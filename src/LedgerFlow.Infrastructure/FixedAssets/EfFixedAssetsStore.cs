using System.Buffers.Binary;
using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FixedAssets;

public sealed class EfFixedAssetsStore : IFixedAssetsStore
{
    public const string ConcurrencyConflictErrorCode = "FA_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatchErrorCode = "FA_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "FA_COMMAND_IN_PROGRESS";
    public const string PeriodNotFoundErrorCode = "FA_PERIOD_NOT_FOUND";
    public const string PeriodLockedErrorCode = "FA_PERIOD_LOCKED";
    public const string ParentAssetNotFoundErrorCode = "FA_PARENT_ASSET_NOT_FOUND";
    public const string SupplierDocumentLineNotFoundErrorCode = "FA_SUPPLIER_DOCUMENT_LINE_NOT_FOUND";
    public const string AssetNotActiveErrorCode = "FA_ASSET_NOT_ACTIVE";
    public const string CapitalizationReversalBlockedErrorCode = "FA_CAPITALIZATION_REVERSAL_BLOCKED";
    public const string DepreciationRunAlreadyPostedErrorCode = "FA_DEPRECIATION_RUN_ALREADY_POSTED";
    public const string DepreciationRunNotFoundErrorCode = "FA_DEPRECIATION_RUN_NOT_FOUND";
    public const string DepreciationRunNotPostedErrorCode = "FA_DEPRECIATION_RUN_NOT_POSTED";
    public const string DepreciationReversalLifoViolationErrorCode = "FA_DEPRECIATION_REVERSAL_LIFO_VIOLATION";
    public const string DepreciationReversalBlockedByDisposalErrorCode = "FA_DEPRECIATION_REVERSAL_BLOCKED_BY_DISPOSAL";
    public const string DisposalNotFoundErrorCode = "FA_DISPOSAL_NOT_FOUND";
    public const string DisposalNotPostedErrorCode = "FA_DISPOSAL_NOT_POSTED";
    public const string ReversalFailedErrorCode = "FA_REVERSAL_FAILED";

    private const string CommandTypeCapitalizeAsset = "CapitalizeFixedAsset";
    private const string CommandTypeReverseCapitalization = "ReverseFixedAssetCapitalization";
    private const string CommandTypeRunPeriodDepreciation = "RunFixedAssetPeriodDepreciation";
    private const string CommandTypeReverseDepreciationRun = "ReverseFixedAssetDepreciationRun";
    private const string CommandTypeDisposeAsset = "DisposeFixedAsset";
    private const string CommandTypeReverseDisposal = "ReverseFixedAssetDisposal";
    private const string CommandTypeImpairAsset = "ImpairFixedAsset";
    private const string CommandTypeTransferAsset = "TransferFixedAsset";

    private const string TargetTypeFixedAsset = "FixedAsset";
    private const string TargetTypeDepreciationRun = "FixedAssetDepreciationRun";
    private const string TargetTypeDisposal = "FixedAssetDisposal";
    private const string TargetTypeImpairment = "FixedAssetImpairment";
    private const string TargetTypeAssetTransfer = "FixedAssetTransfer";

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfFixedAssetsStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfFixedAssetsStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    private EfFixedAssetsStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    public async Task<FixedAssetCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new FixedAssetCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<FixedAssetCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.CurrencyMasters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && c.Code == currencyCode)
            .Select(c => new FixedAssetCurrencyInfo(c.Code, c.Scale, c.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<decimal?> GetActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.ExchangeRateRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.TransactionCurrencyCode == transactionCurrencyCode &&
                        r.BaseCurrencyCode == baseCurrencyCode &&
                        r.EffectiveDate <= effectiveDate)
            .OrderByDescending(r => r.EffectiveDate)
            .ThenByDescending(r => r.Id)
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == glAccountId)
            .Select(a => new FixedAssetGlAccountInfo(
                a.Id,
                a.Code,
                a.NameEn,
                a.IsActive,
                a.IsPostingAccount,
                a.IsControlAccount,
                a.RequiresParty))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<FixedAssetCategoryRecord?> GetCategoryByIdAsync(
        long companyId,
        long categoryId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.FixedAssetCategories
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == companyId && c.Id == categoryId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<FixedAssetCategoryRecord>> ListCategoriesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .OrderBy(c => c.Code)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<FixedAssetCategoryRecord> CreateCategoryAsync(
        FixedAssetCategoryRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.FixedAssetCategories.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "FIXED_ASSET_CATEGORY_CREATED",
            EntityType = "FixedAssetCategory",
            EntityId = record.Id,
            DocumentNo = record.Code,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<FixedAssetDetailsRow?> GetAssetByIdAsync(
        long companyId,
        long assetId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var asset = await context.FixedAssets
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == assetId,
                cancellationToken);
        if (asset is null)
        {
            return null;
        }

        return await LoadAssetDetailsAsync(context, asset, cancellationToken);
    }

    public async Task<IReadOnlyList<FixedAssetDetailsRow>> ListAssetsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var assets = await context.FixedAssets
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderBy(a => a.AssetCode)
            .ToArrayAsync(cancellationToken);

        if (assets.Length == 0)
        {
            return [];
        }

        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var impairmentTotals = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Status == postedImpairmentStatus)
            .GroupBy(i => i.FixedAssetId)
            .Select(g => new { FixedAssetId = g.Key, Total = g.Sum(x => x.ImpairmentAmountBase) })
            .ToDictionaryAsync(x => x.FixedAssetId, x => x.Total, cancellationToken);

        var postedRunStatus = (byte)DepreciationRunStatus.Posted;
        var depreciationCounts = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join run in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { line.CompanyId, Id = line.DepreciationRunId }
                equals new { run.CompanyId, run.Id }
            where line.CompanyId == companyId && run.Status == postedRunStatus
            group line by line.FixedAssetId into g
            select new { FixedAssetId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.FixedAssetId, x => x.Count, cancellationToken);

        return assets
            .Select(a => new FixedAssetDetailsRow(
                a,
                impairmentTotals.GetValueOrDefault(a.Id),
                depreciationCounts.GetValueOrDefault(a.Id)))
            .ToArray();
    }

    public async Task<FixedAssetDetailsRow> CapitalizeAssetAsync(
        long companyId,
        Guid commandId,
        FixedAssetCategoryRecord category,
        string assetCode,
        string name,
        long? parentAssetId,
        string? serialNumber,
        string? location,
        string? custodianName,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? supplierDocumentLineId,
        DateOnly acquisitionDate,
        DateOnly inServiceDate,
        string currencyCode,
        decimal acquisitionCostTransaction,
        decimal exchangeRate,
        decimal acquisitionCostBase,
        decimal salvageValueBase,
        int usefulLifeMonths,
        DepreciationMethod depreciationMethod,
        decimal? decliningBalanceRatePercent,
        long offsetAccountId,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(category);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeCapitalizeAsset}|{companyId}|{assetCode}|{category.Id}|{acquisitionDate:yyyy-MM-dd}|{inServiceDate:yyyy-MM-dd}|{currencyCode}|{acquisitionCostTransaction.ToString(CultureInfo.InvariantCulture)}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{salvageValueBase.ToString(CultureInfo.InvariantCulture)}|{usefulLifeMonths}|{(byte)depreciationMethod}|{offsetAccountId}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var existingAsset = await context.FixedAssets
                .AsNoTracking()
                .SingleAsync(
                    a => a.CompanyId == companyId && a.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
            return await LoadAssetDetailsAsync(context, existingAsset, cancellationToken);
        }

        if (parentAssetId.HasValue)
        {
            var parentExists = await context.FixedAssets
                .AsNoTracking()
                .AnyAsync(
                    a => a.CompanyId == companyId &&
                         a.Id == parentAssetId.Value &&
                         a.Status != (byte)FixedAssetStatus.Reversed,
                    cancellationToken);
            if (!parentExists)
            {
                throw new FixedAssetDomainException(
                    ParentAssetNotFoundErrorCode,
                    $"Parent fixed asset {parentAssetId.Value} was not found.");
            }
        }

        if (supplierDocumentLineId.HasValue)
        {
            var supplierLineExists = await context.SupplierDocumentLines
                .AsNoTracking()
                .AnyAsync(
                    l => l.CompanyId == companyId && l.Id == supplierDocumentLineId.Value,
                    cancellationToken);
            if (!supplierLineExists)
            {
                throw new FixedAssetDomainException(
                    SupplierDocumentLineNotFoundErrorCode,
                    $"Supplier document line {supplierDocumentLineId.Value} was not found.");
            }
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            acquisitionDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeCapitalizeAsset,
            TargetEntityType = TargetTypeFixedAsset,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetCapitalization,
            "FAC",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = docNo,
            JournalType = (byte)JournalType.FixedAssetCapitalization,
            DocumentDate = acquisitionDate,
            PostingDate = acquisitionDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = assetCode,
            Description = description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var debitLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 1,
            AccountId = category.AssetCostAccountId,
            BranchId = branchId,
            DepartmentId = departmentId,
            CostCenterId = costCenterId,
            ProjectId = projectId,
            Debit = acquisitionCostBase,
            Credit = 0m,
            Description = description,
            ReferenceNo = docNo,
            CreatedAtUtc = occurredUtc
        };
        var creditLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 2,
            AccountId = offsetAccountId,
            BranchId = branchId,
            DepartmentId = departmentId,
            CostCenterId = costCenterId,
            ProjectId = projectId,
            Debit = 0m,
            Credit = acquisitionCostBase,
            Description = description,
            ReferenceNo = docNo,
            CreatedAtUtc = occurredUtc
        };
        context.JournalEntryLines.AddRange(debitLine, creditLine);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = acquisitionCostBase;
        journal.TotalCredit = acquisitionCostBase;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        if (!string.Equals(currencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            context.JournalLineCurrencyFacts.AddRange(
                BuildCurrencyFact(
                    companyId,
                    debitLine.Id,
                    currencyCode,
                    acquisitionCostTransaction,
                    baseCurrencyCode,
                    exchangeRate,
                    acquisitionDate,
                    "FixedAssetCapitalization",
                    occurredUtc),
                BuildCurrencyFact(
                    companyId,
                    creditLine.Id,
                    currencyCode,
                    acquisitionCostTransaction,
                    baseCurrencyCode,
                    exchangeRate,
                    acquisitionDate,
                    "FixedAssetCapitalization",
                    occurredUtc));
        }

        var initialStatus = acquisitionCostBase == salvageValueBase
            ? (byte)FixedAssetStatus.FullyDepreciated
            : (byte)FixedAssetStatus.Active;

        var asset = new FixedAssetRecord
        {
            CompanyId = companyId,
            AssetCode = assetCode,
            Name = name,
            Description = description,
            SerialNumber = serialNumber,
            CategoryId = category.Id,
            ParentAssetId = parentAssetId,
            BranchId = branchId,
            DepartmentId = departmentId,
            CostCenterId = costCenterId,
            ProjectId = projectId,
            Location = location,
            Custodian = custodianName,
            AcquisitionDate = acquisitionDate,
            InServiceDate = inServiceDate,
            CurrencyCode = currencyCode,
            ExchangeRate = exchangeRate,
            AcquisitionCostTransaction = acquisitionCostTransaction,
            AcquisitionCostBase = acquisitionCostBase,
            SalvageValueBase = salvageValueBase,
            AccumulatedDepreciationBase = 0m,
            NetBookValueBase = acquisitionCostBase,
            UsefulLifeMonths = usefulLifeMonths,
            DepreciationMethod = (byte)depreciationMethod,
            DecliningBalanceRatePercent = decliningBalanceRatePercent,
            Status = initialStatus,
            SupplierDocumentLineId = supplierDocumentLineId,
            AcquisitionJournalEntryId = journal.Id,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc
        };
        context.FixedAssets.Add(asset);
        await context.SaveChangesAsync(cancellationToken);

        commandExecution.TargetEntityId = asset.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_CAPITALIZED",
            EntityType = TargetTypeFixedAsset,
            EntityId = asset.Id,
            DocumentNo = docNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new FixedAssetDetailsRow(asset, 0m, 0);
    }

    public async Task<FixedAssetDetailsRow> ReverseCapitalizationAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseCapitalization}|{companyId}|{assetId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var existingAsset = await context.FixedAssets
                .AsNoTracking()
                .SingleAsync(
                    a => a.CompanyId == companyId && a.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
            return await LoadAssetDetailsAsync(context, existingAsset, cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);

        if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            throw new FixedAssetDomainException(
                AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' cannot have its capitalization reversed from status '{(FixedAssetStatus)asset.Status}'.");
        }

        var hasActiveDepreciation = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join run in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { line.CompanyId, Id = line.DepreciationRunId }
                equals new { run.CompanyId, run.Id }
            where line.CompanyId == companyId &&
                  line.FixedAssetId == assetId &&
                  run.Status == (byte)DepreciationRunStatus.Posted
            select line.Id)
            .AnyAsync(cancellationToken);
        if (hasActiveDepreciation)
        {
            throw new FixedAssetDomainException(
                CapitalizationReversalBlockedErrorCode,
                $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while non-reversed depreciation runs exist.");
        }

        var hasActiveDisposal = await context.FixedAssetDisposals
            .AsNoTracking()
            .AnyAsync(
                d => d.CompanyId == companyId &&
                     d.FixedAssetId == assetId &&
                     d.Status == (byte)FixedAssetDisposalStatus.Posted,
                cancellationToken);
        if (hasActiveDisposal)
        {
            throw new FixedAssetDomainException(
                CapitalizationReversalBlockedErrorCode,
                $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while a non-reversed disposal exists.");
        }

        var hasActiveImpairment = await context.FixedAssetImpairments
            .AsNoTracking()
            .AnyAsync(
                i => i.CompanyId == companyId &&
                     i.FixedAssetId == assetId &&
                     i.Status == (byte)FixedAssetImpairmentStatus.Posted,
                cancellationToken);
        if (hasActiveImpairment)
        {
            throw new FixedAssetDomainException(
                CapitalizationReversalBlockedErrorCode,
                $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while a non-reversed impairment exists.");
        }

        if (!asset.AcquisitionJournalEntryId.HasValue)
        {
            throw new FixedAssetDomainException(
                ReversalFailedErrorCode,
                $"Fixed asset '{asset.AssetCode}' does not have an acquisition journal entry to reverse.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseCapitalization,
            TargetEntityType = TargetTypeFixedAsset,
            TargetEntityId = asset.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            asset.AcquisitionJournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: null,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: true,
            rejectFixedAssetLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue(ReversalFailedErrorCode, "Failed to reverse fixed asset capitalization journal.");
            throw new FixedAssetDomainException(issue.Code, issue.Message);
        }

        asset.Status = (byte)FixedAssetStatus.Reversed;
        asset.ReversalJournalEntryId = reversalResult.Write!.ReversalJournal.Id;
        asset.UpdatedAtUtc = occurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_CAPITALIZATION_REVERSED",
            EntityType = TargetTypeFixedAsset,
            EntityId = asset.Id,
            DocumentNo = asset.AssetCode,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new FixedAssetDetailsRow(asset, 0m, 0);
    }

    public async Task<FixedAssetDepreciationRunResult> RunPeriodDepreciationAsync(
        long companyId,
        Guid commandId,
        long accountingPeriodId,
        DateOnly runDate,
        string? notes,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeRunPeriodDepreciation}|{companyId}|{accountingPeriodId}|{runDate:yyyy-MM-dd}|{notes}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await LoadDepreciationRunResultAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var period = await LockOpenAccountingPeriodByIdAsync(
            context,
            companyId,
            accountingPeriodId,
            runDate,
            cancellationToken);

        var existingPostedRun = await context.FixedAssetDepreciationRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetDepreciationRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [AccountingPeriodId] = {accountingPeriodId}
                   AND [Status] = {(byte)DepreciationRunStatus.Posted}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (existingPostedRun is not null)
        {
            throw new FixedAssetDomainException(
                DepreciationRunAlreadyPostedErrorCode,
                $"A posted depreciation run ('{existingPostedRun.RunNumber}') already exists for accounting period {accountingPeriodId}.");
        }

        // Lock eligible assets ordered by Id ASC to prevent deadlocks.
        var candidateAssets = await context.FixedAssets
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAsset] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Status] = {(byte)FixedAssetStatus.Active}
                   AND [InServiceDate] <= {period.EndDate}
                 ORDER BY [Id] ASC
                 """)
            .ToArrayAsync(cancellationToken);

        var computedItems = new List<(FixedAssetRecord Asset, DepreciationCalculationResult Calc)>(candidateAssets.Length);
        foreach (var asset in candidateAssets)
        {
            var calc = DepreciationCalculationEngine.CalculatePeriodDepreciation(
                new DepreciationCalculationInput(
                    AssetStatus: (FixedAssetStatus)asset.Status,
                    DepreciationMethod: (DepreciationMethod)asset.DepreciationMethod,
                    InServiceDate: asset.InServiceDate,
                    PeriodStartDate: period.StartDate,
                    PeriodEndDate: period.EndDate,
                    AcquisitionCostBase: asset.AcquisitionCostBase,
                    SalvageValueBase: asset.SalvageValueBase,
                    AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                    UsefulLifeMonths: asset.UsefulLifeMonths,
                    DecliningBalanceRatePercent: asset.DecliningBalanceRatePercent,
                    BaseCurrencyScale: baseCurrencyScale));

            if (calc.DepreciationAmount > 0m)
            {
                computedItems.Add((asset, calc));
            }
        }

        // Reject empty run BEFORE inserting CommandExecution or allocating any sequence number.
        if (computedItems.Count == 0)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.NoEligibleAssetsForPeriodErrorCode,
                $"No eligible fixed assets require depreciation for accounting period {accountingPeriodId}.");
        }

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeRunPeriodDepreciation,
            TargetEntityType = TargetTypeDepreciationRun,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var runNumber = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            period.FiscalYearId,
            FinancialDocumentType.FixedAssetDepreciation,
            "FAD",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var categoryIds = computedItems.Select(x => x.Asset.CategoryId).Distinct().ToArray();
        var categories = await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, cancellationToken);

        var totalDepreciation = computedItems.Sum(x => x.Calc.DepreciationAmount);
        var journalDescription = string.IsNullOrWhiteSpace(notes)
            ? $"Fixed asset depreciation run {runNumber} for period {period.StartDate:yyyy-MM-dd} to {period.EndDate:yyyy-MM-dd}"
            : notes;

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = runNumber,
            JournalType = (byte)JournalType.FixedAssetDepreciation,
            DocumentDate = runDate,
            PostingDate = runDate,
            FiscalYearId = period.FiscalYearId,
            AccountingPeriodId = period.Id,
            ReferenceNo = runNumber,
            Description = journalDescription,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = new List<JournalEntryLine>(computedItems.Count * 2);
        var lineNo = 1;
        foreach (var (asset, calc) in computedItems)
        {
            var category = categories[asset.CategoryId];
            var lineDesc = $"Depreciation {runNumber} - {asset.AssetCode}";

            journalLines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = lineNo++,
                AccountId = category.DepreciationExpenseAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = calc.DepreciationAmount,
                Credit = 0m,
                Description = lineDesc,
                ReferenceNo = asset.AssetCode,
                CreatedAtUtc = occurredUtc
            });

            journalLines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = lineNo++,
                AccountId = category.AccumulatedDepreciationAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = 0m,
                Credit = calc.DepreciationAmount,
                Description = lineDesc,
                ReferenceNo = asset.AssetCode,
                CreatedAtUtc = occurredUtc
            });
        }
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = totalDepreciation;
        journal.TotalCredit = totalDepreciation;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        var run = new FixedAssetDepreciationRunRecord
        {
            CompanyId = companyId,
            RunNumber = runNumber,
            AccountingPeriodId = period.Id,
            RunDate = runDate,
            Status = (byte)DepreciationRunStatus.Draft,
            AssetCount = computedItems.Count,
            TotalDepreciationBase = totalDepreciation,
            JournalEntryId = journal.Id,
            Notes = notes,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = null
        };
        context.FixedAssetDepreciationRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);

        var runLineDetails = new List<FixedAssetDepreciationLineDetail>(computedItems.Count);
        foreach (var (asset, calc) in computedItems)
        {
            var depLine = new FixedAssetDepreciationLineRecord
            {
                CompanyId = companyId,
                DepreciationRunId = run.Id,
                FixedAssetId = asset.Id,
                DepreciationAmountBase = calc.DepreciationAmount,
                AccumulatedDepreciationBeforeBase = asset.AccumulatedDepreciationBase,
                AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciation,
                NetBookValueBeforeBase = asset.NetBookValueBase,
                NetBookValueAfterBase = calc.NewNetBookValue,
                WasProRata = calc.WasProRata,
                WasCappedAtSalvage = calc.WasCappedAtSalvage,
                BecameFullyDepreciated = calc.BecomesFullyDepreciated,
                CreatedAtUtc = occurredAtUtc
            };
            context.FixedAssetDepreciationLines.Add(depLine);
            runLineDetails.Add(new FixedAssetDepreciationLineDetail(depLine, asset.AssetCode, asset.Name));

            asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciation;
            asset.NetBookValueBase = calc.NewNetBookValue;
            asset.LastDepreciationPeriodId = period.Id;
            if (calc.BecomesFullyDepreciated)
            {
                asset.Status = (byte)FixedAssetStatus.FullyDepreciated;
            }
            asset.UpdatedAtUtc = occurredAtUtc;
        }
        await context.SaveChangesAsync(cancellationToken);

        run.Status = (byte)DepreciationRunStatus.Posted;
        run.PostedAtUtc = occurredAtUtc;

        commandExecution.TargetEntityId = run.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DEPRECIATION_POSTED",
            EntityType = TargetTypeDepreciationRun,
            EntityId = run.Id,
            DocumentNo = run.RunNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return new FixedAssetDepreciationRunResult(run, runLineDetails);
    }

    public async Task<FixedAssetDepreciationRunResult> ReverseDepreciationRunAsync(
        long companyId,
        long depreciationRunId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseDepreciationRun}|{companyId}|{depreciationRunId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await LoadDepreciationRunResultAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                cancellationToken);
        }

        var run = await context.FixedAssetDepreciationRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetDepreciationRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {depreciationRunId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (run is null)
        {
            throw new FixedAssetDomainException(
                DepreciationRunNotFoundErrorCode,
                $"Depreciation run {depreciationRunId} was not found.");
        }

        EnsureRowVersionMatches(run.RowVersion, expectedRowVersion, TargetTypeDepreciationRun);

        if ((DepreciationRunStatus)run.Status != DepreciationRunStatus.Posted)
        {
            throw new FixedAssetDomainException(
                DepreciationRunNotPostedErrorCode,
                $"Depreciation run '{run.RunNumber}' is not in Posted status.");
        }

        var runLines = await context.FixedAssetDepreciationLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.DepreciationRunId == run.Id)
            .OrderBy(l => l.FixedAssetId)
            .ToArrayAsync(cancellationToken);

        var assetIds = runLines.Select(l => l.FixedAssetId).Distinct().OrderBy(id => id).ToArray();

        // Lock all affected assets in deterministic Id ASC order.
        var lockedAssets = new Dictionary<long, FixedAssetRecord>(assetIds.Length);
        foreach (var assetId in assetIds)
        {
            var locked = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
            if (locked is null)
            {
                throw new FixedAssetDomainException(
                    FixedAssetsService.AssetNotFoundErrorCode,
                    $"Fixed asset {assetId} referenced by depreciation run '{run.RunNumber}' was not found.");
            }
            lockedAssets[assetId] = locked;
        }

        var runPeriod = await context.AccountingPeriods
            .AsNoTracking()
            .SingleAsync(
                p => p.CompanyId == companyId && p.Id == run.AccountingPeriodId,
                cancellationToken);

        // Strict LIFO check 1: no later non-reversed depreciation run for any asset in this run.
        var hasLaterPostedRun = await (
            from otherLine in context.FixedAssetDepreciationLines.AsNoTracking()
            join otherRun in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { otherLine.CompanyId, Id = otherLine.DepreciationRunId }
                equals new { otherRun.CompanyId, otherRun.Id }
            join otherPeriod in context.AccountingPeriods.AsNoTracking()
                on new { otherRun.CompanyId, Id = otherRun.AccountingPeriodId }
                equals new { otherPeriod.CompanyId, otherPeriod.Id }
            where otherLine.CompanyId == companyId &&
                  assetIds.Contains(otherLine.FixedAssetId) &&
                  otherRun.Status == (byte)DepreciationRunStatus.Posted &&
                  otherRun.Id != run.Id &&
                  (otherPeriod.StartDate > runPeriod.StartDate ||
                   (otherPeriod.StartDate == runPeriod.StartDate && otherRun.Id > run.Id))
            select otherRun.Id)
            .AnyAsync(cancellationToken);
        if (hasLaterPostedRun)
        {
            throw new FixedAssetDomainException(
                DepreciationReversalLifoViolationErrorCode,
                $"Cannot reverse depreciation run '{run.RunNumber}' because a later non-reversed depreciation run exists for one or more assets in this run.");
        }

        // Strict LIFO check 2: no active disposal for any asset in this run.
        var hasActiveDisposal = await context.FixedAssetDisposals
            .AsNoTracking()
            .AnyAsync(
                d => d.CompanyId == companyId &&
                     assetIds.Contains(d.FixedAssetId) &&
                     d.Status == (byte)FixedAssetDisposalStatus.Posted,
                cancellationToken);
        if (hasActiveDisposal)
        {
            throw new FixedAssetDomainException(
                DepreciationReversalBlockedByDisposalErrorCode,
                $"Cannot reverse depreciation run '{run.RunNumber}' because one or more assets in this run have an active disposal.");
        }

        if (!run.JournalEntryId.HasValue)
        {
            throw new FixedAssetDomainException(
                ReversalFailedErrorCode,
                $"Depreciation run '{run.RunNumber}' does not have a journal entry to reverse.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseDepreciationRun,
            TargetEntityType = TargetTypeDepreciationRun,
            TargetEntityId = run.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            run.JournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: null,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: true,
            rejectFixedAssetLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue(ReversalFailedErrorCode, "Failed to reverse depreciation run journal.");
            throw new FixedAssetDomainException(issue.Code, issue.Message);
        }

        // Only update governed reversal columns so TR_FixedAssetDepreciationRun_ImmutablePosted permits the transition.
        run.Status = (byte)DepreciationRunStatus.Reversed;
        run.ReversalJournalEntryId = reversalResult.Write!.ReversalJournal.Id;
        run.ReversalReason = reason;
        run.ReversedByUserId = userId;
        run.ReversedAtUtc = occurredAtUtc;

        var previousPeriodsByAsset = await (
            from prevLine in context.FixedAssetDepreciationLines.AsNoTracking()
            join prevRun in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { prevLine.CompanyId, Id = prevLine.DepreciationRunId }
                equals new { prevRun.CompanyId, prevRun.Id }
            join prevPeriod in context.AccountingPeriods.AsNoTracking()
                on new { prevRun.CompanyId, Id = prevRun.AccountingPeriodId }
                equals new { prevPeriod.CompanyId, prevPeriod.Id }
            where prevLine.CompanyId == companyId &&
                  assetIds.Contains(prevLine.FixedAssetId) &&
                  prevRun.Status == (byte)DepreciationRunStatus.Posted &&
                  prevRun.Id != run.Id
            select new
            {
                prevLine.FixedAssetId,
                prevRun.AccountingPeriodId,
                prevPeriod.StartDate,
                prevRun.Id
            })
            .ToArrayAsync(cancellationToken);

        var latestPriorPeriodLookup = previousPeriodsByAsset
            .GroupBy(x => x.FixedAssetId)
            .ToDictionary(
                g => g.Key,
                g => (long?)g.OrderByDescending(x => x.StartDate).ThenByDescending(x => x.Id).First().AccountingPeriodId);

        foreach (var line in runLines)
        {
            var asset = lockedAssets[line.FixedAssetId];
            asset.AccumulatedDepreciationBase -= line.DepreciationAmountBase;
            asset.NetBookValueBase = asset.AcquisitionCostBase - asset.AccumulatedDepreciationBase;
            asset.Status = asset.NetBookValueBase == asset.SalvageValueBase
                ? (byte)FixedAssetStatus.FullyDepreciated
                : (byte)FixedAssetStatus.Active;
            asset.LastDepreciationPeriodId = latestPriorPeriodLookup.GetValueOrDefault(asset.Id);
            asset.UpdatedAtUtc = occurredAtUtc;
        }

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DEPRECIATION_REVERSED",
            EntityType = TargetTypeDepreciationRun,
            EntityId = run.Id,
            DocumentNo = run.RunNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeDepreciationRun, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        var lineDetails = runLines
            .Select(l => new FixedAssetDepreciationLineDetail(
                l,
                lockedAssets[l.FixedAssetId].AssetCode,
                lockedAssets[l.FixedAssetId].Name))
            .ToArray();
        return new FixedAssetDepreciationRunResult(run, lineDetails);
    }

    public async Task<FixedAssetTransferRecord> TransferAssetAsync(
        long companyId,
        long assetId,
        DateOnly transferDate,
        string? toLocation,
        string? toCustodianName,
        long? toBranchId,
        long? toDepartmentId,
        long? toCostCenterId,
        long? toProjectId,
        string notes,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (commandId.HasValue && commandId.Value == Guid.Empty)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (commandId.HasValue)
        {
            var requestHash = ComputeRequestHash(
                $"{CommandTypeTransferAsset}|{companyId}|{assetId}|{transferDate:yyyy-MM-dd}|{toLocation}|{toCustodianName}|{toBranchId}|{toDepartmentId}|{toCostCenterId}|{toProjectId}|{notes}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId.Value,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                return await context.FixedAssetTransfers
                    .AsNoTracking()
                    .SingleAsync(t => t.CompanyId == companyId && t.Id == existingCommand.TargetEntityId!.Value, cancellationToken);
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId.Value,
                CommandType = CommandTypeTransferAsset,
                TargetEntityType = TargetTypeAssetTransfer,
                TargetEntityId = null,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc.UtcDateTime
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);
        context.Entry(asset).Property(a => a.RowVersion).OriginalValue = expectedRowVersion;

        var transferValidation = new FixedAssetTransferRequest(
            AssetStatus: (FixedAssetStatus)asset.Status,
            InServiceDate: asset.InServiceDate,
            TransferDate: transferDate,
            CurrentBranchId: asset.BranchId.HasValue ? ToDeterministicGuid(asset.BranchId.Value) : null,
            TargetBranchId: toBranchId.HasValue ? ToDeterministicGuid(toBranchId.Value) : null,
            CurrentCostCenterId: asset.CostCenterId.HasValue ? ToDeterministicGuid(asset.CostCenterId.Value) : null,
            TargetCostCenterId: toCostCenterId.HasValue ? ToDeterministicGuid(toCostCenterId.Value) : null,
            CurrentProjectId: asset.ProjectId.HasValue ? ToDeterministicGuid(asset.ProjectId.Value) : null,
            TargetProjectId: toProjectId.HasValue ? ToDeterministicGuid(toProjectId.Value) : null,
            CurrentDepartmentId: asset.DepartmentId.HasValue ? ToDeterministicGuid(asset.DepartmentId.Value) : null,
            TargetDepartmentId: toDepartmentId.HasValue ? ToDeterministicGuid(toDepartmentId.Value) : null,
            CurrentLocation: asset.Location,
            TargetLocation: toLocation,
            CurrentCustodian: asset.Custodian,
            TargetCustodian: toCustodianName);
        FixedAssetMasterRules.EnsureValidTransfer(transferValidation);

        var transfer = new FixedAssetTransferRecord
        {
            CompanyId = companyId,
            FixedAssetId = asset.Id,
            TransferDate = transferDate,
            FromBranchId = asset.BranchId,
            ToBranchId = toBranchId,
            FromDepartmentId = asset.DepartmentId,
            ToDepartmentId = toDepartmentId,
            FromCostCenterId = asset.CostCenterId,
            ToCostCenterId = toCostCenterId,
            FromProjectId = asset.ProjectId,
            ToProjectId = toProjectId,
            FromLocation = asset.Location,
            ToLocation = toLocation,
            FromCustodian = asset.Custodian,
            ToCustodian = toCustodianName,
            Reason = notes,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.FixedAssetTransfers.Add(transfer);

        asset.BranchId = toBranchId;
        asset.DepartmentId = toDepartmentId;
        asset.CostCenterId = toCostCenterId;
        asset.ProjectId = toProjectId;
        asset.Location = toLocation;
        asset.Custodian = toCustodianName;
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        if (commandExecution is not null)
        {
            commandExecution.TargetEntityId = transfer.Id;
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = occurredAtUtc.UtcDateTime;
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_TRANSFERRED",
            EntityType = "FixedAssetTransfer",
            EntityId = transfer.Id,
            DocumentNo = asset.AssetCode,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = notes
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return transfer;
    }

    public async Task<FixedAssetDisposalRecord> DisposeAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly disposalDate,
        AssetDisposalKind disposalKind,
        decimal proceedsBase,
        long? proceedsAccountId,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeDisposeAsset}|{companyId}|{assetId}|{disposalDate:yyyy-MM-dd}|{(byte)disposalKind}|{proceedsBase.ToString(CultureInfo.InvariantCulture)}|{proceedsAccountId}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetDisposals
                .AsNoTracking()
                .SingleAsync(
                    d => d.CompanyId == companyId && d.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);

        var calc = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: (FixedAssetStatus)asset.Status,
                DisposalKind: disposalKind,
                InServiceDate: asset.InServiceDate,
                DisposalDate: disposalDate,
                AcquisitionCostBase: asset.AcquisitionCostBase,
                AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                ProceedsBase: proceedsBase,
                BaseCurrencyScale: baseCurrencyScale));

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            disposalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeDisposeAsset,
            TargetEntityType = TargetTypeDisposal,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var disposalNumber = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetDisposal,
            "FDS",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = disposalNumber,
            JournalType = (byte)JournalType.FixedAssetDisposal,
            DocumentDate = disposalDate,
            PostingDate = disposalDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = $"Disposal ({disposalKind}) of {asset.AssetCode}: {reason}",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = new List<JournalEntryLine>(calc.Legs.Count);
        var lineNo = 1;
        foreach (var leg in calc.Legs)
        {
            var accountId = leg.Role switch
            {
                AssetDisposalLegRole.ProceedsReceivableOrCash => proceedsAccountId
                    ?? throw new FixedAssetDomainException(
                        AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                        "Proceeds GL account is required when disposal proceeds are greater than zero."),
                AssetDisposalLegRole.AccumulatedDepreciationDerecognition => category.AccumulatedDepreciationAccountId,
                AssetDisposalLegRole.DisposalLoss => category.DisposalLossAccountId,
                AssetDisposalLegRole.AssetCostDerecognition => category.AssetCostAccountId,
                AssetDisposalLegRole.DisposalGain => category.DisposalGainAccountId,
                _ => throw new FixedAssetDomainException(
                    AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                    $"Unsupported disposal journal leg role '{leg.Role}'.")
            };

            journalLines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = lineNo++,
                AccountId = accountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = leg.IsDebit ? leg.AmountBase : 0m,
                Credit = leg.IsDebit ? 0m : leg.AmountBase,
                Description = $"{leg.Role} - {asset.AssetCode}",
                ReferenceNo = disposalNumber,
                CreatedAtUtc = occurredUtc
            });
        }
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calc.TotalDebitBase;
        journal.TotalCredit = calc.TotalCreditBase;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        var disposal = new FixedAssetDisposalRecord
        {
            CompanyId = companyId,
            DisposalNumber = disposalNumber,
            FixedAssetId = asset.Id,
            DisposalKind = (byte)disposalKind,
            DisposalDate = disposalDate,
            AcquisitionCostBase = calc.AcquisitionCostBase,
            AccumulatedDepreciationBase = calc.AccumulatedDepreciationBase,
            NetBookValueBase = calc.NetBookValueBase,
            ProceedsBase = calc.ProceedsBase,
            GainOrLossBase = calc.GainOrLossBase,
            ProceedsAccountId = proceedsAccountId,
            JournalEntryId = journal.Id,
            Status = (byte)FixedAssetDisposalStatus.Posted,
            Notes = reason,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = occurredAtUtc
        };
        context.FixedAssetDisposals.Add(disposal);

        asset.Status = (byte)FixedAssetStatus.Disposed;
        asset.DisposedDate = disposalDate;
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        commandExecution.TargetEntityId = disposal.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DISPOSED",
            EntityType = TargetTypeDisposal,
            EntityId = disposal.Id,
            DocumentNo = disposal.DisposalNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return disposal;
    }

    public async Task<FixedAssetDisposalRecord> ReverseDisposalAsync(
        long companyId,
        long disposalId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseDisposal}|{companyId}|{disposalId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetDisposals
                .AsNoTracking()
                .SingleAsync(
                    d => d.CompanyId == companyId && d.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var disposal = await context.FixedAssetDisposals
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetDisposal] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {disposalId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (disposal is null)
        {
            throw new FixedAssetDomainException(
                DisposalNotFoundErrorCode,
                $"Fixed asset disposal {disposalId} was not found.");
        }

        EnsureRowVersionMatches(disposal.RowVersion, expectedRowVersion, TargetTypeDisposal);

        if ((FixedAssetDisposalStatus)disposal.Status != FixedAssetDisposalStatus.Posted)
        {
            throw new FixedAssetDomainException(
                DisposalNotPostedErrorCode,
                $"Fixed asset disposal '{disposal.DisposalNumber}' is not in Posted status.");
        }

        var asset = await LockFixedAssetAsync(context, companyId, disposal.FixedAssetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {disposal.FixedAssetId} was not found.");
        }

        if ((FixedAssetStatus)asset.Status != FixedAssetStatus.Disposed)
        {
            throw new FixedAssetDomainException(
                AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' is not in Disposed status.");
        }

        if (!disposal.JournalEntryId.HasValue)
        {
            throw new FixedAssetDomainException(
                ReversalFailedErrorCode,
                $"Fixed asset disposal '{disposal.DisposalNumber}' does not have a journal entry to reverse.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseDisposal,
            TargetEntityType = TargetTypeDisposal,
            TargetEntityId = disposal.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            disposal.JournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: null,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: true,
            rejectFixedAssetLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue(ReversalFailedErrorCode, "Failed to reverse fixed asset disposal journal.");
            throw new FixedAssetDomainException(issue.Code, issue.Message);
        }

        // Only update governed reversal columns so TR_FixedAssetDisposal_ImmutablePosted permits the transition.
        disposal.Status = (byte)FixedAssetDisposalStatus.Reversed;
        disposal.ReversalJournalEntryId = reversalResult.Write!.ReversalJournal.Id;
        disposal.ReversalReason = reason;
        disposal.ReversedByUserId = userId;
        disposal.ReversedAtUtc = occurredAtUtc;

        asset.Status = asset.NetBookValueBase == asset.SalvageValueBase
            ? (byte)FixedAssetStatus.FullyDepreciated
            : (byte)FixedAssetStatus.Active;
        asset.DisposedDate = null;
        asset.UpdatedAtUtc = occurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_DISPOSAL_REVERSED",
            EntityType = TargetTypeDisposal,
            EntityId = disposal.Id,
            DocumentNo = disposal.DisposalNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeDisposal, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return disposal;
    }

    public async Task<FixedAssetImpairmentRecord> ImpairAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly impairmentDate,
        decimal impairmentAmountBase,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeImpairAsset}|{companyId}|{assetId}|{impairmentDate:yyyy-MM-dd}|{impairmentAmountBase.ToString(CultureInfo.InvariantCulture)}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.FixedAssetImpairments
                .AsNoTracking()
                .SingleAsync(
                    i => i.CompanyId == companyId && i.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);

        if (impairmentDate < asset.InServiceDate)
        {
            throw new FixedAssetDomainException(
                AssetDisposalAndImpairmentCalculator.InvalidImpairmentInputErrorCode,
                "Impairment date must be on or after the asset in-service date.");
        }

        var calc = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
            new AssetImpairmentCalculationInput(
                AssetStatus: (FixedAssetStatus)asset.Status,
                AcquisitionCostBase: asset.AcquisitionCostBase,
                AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                SalvageValueBase: asset.SalvageValueBase,
                ImpairmentAmountBase: impairmentAmountBase,
                BaseCurrencyScale: baseCurrencyScale));

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            impairmentDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeImpairAsset,
            TargetEntityType = TargetTypeImpairment,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var impairmentNumber = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetAdjustment,
            "FAA",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = impairmentNumber,
            JournalType = (byte)JournalType.FixedAssetAdjustment,
            DocumentDate = impairmentDate,
            PostingDate = impairmentDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = $"Impairment of {asset.AssetCode}: {reason}",
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = category.ImpairmentLossAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = calc.ImpairmentAmountBase,
                Credit = 0m,
                Description = $"Impairment loss - {asset.AssetCode}",
                ReferenceNo = impairmentNumber,
                CreatedAtUtc = occurredUtc
            },
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = category.AccumulatedDepreciationAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = 0m,
                Credit = calc.ImpairmentAmountBase,
                Description = $"Accumulated impairment - {asset.AssetCode}",
                ReferenceNo = impairmentNumber,
                CreatedAtUtc = occurredUtc
            });
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calc.ImpairmentAmountBase;
        journal.TotalCredit = calc.ImpairmentAmountBase;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        var impairment = new FixedAssetImpairmentRecord
        {
            CompanyId = companyId,
            ImpairmentNumber = impairmentNumber,
            FixedAssetId = asset.Id,
            ImpairmentDate = impairmentDate,
            ImpairmentAmountBase = calc.ImpairmentAmountBase,
            AccumulatedDepreciationBeforeBase = calc.PreviousAccumulatedDepreciationBase,
            AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciationBase,
            NetBookValueBeforeBase = calc.PreviousNetBookValueBase,
            NetBookValueAfterBase = calc.NewNetBookValueBase,
            JournalEntryId = journal.Id,
            Status = (byte)FixedAssetImpairmentStatus.Posted,
            Reason = reason,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = occurredAtUtc
        };
        context.FixedAssetImpairments.Add(impairment);

        asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciationBase;
        asset.NetBookValueBase = calc.NewNetBookValueBase;
        if (calc.BecomesFullyDepreciated)
        {
            asset.Status = (byte)FixedAssetStatus.FullyDepreciated;
        }
        asset.UpdatedAtUtc = occurredAtUtc;

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        commandExecution.TargetEntityId = impairment.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_IMPAIRED",
            EntityType = TargetTypeImpairment,
            EntityId = impairment.Id,
            DocumentNo = impairment.ImpairmentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return impairment;
    }

    public async Task<FixedAssetRegisterReportData?> LoadRegisterReportDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new FixedAssetCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            return null;
        }

        var joinedAssets = await (
            from asset in context.FixedAssets.AsNoTracking()
            join category in context.FixedAssetCategories.AsNoTracking()
                on new { asset.CompanyId, Id = asset.CategoryId }
                equals new { category.CompanyId, category.Id }
            where asset.CompanyId == companyId &&
                  asset.Status != (byte)FixedAssetStatus.Reversed
            orderby asset.AssetCode
            select new
            {
                Asset = asset,
                CategoryCode = category.Code
            })
            .ToArrayAsync(cancellationToken);

        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var impairmentTotals = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.Status == postedImpairmentStatus)
            .GroupBy(i => i.FixedAssetId)
            .Select(g => new { FixedAssetId = g.Key, Total = g.Sum(x => x.ImpairmentAmountBase) })
            .ToDictionaryAsync(x => x.FixedAssetId, x => x.Total, cancellationToken);

        var rows = joinedAssets
            .Select(x => new FixedAssetRegisterRow(
                x.Asset,
                x.CategoryCode,
                impairmentTotals.GetValueOrDefault(x.Asset.Id)))
            .ToArray();

        var categoryAccounts = await context.FixedAssetCategories
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .Select(c => new { c.AssetCostAccountId, c.AccumulatedDepreciationAccountId })
            .ToArrayAsync(cancellationToken);

        var costAccountIds = categoryAccounts
            .Select(c => c.AssetCostAccountId)
            .Distinct()
            .ToArray();
        var accumDeprAccountIds = categoryAccounts
            .Select(c => c.AccumulatedDepreciationAccountId)
            .Distinct()
            .ToArray();

        var postedJournalStatus = (byte)JournalStatus.Posted;
        var glAssetCostBalance = 0m;
        if (costAccountIds.Length > 0)
        {
            glAssetCostBalance = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      costAccountIds.Contains(line.AccountId) &&
                      entry.Status == postedJournalStatus &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;
        }

        var glAccumDeprBalance = 0m;
        if (accumDeprAccountIds.Length > 0)
        {
            glAccumDeprBalance = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      accumDeprAccountIds.Contains(line.AccountId) &&
                      entry.Status == postedJournalStatus &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Credit - line.Debit))
                .SumAsync(cancellationToken) ?? 0m;
        }

        return new FixedAssetRegisterReportData(
            company,
            rows,
            glAssetCostBalance,
            glAccumDeprBalance);
    }

    private static async Task<FixedAssetDetailsRow> LoadAssetDetailsAsync(
        LedgerFlowDbContext context,
        FixedAssetRecord asset,
        CancellationToken cancellationToken)
    {
        var postedImpairmentStatus = (byte)FixedAssetImpairmentStatus.Posted;
        var impairmentTotal = await context.FixedAssetImpairments
            .AsNoTracking()
            .Where(i => i.CompanyId == asset.CompanyId &&
                        i.FixedAssetId == asset.Id &&
                        i.Status == postedImpairmentStatus)
            .SumAsync(i => (decimal?)i.ImpairmentAmountBase, cancellationToken) ?? 0m;

        var postedRunStatus = (byte)DepreciationRunStatus.Posted;
        var periodsPosted = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join run in context.FixedAssetDepreciationRuns.AsNoTracking()
                on new { line.CompanyId, Id = line.DepreciationRunId }
                equals new { run.CompanyId, run.Id }
            where line.CompanyId == asset.CompanyId &&
                  line.FixedAssetId == asset.Id &&
                  run.Status == postedRunStatus
            select line.Id)
            .CountAsync(cancellationToken);

        return new FixedAssetDetailsRow(asset, impairmentTotal, periodsPosted);
    }

    private static async Task<FixedAssetDepreciationRunResult> LoadDepreciationRunResultAsync(
        LedgerFlowDbContext context,
        long companyId,
        long depreciationRunId,
        CancellationToken cancellationToken)
    {
        var run = await context.FixedAssetDepreciationRuns
            .AsNoTracking()
            .SingleAsync(
                r => r.CompanyId == companyId && r.Id == depreciationRunId,
                cancellationToken);

        var lines = await (
            from line in context.FixedAssetDepreciationLines.AsNoTracking()
            join asset in context.FixedAssets.AsNoTracking()
                on new { line.CompanyId, Id = line.FixedAssetId }
                equals new { asset.CompanyId, asset.Id }
            where line.CompanyId == companyId && line.DepreciationRunId == depreciationRunId
            orderby line.FixedAssetId
            select new FixedAssetDepreciationLineDetail(line, asset.AssetCode, asset.Name))
            .ToArrayAsync(cancellationToken);

        return new FixedAssetDepreciationRunResult(run, lines);
    }

    private static async Task<FixedAssetRecord?> LockFixedAssetAsync(
        LedgerFlowDbContext context,
        long companyId,
        long assetId,
        CancellationToken cancellationToken) =>
        await context.FixedAssets
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAsset] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {assetId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<(long FiscalYearId, long AccountingPeriodId)> LockOpenPostingPeriodByDateAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        var periods = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [StartDate] <= {postingDate}
                   AND [EndDate] >= {postingDate}
                 """)
            .ToArrayAsync(cancellationToken);

        if (periods.Length != 1)
        {
            throw new FixedAssetDomainException(
                PeriodNotFoundErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not resolve to a unique accounting period.");
        }

        var period = periods[0];
        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == period.FiscalYearId,
                cancellationToken);

        if (fiscalYear is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate)
        {
            throw new FixedAssetDomainException(
                PeriodLockedErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not belong to an open fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new FixedAssetDomainException(
                PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period for {postingDate:yyyy-MM-dd} is soft-closed."
                    : $"Accounting period for {postingDate:yyyy-MM-dd} is locked.");
        }

        return (fiscalYear.Id, period.Id);
    }

    private static async Task<AccountingPeriod> LockOpenAccountingPeriodByIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountingPeriodId,
        DateOnly runDate,
        CancellationToken cancellationToken)
    {
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {accountingPeriodId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (period is null)
        {
            throw new FixedAssetDomainException(
                PeriodNotFoundErrorCode,
                $"Accounting period {accountingPeriodId} was not found.");
        }

        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                fy => fy.CompanyId == companyId && fy.Id == period.FiscalYearId,
                cancellationToken);

        if (fiscalYear is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            runDate < fiscalYear.StartDate ||
            runDate > fiscalYear.EndDate ||
            runDate < period.StartDate ||
            runDate > period.EndDate)
        {
            throw new FixedAssetDomainException(
                PeriodLockedErrorCode,
                $"Run date {runDate:yyyy-MM-dd} is outside the selected open accounting period or fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new FixedAssetDomainException(
                PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period {accountingPeriodId} is soft-closed."
                    : $"Accounting period {accountingPeriodId} is locked.");
        }

        return period;
    }

    private static JournalLineCurrencyFact BuildCurrencyFact(
        long companyId,
        long journalEntryLineId,
        string transactionCurrencyCode,
        decimal transactionAmount,
        string baseCurrencyCode,
        decimal rate,
        DateOnly rateEffectiveDate,
        string rateSource,
        DateTime createdAtUtc) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryLineId = journalEntryLineId,
            TransactionCurrencyCode = transactionCurrencyCode,
            TransactionAmount = transactionAmount,
            BaseCurrencyCode = baseCurrencyCode,
            Rate = rate,
            RateEffectiveDate = rateEffectiveDate,
            RateSource = rateSource,
            CreatedAtUtc = createdAtUtc
        };

    private static Guid ToDeterministicGuid(long id)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
        return new Guid(bytes);
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new FixedAssetDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new FixedAssetDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static void EnsureRowVersionMatches(byte[] current, byte[] expected, string entityName)
    {
        if (!current.SequenceEqual(expected))
        {
            throw new FixedAssetDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified by another user or process.");
        }
    }

    private static async Task SaveWithConcurrencyGuardAsync(
        LedgerFlowDbContext context,
        string entityName,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new FixedAssetDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified concurrently.",
                ex);
        }
    }
}
