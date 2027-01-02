using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class JournalStoreTests
{
    [Fact]
    public async Task ManualJournalPostingCommitsNumberAuditAndCommandAtomically()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalPost_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);

            var draftResult = await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken);
            var draft = Required(draftResult);

            Assert.Null(draft.JournalNo);
            Assert.Equal(JournalStatus.Draft, draft.Status);

            var commandId = Guid.Parse("aa84164c-b2d1-48f6-ad8f-e5f4228b1860");
            var postResult = await service.PostAsync(
                actor,
                draft.Id,
                commandId,
                draft.RowVersion,
                cancellationToken);
            var posted = Required(postResult);

            Assert.Equal(JournalStatus.Posted, posted.Status);
            Assert.Equal("JV-2026-000001", posted.JournalNo);
            Assert.Equal(100.000m, posted.TotalDebit);
            Assert.Equal(100.000m, posted.TotalCredit);
            Assert.Equal(seed.UserId, posted.PostedByUserId);
            Assert.NotEqual(default, posted.PostedAtUtc);

            await using var verification = CreateContext(connectionString);
            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 1,
                    cancellationToken);
            Assert.Equal("JV-2026-", sequence.Prefix);
            Assert.Equal(2, sequence.NextValue);
            Assert.Equal(6, sequence.Padding);

            var command = await verification.CommandExecutions
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.CommandId == commandId,
                    cancellationToken);
            Assert.Equal(1, command.Status);
            Assert.Equal("PostManualJournal", command.CommandType);
            Assert.Equal(posted.JournalEntryId, command.TargetEntityId);
            Assert.NotNull(command.CompletedAtUtc);
            Assert.Contains(
                "JV-2026-000001",
                command.ResultPayloadJson ?? string.Empty,
                StringComparison.Ordinal);

            var postedAudit = await verification.AuditEvents
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityType == "JournalEntry" &&
                        item.EntityId == posted.JournalEntryId &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken);
            Assert.Equal("JV-2026-000001", postedAudit.DocumentNo);
            Assert.Equal(actor.CorrelationId, postedAudit.CorrelationId);

            var lines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.CompanyId == seed.CompanyId && line.JournalEntryId == posted.JournalEntryId)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, lines.Length);
            Assert.Equal(
                0.000m,
                lines.Sum(line => line.Debit - line.Credit));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task LockedPeriodPostingRollsBackWithoutConsumingSequenceOrCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalLocked_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods.SingleAsync(
                    item => item.Id == seed.PeriodId,
                    cancellationToken);
                period.Status = 2;
                period.LockedAtUtc = actor.OccurredAtUtc.AddMinutes(1);
                period.LockedByUserId = seed.UserId;
                period.LockReason = "Integration test lock";
                await context.SaveChangesAsync(cancellationToken);
            }

            var commandId = Guid.Parse("803a07ad-e2f9-4993-9ebc-e96ca470c725");
            var storeResult = await new EfJournalStore(connectionString).PostDraftAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(2),
                draft.RowVersion,
                cancellationToken);

            Assert.Equal(JournalPostStoreStatus.PeriodLocked, storeResult.Status);
            Assert.Contains(
                storeResult.Issues,
                issue => issue.Code == JournalIssueCodes.PeriodLocked);

            await using var verification = CreateContext(connectionString);
            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)JournalStatus.Draft, journal.Status);
            Assert.Null(journal.JournalNo);
            Assert.Null(journal.PostedAtUtc);
            Assert.Equal(
                0,
                await verification.DocumentSequences.CountAsync(cancellationToken));
            Assert.Equal(
                0,
                await verification.CommandExecutions.CountAsync(
                    item => item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.EntityId == draft.Id &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostingRevalidatesAccountStateInsidePersistenceBoundary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalAccount_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            await using (var context = CreateContext(connectionString))
            {
                var account = await context.Accounts.SingleAsync(
                    item => item.Id == seed.DebitAccountId,
                    cancellationToken);
                account.IsActive = false;
                account.UpdatedByUserId = seed.UserId;
                account.UpdatedAtUtc = actor.OccurredAtUtc.AddMinutes(1);
                await context.SaveChangesAsync(cancellationToken);
            }

            var commandId = Guid.Parse("73d9a323-f83b-44b1-a73c-23f2661a0094");
            var storeResult = await new EfJournalStore(connectionString).PostDraftAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(2),
                draft.RowVersion,
                cancellationToken);

            Assert.Equal(JournalPostStoreStatus.ValidationFailed, storeResult.Status);
            Assert.Contains(
                storeResult.Issues,
                issue =>
                    issue.Code == JournalIssueCodes.AccountInactive &&
                    issue.LineNo == 1);

            await using var verification = CreateContext(connectionString);
            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)JournalStatus.Draft, journal.Status);
            Assert.Null(journal.JournalNo);
            Assert.Equal(0, await verification.DocumentSequences.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.CommandExecutions.CountAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostingCommandPersistsRecoverableOutcomeAndRejectsDifferentMaterial()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalIdempotency_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(actor, DraftCommand(seed), cancellationToken));
            var commandId = Guid.Parse("91549940-14e0-429e-b5aa-693a6d05606f");

            var first = Required(await service.PostAsync(
                actor,
                draft.Id,
                commandId,
                draft.RowVersion,
                cancellationToken));
            var retry = Required(await service.PostAsync(
                actor,
                draft.Id,
                commandId,
                draft.RowVersion,
                cancellationToken));

            Assert.Equal(first.JournalEntryId, retry.JournalEntryId);
            Assert.Equal(first.JournalNo, retry.JournalNo);
            Assert.Equal(first.Status, retry.Status);
            Assert.Equal(first.RowVersion, retry.RowVersion);

            var mismatch = await service.PostAsync(
                actor,
                draft.Id,
                commandId,
                first.RowVersion,
                cancellationToken);
            Assert.Equal(JournalOperationStatus.Conflict, mismatch.Status);
            Assert.Contains(mismatch.Issues, issue => issue.Code == JournalIssueCodes.CommandIdReuseMismatch);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.CommandExecutions.CountAsync(
                    item => item.CompanyId == seed.CompanyId && item.CommandId == commandId,
                    cancellationToken));
            var command = await verification.CommandExecutions
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.CommandId == commandId,
                    cancellationToken);
            Assert.Equal(FinancialCommandStates.Succeeded, command.Status);
            Assert.Contains(first.JournalNo, command.ResultPayloadJson, StringComparison.Ordinal);
            Assert.Contains(Convert.ToBase64String(first.RowVersion), command.ResultPayloadJson, StringComparison.Ordinal);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ConcurrentDistinctJournalPostsAllocateUniqueContiguousOfficialNumbers()
    {
        const int concurrentPostCount = 16;
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalSequenceStress_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var drafts = new JournalSnapshot[concurrentPostCount];

            for (var index = 0; index < concurrentPostCount; index++)
            {
                drafts[index] = Required(await service.CreateDraftAsync(
                    actor,
                    DraftCommand(seed),
                    cancellationToken));
            }

            var startGate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = drafts
                .Select((draft, index) => PostAfterGateAsync(
                    connectionString,
                    actor,
                    draft,
                    DeterministicCommandId(index),
                    startGate.Task,
                    cancellationToken))
                .ToArray();

            startGate.SetResult(true);
            var results = await Task.WhenAll(tasks);
            var posted = results.Select(Required).ToArray();

            var actualNumbers = posted
                .Select(item => item.JournalNo)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var expectedNumbers = Enumerable
                .Range(1, concurrentPostCount)
                .Select(value => $"JV-2026-{value:D6}")
                .ToArray();

            Assert.Equal(concurrentPostCount, actualNumbers.Distinct(StringComparer.Ordinal).Count());
            Assert.Equal(expectedNumbers, actualNumbers);

            await using var verification = CreateContext(connectionString);
            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 1,
                    cancellationToken);

            Assert.Equal(concurrentPostCount + 1, sequence.NextValue);
            Assert.Equal(
                concurrentPostCount,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.Status == (byte)JournalStatus.Posted,
                    cancellationToken));
            Assert.Equal(
                concurrentPostCount,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.Status == FinancialCommandStates.Succeeded,
                    cancellationToken));
            Assert.Equal(
                concurrentPostCount,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken));

            var postedTotals = await (
                from line in verification.JournalEntryLines.AsNoTracking()
                join journal in verification.JournalEntries.AsNoTracking()
                    on line.JournalEntryId equals journal.Id
                where
                    line.CompanyId == seed.CompanyId &&
                    journal.CompanyId == seed.CompanyId &&
                    journal.Status == (byte)JournalStatus.Posted
                select new
                {
                    line.Debit,
                    line.Credit
                })
                .ToArrayAsync(cancellationToken);

            Assert.Equal(concurrentPostCount * 2, postedTotals.Length);
            Assert.Equal(100.000m * concurrentPostCount, postedTotals.Sum(line => line.Debit));
            Assert.Equal(100.000m * concurrentPostCount, postedTotals.Sum(line => line.Credit));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ConcurrentSameCommandPostingCommitsOneFinancialEffect()
    {
        const int concurrentRetryCount = 12;
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalCommandStress_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var commandId = Guid.Parse("cb887c32-aae2-4d3d-b042-eaac25129748");

            var startGate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = Enumerable
                .Range(0, concurrentRetryCount)
                .Select(_ => PostAfterGateAsync(
                    connectionString,
                    actor,
                    draft,
                    commandId,
                    startGate.Task,
                    cancellationToken))
                .ToArray();

            startGate.SetResult(true);
            var results = await Task.WhenAll(tasks);
            var posted = results.Select(Required).ToArray();
            var authoritative = posted[0];

            Assert.All(posted, item =>
            {
                Assert.Equal(authoritative.JournalEntryId, item.JournalEntryId);
                Assert.Equal(authoritative.JournalNo, item.JournalNo);
                Assert.Equal(authoritative.Status, item.Status);
                Assert.Equal(authoritative.RowVersion, item.RowVersion);
            });

            await using var verification = CreateContext(connectionString);
            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 1,
                    cancellationToken);

            Assert.Equal(2, sequence.NextValue);
            Assert.Equal(
                1,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == commandId &&
                        item.Status == FinancialCommandStates.Succeeded,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityId == draft.Id &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken));

            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                    cancellationToken);

            Assert.Equal((byte)JournalStatus.Posted, journal.Status);
            Assert.Equal(authoritative.JournalNo, journal.JournalNo);
            Assert.Equal(100.000m, journal.TotalDebit);
            Assert.Equal(100.000m, journal.TotalCredit);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PreCommitFaultCheckpointsRollbackEveryFinancialWrite()
    {
        var checkpoints = new[]
        {
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            FinancialTransactionCheckpoint.BeforeCommit
        };
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();

        foreach (var checkpoint in checkpoints)
        {
            var databaseName = $"LedgerFlowJournalFault_{(int)checkpoint}_{Guid.NewGuid():N}";
            var connectionString = WithDatabase(masterConnectionString, databaseName);

            try
            {
                var seed = await SeedAsync(connectionString, cancellationToken);
                var service = CreateService(connectionString);
                var actor = Actor(seed.CompanyId, seed.UserId);
                var draft = Required(await service.CreateDraftAsync(
                    actor,
                    DraftCommand(seed),
                    cancellationToken));
                var commandId = FaultCommandId(checkpoint);
                var faultStore = new EfJournalStore(
                    connectionString,
                    new ThrowOnceFinancialTransactionFaultInjector(checkpoint));

                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => faultStore.PostDraftAsync(
                        seed.CompanyId,
                        draft.Id,
                        seed.UserId,
                        commandId,
                        actor.CorrelationId,
                        actor.OccurredAtUtc.AddMinutes(5),
                        draft.RowVersion,
                        cancellationToken));
                Assert.Contains(
                    checkpoint.ToString(),
                    exception.Message,
                    StringComparison.Ordinal);

                await using var verification = CreateContext(connectionString);
                var journal = await verification.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(
                        item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                        cancellationToken);

                Assert.Equal((byte)JournalStatus.Draft, journal.Status);
                Assert.Null(journal.JournalNo);
                Assert.Null(journal.PostedByUserId);
                Assert.Null(journal.PostedAtUtc);
                Assert.True(journal.RowVersion.SequenceEqual(draft.RowVersion));

                Assert.Equal(
                    0,
                    await verification.DocumentSequences.CountAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.FiscalYearId == seed.FiscalYearId &&
                            item.DocumentType == 1,
                        cancellationToken));
                Assert.Equal(
                    0,
                    await verification.CommandExecutions.CountAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.CommandId == commandId,
                        cancellationToken));
                Assert.Equal(
                    0,
                    await verification.AuditEvents.CountAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.EntityId == draft.Id &&
                            item.EventType == "JOURNAL_POSTED",
                        cancellationToken));
            }
            finally
            {
                DropDatabase(masterConnectionString, databaseName);
            }
        }
    }

    [Fact]
    public async Task CommittedPostingOutcomeIsRecoveredAfterInjectedResponseLossWithoutDuplicate()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalCommittedFault_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var setupService = CreateService(connectionString);
            var draft = Required(await setupService.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var commandId = Guid.Parse("d7be2163-b96a-437d-b232-3e7fb14a2c30");
            var faultService = CreateService(
                connectionString,
                new ThrowOnceFinancialTransactionFaultInjector(
                    FinancialTransactionCheckpoint.AfterCommitBeforeResponse));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => faultService.PostAsync(
                    actor,
                    draft.Id,
                    commandId,
                    draft.RowVersion,
                    cancellationToken));
            Assert.Contains(
                FinancialTransactionCheckpoint.AfterCommitBeforeResponse.ToString(),
                exception.Message,
                StringComparison.Ordinal);

            await using (var committed = CreateContext(connectionString))
            {
                var journal = await committed.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(
                        item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                        cancellationToken);
                Assert.Equal((byte)JournalStatus.Posted, journal.Status);
                Assert.Equal("JV-2026-000001", journal.JournalNo);

                var command = await committed.CommandExecutions
                    .AsNoTracking()
                    .SingleAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.CommandId == commandId,
                        cancellationToken);
                Assert.Equal(FinancialCommandStates.Succeeded, command.Status);
                Assert.NotNull(command.CompletedAtUtc);
                Assert.Contains(
                    "JV-2026-000001",
                    command.ResultPayloadJson,
                    StringComparison.Ordinal);

                Assert.Equal(
                    1,
                    await committed.AuditEvents.CountAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.EntityId == draft.Id &&
                            item.EventType == "JOURNAL_POSTED",
                        cancellationToken));

                var sequence = await committed.DocumentSequences
                    .AsNoTracking()
                    .SingleAsync(
                        item =>
                            item.CompanyId == seed.CompanyId &&
                            item.FiscalYearId == seed.FiscalYearId &&
                            item.DocumentType == 1,
                        cancellationToken);
                Assert.Equal(2, sequence.NextValue);
            }

            var recovered = Required(await CreateService(connectionString).PostAsync(
                actor,
                draft.Id,
                commandId,
                draft.RowVersion,
                cancellationToken));
            Assert.Equal("JV-2026-000001", recovered.JournalNo);
            Assert.Equal(JournalStatus.Posted, recovered.Status);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityId == draft.Id &&
                        item.EventType == "JOURNAL_POSTED",
                    cancellationToken));
            var finalSequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 1,
                    cancellationToken);
            Assert.Equal(2, finalSequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReversalFaultBeforeCommitRollsBackReversalSequenceAuditAndCommand()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReversalFault_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var posted = Required(await service.PostAsync(
                actor,
                draft.Id,
                Guid.Parse("12828c44-79d0-4555-b295-d61ce70ee7b1"),
                draft.RowVersion,
                cancellationToken));

            var commandId = Guid.Parse("9b598903-80c8-4f73-b667-46a6c06bc707");
            var faultStore = new EfJournalStore(
                connectionString,
                new ThrowOnceFinancialTransactionFaultInjector(
                    FinancialTransactionCheckpoint.BeforeCommit));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => faultStore.ReversePostedAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    commandId,
                    actor.CorrelationId,
                    actor.OccurredAtUtc.AddMinutes(6),
                    new DateOnly(2026, 12, 6),
                    seed.FiscalYearId,
                    seed.PeriodId,
                    "Injected rollback verification",
                    cancellationToken));
            Assert.Contains(
                FinancialTransactionCheckpoint.BeforeCommit.ToString(),
                exception.Message,
                StringComparison.Ordinal);

            await using var verification = CreateContext(connectionString);
            var original = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                    cancellationToken);
            Assert.Equal((byte)JournalStatus.Posted, original.Status);
            Assert.Equal(posted.JournalNo, original.JournalNo);
            Assert.True(original.RowVersion.SequenceEqual(posted.RowVersion));

            Assert.Equal(
                0,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.ReversalOfJournalEntryId == draft.Id,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.DocumentSequences.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 5,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EventType == "JOURNAL_REVERSED",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReversalBeforeOriginalPostingDateIsRejected()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalReversalDate_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var posted = Required(await service.PostAsync(
                actor,
                draft.Id,
                Guid.Parse("d8803d78-3d7a-4f18-8604-a4f3a6253299"),
                draft.RowVersion,
                cancellationToken));

            var earlierReversal = await service.ReverseAsync(
                actor,
                draft.Id,
                new ReverseJournalCommand(
                    Guid.Parse("b48030df-ad10-4cbb-b090-6d464f7ab099"),
                    posted.PostingDate.AddDays(-1),
                    "Attempted backdated reversal"),
                cancellationToken);

            Assert.Equal(JournalOperationStatus.ValidationFailed, earlierReversal.Status);
            Assert.Contains(
                earlierReversal.Issues,
                issue =>
                    issue.Code == JournalIssueCodes.ValidationFailed &&
                    issue.Message.Contains(
                        "Reversal posting date cannot precede the original journal entry posting date.",
                        StringComparison.Ordinal));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReversalCommitsExactOppositeWithoutMutatingOriginalAndIsIdempotent()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalReversal_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var posted = Required(await service.PostAsync(
                actor,
                draft.Id,
                Guid.Parse("d8803d78-3d7a-4f18-8604-a4f3a6253256"),
                draft.RowVersion,
                cancellationToken));

            var reversalCommandId = Guid.Parse("b48030df-ad10-4cbb-b090-6d464f7ab0f1");
            var reversalCommand = new ReverseJournalCommand(
                reversalCommandId,
                new DateOnly(2026, 12, 6),
                "Correct classification");
            var reversed = Required(await service.ReverseAsync(
                actor,
                draft.Id,
                reversalCommand,
                cancellationToken));

            Assert.Equal(draft.Id, reversed.OriginalJournalEntryId);
            Assert.Equal("RX-2026-000001", reversed.JournalNo);
            Assert.Equal(JournalStatus.Posted, reversed.Status);
            Assert.Equal("Correct classification", reversed.Reason);
            Assert.Equal(posted.TotalCredit, reversed.TotalDebit);
            Assert.Equal(posted.TotalDebit, reversed.TotalCredit);

            var retry = Required(await service.ReverseAsync(
                actor,
                draft.Id,
                reversalCommand,
                cancellationToken));
            Assert.Equal(reversed.OriginalJournalEntryId, retry.OriginalJournalEntryId);
            Assert.Equal(reversed.ReversalJournalEntryId, retry.ReversalJournalEntryId);
            Assert.Equal(reversed.JournalNo, retry.JournalNo);
            Assert.Equal(reversed.Status, retry.Status);
            Assert.Equal(reversed.PostingDate, retry.PostingDate);
            Assert.Equal(reversed.TotalDebit, retry.TotalDebit);
            Assert.Equal(reversed.TotalCredit, retry.TotalCredit);
            Assert.Equal(reversed.Reason, retry.Reason);
            Assert.Equal(reversed.PostedByUserId, retry.PostedByUserId);
            Assert.Equal(reversed.PostedAtUtc, retry.PostedAtUtc);
            Assert.Equal(reversed.RowVersion, retry.RowVersion);

            var second = await service.ReverseAsync(
                actor,
                draft.Id,
                reversalCommand with { CommandId = Guid.NewGuid() },
                cancellationToken);
            Assert.Equal(JournalOperationStatus.Conflict, second.Status);
            Assert.Contains(
                second.Issues,
                issue => issue.Code == JournalIssueCodes.JournalAlreadyReversed);

            await using var verification = CreateContext(connectionString);
            var original = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                    cancellationToken);
            var reversal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.Id == reversed.ReversalJournalEntryId,
                    cancellationToken);

            Assert.Equal((byte)JournalStatus.Posted, original.Status);
            Assert.Equal(posted.JournalNo, original.JournalNo);
            Assert.Equal(posted.RowVersion, original.RowVersion);
            Assert.Null(original.ReversalOfJournalEntryId);
            Assert.Null(original.ReversalReason);

            Assert.Equal((byte)JournalType.Reversal, reversal.JournalType);
            Assert.Equal((byte)JournalStatus.Posted, reversal.Status);
            Assert.Equal(original.Id, reversal.ReversalOfJournalEntryId);
            Assert.Equal("Correct classification", reversal.ReversalReason);
            Assert.Equal("RX-2026-000001", reversal.JournalNo);

            var originalLines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.CompanyId == seed.CompanyId && line.JournalEntryId == original.Id)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            var reversalLines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.CompanyId == seed.CompanyId && line.JournalEntryId == reversal.Id)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);

            Assert.Equal(originalLines.Length, reversalLines.Length);
            for (var index = 0; index < originalLines.Length; index++)
            {
                Assert.Equal(originalLines[index].LineNo, reversalLines[index].LineNo);
                Assert.Equal(originalLines[index].AccountId, reversalLines[index].AccountId);
                Assert.Equal(originalLines[index].PartyId, reversalLines[index].PartyId);
                Assert.Equal(originalLines[index].Credit, reversalLines[index].Debit);
                Assert.Equal(originalLines[index].Debit, reversalLines[index].Credit);
                Assert.Equal(originalLines[index].Description, reversalLines[index].Description);
                Assert.Equal(originalLines[index].ReferenceNo, reversalLines[index].ReferenceNo);
                Assert.Null(reversalLines[index].SourceVoucherLineId);
            }

            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.ReversalOfJournalEntryId == original.Id,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityId == reversal.Id &&
                        item.EventType == "JOURNAL_REVERSED" &&
                        item.Reason == "Correct classification",
                    cancellationToken));

            var command = await verification.CommandExecutions
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == reversalCommandId,
                    cancellationToken);
            Assert.Equal(FinancialCommandTypes.ReverseJournal, command.CommandType);
            Assert.Equal(FinancialCommandStates.Succeeded, command.Status);
            Assert.Contains("RX-2026-000001", command.ResultPayloadJson, StringComparison.Ordinal);

            var reversalSequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 5,
                    cancellationToken);
            Assert.Equal("RX-2026-", reversalSequence.Prefix);
            Assert.Equal(2, reversalSequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PersistenceBoundaryRejectsReversalIntoLockedPeriodWithoutPartialState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalReversalLocked_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);
            var draft = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            await service.PostAsync(
                actor,
                draft.Id,
                Guid.Parse("e1db6a77-5884-4547-a6ff-b58e33f322aa"),
                draft.RowVersion,
                cancellationToken);

            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods.SingleAsync(
                    item => item.Id == seed.PeriodId,
                    cancellationToken);
                period.Status = 2;
                period.LockedAtUtc = actor.OccurredAtUtc.AddMinutes(3);
                period.LockedByUserId = seed.UserId;
                period.LockReason = "Close";
                await context.SaveChangesAsync(cancellationToken);
            }

            var commandId = Guid.Parse("133c6c79-bda1-4126-8a3f-9edab543106b");
            var storeResult = await new EfJournalStore(connectionString).ReversePostedAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                actor.CorrelationId,
                actor.OccurredAtUtc.AddMinutes(4),
                new DateOnly(2026, 12, 6),
                seed.FiscalYearId,
                seed.PeriodId,
                "Locked period attempt",
                cancellationToken);

            Assert.Equal(JournalReverseStoreStatus.PeriodLocked, storeResult.Status);
            Assert.Contains(
                storeResult.Issues,
                issue => issue.Code == JournalIssueCodes.PeriodLocked);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                0,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.ReversalOfJournalEntryId == draft.Id,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.DocumentSequences.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == 5,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EventType == "JOURNAL_REVERSED",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PostedLedgerProjectionBalancesAndExcludesDraftJournals()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowJournalProjection_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var service = CreateService(connectionString);
            var actor = Actor(seed.CompanyId, seed.UserId);

            var draftOnly = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));
            var toPost = Required(await service.CreateDraftAsync(
                actor,
                DraftCommand(seed),
                cancellationToken));

            var posted = Required(await service.PostAsync(
                actor,
                toPost.Id,
                Guid.Parse("2a14daab-5d2d-44aa-a5d1-c86010b1bbd0"),
                toPost.RowVersion,
                cancellationToken));

            Assert.Equal(JournalStatus.Draft, draftOnly.Status);
            Assert.Equal(JournalStatus.Posted, posted.Status);

            await using var verification = CreateContext(connectionString);

            var allJournalLineCount = await verification.JournalEntryLines
                .AsNoTracking()
                .CountAsync(
                    line => line.CompanyId == seed.CompanyId,
                    cancellationToken);

            var postedLines = await (
                from line in verification.JournalEntryLines.AsNoTracking()
                join journal in verification.JournalEntries.AsNoTracking()
                    on line.JournalEntryId equals journal.Id
                where
                    line.CompanyId == seed.CompanyId &&
                    journal.CompanyId == seed.CompanyId &&
                    journal.Status == (byte)JournalStatus.Posted
                select new
                {
                    line.JournalEntryId,
                    line.Debit,
                    line.Credit
                })
                .ToArrayAsync(cancellationToken);

            Assert.Equal(4, allJournalLineCount);
            Assert.Equal(2, postedLines.Length);
            Assert.DoesNotContain(
                postedLines,
                line => line.JournalEntryId == draftOnly.Id);
            Assert.All(
                postedLines,
                line => Assert.Equal(posted.JournalEntryId, line.JournalEntryId));

            var totalDebit = postedLines.Sum(line => line.Debit);
            var totalCredit = postedLines.Sum(line => line.Credit);

            Assert.Equal(100.000m, totalDebit);
            Assert.Equal(100.000m, totalCredit);
            Assert.Equal(0.000m, totalDebit - totalCredit);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<JournalResult<JournalPostOutcomeSnapshot>> PostAfterGateAsync(
        string connectionString,
        JournalActor actor,
        JournalSnapshot draft,
        Guid commandId,
        Task startGate,
        CancellationToken cancellationToken)
    {
        await startGate.WaitAsync(cancellationToken);
        return await CreateService(connectionString).PostAsync(
            actor,
            draft.Id,
            commandId,
            draft.RowVersion,
            cancellationToken);
    }

    private static Guid DeterministicCommandId(int index)
    {
        var bytes = Guid.Parse("7fe508e1-720e-4b74-a924-000000000000").ToByteArray();
        BitConverter.GetBytes(index + 1).CopyTo(bytes, 12);
        return new Guid(bytes);
    }

    private static JournalService CreateService(
        string connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new JournalService(
            new EfJournalStore(connectionString, faultInjector),
            new EfAccountStore(connectionString),
            new EfPartyStore(connectionString),
            new FiscalPeriodService(new EfFiscalPeriodStore(connectionString)),
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore));
    }

    private static Guid FaultCommandId(FinancialTransactionCheckpoint checkpoint)
    {
        var bytes = Guid.Parse("f1117d10-7ced-4c41-bd68-000000000000").ToByteArray();
        BitConverter.GetBytes((int)checkpoint + 1).CopyTo(bytes, 12);
        return new Guid(bytes);
    }

    private static JournalActor Actor(long companyId, long userId) =>
        new(
            companyId,
            userId,
            new HashSet<string>(
                [
                    PermissionKeys.JournalView,
                    PermissionKeys.JournalCreate,
                    PermissionKeys.JournalEditDraft,
                    PermissionKeys.JournalPost
                ],
                StringComparer.Ordinal),
            Guid.Parse("30bdb2a1-0145-4655-977b-322592ee28f5"),
            new DateTime(2026, 12, 6, 17, 0, 0, DateTimeKind.Utc));

    private static CreateJournalDraftCommand DraftCommand(SeedState seed) =>
        new(
            JournalType.General,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            "ADJ-1206",
            "Integration journal",
            [
                new JournalLineCommand(
                    1,
                    seed.DebitAccountId,
                    null,
                    100.000m,
                    0m,
                    "Expense accrual",
                    null),
                new JournalLineCommand(
                    2,
                    seed.CreditAccountId,
                    null,
                    0m,
                    100.000m,
                    "Accrued liability",
                    null)
            ]);

    private static JournalSnapshot Required(JournalResult<JournalSnapshot> result)
    {
        Assert.Equal(JournalOperationStatus.Success, result.Status);
        return result.Value
               ?? throw new InvalidOperationException("Journal result did not contain a Journal.");
    }

    private static JournalPostOutcomeSnapshot Required(
        JournalResult<JournalPostOutcomeSnapshot> result)
    {
        Assert.Equal(JournalOperationStatus.Success, result.Status);
        return result.Value
               ?? throw new InvalidOperationException("Journal result did not contain a posting outcome.");
    }

    private static JournalReversalOutcomeSnapshot Required(
        JournalResult<JournalReversalOutcomeSnapshot> result)
    {
        Assert.Equal(JournalOperationStatus.Success, result.Status);
        return result.Value
               ?? throw new InvalidOperationException("Journal result did not contain a reversal outcome.");
    }

    private static async Task<SeedState> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "JRNLTEST",
            NameEn = "Journal Test Company",
            NameAr = "شركة اختبار القيود",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(cancellationToken);

        var user = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = "journal-user",
            DisplayName = "Journal User",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);

        var fiscalYear = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0,
            IsCurrent = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.FiscalYears.Add(fiscalYear);
        await context.SaveChangesAsync(cancellationToken);

        var period = new AccountingPeriod
        {
            CompanyId = company.Id,
            FiscalYearId = fiscalYear.Id,
            PeriodNo = 12,
            Name = "December 2026",
            StartDate = new DateOnly(2026, 12, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = 0
        };
        context.AccountingPeriods.Add(period);

        var debitAccount = new Account
        {
            CompanyId = company.Id,
            Code = "5100",
            NameEn = "Accrual Expense",
            NameAr = "مصروف مستحق",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var creditAccount = new Account
        {
            CompanyId = company.Id,
            Code = "2200",
            NameEn = "Accrued Liability",
            NameAr = "التزامات مستحقة",
            AccountClass = (byte)AccountClass.Liability,
            NormalBalance = "C",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Accounts.AddRange(debitAccount, creditAccount);
        await context.SaveChangesAsync(cancellationToken);

        return new SeedState(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            debitAccount.Id,
            creditAccount.Id);
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }

    private sealed class ThrowOnceFinancialTransactionFaultInjector(
        FinancialTransactionCheckpoint targetCheckpoint) : IFinancialTransactionFaultInjector
    {
        private int _triggered;

        public ValueTask CheckpointAsync(
            FinancialTransactionCheckpoint checkpoint,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (checkpoint == targetCheckpoint &&
                Interlocked.Exchange(ref _triggered, 1) == 0)
            {
                throw new InvalidOperationException(
                    $"Injected journal transaction fault at {checkpoint}.");
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed record SeedState(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long DebitAccountId,
        long CreditAccountId);
}
