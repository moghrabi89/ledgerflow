using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Vouchers;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class VoucherDraftStoreTests
{
    [Fact]
    public async Task ReceiptDraftLifecyclePersistsLinesRowversionAndAuditWithoutSchemaChange()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptDraft_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            await using (var setup = CreateContext(connectionString))
            {
                await setup.Database.MigrateAsync(cancellationToken);
            }

            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var createdAt = OccurredAt();

            var created = Required(await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.Parse("11111111-1111-4111-8111-111111111111"),
                createdAt,
                Mutation(seed, 500.000m),
                cancellationToken));

            Assert.Equal(VoucherType.Receipt, created.VoucherType);
            Assert.Equal(VoucherStatus.Draft, created.Status);
            Assert.Null(created.VoucherNo);
            Assert.Null(created.JournalEntryId);
            Assert.Equal(500.000m, created.Amount);
            Assert.Single(created.Lines);
            Assert.Equal(seed.ArAccountId, created.Lines[0].AccountId);
            Assert.Equal(seed.CustomerPartyId, created.Lines[0].PartyId);

            var updated = Required(await store.ReplaceDraftAsync(
                seed.CompanyId,
                created.Id,
                seed.UserId,
                Guid.Parse("22222222-2222-4222-8222-222222222222"),
                createdAt.AddMinutes(1),
                Mutation(seed, 700.000m),
                created.RowVersion,
                cancellationToken));

            Assert.Equal(700.000m, updated.Amount);
            Assert.False(created.RowVersion.SequenceEqual(updated.RowVersion));

            var stale = await store.ReplaceDraftAsync(
                seed.CompanyId,
                created.Id,
                seed.UserId,
                Guid.Parse("33333333-3333-4333-8333-333333333333"),
                createdAt.AddMinutes(2),
                Mutation(seed, 800.000m),
                created.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.ConcurrencyConflict, stale.Status);

            var discarded = await store.DiscardDraftAsync(
                seed.CompanyId,
                created.Id,
                seed.UserId,
                Guid.Parse("44444444-4444-4444-8444-444444444444"),
                createdAt.AddMinutes(3),
                updated.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherStoreWriteStatus.Success, discarded.Status);

            await using var final = CreateContext(connectionString);
            Assert.Equal(0, await final.Vouchers.CountAsync(cancellationToken));
            Assert.Equal(0, await final.VoucherLines.CountAsync(cancellationToken));
            Assert.Equal(
                3,
                await final.AuditEvents.CountAsync(
                    item => item.EntityType == "Voucher",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptPostingCreatesOneCanonicalJournalAndBalancedCustomerArEffect()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptPost_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var draft = Required(await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                OccurredAt(),
                MultiLineMutation(seed),
                cancellationToken));
            var commandId = Guid.Parse("5ab91d64-2afe-49bd-8dc7-d07ce2658a01");

            var posted = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                Guid.Parse("4c55963c-778a-4e89-8526-c71373f66321"),
                OccurredAt().AddMinutes(5),
                draft.RowVersion,
                cancellationToken));

            Assert.Equal("RV-2026-000001", posted.VoucherNo);
            Assert.Equal(posted.VoucherNo, posted.JournalNo);
            Assert.Equal(VoucherStatus.Posted, posted.Status);
            Assert.Equal(500.000m, posted.Amount);

            await using var verification = CreateContext(connectionString);
            var voucher = await verification.Vouchers
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.Id == draft.Id,
                    cancellationToken);
            Assert.Equal((byte)VoucherStatus.Posted, voucher.Status);
            Assert.Equal(posted.VoucherNo, voucher.VoucherNo);
            Assert.Equal(posted.JournalEntryId, voucher.JournalEntryId);

            var journal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.CompanyId == seed.CompanyId && item.Id == posted.JournalEntryId,
                    cancellationToken);
            Assert.Equal((byte)JournalType.Receipt, journal.JournalType);
            Assert.Equal((byte)JournalStatus.Posted, journal.Status);
            Assert.Equal(posted.VoucherNo, journal.JournalNo);
            Assert.Equal(500.000m, journal.TotalDebit);
            Assert.Equal(500.000m, journal.TotalCredit);

            var lines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line =>
                    line.CompanyId == seed.CompanyId &&
                    line.JournalEntryId == journal.Id)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(3, lines.Length);

            var cashLine = Assert.Single(lines, line => line.AccountId == seed.CashAccountId);
            Assert.Equal(500.000m, cashLine.Debit);
            Assert.Equal(0m, cashLine.Credit);
            Assert.Null(cashLine.SourceVoucherLineId);

            var arLine = Assert.Single(lines, line => line.AccountId == seed.ArAccountId);
            Assert.Equal(0m, arLine.Debit);
            Assert.Equal(300.000m, arLine.Credit);
            Assert.Equal(seed.CustomerPartyId, arLine.PartyId);
            Assert.NotNull(arLine.SourceVoucherLineId);

            var incomeLine = Assert.Single(lines, line => line.AccountId == seed.OtherIncomeAccountId);
            Assert.Equal(0m, incomeLine.Debit);
            Assert.Equal(200.000m, incomeLine.Credit);
            Assert.Null(incomeLine.PartyId);
            Assert.NotNull(incomeLine.SourceVoucherLineId);

            Assert.Equal(0.000m, lines.Sum(line => line.Debit - line.Credit));
            Assert.Equal(
                -300.000m,
                lines.Where(line =>
                        line.AccountId == seed.ArAccountId &&
                        line.PartyId == seed.CustomerPartyId)
                    .Sum(line => line.Debit - line.Credit));

            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == (byte)FinancialDocumentType.ReceiptVoucher,
                    cancellationToken);
            Assert.Equal("RV-2026-", sequence.Prefix);
            Assert.Equal(2, sequence.NextValue);

            var command = await verification.CommandExecutions
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandId == commandId,
                    cancellationToken);
            Assert.Equal(FinancialCommandTypes.PostReceiptVoucher, command.CommandType);
            Assert.Equal(FinancialCommandTargetTypes.Voucher, command.TargetEntityType);
            Assert.Equal(FinancialCommandStates.Succeeded, command.Status);
            Assert.Contains("RV-2026-000001", command.ResultPayloadJson, StringComparison.Ordinal);

            var audit = await verification.AuditEvents
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.EntityId == draft.Id &&
                        item.EventType == "RECEIPT_POSTED",
                    cancellationToken);
            Assert.Equal("RV-2026-000001", audit.DocumentNo);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptPostingCommandIsIdempotentAndRejectsDifferentMaterial()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptIdempotency_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var draft = await CreateDraftAsync(store, seed, 500.000m, cancellationToken);
            var commandId = Guid.Parse("15487210-037e-4737-a41b-c23d621559c1");

            var first = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(5),
                draft.RowVersion,
                cancellationToken));
            var retry = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(6),
                draft.RowVersion,
                cancellationToken));

            Assert.Equal(first.VoucherId, retry.VoucherId);
            Assert.Equal(first.VoucherNo, retry.VoucherNo);
            Assert.Equal(first.Status, retry.Status);
            Assert.Equal(first.Amount, retry.Amount);
            Assert.Equal(first.JournalEntryId, retry.JournalEntryId);
            Assert.Equal(first.JournalNo, retry.JournalNo);
            Assert.Equal(first.PostingDate, retry.PostingDate);
            Assert.Equal(first.RowVersion, retry.RowVersion);

            var mismatch = await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(7),
                first.RowVersion,
                cancellationToken);
            Assert.Equal(VoucherPostStoreStatus.CommandConflict, mismatch.Status);
            Assert.Contains(
                mismatch.Issues,
                issue => issue.Code == VoucherIssueCodes.CommandIdReuseMismatch);

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(
                    item => item.CompanyId == seed.CompanyId,
                    cancellationToken));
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
                        item.EventType == "RECEIPT_POSTED",
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ConcurrentReceiptPostsAllocateUniqueContiguousRvNumbers()
    {
        const int concurrentPostCount = 8;
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptSequence_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var setupStore = new EfVoucherDraftStore(connectionString);
            var drafts = new VoucherSnapshot[concurrentPostCount];
            for (var index = 0; index < concurrentPostCount; index++)
            {
                drafts[index] = await CreateDraftAsync(
                    setupStore,
                    seed,
                    100.000m + index,
                    cancellationToken);
            }

            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = drafts
                .Select((draft, index) => PostAfterGateAsync(
                    connectionString,
                    seed,
                    draft,
                    DeterministicCommandId(index),
                    gate.Task,
                    cancellationToken))
                .ToArray();

            gate.SetResult(true);
            var posted = (await Task.WhenAll(tasks)).Select(Required).ToArray();

            var actualNumbers = posted
                .Select(item => item.VoucherNo)
                .Order(StringComparer.Ordinal)
                .ToArray();
            var expectedNumbers = Enumerable
                .Range(1, concurrentPostCount)
                .Select(value => $"RV-2026-{value:D6}")
                .ToArray();

            Assert.Equal(expectedNumbers, actualNumbers);
            Assert.All(posted, item => Assert.Equal(item.VoucherNo, item.JournalNo));

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                concurrentPostCount,
                await verification.Vouchers.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.Status == (byte)VoucherStatus.Posted,
                    cancellationToken));
            Assert.Equal(
                concurrentPostCount,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.JournalType == (byte)JournalType.Receipt &&
                        item.Status == (byte)JournalStatus.Posted,
                    cancellationToken));
            Assert.Equal(
                concurrentPostCount,
                await verification.CommandExecutions.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.CommandType == FinancialCommandTypes.PostReceiptVoucher,
                    cancellationToken));

            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == (byte)FinancialDocumentType.ReceiptVoucher,
                    cancellationToken);
            Assert.Equal(concurrentPostCount + 1, sequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ConcurrentSameReceiptCommandCommitsOneFinancialEffect()
    {
        const int concurrentRetryCount = 8;
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptCommandStress_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var setupStore = new EfVoucherDraftStore(connectionString);
            var draft = await CreateDraftAsync(
                setupStore,
                seed,
                500.000m,
                cancellationToken);
            var commandId = Guid.Parse("e2fe70d2-f606-4e8d-8585-91d04091aee0");
            var gate = new TaskCompletionSource<bool>(
                TaskCreationOptions.RunContinuationsAsynchronously);
            var tasks = Enumerable
                .Range(0, concurrentRetryCount)
                .Select(_ => PostAfterGateAsync(
                    connectionString,
                    seed,
                    draft,
                    commandId,
                    gate.Task,
                    cancellationToken))
                .ToArray();

            gate.SetResult(true);
            var posted = (await Task.WhenAll(tasks)).Select(Required).ToArray();
            var authoritative = posted[0];

            Assert.All(posted, item =>
            {
                Assert.Equal(authoritative.VoucherId, item.VoucherId);
                Assert.Equal(authoritative.VoucherNo, item.VoucherNo);
                Assert.Equal(authoritative.JournalEntryId, item.JournalEntryId);
                Assert.Equal(authoritative.JournalNo, item.JournalNo);
                Assert.Equal(authoritative.RowVersion, item.RowVersion);
            });

            await using var verification = CreateContext(connectionString);
            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.JournalType == (byte)JournalType.Receipt,
                    cancellationToken));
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
                        item.EventType == "RECEIPT_POSTED",
                    cancellationToken));

            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == (byte)FinancialDocumentType.ReceiptVoucher,
                    cancellationToken);
            Assert.Equal(2, sequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptPostingRevalidatesLockedPeriodWithoutPartialState()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptLocked_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var draft = await CreateDraftAsync(store, seed, 500.000m, cancellationToken);

            await using (var context = CreateContext(connectionString))
            {
                var period = await context.AccountingPeriods.SingleAsync(
                    item => item.Id == seed.PeriodId,
                    cancellationToken);
                period.Status = 2;
                period.LockedByUserId = seed.UserId;
                period.LockedAtUtc = OccurredAt().AddMinutes(1);
                period.LockReason = "Receipt lock test";
                await context.SaveChangesAsync(cancellationToken);
            }

            var result = await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                Guid.Parse("81b87db0-c333-4ef0-a7a5-03a3df1a22d4"),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(2),
                draft.RowVersion,
                cancellationToken);

            Assert.Equal(VoucherPostStoreStatus.PeriodLocked, result.Status);
            Assert.Contains(result.Issues, issue => issue.Code == VoucherIssueCodes.PeriodLocked);

            await using var verification = CreateContext(connectionString);
            var voucher = await verification.Vouchers
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)VoucherStatus.Draft, voucher.Status);
            Assert.Null(voucher.VoucherNo);
            Assert.Null(voucher.JournalEntryId);
            Assert.Equal(0, await verification.JournalEntries.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.DocumentSequences.CountAsync(cancellationToken));
            Assert.Equal(0, await verification.CommandExecutions.CountAsync(cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptPreCommitFaultsRollbackAndPostCommitResponseLossRecovers()
    {
        var preCommitCheckpoints = new[]
        {
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            FinancialTransactionCheckpoint.BeforeCommit
        };
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();

        foreach (var checkpoint in preCommitCheckpoints)
        {
            var databaseName = $"LedgerFlowReceiptFault_{(int)checkpoint}_{Guid.NewGuid():N}";
            var connectionString = WithDatabase(masterConnectionString, databaseName);

            try
            {
                var seed = await SeedAsync(connectionString, cancellationToken);
                var setupStore = new EfVoucherDraftStore(connectionString);
                var draft = await CreateDraftAsync(
                    setupStore,
                    seed,
                    500.000m,
                    cancellationToken);
                var commandId = FaultCommandId(checkpoint);
                var faultStore = new EfVoucherDraftStore(
                    connectionString,
                    new ThrowOnceFinancialTransactionFaultInjector(checkpoint));

                var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                    () => faultStore.PostReceiptAsync(
                        seed.CompanyId,
                        draft.Id,
                        seed.UserId,
                        commandId,
                        Guid.NewGuid(),
                        OccurredAt().AddMinutes(5),
                        draft.RowVersion,
                        cancellationToken));
                Assert.Contains(checkpoint.ToString(), exception.Message, StringComparison.Ordinal);

                await using var verification = CreateContext(connectionString);
                var voucher = await verification.Vouchers
                    .AsNoTracking()
                    .SingleAsync(item => item.Id == draft.Id, cancellationToken);
                Assert.Equal((byte)VoucherStatus.Draft, voucher.Status);
                Assert.Null(voucher.VoucherNo);
                Assert.Null(voucher.JournalEntryId);
                Assert.Equal(
                    0,
                    await verification.JournalEntries.CountAsync(cancellationToken));
                Assert.Equal(
                    0,
                    await verification.DocumentSequences.CountAsync(
                        item =>
                            item.DocumentType == (byte)FinancialDocumentType.ReceiptVoucher,
                        cancellationToken));
                Assert.Equal(
                    0,
                    await verification.CommandExecutions.CountAsync(
                        item => item.CommandId == commandId,
                        cancellationToken));
                Assert.Equal(
                    0,
                    await verification.AuditEvents.CountAsync(
                        item => item.EventType == "RECEIPT_POSTED",
                        cancellationToken));
            }
            finally
            {
                DropDatabase(masterConnectionString, databaseName);
            }
        }

        var recoveryDatabaseName = $"LedgerFlowReceiptResponseLoss_{Guid.NewGuid():N}";
        var recoveryConnectionString = WithDatabase(masterConnectionString, recoveryDatabaseName);
        try
        {
            var seed = await SeedAsync(recoveryConnectionString, cancellationToken);
            var setupStore = new EfVoucherDraftStore(recoveryConnectionString);
            var draft = await CreateDraftAsync(
                setupStore,
                seed,
                500.000m,
                cancellationToken);
            var commandId = Guid.Parse("59b40a95-d1d0-40a6-8b4f-297678ec0dd7");
            var faultStore = new EfVoucherDraftStore(
                recoveryConnectionString,
                new ThrowOnceFinancialTransactionFaultInjector(
                    FinancialTransactionCheckpoint.AfterCommitBeforeResponse));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => faultStore.PostReceiptAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    commandId,
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(5),
                    draft.RowVersion,
                    cancellationToken));
            Assert.Contains(
                FinancialTransactionCheckpoint.AfterCommitBeforeResponse.ToString(),
                exception.Message,
                StringComparison.Ordinal);

            var recovered = Required(await new EfVoucherDraftStore(recoveryConnectionString)
                .PostReceiptAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    commandId,
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(6),
                    draft.RowVersion,
                    cancellationToken));

            Assert.Equal("RV-2026-000001", recovered.VoucherNo);
            Assert.Equal(recovered.VoucherNo, recovered.JournalNo);

            await using var verification = CreateContext(recoveryConnectionString);
            Assert.Equal(1, await verification.JournalEntries.CountAsync(cancellationToken));
            Assert.Equal(
                1,
                await verification.CommandExecutions.CountAsync(
                    item => item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item => item.EventType == "RECEIPT_POSTED",
                    cancellationToken));
            var sequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.DocumentType == (byte)FinancialDocumentType.ReceiptVoucher,
                    cancellationToken);
            Assert.Equal(2, sequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, recoveryDatabaseName);
        }
    }

    [Fact]
    public async Task ReceiptReversalUsesCommonEngineAndPreservesLedgerReconciliation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptReverse_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var draft = Required(await store.CreateDraftAsync(
                seed.CompanyId,
                seed.UserId,
                Guid.NewGuid(),
                OccurredAt(),
                MultiLineMutation(seed),
                cancellationToken));
            var posted = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(5),
                draft.RowVersion,
                cancellationToken));

            byte[] originalRowVersion;
            JournalEntryLine[] originalLines;
            await using (var before = CreateContext(connectionString))
            {
                var original = await before.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(
                        item => item.Id == posted.JournalEntryId,
                        cancellationToken);
                originalRowVersion = original.RowVersion.ToArray();
                originalLines = await before.JournalEntryLines
                    .AsNoTracking()
                    .Where(line => line.JournalEntryId == posted.JournalEntryId)
                    .OrderBy(line => line.LineNo)
                    .ToArrayAsync(cancellationToken);

                var customerReceiptEffect = originalLines
                    .Where(line =>
                        line.AccountId == seed.ArAccountId &&
                        line.PartyId == seed.CustomerPartyId)
                    .Sum(line => line.Debit - line.Credit);
                Assert.Equal(-300.000m, customerReceiptEffect);

                var arGl = await PostedAccountBalanceAsync(
                    before,
                    seed.CompanyId,
                    seed.ArAccountId,
                    cancellationToken);
                var arParty = await PostedAccountPartyBalanceAsync(
                    before,
                    seed.CompanyId,
                    seed.ArAccountId,
                    seed.CustomerPartyId,
                    cancellationToken);
                Assert.Equal(0.000m, arGl - arParty);
                Assert.Equal(
                    0.000m,
                    await PostedTrialBalanceDifferenceAsync(
                        before,
                        seed.CompanyId,
                        cancellationToken));
            }

            var directJournalReverse = await new EfJournalStore(connectionString)
                .ReversePostedAsync(
                    seed.CompanyId,
                    posted.JournalEntryId,
                    seed.UserId,
                    Guid.Parse("222045df-1af8-44c6-a499-2ada3ea579fb"),
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(6),
                    new DateOnly(2026, 12, 7),
                    seed.FiscalYearId,
                    seed.PeriodId,
                    "Must use Voucher workflow",
                    cancellationToken);
            Assert.Equal(
                JournalReverseStoreStatus.LifecycleConflict,
                directJournalReverse.Status);
            Assert.Contains(
                directJournalReverse.Issues,
                issue => issue.Code == JournalIssueCodes.VoucherLinkedJournalRequiresVoucherReversal);

            var reversed = Required(await store.ReverseReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                Guid.Parse("e97940ab-6c6b-4c39-82d9-c100716d8b94"),
                Guid.Parse("5f88e608-0933-4baa-8ad2-16e38f5086b1"),
                OccurredAt().AddMinutes(7),
                posted.RowVersion,
                new DateOnly(2026, 12, 7),
                seed.FiscalYearId,
                seed.PeriodId,
                "Customer receipt correction",
                cancellationToken));

            Assert.Equal(VoucherStatus.Reversed, reversed.Status);
            Assert.Equal(posted.VoucherNo, reversed.VoucherNo);
            Assert.Equal(posted.JournalEntryId, reversed.OriginalJournalEntryId);
            Assert.StartsWith("RX-2026-", reversed.ReversalJournalNo, StringComparison.Ordinal);
            Assert.Equal(posted.Amount, reversed.TotalDebit);
            Assert.Equal(posted.Amount, reversed.TotalCredit);

            await using var verification = CreateContext(connectionString);
            var voucher = await verification.Vouchers
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)VoucherStatus.Reversed, voucher.Status);
            Assert.Equal(posted.VoucherNo, voucher.VoucherNo);
            Assert.Equal(posted.JournalEntryId, voucher.JournalEntryId);
            Assert.Equal(posted.Amount, voucher.Amount);

            var originalAfter = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.Id == posted.JournalEntryId,
                    cancellationToken);
            Assert.Equal((byte)JournalType.Receipt, originalAfter.JournalType);
            Assert.Equal((byte)JournalStatus.Posted, originalAfter.Status);
            Assert.Equal(posted.VoucherNo, originalAfter.JournalNo);
            Assert.True(originalRowVersion.SequenceEqual(originalAfter.RowVersion));

            var originalLinesAfter = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.JournalEntryId == posted.JournalEntryId)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(originalLines.Length, originalLinesAfter.Length);
            for (var index = 0; index < originalLines.Length; index++)
            {
                Assert.Equal(originalLines[index].AccountId, originalLinesAfter[index].AccountId);
                Assert.Equal(originalLines[index].PartyId, originalLinesAfter[index].PartyId);
                Assert.Equal(originalLines[index].Debit, originalLinesAfter[index].Debit);
                Assert.Equal(originalLines[index].Credit, originalLinesAfter[index].Credit);
                Assert.Equal(
                    originalLines[index].SourceVoucherLineId,
                    originalLinesAfter[index].SourceVoucherLineId);
            }

            var reversal = await verification.JournalEntries
                .AsNoTracking()
                .SingleAsync(
                    item => item.Id == reversed.ReversalJournalEntryId,
                    cancellationToken);
            Assert.Equal((byte)JournalType.Reversal, reversal.JournalType);
            Assert.Equal((byte)JournalStatus.Posted, reversal.Status);
            Assert.Equal(posted.JournalEntryId, reversal.ReversalOfJournalEntryId);
            Assert.Equal("Customer receipt correction", reversal.ReversalReason);
            Assert.Equal(reversed.ReversalJournalNo, reversal.JournalNo);

            var reversalLines = await verification.JournalEntryLines
                .AsNoTracking()
                .Where(line => line.JournalEntryId == reversal.Id)
                .OrderBy(line => line.LineNo)
                .ToArrayAsync(cancellationToken);
            Assert.Equal(originalLines.Length, reversalLines.Length);
            for (var index = 0; index < originalLines.Length; index++)
            {
                Assert.Equal(originalLines[index].AccountId, reversalLines[index].AccountId);
                Assert.Equal(originalLines[index].PartyId, reversalLines[index].PartyId);
                Assert.Equal(originalLines[index].Credit, reversalLines[index].Debit);
                Assert.Equal(originalLines[index].Debit, reversalLines[index].Credit);
                Assert.Null(reversalLines[index].SourceVoucherLineId);
            }

            var customerStatementLines = await (
                from line in verification.JournalEntryLines.AsNoTracking()
                join journal in verification.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { journal.CompanyId, journal.Id }
                where
                    line.CompanyId == seed.CompanyId &&
                    journal.Status == (byte)JournalStatus.Posted &&
                    line.AccountId == seed.ArAccountId &&
                    line.PartyId == seed.CustomerPartyId
                orderby journal.PostingDate, journal.Id, line.LineNo
                select new
                {
                    journal.JournalNo,
                    line.Debit,
                    line.Credit
                })
                .ToArrayAsync(cancellationToken);
            Assert.Equal(2, customerStatementLines.Length);
            Assert.Equal(-300.000m, customerStatementLines[0].Debit - customerStatementLines[0].Credit);
            Assert.Equal(300.000m, customerStatementLines[1].Debit - customerStatementLines[1].Credit);
            Assert.Equal(
                0.000m,
                customerStatementLines.Sum(line => line.Debit - line.Credit));

            var arGlAfter = await PostedAccountBalanceAsync(
                verification,
                seed.CompanyId,
                seed.ArAccountId,
                cancellationToken);
            var arPartyAfter = await PostedAccountPartyBalanceAsync(
                verification,
                seed.CompanyId,
                seed.ArAccountId,
                seed.CustomerPartyId,
                cancellationToken);
            Assert.Equal(0.000m, arGlAfter - arPartyAfter);
            Assert.Equal(
                0.000m,
                await PostedTrialBalanceDifferenceAsync(
                    verification,
                    seed.CompanyId,
                    cancellationToken));

            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.EntityId == draft.Id &&
                        item.EventType == "RECEIPT_REVERSED",
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item =>
                        item.EntityId == reversal.Id &&
                        item.EventType == "JOURNAL_REVERSED",
                    cancellationToken));

            var reversalSequence = await verification.DocumentSequences
                .AsNoTracking()
                .SingleAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.FiscalYearId == seed.FiscalYearId &&
                        item.DocumentType == (byte)FinancialDocumentType.Reversal,
                    cancellationToken);
            Assert.Equal(2, reversalSequence.NextValue);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptReversalIsIdempotentRejectsMismatchAndHonorsPeriodLock()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowReceiptReverseIdem_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await SeedAsync(connectionString, cancellationToken);
            var store = new EfVoucherDraftStore(connectionString);
            var firstDraft = await CreateDraftAsync(store, seed, 500.000m, cancellationToken);
            var firstPosted = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                firstDraft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(2),
                firstDraft.RowVersion,
                cancellationToken));
            var commandId = Guid.Parse("a1bd6885-a346-48ee-b157-9f746e37cead");

            var first = Required(await store.ReverseReceiptAsync(
                seed.CompanyId,
                firstDraft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(3),
                firstPosted.RowVersion,
                new DateOnly(2026, 12, 7),
                seed.FiscalYearId,
                seed.PeriodId,
                "Correction",
                cancellationToken));
            var retry = Required(await store.ReverseReceiptAsync(
                seed.CompanyId,
                firstDraft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(4),
                firstPosted.RowVersion,
                new DateOnly(2026, 12, 7),
                seed.FiscalYearId,
                seed.PeriodId,
                "Correction",
                cancellationToken));

            Assert.Equal(first.VoucherId, retry.VoucherId);
            Assert.Equal(first.ReversalJournalEntryId, retry.ReversalJournalEntryId);
            Assert.Equal(first.ReversalJournalNo, retry.ReversalJournalNo);
            Assert.Equal(first.RowVersion, retry.RowVersion);

            var mismatch = await store.ReverseReceiptAsync(
                seed.CompanyId,
                firstDraft.Id,
                seed.UserId,
                commandId,
                Guid.NewGuid(),
                OccurredAt().AddMinutes(5),
                firstPosted.RowVersion,
                new DateOnly(2026, 12, 7),
                seed.FiscalYearId,
                seed.PeriodId,
                "Different correction",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.CommandConflict, mismatch.Status);
            Assert.Contains(
                mismatch.Issues,
                issue => issue.Code == VoucherIssueCodes.CommandIdReuseMismatch);

            var secondDraft = await CreateDraftAsync(store, seed, 250.000m, cancellationToken);
            var secondPosted = Required(await store.PostReceiptAsync(
                seed.CompanyId,
                secondDraft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(6),
                secondDraft.RowVersion,
                cancellationToken));

            await using (var locking = CreateContext(connectionString))
            {
                var period = await locking.AccountingPeriods
                    .SingleAsync(item => item.Id == seed.PeriodId, cancellationToken);
                period.Status = 2;
                await locking.SaveChangesAsync(cancellationToken);
            }

            var locked = await store.ReverseReceiptAsync(
                seed.CompanyId,
                secondDraft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(7),
                secondPosted.RowVersion,
                new DateOnly(2026, 12, 8),
                seed.FiscalYearId,
                seed.PeriodId,
                "Locked period correction",
                cancellationToken);
            Assert.Equal(VoucherReverseStoreStatus.PeriodLocked, locked.Status);
            Assert.Contains(
                locked.Issues,
                issue => issue.Code == VoucherIssueCodes.PeriodLocked);

            await using var verification = CreateContext(connectionString);
            var secondVoucher = await verification.Vouchers
                .AsNoTracking()
                .SingleAsync(item => item.Id == secondDraft.Id, cancellationToken);
            Assert.Equal((byte)VoucherStatus.Posted, secondVoucher.Status);
            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(
                    item =>
                        item.CompanyId == seed.CompanyId &&
                        item.ReversalOfJournalEntryId != null,
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReceiptReversalFaultsRollbackLifecycleAndCommittedLossRecovers()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();

        var rollbackDatabaseName = $"LedgerFlowReceiptReverseRollback_{Guid.NewGuid():N}";
        var rollbackConnectionString = WithDatabase(masterConnectionString, rollbackDatabaseName);
        try
        {
            var seed = await SeedAsync(rollbackConnectionString, cancellationToken);
            var setupStore = new EfVoucherDraftStore(rollbackConnectionString);
            var draft = await CreateDraftAsync(setupStore, seed, 500.000m, cancellationToken);
            var posted = Required(await setupStore.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(2),
                draft.RowVersion,
                cancellationToken));
            var reverseCommandId = Guid.Parse("e41534c2-dda8-466c-8ca1-dda8738a0c11");
            var faultStore = new EfVoucherDraftStore(
                rollbackConnectionString,
                new ThrowOnceFinancialTransactionFaultInjector(
                    FinancialTransactionCheckpoint.BeforeCommit));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => faultStore.ReverseReceiptAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    reverseCommandId,
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(3),
                    posted.RowVersion,
                    new DateOnly(2026, 12, 7),
                    seed.FiscalYearId,
                    seed.PeriodId,
                    "Rollback proof",
                    cancellationToken));
            Assert.Contains(
                FinancialTransactionCheckpoint.BeforeCommit.ToString(),
                exception.Message,
                StringComparison.Ordinal);

            await using var verification = CreateContext(rollbackConnectionString);
            var voucher = await verification.Vouchers
                .AsNoTracking()
                .SingleAsync(item => item.Id == draft.Id, cancellationToken);
            Assert.Equal((byte)VoucherStatus.Posted, voucher.Status);
            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(cancellationToken));
            Assert.Equal(
                0,
                await verification.JournalEntries.CountAsync(
                    item => item.ReversalOfJournalEntryId != null,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.CommandExecutions.CountAsync(
                    item => item.CommandId == reverseCommandId,
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.AuditEvents.CountAsync(
                    item => item.EventType == "RECEIPT_REVERSED",
                    cancellationToken));
            Assert.Equal(
                0,
                await verification.DocumentSequences.CountAsync(
                    item => item.DocumentType == (byte)FinancialDocumentType.Reversal,
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, rollbackDatabaseName);
        }

        var recoveryDatabaseName = $"LedgerFlowReceiptReverseRecovery_{Guid.NewGuid():N}";
        var recoveryConnectionString = WithDatabase(masterConnectionString, recoveryDatabaseName);
        try
        {
            var seed = await SeedAsync(recoveryConnectionString, cancellationToken);
            var setupStore = new EfVoucherDraftStore(recoveryConnectionString);
            var draft = await CreateDraftAsync(setupStore, seed, 500.000m, cancellationToken);
            var posted = Required(await setupStore.PostReceiptAsync(
                seed.CompanyId,
                draft.Id,
                seed.UserId,
                Guid.NewGuid(),
                Guid.NewGuid(),
                OccurredAt().AddMinutes(2),
                draft.RowVersion,
                cancellationToken));
            var commandId = Guid.Parse("b71fd3e9-905d-4139-8261-683dc47dd515");
            var faultStore = new EfVoucherDraftStore(
                recoveryConnectionString,
                new ThrowOnceFinancialTransactionFaultInjector(
                    FinancialTransactionCheckpoint.AfterCommitBeforeResponse));

            var exception = await Assert.ThrowsAsync<InvalidOperationException>(
                () => faultStore.ReverseReceiptAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    commandId,
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(3),
                    posted.RowVersion,
                    new DateOnly(2026, 12, 7),
                    seed.FiscalYearId,
                    seed.PeriodId,
                    "Response loss proof",
                    cancellationToken));
            Assert.Contains(
                FinancialTransactionCheckpoint.AfterCommitBeforeResponse.ToString(),
                exception.Message,
                StringComparison.Ordinal);

            var recovered = Required(await new EfVoucherDraftStore(recoveryConnectionString)
                .ReverseReceiptAsync(
                    seed.CompanyId,
                    draft.Id,
                    seed.UserId,
                    commandId,
                    Guid.NewGuid(),
                    OccurredAt().AddMinutes(4),
                    posted.RowVersion,
                    new DateOnly(2026, 12, 7),
                    seed.FiscalYearId,
                    seed.PeriodId,
                    "Response loss proof",
                    cancellationToken));
            Assert.Equal(VoucherStatus.Reversed, recovered.Status);
            Assert.StartsWith("RX-2026-", recovered.ReversalJournalNo, StringComparison.Ordinal);

            await using var verification = CreateContext(recoveryConnectionString);
            Assert.Equal(
                2,
                await verification.JournalEntries.CountAsync(cancellationToken));
            Assert.Equal(
                1,
                await verification.JournalEntries.CountAsync(
                    item => item.ReversalOfJournalEntryId == posted.JournalEntryId,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.CommandExecutions.CountAsync(
                    item => item.CommandId == commandId,
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item => item.EventType == "RECEIPT_REVERSED",
                    cancellationToken));
            Assert.Equal(
                1,
                await verification.AuditEvents.CountAsync(
                    item => item.EventType == "JOURNAL_REVERSED",
                    cancellationToken));
            Assert.Equal(
                0.000m,
                await PostedTrialBalanceDifferenceAsync(
                    verification,
                    seed.CompanyId,
                    cancellationToken));
        }
        finally
        {
            DropDatabase(masterConnectionString, recoveryDatabaseName);
        }
    }

    private static async Task<VoucherSnapshot> CreateDraftAsync(
        EfVoucherDraftStore store,
        Seed seed,
        decimal amount,
        CancellationToken cancellationToken) =>
        Required(await store.CreateDraftAsync(
            seed.CompanyId,
            seed.UserId,
            Guid.NewGuid(),
            OccurredAt(),
            Mutation(seed, amount),
            cancellationToken));

    private static async Task<VoucherPostStoreResult> PostAfterGateAsync(
        string connectionString,
        Seed seed,
        VoucherSnapshot draft,
        Guid commandId,
        Task gate,
        CancellationToken cancellationToken)
    {
        await gate.WaitAsync(cancellationToken);
        return await new EfVoucherDraftStore(connectionString).PostReceiptAsync(
            seed.CompanyId,
            draft.Id,
            seed.UserId,
            commandId,
            Guid.NewGuid(),
            OccurredAt().AddMinutes(5),
            draft.RowVersion,
            cancellationToken);
    }

    private static VoucherDraftMutation Mutation(Seed seed, decimal amount) =>
        new(
            VoucherType.Receipt,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            seed.CashAccountId,
            seed.CustomerPartyId,
            "Al Noor Trading",
            "TRX-TEST",
            PaymentMethod.BankTransfer,
            "Customer receipt",
            amount,
            [
                new VoucherLineMutation(
                    1,
                    seed.ArAccountId,
                    seed.CustomerPartyId,
                    amount,
                    "Settlement",
                    null)
            ]);

    private static VoucherDraftMutation MultiLineMutation(Seed seed) =>
        new(
            VoucherType.Receipt,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            seed.CashAccountId,
            seed.CustomerPartyId,
            "Al Noor Trading",
            "TRX-MULTI",
            PaymentMethod.BankTransfer,
            "Customer receipt with multiple allocations",
            500.000m,
            [
                new VoucherLineMutation(
                    1,
                    seed.ArAccountId,
                    seed.CustomerPartyId,
                    300.000m,
                    "Customer settlement",
                    null),
                new VoucherLineMutation(
                    2,
                    seed.OtherIncomeAccountId,
                    null,
                    200.000m,
                    "Other income allocation",
                    null)
            ]);

    private static async Task<Seed> SeedAsync(
        string connectionString,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(cancellationToken);

        var company = new Company
        {
            Code = "RECEIPT",
            NameEn = "Receipt Test Company",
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
            Username = "receipt-tester",
            DisplayName = "Receipt Tester",
            PasswordHash = "test-hash",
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

        var cash = new Account
        {
            CompanyId = company.Id,
            Code = "1100",
            NameEn = "Cash",
            AccountClass = (byte)AccountClass.Asset,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsCashAccount = true,
            IsBankAccount = false,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var ar = new Account
        {
            CompanyId = company.Id,
            Code = "1200",
            NameEn = "Accounts Receivable",
            AccountClass = (byte)AccountClass.Asset,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = true,
            PartyRoleRequirement = (byte)PartyRoleRequirement.CustomerOrBoth,
            IsCashAccount = false,
            IsBankAccount = false,
            IsControlAccount = true,
            ControlAccountType = (byte)ControlAccountType.AccountsReceivable,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        var otherIncome = new Account
        {
            CompanyId = company.Id,
            Code = "4200",
            NameEn = "Other Income",
            AccountClass = (byte)AccountClass.Revenue,
            NormalBalance = "C",
            IsPostingAccount = true,
            IsActive = true,
            RequiresParty = false,
            PartyRoleRequirement = (byte)PartyRoleRequirement.None,
            IsCashAccount = false,
            IsBankAccount = false,
            IsControlAccount = false,
            ControlAccountType = (byte)ControlAccountType.None,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Accounts.AddRange(cash, ar, otherIncome);
        await context.SaveChangesAsync(cancellationToken);

        var customer = new Party
        {
            CompanyId = company.Id,
            PartyCode = "C0001",
            PartyType = 1,
            NameEn = "Al Noor Trading",
            DefaultReceivableAccountId = ar.Id,
            IsActive = true,
            CreatedByUserId = user.Id,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Parties.Add(customer);
        await context.SaveChangesAsync(cancellationToken);

        return new Seed(
            company.Id,
            user.Id,
            fiscalYear.Id,
            period.Id,
            cash.Id,
            ar.Id,
            otherIncome.Id,
            customer.Id);
    }

    private static async Task<decimal> PostedAccountBalanceAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountId,
        CancellationToken cancellationToken) =>
        await (
            from line in context.JournalEntryLines.AsNoTracking()
            join journal in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { journal.CompanyId, journal.Id }
            where
                line.CompanyId == companyId &&
                journal.Status == (byte)JournalStatus.Posted &&
                line.AccountId == accountId
            select line.Debit - line.Credit)
            .SumAsync(cancellationToken);

    private static async Task<decimal> PostedAccountPartyBalanceAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountId,
        long partyId,
        CancellationToken cancellationToken) =>
        await (
            from line in context.JournalEntryLines.AsNoTracking()
            join journal in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { journal.CompanyId, journal.Id }
            where
                line.CompanyId == companyId &&
                journal.Status == (byte)JournalStatus.Posted &&
                line.AccountId == accountId &&
                line.PartyId == partyId
            select line.Debit - line.Credit)
            .SumAsync(cancellationToken);

    private static async Task<decimal> PostedTrialBalanceDifferenceAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken) =>
        await (
            from line in context.JournalEntryLines.AsNoTracking()
            join journal in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { journal.CompanyId, journal.Id }
            where
                line.CompanyId == companyId &&
                journal.Status == (byte)JournalStatus.Posted
            select line.Debit - line.Credit)
            .SumAsync(cancellationToken);

    private static VoucherSnapshot Required(VoucherStoreWriteResult result)
    {
        Assert.Equal(VoucherStoreWriteStatus.Success, result.Status);
        return result.Voucher
               ?? throw new InvalidOperationException("Voucher store did not return a snapshot.");
    }

    private static VoucherPostOutcomeSnapshot Required(VoucherPostStoreResult result)
    {
        Assert.Equal(VoucherPostStoreStatus.Success, result.Status);
        return result.Outcome
               ?? throw new InvalidOperationException("Voucher post store did not return an outcome.");
    }

    private static VoucherReversalOutcomeSnapshot Required(
        VoucherReverseStoreResult result)
    {
        Assert.Equal(VoucherReverseStoreStatus.Success, result.Status);
        return result.Outcome
               ?? throw new InvalidOperationException(
                   "Voucher reversal store did not return an outcome.");
    }

    private static Guid DeterministicCommandId(int index)
    {
        var bytes = Guid.Parse("88ad2844-b5b8-41bc-b13e-000000000000").ToByteArray();
        BitConverter.GetBytes(index + 1).CopyTo(bytes, 12);
        return new Guid(bytes);
    }

    private static Guid FaultCommandId(FinancialTransactionCheckpoint checkpoint)
    {
        var bytes = Guid.Parse("70c2992c-d92e-4795-87b0-000000000000").ToByteArray();
        BitConverter.GetBytes((int)checkpoint + 1).CopyTo(bytes, 12);
        return new Guid(bytes);
    }

    private static DateTime OccurredAt() =>
        new(2026, 12, 6, 20, 30, 0, DateTimeKind.Utc);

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
                    $"Injected financial transaction fault at {checkpoint}.");
            }

            return ValueTask.CompletedTask;
        }
    }

    private sealed record Seed(
        long CompanyId,
        long UserId,
        long FiscalYearId,
        long PeriodId,
        long CashAccountId,
        long ArAccountId,
        long OtherIncomeAccountId,
        long CustomerPartyId);
}
