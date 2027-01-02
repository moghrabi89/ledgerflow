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

public sealed partial class EfFixedAssetsStore
{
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

        var candidateAssetIds = candidateAssets.Select(a => a.Id).ToArray();
        var impairedAssetIds = candidateAssetIds.Length == 0
            ? new HashSet<long>()
            : (await context.FixedAssetImpairments
                .AsNoTracking()
                .Where(i =>
                    i.CompanyId == companyId &&
                    candidateAssetIds.Contains(i.FixedAssetId) &&
                    i.Status == (byte)FixedAssetImpairmentStatus.Posted)
                .Select(i => i.FixedAssetId)
                .Distinct()
                .ToArrayAsync(cancellationToken))
                .ToHashSet();

        var computedItems = new List<(FixedAssetRecord Asset, DepreciationCalculationResult Calc)>(candidateAssets.Length);
        foreach (var asset in candidateAssets)
        {
            var hasPriorImpairmentOrRevaluation =
                asset.CumulativeImpairment > 0m ||
                impairedAssetIds.Contains(asset.Id) ||
                asset.CumulativeRevaluationSurplus != 0m ||
                asset.PriorRevaluationLossInPnl != 0m;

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
                    BaseCurrencyScale: baseCurrencyScale,
                    UseProspectiveRemainingLife: hasPriorImpairmentOrRevaluation));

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
}
