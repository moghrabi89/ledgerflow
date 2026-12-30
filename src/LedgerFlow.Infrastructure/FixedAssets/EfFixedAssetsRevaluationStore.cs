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

public sealed class EfFixedAssetsRevaluationStore : IFixedAssetsRevaluationStore
{
    private const string CommandTypeReverseImpairment = "ReverseFixedAssetImpairment";
    private const string TargetTypeFixedAsset = "FixedAsset";
    private const string TargetTypeRevaluation = "FixedAssetRevaluation";
    private const string TargetTypeImpairment = "FixedAssetImpairment";

    private const byte RevaluationStatusPosted = 1;

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfFixedAssetsRevaluationStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfFixedAssetsRevaluationStore(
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

    private EfFixedAssetsRevaluationStore(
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

    public async Task<FixedAssetRevaluationAssetSnapshot?> GetAssetSnapshotAsync(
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

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        return new FixedAssetRevaluationAssetSnapshot(asset, category);
    }

    public async Task<FixedAssetImpairmentSnapshot?> GetImpairmentSnapshotAsync(
        long companyId,
        long impairmentId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var impairment = await context.FixedAssetImpairments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                i => i.CompanyId == companyId && i.Id == impairmentId,
                cancellationToken);
        if (impairment is null)
        {
            return null;
        }

        var asset = await context.FixedAssets
            .AsNoTracking()
            .SingleAsync(
                a => a.CompanyId == companyId && a.Id == impairment.FixedAssetId,
                cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        return new FixedAssetImpairmentSnapshot(impairment, asset, category);
    }

    public async Task<IReadOnlyList<FixedAssetRevaluationSummary>> ListRevaluationsAsync(
        long companyId,
        long? assetId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var query =
            from rev in context.FixedAssetRevaluations.AsNoTracking()
            join asset in context.FixedAssets.AsNoTracking()
                on new { rev.CompanyId, Id = rev.FixedAssetId }
                equals new { asset.CompanyId, asset.Id }
            where rev.CompanyId == companyId &&
                  (!assetId.HasValue || rev.FixedAssetId == assetId.Value)
            orderby rev.RevaluationDate descending, rev.Id descending
            select new { Revaluation = rev, asset.AssetCode, asset.PriorRevaluationLossInPnl };

        var rows = await query.ToArrayAsync(cancellationToken);
        return rows
            .Select(x => MapRevaluationSummary(x.Revaluation, x.AssetCode, x.PriorRevaluationLossInPnl))
            .ToArray();
    }

    public async Task<FixedAssetRevaluationSummary> RevalueAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly revaluationDate,
        decimal fairValue,
        long revaluationSurplusAccountId,
        long revaluationPnlAccountId,
        string? notes,
        byte[]? expectedRowVersion,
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

        var roundedFairValue = CurrencyRules.RoundMonetary(fairValue, baseCurrencyScale);

        var existingRevaluation = await context.FixedAssetRevaluations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetRevaluation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [CommandId] = {commandId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (existingRevaluation is not null)
        {
            if (existingRevaluation.FixedAssetId != assetId ||
                existingRevaluation.RevaluationDate != revaluationDate ||
                existingRevaluation.FairValue != roundedFairValue ||
                existingRevaluation.RevaluationSurplusAccountId != revaluationSurplusAccountId ||
                existingRevaluation.RevaluationPnlAccountId != revaluationPnlAccountId)
            {
                throw new FixedAssetDomainException(
                    EfFixedAssetsStore.CommandIdReuseMismatchErrorCode,
                    $"CommandId '{commandId}' was already used with different revaluation parameters.");
            }

            var existingAsset = await context.FixedAssets
                .AsNoTracking()
                .SingleAsync(
                    a => a.CompanyId == companyId && a.Id == existingRevaluation.FixedAssetId,
                    cancellationToken);

            return MapRevaluationSummary(
                existingRevaluation,
                existingAsset.AssetCode,
                existingAsset.PriorRevaluationLossInPnl);
        }

        var asset = await LockFixedAssetAsync(context, companyId, assetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {assetId} was not found.");
        }

        if (expectedRowVersion is not null)
        {
            EnsureRowVersionMatches(asset.RowVersion, expectedRowVersion, TargetTypeFixedAsset);
        }

        if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            throw new FixedAssetDomainException(
                FixedAssetsRevaluationService.AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' cannot be revalued from status '{(FixedAssetStatus)asset.Status}'.");
        }

        if (revaluationDate < asset.InServiceDate)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidRevaluationInputErrorCode,
                "Revaluation date must be on or after the asset in-service date.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            revaluationDate,
            cancellationToken);

        var previousCarryingAmount = CurrencyRules.RoundMonetary(asset.NetBookValueBase, baseCurrencyScale);
        var calc = AssetRevaluationCalculator.CalculateRevaluation(
            new AssetRevaluationRequest(
                CurrentCarryingAmount: previousCarryingAmount,
                FairValue: roundedFairValue,
                ExistingRevaluationSurplus: asset.CumulativeRevaluationSurplus,
                PriorRevaluationLossInPnl: asset.PriorRevaluationLossInPnl,
                CurrencyScale: baseCurrencyScale));

        var totalDelta = CurrencyRules.RoundMonetary(calc.NewCarryingAmount - previousCarryingAmount, baseCurrencyScale);
        var newAcquisitionCostBase = CurrencyRules.RoundMonetary(asset.AcquisitionCostBase + totalDelta, baseCurrencyScale);
        if (calc.NewCarryingAmount < asset.SalvageValueBase || newAcquisitionCostBase < asset.SalvageValueBase)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidRevaluationInputErrorCode,
                "Revalued carrying amount and adjusted acquisition cost cannot fall below the asset salvage value.");
        }

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var revaluationNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetAdjustment,
            "FAR",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = revaluationNo,
            JournalType = (byte)JournalType.FixedAssetAdjustment,
            DocumentDate = revaluationDate,
            PostingDate = revaluationDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = string.IsNullOrWhiteSpace(notes)
                ? $"IAS 16 revaluation of {asset.AssetCode}"
                : $"IAS 16 revaluation of {asset.AssetCode}: {notes}",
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

        var lines = BuildRevaluationJournalLines(
            companyId,
            journal.Id,
            revaluationNo,
            asset,
            category.AssetCostAccountId,
            revaluationSurplusAccountId,
            revaluationPnlAccountId,
            totalDelta,
            calc,
            occurredUtc);

        context.JournalEntryLines.AddRange(lines);
        await context.SaveChangesAsync(cancellationToken);

        var totalDebit = lines.Sum(l => l.Debit);
        var totalCredit = lines.Sum(l => l.Credit);
        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = totalDebit;
        journal.TotalCredit = totalCredit;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        asset.AcquisitionCostBase = newAcquisitionCostBase;
        asset.CumulativeRevaluationSurplus = calc.NewRevaluationSurplus;
        asset.PriorRevaluationLossInPnl = calc.NewPriorRevaluationLossInPnl;
        asset.NetBookValueBase = calc.NewCarryingAmount;
        asset.Status = calc.NewCarryingAmount == asset.SalvageValueBase
            ? (byte)FixedAssetStatus.FullyDepreciated
            : (byte)FixedAssetStatus.Active;
        asset.UpdatedAtUtc = occurredAtUtc;

        var revaluation = new FixedAssetRevaluation
        {
            CompanyId = companyId,
            FixedAssetId = asset.Id,
            RevaluationNo = revaluationNo,
            RevaluationDate = revaluationDate,
            PreviousCarryingAmount = previousCarryingAmount,
            FairValue = calc.NewCarryingAmount,
            OciDelta = calc.OciDelta,
            PnlDelta = calc.PnlDelta,
            NewRevaluationSurplus = calc.NewRevaluationSurplus,
            RevaluationSurplusAccountId = revaluationSurplusAccountId,
            RevaluationPnlAccountId = revaluationPnlAccountId,
            JournalEntryId = journal.Id,
            Status = RevaluationStatusPosted,
            CommandId = commandId,
            Notes = notes,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.FixedAssetRevaluations.Add(revaluation);

        await SaveWithConcurrencyGuardAsync(context, TargetTypeFixedAsset, cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_REVALUED",
            EntityType = TargetTypeRevaluation,
            EntityId = revaluation.Id,
            DocumentNo = revaluation.RevaluationNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = notes
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return MapRevaluationSummary(revaluation, asset.AssetCode, asset.PriorRevaluationLossInPnl);
    }

    public async Task<FixedAssetImpairmentReversalSummary> ReverseImpairmentAsync(
        long companyId,
        long impairmentId,
        Guid commandId,
        DateOnly reversalDate,
        decimal recoverableAmount,
        decimal undepreciatedHistoricalCarryingCeiling,
        long reversalGainAccountId,
        string reason,
        byte[]? expectedRowVersion,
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
            $"{CommandTypeReverseImpairment}|{companyId}|{impairmentId}|{reversalDate:yyyy-MM-dd}|{recoverableAmount.ToString(CultureInfo.InvariantCulture)}|{undepreciatedHistoricalCarryingCeiling.ToString(CultureInfo.InvariantCulture)}|{reversalGainAccountId}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await LoadReversedImpairmentSummaryAsync(
                context,
                companyId,
                existingCommand.TargetEntityId!.Value,
                reversalDate,
                recoverableAmount,
                undepreciatedHistoricalCarryingCeiling,
                reversalGainAccountId,
                cancellationToken);
        }

        var impairment = await context.FixedAssetImpairments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FixedAssetImpairment] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {impairmentId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (impairment is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsRevaluationService.ImpairmentNotFoundErrorCode,
                $"Fixed asset impairment {impairmentId} was not found.");
        }

        if (expectedRowVersion is not null)
        {
            EnsureRowVersionMatches(impairment.RowVersion, expectedRowVersion, TargetTypeImpairment);
        }

        if ((FixedAssetImpairmentStatus)impairment.Status != FixedAssetImpairmentStatus.Posted)
        {
            throw new FixedAssetDomainException(
                FixedAssetsRevaluationService.ImpairmentNotPostedErrorCode,
                $"Fixed asset impairment '{impairment.ImpairmentNumber}' is not in Posted status.");
        }

        if (reversalDate < impairment.ImpairmentDate)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode,
                "Impairment reversal date must be on or after the original impairment date.");
        }

        var asset = await LockFixedAssetAsync(context, companyId, impairment.FixedAssetId, cancellationToken);
        if (asset is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {impairment.FixedAssetId} was not found.");
        }

        if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            throw new FixedAssetDomainException(
                FixedAssetsRevaluationService.AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' cannot reverse impairment from status '{(FixedAssetStatus)asset.Status}'.");
        }

        var (fiscalYearId, periodId) = await LockOpenPostingPeriodByDateAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var previousCarryingAmount = CurrencyRules.RoundMonetary(asset.NetBookValueBase, baseCurrencyScale);
        var effectiveCumulativeImpairment = asset.CumulativeImpairment > 0m
            ? asset.CumulativeImpairment
            : impairment.ImpairmentAmountBase;

        var calc = AssetRevaluationCalculator.CalculateImpairmentReversal(
            new AssetImpairmentReversalRequest(
                CurrentCarryingAmount: previousCarryingAmount,
                RecoverableAmount: recoverableAmount,
                CumulativeImpairmentBalance: effectiveCumulativeImpairment,
                UndepreciatedHistoricalCarryingCeiling: undepreciatedHistoricalCarryingCeiling,
                CurrencyScale: baseCurrencyScale));

        if (calc.ReversalAmount <= 0m)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode,
                "Calculated impairment reversal amount must be greater than zero.");
        }

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseImpairment,
            TargetEntityType = TargetTypeImpairment,
            TargetEntityId = impairment.Id,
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

        var reversalJournalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.FixedAssetAdjustment,
            "FARV",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var category = await context.FixedAssetCategories
            .AsNoTracking()
            .SingleAsync(
                c => c.CompanyId == companyId && c.Id == asset.CategoryId,
                cancellationToken);

        var debitAccountId = category.AccumulatedImpairmentAccountId ?? category.AccumulatedDepreciationAccountId;

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = reversalJournalNo,
            JournalType = (byte)JournalType.FixedAssetAdjustment,
            DocumentDate = reversalDate,
            PostingDate = reversalDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = asset.AssetCode,
            Description = $"IAS 36 impairment reversal of {asset.AssetCode} ({impairment.ImpairmentNumber}): {reason}",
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
                AccountId = debitAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = calc.ReversalAmount,
                Credit = 0m,
                Description = $"Impairment reversal - {asset.AssetCode}",
                ReferenceNo = reversalJournalNo,
                CreatedAtUtc = occurredUtc
            },
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = reversalGainAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = 0m,
                Credit = calc.ReversalAmount,
                Description = $"Impairment reversal gain - {asset.AssetCode}",
                ReferenceNo = reversalJournalNo,
                CreatedAtUtc = occurredUtc
            });
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calc.ReversalAmount;
        journal.TotalCredit = calc.ReversalAmount;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;

        // Only update governed reversal columns so TR_FixedAssetImpairment_ImmutablePosted permits the transition.
        impairment.Status = (byte)FixedAssetImpairmentStatus.Reversed;
        impairment.ReversalJournalEntryId = journal.Id;
        impairment.ReversalReason = reason;
        impairment.ReversedByUserId = userId;
        impairment.ReversedAtUtc = occurredAtUtc;

        asset.CumulativeImpairment = asset.CumulativeImpairment >= calc.ReversalAmount
            ? CurrencyRules.RoundMonetary(asset.CumulativeImpairment - calc.ReversalAmount, baseCurrencyScale)
            : 0m;
        asset.AccumulatedDepreciationBase = Math.Max(
            0m,
            CurrencyRules.RoundMonetary(asset.AccumulatedDepreciationBase - calc.ReversalAmount, baseCurrencyScale));
        asset.NetBookValueBase = calc.NewCarryingAmount;
        if (asset.Status == (byte)FixedAssetStatus.FullyDepreciated && asset.NetBookValueBase > asset.SalvageValueBase)
        {
            asset.Status = (byte)FixedAssetStatus.Active;
        }
        asset.UpdatedAtUtc = occurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FIXED_ASSET_IMPAIRMENT_REVERSED",
            EntityType = TargetTypeImpairment,
            EntityId = impairment.Id,
            DocumentNo = impairment.ImpairmentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeImpairment, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new FixedAssetImpairmentReversalSummary(
            ImpairmentId: impairment.Id,
            CompanyId: impairment.CompanyId,
            FixedAssetId: asset.Id,
            AssetCode: asset.AssetCode,
            ImpairmentNumber: impairment.ImpairmentNumber,
            ReversalDate: reversalDate,
            PreviousCarryingAmount: previousCarryingAmount,
            RecoverableAmount: CurrencyRules.RoundMonetary(recoverableAmount, baseCurrencyScale),
            UndepreciatedHistoricalCarryingCeiling: CurrencyRules.RoundMonetary(undepreciatedHistoricalCarryingCeiling, baseCurrencyScale),
            ReversalAmount: calc.ReversalAmount,
            NewCarryingAmount: calc.NewCarryingAmount,
            RemainingImpairmentBalance: calc.RemainingImpairmentBalance,
            ReversalJournalEntryId: journal.Id,
            ReversalGainAccountId: reversalGainAccountId,
            Status: FixedAssetImpairmentStatus.Reversed.ToString(),
            Reason: reason,
            ReversedAtUtc: occurredAtUtc,
            RowVersion: EncodeRowVersion(impairment.RowVersion));
    }

    private static List<JournalEntryLine> BuildRevaluationJournalLines(
        long companyId,
        long journalEntryId,
        string referenceNo,
        FixedAssetRecord asset,
        long assetCostAccountId,
        long revaluationSurplusAccountId,
        long revaluationPnlAccountId,
        decimal totalDelta,
        AssetRevaluationResult calc,
        DateTime occurredUtc)
    {
        var lines = new List<JournalEntryLine>(capacity: 3);
        var lineNo = 1;

        if (totalDelta > 0m)
        {
            lines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journalEntryId,
                LineNo = lineNo++,
                AccountId = assetCostAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = totalDelta,
                Credit = 0m,
                Description = $"Upward revaluation carrying adjustment - {asset.AssetCode}",
                ReferenceNo = referenceNo,
                CreatedAtUtc = occurredUtc
            });

            if (calc.OciSurplusIncrease > 0m)
            {
                lines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntryId,
                    LineNo = lineNo++,
                    AccountId = revaluationSurplusAccountId,
                    BranchId = asset.BranchId,
                    DepartmentId = asset.DepartmentId,
                    CostCenterId = asset.CostCenterId,
                    ProjectId = asset.ProjectId,
                    Debit = 0m,
                    Credit = calc.OciSurplusIncrease,
                    Description = $"Revaluation surplus (OCI) - {asset.AssetCode}",
                    ReferenceNo = referenceNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            if (calc.ProfitOrLossGain > 0m)
            {
                lines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntryId,
                    LineNo = lineNo++,
                    AccountId = revaluationPnlAccountId,
                    BranchId = asset.BranchId,
                    DepartmentId = asset.DepartmentId,
                    CostCenterId = asset.CostCenterId,
                    ProjectId = asset.ProjectId,
                    Debit = 0m,
                    Credit = calc.ProfitOrLossGain,
                    Description = $"Revaluation gain (P&L reversal of prior loss) - {asset.AssetCode}",
                    ReferenceNo = referenceNo,
                    CreatedAtUtc = occurredUtc
                });
            }
        }
        else
        {
            var decrease = -totalDelta;

            if (calc.OciSurplusDecrease > 0m)
            {
                lines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntryId,
                    LineNo = lineNo++,
                    AccountId = revaluationSurplusAccountId,
                    BranchId = asset.BranchId,
                    DepartmentId = asset.DepartmentId,
                    CostCenterId = asset.CostCenterId,
                    ProjectId = asset.ProjectId,
                    Debit = calc.OciSurplusDecrease,
                    Credit = 0m,
                    Description = $"Revaluation surplus reduction (OCI) - {asset.AssetCode}",
                    ReferenceNo = referenceNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            if (calc.ProfitOrLossLoss > 0m)
            {
                lines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalEntryId,
                    LineNo = lineNo++,
                    AccountId = revaluationPnlAccountId,
                    BranchId = asset.BranchId,
                    DepartmentId = asset.DepartmentId,
                    CostCenterId = asset.CostCenterId,
                    ProjectId = asset.ProjectId,
                    Debit = calc.ProfitOrLossLoss,
                    Credit = 0m,
                    Description = $"Revaluation loss (P&L) - {asset.AssetCode}",
                    ReferenceNo = referenceNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            lines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journalEntryId,
                LineNo = lineNo++,
                AccountId = assetCostAccountId,
                BranchId = asset.BranchId,
                DepartmentId = asset.DepartmentId,
                CostCenterId = asset.CostCenterId,
                ProjectId = asset.ProjectId,
                Debit = 0m,
                Credit = decrease,
                Description = $"Downward revaluation carrying adjustment - {asset.AssetCode}",
                ReferenceNo = referenceNo,
                CreatedAtUtc = occurredUtc
            });
        }

        return lines;
    }

    private static async Task<FixedAssetImpairmentReversalSummary> LoadReversedImpairmentSummaryAsync(
        LedgerFlowDbContext context,
        long companyId,
        long impairmentId,
        DateOnly reversalDate,
        decimal recoverableAmount,
        decimal undepreciatedHistoricalCarryingCeiling,
        long reversalGainAccountId,
        CancellationToken cancellationToken)
    {
        var impairment = await context.FixedAssetImpairments
            .AsNoTracking()
            .SingleAsync(
                i => i.CompanyId == companyId && i.Id == impairmentId,
                cancellationToken);
        var asset = await context.FixedAssets
            .AsNoTracking()
            .SingleAsync(
                a => a.CompanyId == companyId && a.Id == impairment.FixedAssetId,
                cancellationToken);

        var reversalJournalId = impairment.ReversalJournalEntryId!.Value;
        var journal = await context.JournalEntries
            .AsNoTracking()
            .SingleAsync(
                j => j.CompanyId == companyId && j.Id == reversalJournalId,
                cancellationToken);

        var reversalAmount = journal.TotalDebit;
        var previousCarryingAmount = asset.NetBookValueBase - reversalAmount;

        return new FixedAssetImpairmentReversalSummary(
            ImpairmentId: impairment.Id,
            CompanyId: impairment.CompanyId,
            FixedAssetId: asset.Id,
            AssetCode: asset.AssetCode,
            ImpairmentNumber: impairment.ImpairmentNumber,
            ReversalDate: reversalDate,
            PreviousCarryingAmount: previousCarryingAmount,
            RecoverableAmount: recoverableAmount,
            UndepreciatedHistoricalCarryingCeiling: undepreciatedHistoricalCarryingCeiling,
            ReversalAmount: reversalAmount,
            NewCarryingAmount: asset.NetBookValueBase,
            RemainingImpairmentBalance: asset.CumulativeImpairment,
            ReversalJournalEntryId: reversalJournalId,
            ReversalGainAccountId: reversalGainAccountId,
            Status: ((FixedAssetImpairmentStatus)impairment.Status).ToString(),
            Reason: impairment.ReversalReason ?? string.Empty,
            ReversedAtUtc: impairment.ReversedAtUtc ?? DateTimeOffset.UtcNow,
            RowVersion: EncodeRowVersion(impairment.RowVersion));
    }

    private static FixedAssetRevaluationSummary MapRevaluationSummary(
        FixedAssetRevaluation revaluation,
        string assetCode,
        decimal priorRevaluationLossInPnl) =>
        new(
            Id: revaluation.Id,
            CompanyId: revaluation.CompanyId,
            FixedAssetId: revaluation.FixedAssetId,
            AssetCode: assetCode,
            RevaluationNo: revaluation.RevaluationNo,
            RevaluationDate: revaluation.RevaluationDate,
            PreviousCarryingAmount: revaluation.PreviousCarryingAmount,
            FairValue: revaluation.FairValue,
            OciDelta: revaluation.OciDelta,
            PnlDelta: revaluation.PnlDelta,
            NewRevaluationSurplus: revaluation.NewRevaluationSurplus,
            NewPriorRevaluationLossInPnl: priorRevaluationLossInPnl,
            RevaluationSurplusAccountId: revaluation.RevaluationSurplusAccountId,
            RevaluationPnlAccountId: revaluation.RevaluationPnlAccountId,
            JournalEntryId: revaluation.JournalEntryId,
            Status: revaluation.Status == RevaluationStatusPosted ? "Posted" : "Reversed",
            Notes: revaluation.Notes,
            CreatedAtUtc: revaluation.CreatedAtUtc,
            RowVersion: EncodeRowVersion(revaluation.RowVersion));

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
                EfFixedAssetsStore.PeriodNotFoundErrorCode,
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
                EfFixedAssetsStore.PeriodLockedErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not belong to an open fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new FixedAssetDomainException(
                EfFixedAssetsStore.PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period for {postingDate:yyyy-MM-dd} is soft-closed."
                    : $"Accounting period for {postingDate:yyyy-MM-dd} is locked.");
        }

        return (fiscalYear.Id, period.Id);
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new FixedAssetDomainException(
                EfFixedAssetsStore.CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new FixedAssetDomainException(
                EfFixedAssetsStore.CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static void EnsureRowVersionMatches(byte[] current, byte[] expected, string entityName)
    {
        if (!current.SequenceEqual(expected))
        {
            throw new FixedAssetDomainException(
                EfFixedAssetsStore.ConcurrencyConflictErrorCode,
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
                EfFixedAssetsStore.ConcurrencyConflictErrorCode,
                $"{entityName} has been modified concurrently.",
                ex);
        }
    }

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;
}
