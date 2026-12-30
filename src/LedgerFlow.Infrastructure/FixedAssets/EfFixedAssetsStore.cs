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

public sealed partial class EfFixedAssetsStore : IFixedAssetsStore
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
