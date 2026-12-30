using System.Data;
using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Currencies;

public sealed class EfFxRevaluationStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : IFxRevaluationStore
{
    private static readonly JsonSerializerOptions CommandJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;
    private readonly IFinancialTransactionFaultInjector _faultInjector =
        faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;

    public async Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
        FxRevaluationActor actor,
        PostFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var requestHash = FxRevaluationCommandHash.ForPost(command);
        var normalizedRunKey = command.RunKey.Trim();

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingPostCommand(existingCommand, requestHash);
        }

        var existingRun = await LockRunByKeyAsync(
            context,
            actor.CompanyId,
            normalizedRunKey,
            cancellationToken);
        if (existingRun is not null)
        {
            if (!existingRun.RequestHash.SequenceEqual(requestHash))
            {
                return Failure<FxRevaluationPostOutcomeSnapshot>(
                    FxRevaluationOperationStatus.RunConflict,
                    FxRevaluationIssueCodes.RunKeyReuseMismatch,
                    "The FX revaluation RunKey already exists with different material.");
            }

            if ((FxRevaluationRunStatus)existingRun.Status == FxRevaluationRunStatus.Reversed)
            {
                return Failure<FxRevaluationPostOutcomeSnapshot>(
                    FxRevaluationOperationStatus.LifecycleConflict,
                    FxRevaluationIssueCodes.LifecycleConflict,
                    "The matching FX revaluation run was already reversed and cannot be reposted.");
            }

            var recovered = await ExistingPostOutcomeAsync(
                context,
                existingRun,
                cancellationToken);
            context.CommandExecutions.Add(
                SucceededCommand(
                    actor,
                    command.CommandId,
                    FinancialCommandTypes.PostFxRevaluation,
                    existingRun.Id,
                    requestHash,
                    recovered));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(recovered);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item => item.Id == actor.CompanyId,
                cancellationToken);
        if (company is null)
        {
            return Failure<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.NotFound,
                FxRevaluationIssueCodes.ResourceNotFound,
                "The authenticated company was not found.");
        }

        if (!string.Equals(company.BaseCurrencyCode, command.Quote.BaseCurrencyCode, StringComparison.Ordinal))
        {
            return Failure<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation base currency must match the company base currency.");
        }

        var transactionCurrency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == actor.CompanyId &&
                    item.Code == command.Quote.TransactionCurrencyCode,
                cancellationToken);
        var baseCurrency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == actor.CompanyId &&
                    item.Code == command.Quote.BaseCurrencyCode,
                cancellationToken);
        if (transactionCurrency is null || baseCurrency is null ||
            !transactionCurrency.IsActive || !baseCurrency.IsActive)
        {
            return Failure<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation currencies must exist and be active for the authenticated company.");
        }

        if (command.ExchangeRateRecordId is { } exchangeRateRecordId)
        {
            var registeredRate = await context.ExchangeRateRecords
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    item =>
                        item.CompanyId == actor.CompanyId &&
                        item.Id == exchangeRateRecordId,
                    cancellationToken);
            if (registeredRate is null ||
                !Matches(command.Quote, registeredRate))
            {
                return Failure<FxRevaluationPostOutcomeSnapshot>(
                    FxRevaluationOperationStatus.ValidationFailed,
                    FxRevaluationIssueCodes.ValidationFailed,
                    "The registered exchange rate does not match the revaluation quote.");
            }
        }

        var periodResult = await ResolvePostingPeriodAsync(
            context,
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        if (periodResult.Issue is not null)
        {
            return new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                periodResult.Status,
                null,
                [periodResult.Issue]);
        }

        var gainLossValidation = await ValidateGainLossAccountsAsync(
            context,
            actor.CompanyId,
            command.UnrealizedGainAccountId,
            command.UnrealizedLossAccountId,
            cancellationToken);
        if (gainLossValidation is not null)
        {
            return new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                [gainLossValidation]);
        }

        var validatedExposures = new List<ValidatedExposure>(command.Exposures.Count);
        foreach (var exposure in command.Exposures)
        {
            var validated = await ValidateExposureAsync(
                context,
                actor.CompanyId,
                command,
                exposure,
                cancellationToken);
            if (validated.Issue is not null)
            {
                return new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                    FxRevaluationOperationStatus.ValidationFailed,
                    null,
                    [validated.Issue]);
            }

            validatedExposures.Add(
                validated.Exposure
                ?? throw new InvalidOperationException("Validated FX exposure did not contain source state."));
        }

        var evaluation = FxRevaluationMath.Evaluate(
            command.RevaluationDate,
            new CurrencyDefinition(transactionCurrency.Code, transactionCurrency.Scale),
            new CurrencyDefinition(baseCurrency.Code, baseCurrency.Scale),
            command.Quote,
            validatedExposures
                .Select(item => new FxRevaluationExposure(
                    item.Command.JournalLineCurrencyFactId,
                    item.Command.Kind,
                    item.Command.OpenTransactionAmount,
                    item.Command.BaseCarryingAmount,
                    IsCreditBalance: item.SourceLine.Credit > 0m))
                .ToArray());
        if (!evaluation.IsValid)
        {
            return new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                evaluation.Errors
                    .Select(error => new FxRevaluationIssue(
                        FxRevaluationIssueCodes.ValidationFailed,
                        error))
                    .ToArray());
        }

        var calculation = evaluation.Result
            ?? throw new InvalidOperationException("Valid FX revaluation evaluation did not contain a result.");

        JournalEntry? journal = null;
        JournalEntryLine[] journalLines = [];
        if (calculation.HasFinancialEffect)
        {
            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.BeforeSequenceAllocation,
                cancellationToken);

            var period = periodResult.Period
                ?? throw new InvalidOperationException("Successful period resolution did not return a period.");
            var journalNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                context,
                actor.CompanyId,
                period.FiscalYearId,
                FinancialDocumentType.FxRevaluation,
                "FXR",
                cancellationToken);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
                cancellationToken);

            journal = new JournalEntry
            {
                CompanyId = actor.CompanyId,
                JournalNo = journalNo,
                JournalType = (byte)JournalType.FxRevaluation,
                DocumentDate = command.RevaluationDate,
                PostingDate = command.PostingDate,
                FiscalYearId = period.FiscalYearId,
                AccountingPeriodId = period.Id,
                ReferenceNo = normalizedRunKey,
                Description = $"FX revaluation {normalizedRunKey}",
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc,
                PostedByUserId = null,
                PostedAtUtc = null
            };
            context.JournalEntries.Add(journal);
            await context.SaveChangesAsync(cancellationToken);

            journalLines = BuildJournalLines(
                actor.CompanyId,
                journal.Id,
                normalizedRunKey,
                actor.OccurredAtUtc,
                calculation,
                validatedExposures,
                command.UnrealizedGainAccountId,
                command.UnrealizedLossAccountId);
            context.JournalEntryLines.AddRange(journalLines);
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = calculation.BalancedJournalTotal;
            journal.TotalCredit = calculation.BalancedJournalTotal;
            journal.PostedByUserId = actor.UserId;
            journal.PostedAtUtc = actor.OccurredAtUtc;
            await context.SaveChangesAsync(cancellationToken);
        }

        var run = new FxRevaluationRun
        {
            CompanyId = actor.CompanyId,
            RunKey = normalizedRunKey,
            RevaluationDate = command.RevaluationDate,
            PostingDate = command.PostingDate,
            TransactionCurrencyCode = command.Quote.TransactionCurrencyCode,
            BaseCurrencyCode = command.Quote.BaseCurrencyCode,
            Rate = command.Quote.Rate,
            RateEffectiveDate = command.Quote.EffectiveDate,
            RateSource = command.Quote.Source.Trim(),
            RateSourceReference = NormalizeOptional(command.Quote.SourceReference),
            ExchangeRateRecordId = command.ExchangeRateRecordId,
            UnrealizedGainAccountId = command.UnrealizedGainAccountId,
            UnrealizedLossAccountId = command.UnrealizedLossAccountId,
            RequestHash = requestHash,
            Status = (byte)(calculation.HasFinancialEffect
                ? FxRevaluationRunStatus.Posted
                : FxRevaluationRunStatus.NoEffect),
            JournalEntryId = journal?.Id,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.FxRevaluationRuns.Add(run);
        await context.SaveChangesAsync(cancellationToken);

        var resultBySource = calculation.Lines.ToDictionary(
            item => item.SourceJournalLineCurrencyFactId);
        context.FxRevaluationLines.AddRange(
            validatedExposures.Select(item =>
            {
                var result = resultBySource[item.Command.JournalLineCurrencyFactId];
                return new FxRevaluationLine
                {
                    CompanyId = actor.CompanyId,
                    FxRevaluationRunId = run.Id,
                    SourceJournalLineCurrencyFactId = item.Command.JournalLineCurrencyFactId,
                    ExposureKind = (byte)item.Command.Kind,
                    OpenTransactionAmount = item.Command.OpenTransactionAmount.Amount,
                    PriorBaseCarryingAmount = item.Command.BaseCarryingAmount.Amount,
                    RevaluedBaseAmount = result.RevaluedBaseAmount.Amount,
                    SignedGainLossAmount = result.SignedGainLossBaseAmount.Amount,
                    IsActiveEffect = result.SignedGainLossBaseAmount.Amount != 0m,
                    CreatedAtUtc = actor.OccurredAtUtc
                };
            }));
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var total = calculation.BalancedJournalTotal;
        var eventType = calculation.HasFinancialEffect
            ? "FX_REVALUATION_POSTED"
            : "FX_REVALUATION_NO_EFFECT";
        var afterJson = JsonSerializer.Serialize(new
        {
            runId = run.Id,
            runKey = run.RunKey,
            status = ((FxRevaluationRunStatus)run.Status).ToString(),
            run.RevaluationDate,
            run.PostingDate,
            transactionCurrency = run.TransactionCurrencyCode,
            baseCurrency = run.BaseCurrencyCode,
            run.Rate,
            run.RateEffectiveDate,
            run.RateSource,
            run.RateSourceReference,
            run.JournalEntryId,
            journalNo = journal?.JournalNo,
            totalDebit = total,
            totalCredit = total,
            grossGain = calculation.GrossGainBaseAmount.Amount,
            grossLoss = calculation.GrossLossBaseAmount.Amount
        });

        var auditEvents = new List<AuditEvent>
        {
            new()
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = eventType,
                EntityType = FinancialCommandTargetTypes.FxRevaluationRun,
                EntityId = run.Id,
                DocumentNo = journal?.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                AfterJson = afterJson,
                PayloadHash = requestHash
            }
        };
        if (journal is not null)
        {
            auditEvents.Add(new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = "JOURNAL_POSTED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = journal.Id,
                DocumentNo = journal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                AfterJson = afterJson,
                PayloadHash = requestHash
            });
        }

        context.AuditEvents.AddRange(auditEvents);

        var outcome = new FxRevaluationPostOutcomeSnapshot(
            run.Id,
            run.RunKey,
            (FxRevaluationRunStatus)run.Status,
            journal?.Id,
            journal?.JournalNo,
            run.PostingDate,
            total,
            total,
            actor.UserId,
            actor.OccurredAtUtc,
            run.RowVersion.ToArray());

        context.CommandExecutions.Add(
            SucceededCommand(
                actor,
                command.CommandId,
                FinancialCommandTypes.PostFxRevaluation,
                run.Id,
                requestHash,
                outcome));
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return Success(outcome);
    }

    public async Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
        FxRevaluationActor actor,
        long runId,
        ReverseFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var requestHash = FxRevaluationCommandHash.ForReversal(
            runId,
            command.ExpectedRowVersion,
            command.PostingDate,
            command.Reason);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingReversalCommand(existingCommand, requestHash);
        }

        var run = await LockRunByIdAsync(context, actor.CompanyId, runId, cancellationToken);
        if (run is null)
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.NotFound,
                FxRevaluationIssueCodes.ResourceNotFound,
                "The FX revaluation run was not found in the authenticated company.");
        }

        if (!run.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.ConcurrencyConflict,
                FxRevaluationIssueCodes.ConcurrencyConflict,
                "FX revaluation rowversion is stale.");
        }

        if ((FxRevaluationRunStatus)run.Status == FxRevaluationRunStatus.NoEffect)
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.LifecycleConflict,
                FxRevaluationIssueCodes.LifecycleConflict,
                "A no-effect FX revaluation has no Journal to reverse.");
        }

        if ((FxRevaluationRunStatus)run.Status == FxRevaluationRunStatus.Reversed)
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.LifecycleConflict,
                FxRevaluationIssueCodes.LifecycleConflict,
                "The FX revaluation run is already reversed.");
        }

        if (run.JournalEntryId is not { } originalJournalId)
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                FxRevaluationIssueCodes.SourceExposureInvalid,
                "The posted FX revaluation does not have a canonical Journal link.");
        }

        var periodResult = await ResolvePostingPeriodAsync(
            context,
            actor.CompanyId,
            command.PostingDate,
            cancellationToken);
        if (periodResult.Issue is not null)
        {
            return new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
                periodResult.Status,
                null,
                [periodResult.Issue]);
        }

        var period = periodResult.Period
            ?? throw new InvalidOperationException("Successful reversal period resolution did not return a period.");

        var commandExecution = new CommandExecution
        {
            CompanyId = actor.CompanyId,
            CommandId = command.CommandId,
            CommandType = FinancialCommandTypes.ReverseFxRevaluation,
            TargetEntityType = FinancialCommandTargetTypes.FxRevaluationRun,
            TargetEntityId = run.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            actor.CompanyId,
            originalJournalId,
            actor.UserId,
            actor.OccurredAtUtc,
            command.PostingDate,
            period.FiscalYearId,
            period.Id,
            command.Reason.Trim(),
            _faultInjector,
            rejectVoucherLinkedSource: false,
            rejectFxRevaluationLinkedSource: false,
            requiredSourceType: JournalType.FxRevaluation,
            requiredSourceJournalNo: null,
            requiredSourceAmount: null,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? throw new InvalidOperationException("FX revaluation reversal failure did not include an issue.");
            return new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
                reversalResult.Status switch
                {
                    FinancialReversalPersistenceStatus.NotFound =>
                        FxRevaluationOperationStatus.ValidationFailed,
                    FinancialReversalPersistenceStatus.LifecycleConflict =>
                        FxRevaluationOperationStatus.LifecycleConflict,
                    FinancialReversalPersistenceStatus.ValidationFailed =>
                        FxRevaluationOperationStatus.ValidationFailed,
                    FinancialReversalPersistenceStatus.PeriodLocked =>
                        FxRevaluationOperationStatus.PeriodLocked,
                    _ => throw new InvalidOperationException("Unknown FX reversal persistence status.")
                },
                null,
                [new FxRevaluationIssue(issue.Code, issue.Message)]);
        }

        var write = reversalResult.Write
            ?? throw new InvalidOperationException("Successful FX revaluation reversal did not return a write model.");

        context.Entry(run).Property(item => item.RowVersion).OriginalValue = command.ExpectedRowVersion;
        run.Status = (byte)FxRevaluationRunStatus.Reversed;
        run.ReversalJournalEntryId = write.ReversalJournal.Id;
        run.ReversedByUserId = actor.UserId;
        run.ReversedAtUtc = actor.OccurredAtUtc;

        var activeLines = await context.FxRevaluationLines
            .Where(item =>
                item.CompanyId == actor.CompanyId &&
                item.FxRevaluationRunId == run.Id &&
                item.IsActiveEffect)
            .ToArrayAsync(cancellationToken);
        foreach (var line in activeLines)
        {
            line.IsActiveEffect = false;
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.ConcurrencyConflict,
                FxRevaluationIssueCodes.ConcurrencyConflict,
                "FX revaluation rowversion changed during reversal.");
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var reversal = write.ReversalJournal;
        var afterJson = JsonSerializer.Serialize(new
        {
            runId = run.Id,
            runKey = run.RunKey,
            status = FxRevaluationRunStatus.Reversed.ToString(),
            originalJournalEntryId = originalJournalId,
            reversalJournalEntryId = reversal.Id,
            reversalJournalNo = reversal.JournalNo,
            command.PostingDate,
            totalDebit = write.TotalDebit,
            totalCredit = write.TotalCredit,
            reason = command.Reason.Trim()
        });

        context.AuditEvents.AddRange(
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = "JOURNAL_REVERSED",
                EntityType = FinancialCommandTargetTypes.JournalEntry,
                EntityId = reversal.Id,
                DocumentNo = reversal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                Reason = command.Reason.Trim(),
                AfterJson = afterJson,
                PayloadHash = requestHash
            },
            new AuditEvent
            {
                CompanyId = actor.CompanyId,
                UserId = actor.UserId,
                EventType = "FX_REVALUATION_REVERSED",
                EntityType = FinancialCommandTargetTypes.FxRevaluationRun,
                EntityId = run.Id,
                DocumentNo = reversal.JournalNo,
                OccurredAtUtc = actor.OccurredAtUtc,
                CorrelationId = actor.CorrelationId,
                Reason = command.Reason.Trim(),
                AfterJson = afterJson,
                PayloadHash = requestHash
            });
        await context.SaveChangesAsync(cancellationToken);

        var outcome = new FxRevaluationReversalOutcomeSnapshot(
            run.Id,
            run.RunKey,
            FxRevaluationRunStatus.Reversed,
            originalJournalId,
            reversal.Id,
            reversal.JournalNo
                ?? throw new InvalidOperationException("FX revaluation reversal Journal number was not allocated."),
            command.PostingDate,
            write.TotalDebit,
            write.TotalCredit,
            command.Reason.Trim(),
            actor.UserId,
            actor.OccurredAtUtc,
            run.RowVersion.ToArray());

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(
            PersistedReversalOutcome.From(outcome),
            CommandJsonOptions);
        commandExecution.CompletedAtUtc = actor.OccurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return Success(outcome);
    }

    private static async Task<ExposureValidation> ValidateExposureAsync(
        LedgerFlowDbContext context,
        long companyId,
        PostFxRevaluationCommand command,
        FxRevaluationExposureCommand exposure,
        CancellationToken cancellationToken)
    {
        var fact = await context.JournalLineCurrencyFacts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.Id == exposure.JournalLineCurrencyFactId,
                cancellationToken);
        if (fact is null)
        {
            return ExposureFailure(
                exposure.JournalLineCurrencyFactId,
                "The FX source currency fact was not found.");
        }

        if (!string.Equals(fact.TransactionCurrencyCode, command.Quote.TransactionCurrencyCode, StringComparison.Ordinal) ||
            !string.Equals(fact.BaseCurrencyCode, command.Quote.BaseCurrencyCode, StringComparison.Ordinal) ||
            exposure.OpenTransactionAmount.Amount > fact.TransactionAmount)
        {
            return ExposureFailure(
                exposure.JournalLineCurrencyFactId,
                "The FX source currency fact does not match the run pair or open transaction amount.");
        }

        if (command.RevaluationDate < fact.RateEffectiveDate)
        {
            return ExposureFailure(
                exposure.JournalLineCurrencyFactId,
                "FX revaluation date cannot precede the source exposure rate date.");
        }

        var activeEffectExists = await context.FxRevaluationLines
            .AnyAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.SourceJournalLineCurrencyFactId == fact.Id &&
                    item.IsActiveEffect,
                cancellationToken);
        if (activeEffectExists)
        {
            return new ExposureValidation(
                null,
                new FxRevaluationIssue(
                    FxRevaluationIssueCodes.ActiveRevaluationExists,
                    "The FX exposure already has an active revaluation effect that must be reversed first.",
                    fact.Id));
        }

        var sourceLine = await context.JournalEntryLines
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.Id == fact.JournalEntryLineId,
                cancellationToken);
        if (sourceLine is null)
        {
            return ExposureFailure(fact.Id, "The FX source Journal line was not found.");
        }

        var sourceJournal = await context.JournalEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.Id == sourceLine.JournalEntryId,
                cancellationToken);
        if (sourceJournal is null || (JournalStatus)sourceJournal.Status != JournalStatus.Posted)
        {
            return ExposureFailure(fact.Id, "FX revaluation requires an immutable Posted source Journal.");
        }

        var account = await context.Accounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.Id == sourceLine.AccountId,
                cancellationToken);
        if (account is null)
        {
            return ExposureFailure(fact.Id, "FX revaluation source account was not found.");
        }

        if (exposure.Kind == FxExposureKind.MonetaryCashOrBank)
        {
            var hasExactlyOneSide = (sourceLine.Debit > 0m) != (sourceLine.Credit > 0m);
            if ((!account.IsBankAccount && !account.IsCashAccount) ||
                account.IsControlAccount ||
                account.RequiresParty ||
                sourceLine.PartyId is not null ||
                !hasExactlyOneSide)
            {
                return ExposureFailure(
                    fact.Id,
                    "MonetaryCashOrBank FX revaluation source must reference a non-control Bank or Cashbox account line without a Party.");
            }

            var sourceBaseAmount = sourceLine.Credit > 0m
                ? sourceLine.Credit
                : sourceLine.Debit;
            if (exposure.BaseCarryingAmount.Amount > sourceBaseAmount)
            {
                return ExposureFailure(
                    fact.Id,
                    "FX revaluation carrying amount cannot exceed the original source-line base amount.");
            }
        }
        else if (exposure.Kind == FxExposureKind.GeneralMonetary)
        {
            var accountClass = (AccountClass)account.AccountClass;
            var hasExactlyOneSide = (sourceLine.Debit > 0m) != (sourceLine.Credit > 0m);
            if ((accountClass is not AccountClass.Asset and not AccountClass.Liability) ||
                account.IsControlAccount ||
                account.IsCashAccount ||
                account.IsBankAccount ||
                !hasExactlyOneSide)
            {
                return ExposureFailure(
                    fact.Id,
                    "GeneralMonetary FX revaluation source must reference a non-control monetary Asset or Liability account line (not AR/AP/Cash/Bank).");
            }

            var sourceBaseAmount = sourceLine.Credit > 0m
                ? sourceLine.Credit
                : sourceLine.Debit;
            if (exposure.BaseCarryingAmount.Amount > sourceBaseAmount)
            {
                return ExposureFailure(
                    fact.Id,
                    "FX revaluation carrying amount cannot exceed the original source-line base amount.");
            }
        }
        else
        {
            if (sourceLine.PartyId is null)
            {
                return ExposureFailure(fact.Id, "FX revaluation source must reference a Party-tracked AR/AP control account.");
            }

            var sourceBaseAmount = exposure.Kind == FxExposureKind.Receivable
                ? sourceLine.Debit
                : sourceLine.Credit;
            if (exposure.BaseCarryingAmount.Amount > sourceBaseAmount)
            {
                return ExposureFailure(
                    fact.Id,
                    "FX revaluation carrying amount cannot exceed the original source-line base amount.");
            }

            var expectedControl = exposure.Kind == FxExposureKind.Receivable
                ? ControlAccountType.AccountsReceivable
                : ControlAccountType.AccountsPayable;
            var expectedDebitSide = exposure.Kind == FxExposureKind.Receivable;
            if (!account.IsControlAccount ||
                (ControlAccountType)account.ControlAccountType != expectedControl ||
                !account.RequiresParty ||
                (expectedDebitSide && (sourceLine.Debit <= 0m || sourceLine.Credit != 0m)) ||
                (!expectedDebitSide && (sourceLine.Credit <= 0m || sourceLine.Debit != 0m)))
            {
                return ExposureFailure(
                    fact.Id,
                    "FX exposure kind must match the source AR/AP control account and original Journal side.");
            }
        }

        return new ExposureValidation(
            new ValidatedExposure(exposure, fact, sourceLine, sourceJournal),
            null);
    }

    private static async Task<FxRevaluationIssue?> ValidateGainLossAccountsAsync(
        LedgerFlowDbContext context,
        long companyId,
        long gainAccountId,
        long lossAccountId,
        CancellationToken cancellationToken)
    {
        var accounts = await context.Accounts
            .AsNoTracking()
            .Where(item =>
                item.CompanyId == companyId &&
                (item.Id == gainAccountId || item.Id == lossAccountId))
            .ToArrayAsync(cancellationToken);
        if (accounts.Length != 2)
        {
            return new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "Configured unrealized FX gain/loss accounts were not found.");
        }

        var gain = accounts.Single(item => item.Id == gainAccountId);
        var loss = accounts.Single(item => item.Id == lossAccountId);

        if (!IsPlainPostingAccount(gain) ||
            (AccountClass)gain.AccountClass != AccountClass.Revenue ||
            !string.Equals(gain.NormalBalance, "C", StringComparison.Ordinal) ||
            !IsPlainPostingAccount(loss) ||
            (AccountClass)loss.AccountClass != AccountClass.Expense ||
            !string.Equals(loss.NormalBalance, "D", StringComparison.Ordinal))
        {
            return new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "Unrealized FX gain must be an active non-control Revenue credit account and loss must be an active non-control Expense debit account.");
        }

        return null;
    }

    private static bool IsPlainPostingAccount(Account account) =>
        account.IsActive &&
        account.IsPostingAccount &&
        !account.IsControlAccount &&
        !account.RequiresParty &&
        !account.IsCashAccount &&
        !account.IsBankAccount;

    private static JournalEntryLine[] BuildJournalLines(
        long companyId,
        long journalId,
        string runKey,
        DateTime occurredAtUtc,
        FxRevaluationResult calculation,
        IReadOnlyList<ValidatedExposure> validatedExposures,
        long gainAccountId,
        long lossAccountId)
    {
        var validatedBySource = validatedExposures.ToDictionary(
            item => item.Command.JournalLineCurrencyFactId);
        var lines = new List<JournalEntryLine>();
        var lineNo = 1;

        foreach (var result in calculation.Lines)
        {
            var signed = result.SignedGainLossBaseAmount.Amount;
            if (signed == 0m)
            {
                continue;
            }

            var source = validatedBySource[result.SourceJournalLineCurrencyFactId];
            var amount = Math.Abs(signed);
            var isGain = signed > 0m;
            lines.Add(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = lineNo++,
                    AccountId = source.SourceLine.AccountId,
                    PartyId = source.SourceLine.PartyId,
                    CostCenterId = source.SourceLine.CostCenterId,
                    DepartmentId = source.SourceLine.DepartmentId,
                    BranchId = source.SourceLine.BranchId,
                    ProjectId = source.SourceLine.ProjectId,
                    ProfitCenterId = source.SourceLine.ProfitCenterId,
                    Debit = isGain ? amount : 0m,
                    Credit = isGain ? 0m : amount,
                    Description = $"FX revaluation {runKey}",
                    ReferenceNo = source.SourceJournal.JournalNo,
                    CreatedAtUtc = occurredAtUtc
                });
            lines.Add(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = lineNo++,
                    AccountId = isGain ? gainAccountId : lossAccountId,
                    PartyId = null,
                    CostCenterId = source.SourceLine.CostCenterId,
                    DepartmentId = source.SourceLine.DepartmentId,
                    BranchId = source.SourceLine.BranchId,
                    ProjectId = source.SourceLine.ProjectId,
                    ProfitCenterId = source.SourceLine.ProfitCenterId,
                    Debit = isGain ? 0m : amount,
                    Credit = isGain ? amount : 0m,
                    Description = isGain
                        ? $"Unrealized FX gain {runKey}"
                        : $"Unrealized FX loss {runKey}",
                    ReferenceNo = source.SourceJournal.JournalNo,
                    CreatedAtUtc = occurredAtUtc
                });
        }

        return lines.ToArray();
    }

    private static async Task<PostingPeriodResult> ResolvePostingPeriodAsync(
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
            return new PostingPeriodResult(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                new FxRevaluationIssue(
                    FxRevaluationIssueCodes.ValidationFailed,
                    "FX revaluation posting date must resolve to exactly one accounting period."));
        }

        var period = periods[0];
        var fiscalYear = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                item =>
                    item.CompanyId == companyId &&
                    item.Id == period.FiscalYearId,
                cancellationToken);
        if (fiscalYear is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate)
        {
            return new PostingPeriodResult(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                new FxRevaluationIssue(
                    FxRevaluationIssueCodes.ValidationFailed,
                    "FX revaluation posting date belongs to a closed or invalid fiscal year."));
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            return new PostingPeriodResult(
                FxRevaluationOperationStatus.PeriodLocked,
                null,
                new FxRevaluationIssue(
                    FxRevaluationIssueCodes.PeriodLocked,
                    period.Status == (byte)AccountingPeriodStatus.SoftClosed
                        ? "FX revaluation posting period is soft-closed."
                        : "FX revaluation posting period is locked."));
        }

        return new PostingPeriodResult(FxRevaluationOperationStatus.Success, period, null);
    }

    private static async Task<FxRevaluationRun?> LockRunByKeyAsync(
        LedgerFlowDbContext context,
        long companyId,
        string runKey,
        CancellationToken cancellationToken) =>
        await context.FxRevaluationRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FxRevaluationRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [RunKey] = {runKey}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<FxRevaluationRun?> LockRunByIdAsync(
        LedgerFlowDbContext context,
        long companyId,
        long runId,
        CancellationToken cancellationToken) =>
        await context.FxRevaluationRuns
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FxRevaluationRun] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {runId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static FxRevaluationResult<FxRevaluationPostOutcomeSnapshot> ResolveExistingPostCommand(
        CommandExecution command,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.PostFxRevaluation, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.FxRevaluationRun, StringComparison.Ordinal) ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.CommandConflict,
                FxRevaluationIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different FX revaluation material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.CommandConflict,
                FxRevaluationIssueCodes.LifecycleConflict,
                "The existing FX revaluation command does not contain a completed outcome.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedPostOutcome>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted FX revaluation outcome is invalid.");
        return Success(persisted.ToSnapshot());
    }

    private static FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot> ResolveExistingReversalCommand(
        CommandExecution command,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.ReverseFxRevaluation, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.FxRevaluationRun, StringComparison.Ordinal) ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.CommandConflict,
                FxRevaluationIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different FX revaluation reversal material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.CommandConflict,
                FxRevaluationIssueCodes.LifecycleConflict,
                "The existing FX revaluation reversal command does not contain a completed outcome.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedReversalOutcome>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted FX revaluation reversal outcome is invalid.");
        return Success(persisted.ToSnapshot());
    }

    private static async Task<FxRevaluationPostOutcomeSnapshot> ExistingPostOutcomeAsync(
        LedgerFlowDbContext context,
        FxRevaluationRun run,
        CancellationToken cancellationToken)
    {
        string? journalNo = null;
        decimal total = 0m;
        if (run.JournalEntryId is { } journalId)
        {
            var journal = await context.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == run.CompanyId && item.Id == journalId,
                    cancellationToken);
            journalNo = journal.JournalNo;
            total = journal.TotalDebit;
        }

        return new FxRevaluationPostOutcomeSnapshot(
            run.Id,
            run.RunKey,
            (FxRevaluationRunStatus)run.Status,
            run.JournalEntryId,
            journalNo,
            run.PostingDate,
            total,
            total,
            run.CreatedByUserId,
            run.CreatedAtUtc,
            run.RowVersion.ToArray());
    }

    private static CommandExecution SucceededCommand<T>(
        FxRevaluationActor actor,
        Guid commandId,
        string commandType,
        long runId,
        byte[] requestHash,
        T outcome) =>
        new()
        {
            CompanyId = actor.CompanyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = FinancialCommandTargetTypes.FxRevaluationRun,
            TargetEntityId = runId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            ResultPayloadJson = JsonSerializer.Serialize(outcome, CommandJsonOptions),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            CompletedAtUtc = actor.OccurredAtUtc
        };

    private static bool Matches(ExchangeRateQuote quote, ExchangeRateRecord record) =>
        string.Equals(quote.TransactionCurrencyCode, record.TransactionCurrencyCode, StringComparison.Ordinal) &&
        string.Equals(quote.BaseCurrencyCode, record.BaseCurrencyCode, StringComparison.Ordinal) &&
        quote.Rate == record.Rate &&
        quote.EffectiveDate == record.EffectiveDate &&
        string.Equals(quote.Source.Trim(), record.Source.Trim(), StringComparison.Ordinal) &&
        string.Equals(
            NormalizeOptional(quote.SourceReference),
            NormalizeOptional(record.SourceReference),
            StringComparison.Ordinal);

    private static ExposureValidation ExposureFailure(long sourceId, string message) =>
        new(
            null,
            new FxRevaluationIssue(
                FxRevaluationIssueCodes.SourceExposureInvalid,
                message,
                sourceId));

    private static FxRevaluationResult<T> Failure<T>(
        FxRevaluationOperationStatus status,
        string code,
        string message) =>
        new(status, default, [new FxRevaluationIssue(code, message)]);

    private static FxRevaluationResult<T> Success<T>(T value) =>
        new(FxRevaluationOperationStatus.Success, value, []);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow SQL Server connection string is required.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private sealed record ValidatedExposure(
        FxRevaluationExposureCommand Command,
        JournalLineCurrencyFact Fact,
        JournalEntryLine SourceLine,
        JournalEntry SourceJournal);

    private sealed record ExposureValidation(
        ValidatedExposure? Exposure,
        FxRevaluationIssue? Issue);

    private sealed record PostingPeriodResult(
        FxRevaluationOperationStatus Status,
        AccountingPeriod? Period,
        FxRevaluationIssue? Issue);

    private sealed record PersistedPostOutcome(
        long RunId,
        string RunKey,
        FxRevaluationRunStatus Status,
        long? JournalEntryId,
        string? JournalNo,
        DateOnly PostingDate,
        decimal TotalDebit,
        decimal TotalCredit,
        long CompletedByUserId,
        DateTime CompletedAtUtc,
        byte[] RowVersion)
    {
        public FxRevaluationPostOutcomeSnapshot ToSnapshot() =>
            new(
                RunId,
                RunKey,
                Status,
                JournalEntryId,
                JournalNo,
                PostingDate,
                TotalDebit,
                TotalCredit,
                CompletedByUserId,
                CompletedAtUtc,
                RowVersion);

        public static PersistedPostOutcome From(FxRevaluationPostOutcomeSnapshot value) =>
            new(
                value.RunId,
                value.RunKey,
                value.Status,
                value.JournalEntryId,
                value.JournalNo,
                value.PostingDate,
                value.TotalDebit,
                value.TotalCredit,
                value.CompletedByUserId,
                value.CompletedAtUtc,
                value.RowVersion);
    }

    private sealed record PersistedReversalOutcome(
        long RunId,
        string RunKey,
        FxRevaluationRunStatus Status,
        long OriginalJournalEntryId,
        long ReversalJournalEntryId,
        string ReversalJournalNo,
        DateOnly PostingDate,
        decimal TotalDebit,
        decimal TotalCredit,
        string Reason,
        long ReversedByUserId,
        DateTime ReversedAtUtc,
        byte[] RowVersion)
    {
        public FxRevaluationReversalOutcomeSnapshot ToSnapshot() =>
            new(
                RunId,
                RunKey,
                Status,
                OriginalJournalEntryId,
                ReversalJournalEntryId,
                ReversalJournalNo,
                PostingDate,
                TotalDebit,
                TotalCredit,
                Reason,
                ReversedByUserId,
                ReversedAtUtc,
                RowVersion);

        public static PersistedReversalOutcome From(FxRevaluationReversalOutcomeSnapshot value) =>
            new(
                value.RunId,
                value.RunKey,
                value.Status,
                value.OriginalJournalEntryId,
                value.ReversalJournalEntryId,
                value.ReversalJournalNo,
                value.PostingDate,
                value.TotalDebit,
                value.TotalCredit,
                value.Reason,
                value.ReversedByUserId,
                value.ReversedAtUtc,
                value.RowVersion);
    }
}
