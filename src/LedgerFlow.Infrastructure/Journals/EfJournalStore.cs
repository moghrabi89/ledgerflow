using System.Data;
using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Journals;

public sealed class EfJournalStore(
    string? connectionString,
    IJournalTransactionFaultInjector? faultInjector = null) : IJournalStore
{
    private static readonly JsonSerializerOptions CommandResultJsonOptions = new(JsonSerializerDefaults.Web);
    private const byte ManualJournalDocumentType = 1;
    private const byte ReversalDocumentType = 5;
    private readonly string? _connectionString = connectionString;
    private readonly IJournalTransactionFaultInjector _faultInjector =
        faultInjector ?? NoOpJournalTransactionFaultInjector.Instance;

    public async Task<JournalSnapshot?> GetAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var journal = await context.JournalEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.Id == journalId,
                cancellationToken);

        if (journal is null)
        {
            return null;
        }

        var lines = await context.JournalEntryLines
            .AsNoTracking()
            .Where(line => line.CompanyId == companyId && line.JournalEntryId == journalId)
            .OrderBy(line => line.LineNo)
            .ThenBy(line => line.Id)
            .ToArrayAsync(cancellationToken);

        return ToSnapshot(journal, lines);
    }

    public async Task<JournalStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = null,
            JournalType = (byte)mutation.JournalType,
            DocumentDate = mutation.DocumentDate,
            PostingDate = mutation.PostingDate,
            FiscalYearId = mutation.FiscalYearId,
            AccountingPeriodId = mutation.AccountingPeriodId,
            ReferenceNo = mutation.ReferenceNo,
            Description = mutation.Description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = mutation.TotalDebit,
            TotalCredit = mutation.TotalCredit,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                journal.Id,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "JOURNAL_DRAFT_CREATED",
            EntityType = "JournalEntry",
            EntityId = journal.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = AuditState(journal, mutation.Lines)
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new JournalStoreWriteResult(
            JournalStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, journal.Id, cancellationToken));
    }

    public async Task<JournalStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var journal = await LockJournalAsync(context, companyId, journalId, cancellationToken);
        if (journal is null)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.NotFound, null);
        }

        if ((JournalStatus)journal.Status != JournalStatus.Draft)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.LifecycleConflict, null);
        }

        if (!journal.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.ConcurrencyConflict, null);
        }

        var beforeLines = await LoadLinesAsync(context, companyId, journalId, cancellationToken);
        var beforeJson = AuditState(journal, beforeLines);

        context.Entry(journal).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        journal.JournalType = (byte)mutation.JournalType;
        journal.DocumentDate = mutation.DocumentDate;
        journal.PostingDate = mutation.PostingDate;
        journal.FiscalYearId = mutation.FiscalYearId;
        journal.AccountingPeriodId = mutation.AccountingPeriodId;
        journal.ReferenceNo = mutation.ReferenceNo;
        journal.Description = mutation.Description;
        journal.TotalDebit = mutation.TotalDebit;
        journal.TotalCredit = mutation.TotalCredit;
        journal.UpdatedByUserId = userId;
        journal.UpdatedAtUtc = occurredAtUtc;

        await context.JournalEntryLines
            .Where(line => line.CompanyId == companyId && line.JournalEntryId == journalId)
            .ExecuteDeleteAsync(cancellationToken);

        context.JournalEntryLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                journalId,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "JOURNAL_DRAFT_EDITED",
            EntityType = "JournalEntry",
            EntityId = journalId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson,
            AfterJson = AuditState(journal, mutation.Lines)
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);

        return new JournalStoreWriteResult(
            JournalStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, journalId, cancellationToken));
    }

    public async Task<JournalStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var journal = await LockJournalAsync(context, companyId, journalId, cancellationToken);
        if (journal is null)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.NotFound, null);
        }

        if ((JournalStatus)journal.Status != JournalStatus.Draft)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.LifecycleConflict, null);
        }

        if (!journal.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.ConcurrencyConflict, null);
        }

        var lines = await LoadLinesAsync(context, companyId, journalId, cancellationToken);
        var beforeJson = AuditState(journal, lines);

        await context.JournalEntryLines
            .Where(line => line.CompanyId == companyId && line.JournalEntryId == journalId)
            .ExecuteDeleteAsync(cancellationToken);

        context.Entry(journal).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        context.JournalEntries.Remove(journal);
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "JOURNAL_DRAFT_DISCARDED",
            EntityType = "JournalEntry",
            EntityId = journalId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new JournalStoreWriteResult(JournalStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return new JournalStoreWriteResult(JournalStoreWriteStatus.Success, null);
    }

    public async Task<JournalPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        var command = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.CommandId == commandId,
                cancellationToken);

        if (command is null)
        {
            return null;
        }

        var requestHash = FinancialCommandRequestHash.ForManualJournalPost(journalId, expectedRowVersion);
        return ResolveExistingPostCommand(command, journalId, requestHash);
    }

    public async Task<JournalPostStoreResult> PostDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = FinancialCommandRequestHash.ForManualJournalPost(journalId, expectedRowVersion);
        var existingCommand = await LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingPostCommand(existingCommand, journalId, requestHash);
        }

        var journal = await LockJournalAsync(context, companyId, journalId, cancellationToken);
        if (journal is null)
        {
            return new JournalPostStoreResult(JournalPostStoreStatus.NotFound, null, []);
        }

        if ((JournalStatus)journal.Status != JournalStatus.Draft)
        {
            return PostFailure(
                JournalPostStoreStatus.LifecycleConflict,
                JournalIssueCodes.JournalAlreadyPosted,
                "Only a Draft Journal may be posted.");
        }

        if (!journal.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return PostFailure(
                JournalPostStoreStatus.ConcurrencyConflict,
                JournalIssueCodes.ConcurrencyConflict,
                "Journal rowversion is stale.");
        }

        var lines = await LoadLinesAsync(context, companyId, journalId, cancellationToken);
        var validationIssues = await ValidatePostingStateAsync(
            context,
            journal,
            lines,
            cancellationToken);
        if (validationIssues.Count > 0)
        {
            var locked = validationIssues.Any(issue => issue.Code == JournalIssueCodes.PeriodLocked);
            return new JournalPostStoreResult(
                locked ? JournalPostStoreStatus.PeriodLocked : JournalPostStoreStatus.ValidationFailed,
                null,
                validationIssues);
        }

        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = FinancialCommandTypes.PostManualJournal,
            TargetEntityType = FinancialCommandTargetTypes.JournalEntry,
            TargetEntityId = journalId,
            RequestHash = requestHash,
            Status = 0,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var sequence = await context.DocumentSequences
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DocumentSequence] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [FiscalYearId] = {journal.FiscalYearId}
                   AND [DocumentType] = {ManualJournalDocumentType}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        long allocatedValue;
        if (sequence is null)
        {
            var fiscalYear = await context.FiscalYears
                .AsNoTracking()
                .SingleAsync(
                    year => year.CompanyId == companyId && year.Id == journal.FiscalYearId,
                    cancellationToken);
            allocatedValue = 1;
            sequence = new DocumentSequence
            {
                CompanyId = companyId,
                FiscalYearId = journal.FiscalYearId,
                DocumentType = ManualJournalDocumentType,
                Prefix = $"JV-{fiscalYear.StartDate.Year.ToString(CultureInfo.InvariantCulture)}-",
                NextValue = 2,
                Padding = 6
            };
            context.DocumentSequences.Add(sequence);
        }
        else
        {
            allocatedValue = sequence.NextValue;
            sequence.NextValue = checked(sequence.NextValue + 1);
        }

        var journalNo = string.Concat(
            sequence.Prefix,
            allocatedValue.ToString(
                $"D{sequence.Padding.ToString(CultureInfo.InvariantCulture)}",
                CultureInfo.InvariantCulture));

        await context.SaveChangesAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterSequenceAllocationBeforeJournalWrite,
            cancellationToken);

        var totals = JournalRules.CalculateTotals(
            lines.Select(ToDefinition).ToArray());

        context.Entry(journal).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        journal.JournalNo = journalNo;
        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = totals.Debit;
        journal.TotalCredit = totals.Credit;
        journal.UpdatedByUserId = userId;
        journal.UpdatedAtUtc = occurredAtUtc;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredAtUtc;

        var afterJson = JsonSerializer.Serialize(new
        {
            journalEntryId = journal.Id,
            journalNo,
            status = JournalStatus.Posted.ToString(),
            postingDate = journal.PostingDate,
            totalDebit = totals.Debit,
            totalCredit = totals.Credit,
            postedAtUtc = occurredAtUtc
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PostFailure(
                JournalPostStoreStatus.ConcurrencyConflict,
                JournalIssueCodes.ConcurrencyConflict,
                "Journal rowversion changed during posting.");
        }

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterJournalWriteBeforeAuditEvent,
            cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "JOURNAL_POSTED",
            EntityType = "JournalEntry",
            EntityId = journal.Id,
            DocumentNo = journalNo,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = afterJson,
            PayloadHash = requestHash
        });
        await context.SaveChangesAsync(cancellationToken);

        var outcome = new JournalPostOutcomeSnapshot(
            journal.Id,
            journalNo,
            JournalStatus.Posted,
            journal.PostingDate,
            totals.Debit,
            totals.Credit,
            userId,
            occurredAtUtc,
            journal.RowVersion.ToArray());

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(
            PersistedJournalPostOutcome.From(outcome),
            CommandResultJsonOptions);
        commandExecution.CompletedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new JournalPostStoreResult(
            JournalPostStoreStatus.Success,
            outcome,
            []);
    }

    public async Task<JournalReverseStoreResult?> ResolveReverseCommandAsync(
        long companyId,
        long journalId,
        Guid commandId,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var command = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.CommandId == commandId,
                cancellationToken);

        if (command is null)
        {
            return null;
        }

        var requestHash = FinancialCommandRequestHash.ForJournalReversal(
            journalId,
            postingDate,
            reason);
        return ResolveExistingReverseCommand(command, journalId, requestHash);
    }

    public async Task<JournalReverseStoreResult> ReversePostedAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = FinancialCommandRequestHash.ForJournalReversal(
            journalId,
            postingDate,
            reason);
        var existingCommand = await LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingReverseCommand(existingCommand, journalId, requestHash);
        }

        var original = await LockJournalAsync(context, companyId, journalId, cancellationToken);
        if (original is null)
        {
            return new JournalReverseStoreResult(
                JournalReverseStoreStatus.NotFound,
                null,
                []);
        }

        if ((JournalStatus)original.Status != JournalStatus.Posted)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.LifecycleConflict,
                JournalIssueCodes.JournalNotPosted,
                "Only a Posted Journal may be reversed.");
        }

        if ((JournalType)original.JournalType == JournalType.Reversal ||
            original.ReversalOfJournalEntryId is not null)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.LifecycleConflict,
                JournalIssueCodes.JournalReversalSourceInvalid,
                "A reversal Journal cannot be reversed again in V1.");
        }

        var existingReversal = await context.JournalEntries
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[JournalEntry] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [ReversalOfJournalEntryId] = {journalId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (existingReversal is not null)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.LifecycleConflict,
                JournalIssueCodes.JournalAlreadyReversed,
                "The Journal already has a committed reversal.");
        }

        var fiscalYear = await context.FiscalYears
            .SingleOrDefaultAsync(
                year => year.CompanyId == companyId && year.Id == fiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {accountingPeriodId}
                   AND [FiscalYearId] = {fiscalYearId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null || period is null)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.ValidationFailed,
                JournalIssueCodes.PeriodNotFound,
                "Reversal posting period was not found in the authenticated company.");
        }

        if (fiscalYear.Status != 0 ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate ||
            postingDate < period.StartDate ||
            postingDate > period.EndDate)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.ValidationFailed,
                JournalIssueCodes.PostingDateOutsidePeriod,
                "Reversal posting date does not resolve to the selected fiscal period.");
        }

        if (period.Status == 2)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.PeriodLocked,
                JournalIssueCodes.PeriodLocked,
                "Reversal posting period is locked.");
        }

        var originalLines = await LoadLinesAsync(
            context,
            companyId,
            journalId,
            cancellationToken);
        if (originalLines.Length < 2)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.ValidationFailed,
                JournalIssueCodes.JournalTooFewLines,
                "A Posted Journal must contain at least two lines before it can be reversed.");
        }

        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = FinancialCommandTypes.ReverseJournal,
            TargetEntityType = FinancialCommandTargetTypes.JournalEntry,
            TargetEntityId = journalId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var sequence = await context.DocumentSequences
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[DocumentSequence] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [FiscalYearId] = {fiscalYearId}
                   AND [DocumentType] = {ReversalDocumentType}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        long allocatedValue;
        if (sequence is null)
        {
            allocatedValue = 1;
            sequence = new DocumentSequence
            {
                CompanyId = companyId,
                FiscalYearId = fiscalYearId,
                DocumentType = ReversalDocumentType,
                Prefix = $"RX-{fiscalYear.StartDate.Year.ToString(CultureInfo.InvariantCulture)}-",
                NextValue = 2,
                Padding = 6
            };
            context.DocumentSequences.Add(sequence);
        }
        else
        {
            allocatedValue = sequence.NextValue;
            sequence.NextValue = checked(sequence.NextValue + 1);
        }

        var reversalNo = string.Concat(
            sequence.Prefix,
            allocatedValue.ToString(
                $"D{sequence.Padding.ToString(CultureInfo.InvariantCulture)}",
                CultureInfo.InvariantCulture));

        await context.SaveChangesAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterSequenceAllocationBeforeJournalWrite,
            cancellationToken);

        var totalDebit = originalLines.Sum(line => line.Credit);
        var totalCredit = originalLines.Sum(line => line.Debit);

        var reversal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = reversalNo,
            JournalType = (byte)JournalType.Reversal,
            DocumentDate = postingDate,
            PostingDate = postingDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = accountingPeriodId,
            ReferenceNo = original.JournalNo,
            Description = $"Reversal of {original.JournalNo ?? original.Id.ToString(CultureInfo.InvariantCulture)}",
            Status = (byte)JournalStatus.Posted,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedByUserId = userId,
            PostedAtUtc = occurredAtUtc,
            ReversalOfJournalEntryId = original.Id,
            ReversalReason = reason
        };
        context.JournalEntries.Add(reversal);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterJournalWriteBeforeAuditEvent,
            cancellationToken);

        var reversalLines = originalLines
            .Select(line => new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = reversal.Id,
                LineNo = line.LineNo,
                AccountId = line.AccountId,
                PartyId = line.PartyId,
                SourceVoucherLineId = null,
                Debit = line.Credit,
                Credit = line.Debit,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredAtUtc
            })
            .ToArray();
        context.JournalEntryLines.AddRange(reversalLines);

        var afterJson = JsonSerializer.Serialize(new
        {
            reversalJournalEntryId = reversal.Id,
            originalJournalEntryId = original.Id,
            journalNo = reversalNo,
            journalType = JournalType.Reversal.ToString(),
            status = JournalStatus.Posted.ToString(),
            postingDate,
            totalDebit,
            totalCredit,
            reason,
            lines = reversalLines.Select(ToDefinition).ToArray()
        });

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "JOURNAL_REVERSED",
            EntityType = "JournalEntry",
            EntityId = reversal.Id,
            DocumentNo = reversalNo,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            Reason = reason,
            AfterJson = afterJson,
            PayloadHash = requestHash
        });
        await context.SaveChangesAsync(cancellationToken);

        var outcome = new JournalReversalOutcomeSnapshot(
            original.Id,
            reversal.Id,
            reversalNo,
            JournalStatus.Posted,
            postingDate,
            totalDebit,
            totalCredit,
            reason,
            userId,
            occurredAtUtc,
            reversal.RowVersion.ToArray());

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(
            PersistedJournalReversalOutcome.From(outcome),
            CommandResultJsonOptions);
        commandExecution.CompletedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            JournalTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new JournalReverseStoreResult(
            JournalReverseStoreStatus.Success,
            outcome,
            []);
    }

    private static async Task<List<JournalIssue>> ValidatePostingStateAsync(
        LedgerFlowDbContext context,
        JournalEntry journal,
        IReadOnlyList<JournalEntryLine> lines,
        CancellationToken cancellationToken)
    {
        var issues = new List<JournalIssue>();

        if ((JournalType)journal.JournalType != JournalType.General)
        {
            issues.Add(new JournalIssue(
                JournalIssueCodes.ValidationFailed,
                "Manual Journal posting requires JournalType General."));
        }

        var definition = new JournalDraftDefinition(
            (JournalType)journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.ReferenceNo,
            journal.Description,
            lines.Select(ToDefinition).ToArray());

        foreach (var error in JournalRules.ValidateForPosting(definition))
        {
            var code = error.Contains("at least two lines", StringComparison.Ordinal)
                ? JournalIssueCodes.JournalTooFewLines
                : error.Contains("unbalanced", StringComparison.OrdinalIgnoreCase)
                    ? JournalIssueCodes.JournalUnbalanced
                    : error.Contains("positive debit or credit", StringComparison.OrdinalIgnoreCase) ||
                      error.Contains("negative debit or credit", StringComparison.OrdinalIgnoreCase)
                        ? JournalIssueCodes.JournalInvalidLineSide
                        : JournalIssueCodes.ValidationFailed;
            issues.Add(new JournalIssue(code, error));
        }

        if (lines.Any(line => line.SourceVoucherLineId is not null))
        {
            issues.Add(new JournalIssue(
                JournalIssueCodes.ValidationFailed,
                "Manual Journal lines cannot be linked to Voucher source lines."));
        }

        var fiscalYear = await context.FiscalYears
            .SingleOrDefaultAsync(
                year => year.CompanyId == journal.CompanyId && year.Id == journal.FiscalYearId,
                cancellationToken);
        var period = await context.AccountingPeriods
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == journal.CompanyId &&
                    candidate.Id == journal.AccountingPeriodId &&
                    candidate.FiscalYearId == journal.FiscalYearId,
                cancellationToken);

        if (fiscalYear is null || period is null)
        {
            issues.Add(new JournalIssue(
                JournalIssueCodes.PeriodNotFound,
                "Journal fiscal period was not found in the authenticated company."));
        }
        else
        {
            if (fiscalYear.Status != 0 ||
                journal.PostingDate < fiscalYear.StartDate ||
                journal.PostingDate > fiscalYear.EndDate ||
                journal.PostingDate < period.StartDate ||
                journal.PostingDate > period.EndDate)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.PostingDateOutsidePeriod,
                    "Journal posting date does not resolve to its stored open fiscal period."));
            }

            if (period.Status == 2)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.PeriodLocked,
                    "Posting period is locked."));
            }
        }

        var accountIds = lines.Select(line => line.AccountId).Distinct().ToArray();
        var accounts = await context.Accounts
            .Where(account => account.CompanyId == journal.CompanyId && accountIds.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, cancellationToken);

        var partyIds = lines
            .Where(line => line.PartyId.HasValue)
            .Select(line => line.PartyId.GetValueOrDefault())
            .Distinct()
            .ToArray();
        var parties = await context.Parties
            .Where(party => party.CompanyId == journal.CompanyId && partyIds.Contains(party.Id))
            .ToDictionaryAsync(party => party.Id, cancellationToken);

        foreach (var line in lines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account))
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.ResourceNotFound,
                    "Journal line Account was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!account.IsActive)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.AccountInactive,
                    "Journal line Account is inactive.",
                    line.LineNo));
            }

            if (!account.IsPostingAccount)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.AccountNotPosting,
                    "Journal line Account is not a posting account.",
                    line.LineNo));
            }

            var requiredRole = RequiredPartyRole(account);
            var partyRequired = account.RequiresParty ||
                                (account.IsControlAccount &&
                                 (ControlAccountType)account.ControlAccountType is
                                     ControlAccountType.AccountsReceivable or
                                     ControlAccountType.AccountsPayable);

            if (HasInvalidPartyConfiguration(account))
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.AccountInvalidControlType,
                    "Journal line Account has inconsistent Party/control-account configuration.",
                    line.LineNo));
            }

            if (partyRequired && line.PartyId is null)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.AccountPartyRequired,
                    "Journal line Account requires a Party.",
                    line.LineNo));
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!parties.TryGetValue(partyId, out var party))
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.ResourceNotFound,
                    "Journal line Party was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!party.IsActive)
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.PartyInactive,
                    "Journal line Party is inactive.",
                    line.LineNo));
            }

            if (!IsPartyRoleAllowed(requiredRole, (PartyType)party.PartyType))
            {
                issues.Add(new JournalIssue(
                    JournalIssueCodes.PartyInvalidRole,
                    "Journal line Party role is incompatible with the Account requirement.",
                    line.LineNo));
            }
        }

        return issues;
    }

    private static PartyRoleRequirement RequiredPartyRole(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement
                : PartyRoleRequirement.None;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable => PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsPayable => PartyRoleRequirement.SupplierOrBoth,
            _ => PartyRoleRequirement.None
        };
    }

    private static bool HasInvalidPartyConfiguration(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement == PartyRoleRequirement.None
                : (PartyRoleRequirement)account.PartyRoleRequirement != PartyRoleRequirement.None;
        }

        if (!account.RequiresParty)
        {
            return true;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.CustomerOrBoth or PartyRoleRequirement.AnyParty),
            ControlAccountType.AccountsPayable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.SupplierOrBoth or PartyRoleRequirement.AnyParty),
            _ => true
        };
    }

    private static bool IsPartyRoleAllowed(
        PartyRoleRequirement requirement,
        PartyType partyType) =>
        requirement switch
        {
            PartyRoleRequirement.None => true,
            PartyRoleRequirement.AnyParty => true,
            PartyRoleRequirement.CustomerOrBoth =>
                partyType is PartyType.Customer or PartyType.Both,
            PartyRoleRequirement.SupplierOrBoth =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };

    private static async Task<CommandExecution?> LockCommandExecutionAsync(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken) =>
        await context.CommandExecutions
            .FromSql(
                $"""
                 SELECT *
                 FROM [core].[CommandExecution] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [CommandId] = {commandId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<JournalEntry?> LockJournalAsync(
        LedgerFlowDbContext context,
        long companyId,
        long journalId,
        CancellationToken cancellationToken) =>
        await context.JournalEntries
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[JournalEntry] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {journalId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<JournalEntryLine[]> LoadLinesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long journalId,
        CancellationToken cancellationToken) =>
        await context.JournalEntryLines
            .AsNoTracking()
            .Where(line => line.CompanyId == companyId && line.JournalEntryId == journalId)
            .OrderBy(line => line.LineNo)
            .ThenBy(line => line.Id)
            .ToArrayAsync(cancellationToken);

    private static async Task<JournalSnapshot> LoadSnapshotAsync(
        LedgerFlowDbContext context,
        long companyId,
        long journalId,
        CancellationToken cancellationToken)
    {
        context.ChangeTracker.Clear();

        var journal = await context.JournalEntries
            .AsNoTracking()
            .SingleAsync(
                entry => entry.CompanyId == companyId && entry.Id == journalId,
                cancellationToken);
        var lines = await LoadLinesAsync(context, companyId, journalId, cancellationToken);
        return ToSnapshot(journal, lines);
    }

    private static JournalEntryLine NewLine(
        long companyId,
        long journalId,
        JournalLineMutation mutation,
        DateTime occurredAtUtc) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryId = journalId,
            LineNo = mutation.LineNo,
            AccountId = mutation.AccountId,
            PartyId = mutation.PartyId,
            Debit = mutation.Debit,
            Credit = mutation.Credit,
            Description = mutation.Description,
            ReferenceNo = mutation.ReferenceNo,
            CreatedAtUtc = occurredAtUtc
        };

    private static JournalLineDefinition ToDefinition(JournalEntryLine line) =>
        new(
            line.LineNo,
            line.AccountId,
            line.PartyId,
            line.Debit,
            line.Credit,
            line.Description,
            line.ReferenceNo);

    private static JournalSnapshot ToSnapshot(
        JournalEntry journal,
        IReadOnlyList<JournalEntryLine> lines) =>
        new(
            journal.Id,
            journal.CompanyId,
            journal.JournalNo,
            (JournalType)journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.FiscalYearId,
            journal.AccountingPeriodId,
            journal.ReferenceNo,
            journal.Description,
            (JournalStatus)journal.Status,
            journal.TotalDebit,
            journal.TotalCredit,
            journal.CreatedByUserId,
            journal.CreatedAtUtc,
            journal.PostedByUserId,
            journal.PostedAtUtc,
            journal.RowVersion,
            lines.Select(line => new JournalLineSnapshot(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private static string AuditState(
        JournalEntry journal,
        IReadOnlyList<JournalLineMutation> lines) =>
        JsonSerializer.Serialize(new
        {
            journal.Id,
            journal.JournalNo,
            JournalType = (JournalType)journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.FiscalYearId,
            journal.AccountingPeriodId,
            journal.ReferenceNo,
            journal.Description,
            Status = (JournalStatus)journal.Status,
            journal.TotalDebit,
            journal.TotalCredit,
            Lines = lines
        });

    private static string AuditState(
        JournalEntry journal,
        IReadOnlyList<JournalEntryLine> lines) =>
        JsonSerializer.Serialize(new
        {
            journal.Id,
            journal.JournalNo,
            JournalType = (JournalType)journal.JournalType,
            journal.DocumentDate,
            journal.PostingDate,
            journal.FiscalYearId,
            journal.AccountingPeriodId,
            journal.ReferenceNo,
            journal.Description,
            Status = (JournalStatus)journal.Status,
            journal.TotalDebit,
            journal.TotalCredit,
            Lines = lines.Select(ToDefinition).ToArray()
        });

    private static JournalPostStoreResult ResolveExistingPostCommand(
        CommandExecution command,
        long journalId,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.PostManualJournal, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.JournalEntry, StringComparison.Ordinal) ||
            command.TargetEntityId != journalId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return PostFailure(
                JournalPostStoreStatus.CommandConflict,
                JournalIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with different material request data.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson) ||
            command.CompletedAtUtc is null)
        {
            return PostFailure(
                JournalPostStoreStatus.CommandConflict,
                JournalIssueCodes.CommandInProgress,
                "The financial command exists but its durable outcome is not yet available.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedJournalPostOutcome>(
            command.ResultPayloadJson,
            CommandResultJsonOptions)
            ?? throw new InvalidOperationException("Persisted Journal posting outcome is invalid.");

        if (!string.Equals(persisted.Status, JournalStatus.Posted.ToString(), StringComparison.Ordinal) ||
            persisted.RowVersion.Length != 8)
        {
            throw new InvalidOperationException("Persisted Journal posting outcome is inconsistent.");
        }

        return new JournalPostStoreResult(
            JournalPostStoreStatus.Success,
            persisted.ToSnapshot(),
            []);
    }

    private static JournalReverseStoreResult ResolveExistingReverseCommand(
        CommandExecution command,
        long journalId,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.ReverseJournal, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.JournalEntry, StringComparison.Ordinal) ||
            command.TargetEntityId != journalId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return ReverseFailure(
                JournalReverseStoreStatus.CommandConflict,
                JournalIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with different material request data.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson) ||
            command.CompletedAtUtc is null)
        {
            return ReverseFailure(
                JournalReverseStoreStatus.CommandConflict,
                JournalIssueCodes.CommandInProgress,
                "The financial command exists but its durable outcome is not yet available.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedJournalReversalOutcome>(
            command.ResultPayloadJson,
            CommandResultJsonOptions)
            ?? throw new InvalidOperationException("Persisted Journal reversal outcome is invalid.");

        if (persisted.OriginalJournalEntryId != journalId ||
            !string.Equals(persisted.Status, JournalStatus.Posted.ToString(), StringComparison.Ordinal) ||
            persisted.RowVersion.Length != 8)
        {
            throw new InvalidOperationException("Persisted Journal reversal outcome is inconsistent.");
        }

        return new JournalReverseStoreResult(
            JournalReverseStoreStatus.Success,
            persisted.ToSnapshot(),
            []);
    }

    private static JournalReverseStoreResult ReverseFailure(
        JournalReverseStoreStatus status,
        string code,
        string message) =>
        new(status, null, [new JournalIssue(code, message)]);

    private sealed record PersistedJournalReversalOutcome(
        long OriginalJournalEntryId,
        long ReversalJournalEntryId,
        string JournalNo,
        string Status,
        DateOnly PostingDate,
        decimal TotalDebit,
        decimal TotalCredit,
        string Reason,
        long PostedByUserId,
        DateTime PostedAtUtc,
        byte[] RowVersion)
    {
        public static PersistedJournalReversalOutcome From(JournalReversalOutcomeSnapshot outcome) =>
            new(
                outcome.OriginalJournalEntryId,
                outcome.ReversalJournalEntryId,
                outcome.JournalNo,
                outcome.Status.ToString(),
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.Reason,
                outcome.PostedByUserId,
                outcome.PostedAtUtc,
                outcome.RowVersion.ToArray());

        public JournalReversalOutcomeSnapshot ToSnapshot() =>
            new(
                OriginalJournalEntryId,
                ReversalJournalEntryId,
                JournalNo,
                JournalStatus.Posted,
                PostingDate,
                TotalDebit,
                TotalCredit,
                Reason,
                PostedByUserId,
                PostedAtUtc,
                RowVersion.ToArray());
    }

    private static JournalPostStoreResult PostFailure(
        JournalPostStoreStatus status,
        string code,
        string message) =>
        new(status, null, [new JournalIssue(code, message)]);

    private sealed record PersistedJournalPostOutcome(
        long JournalEntryId,
        string JournalNo,
        string Status,
        DateOnly PostingDate,
        decimal TotalDebit,
        decimal TotalCredit,
        long PostedByUserId,
        DateTime PostedAtUtc,
        byte[] RowVersion)
    {
        public static PersistedJournalPostOutcome From(JournalPostOutcomeSnapshot outcome) =>
            new(
                outcome.JournalEntryId,
                outcome.JournalNo,
                outcome.Status.ToString(),
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.PostedByUserId,
                outcome.PostedAtUtc,
                outcome.RowVersion.ToArray());

        public JournalPostOutcomeSnapshot ToSnapshot() =>
            new(
                JournalEntryId,
                JournalNo,
                JournalStatus.Posted,
                PostingDate,
                TotalDebit,
                TotalCredit,
                PostedByUserId,
                PostedAtUtc,
                RowVersion.ToArray());
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow database connection string is not configured.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
