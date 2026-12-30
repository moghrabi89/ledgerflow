using System.Diagnostics;
using System.Globalization;
using System.Text;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests.Treasury;

public sealed class TreasuryMandatoryScenariosTests
{
    private const long CompanyId = 101;
    private const long UserId = 17;
    private const string ClientMachine = "TREASURY-TEST-WORKSTATION";

    private const long BankJodGlId = 1001;
    private const long BankJod2GlId = 1002;
    private const long BankUsdGlId = 1003;
    private const long CashboxJodGlId = 1004;
    private const long PettyCashJodGlId = 1005;
    private const long BankChargesExpenseGlId = 5001;
    private const long BankInterestIncomeGlId = 4001;
    private const long ClearingOffsetGlId = 2001;
    private const long BankEurGlId = 1006;
    private const long ArControlGlId = 1201;

    private static readonly long[] ExpectedManyToOneBookLineIds = [20002L, 20003L, 20004L];

    private static readonly TreasuryActor FullAccessActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.TreasuryView,
            PermissionKeys.TreasuryManage,
            PermissionKeys.TreasuryReconcile,
            PermissionKeys.TreasuryPost
        },
        ClientMachine);

    private static readonly TreasuryActor ViewOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.TreasuryView
        },
        ClientMachine);

    private static readonly TreasuryActor ManageWithoutReconcileOrPostActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.TreasuryView,
            PermissionKeys.TreasuryManage
        },
        ClientMachine);

    private static readonly TreasuryActor ReconcileWithoutPostActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.TreasuryView,
            PermissionKeys.TreasuryManage,
            PermissionKeys.TreasuryReconcile
        },
        ClientMachine);

    private static readonly TreasuryActor NoPermissionsActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal),
        ClientMachine);

    [Fact]
    public async Task MatchingSuggestionsSupportOneToOneAndManyToOneManualMatchAndRejectDoubleMatch()
    {
        var (store, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-MATCH", BankJodGlId);

        store.SeedBookLine(BankJodGlId, 20001, 10001, new DateOnly(2026, 3, 5), 500.000m, "REF-101", "Customer wire receipt");
        store.SeedBookLine(BankJodGlId, 20002, 10002, new DateOnly(2026, 3, 10), 400.000m, "BATCH-01", "POS settlement part 1");
        store.SeedBookLine(BankJodGlId, 20003, 10003, new DateOnly(2026, 3, 10), 500.000m, "BATCH-01", "POS settlement part 2");
        store.SeedBookLine(BankJodGlId, 20004, 10004, new DateOnly(2026, 3, 11), 600.000m, "BATCH-01", "POS settlement part 3");

        var csv = BuildCsv(
            ("2026-03-05", "Incoming wire REF-101", "REF-101", "0.000", "500.000", "500.000"),
            ("2026-03-11", "POS batch settlement", "BATCH-01", "0.000", "1500.000", "2000.000"));

        var imported = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-03",
                new DateOnly(2026, 3, 1),
                new DateOnly(2026, 3, 31),
                0.000m,
                2000.000m,
                csv,
                "Date",
                "Description",
                "Reference",
                "Debit",
                "Credit",
                "Balance"),
            CancellationToken.None);

        var reconciliation = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, imported.Id, new DateOnly(2026, 3, 31)),
            CancellationToken.None);

        var suggestions = await service.GetMatchSuggestionsAsync(
            FullAccessActor,
            reconciliation.Id,
            CancellationToken.None);

        var oneToOneLine = imported.Lines[0];
        var manyToOneLine = imported.Lines[1];

        var oneToOneSuggestion = Assert.Single(
            suggestions,
            s => s.BankStatementLineId == oneToOneLine.Id && s.MatchKind == nameof(ReconciliationMatchKind.OneToOne));
        Assert.Equal([20001L], oneToOneSuggestion.JournalEntryLineIds);
        Assert.Equal(500.000m, oneToOneSuggestion.Amount);
        Assert.True(oneToOneSuggestion.ConfidenceScore >= 90);

        var manyToOneSuggestion = Assert.Single(
            suggestions,
            s => s.BankStatementLineId == manyToOneLine.Id && s.MatchKind == nameof(ReconciliationMatchKind.ManyToOne));
        Assert.Equal(3, manyToOneSuggestion.JournalEntryLineIds.Count);
        Assert.Equal(ExpectedManyToOneBookLineIds, manyToOneSuggestion.JournalEntryLineIds.OrderBy(id => id).ToArray());
        Assert.Equal(1500.000m, manyToOneSuggestion.Amount);

        var afterFirstMatch = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(
                reconciliation.Id,
                oneToOneLine.Id,
                [20001L],
                "Confirmed 1:1 wire match"),
            CancellationToken.None);
        Assert.Equal(1, afterFirstMatch.MatchedCount);
        Assert.Equal(1, afterFirstMatch.UnmatchedStatementLineCount);

        var afterBatchMatch = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(
                reconciliation.Id,
                manyToOneLine.Id,
                [20002L, 20003L, 20004L],
                "Confirmed N:1 POS batch match"),
            CancellationToken.None);
        Assert.Equal(2, afterBatchMatch.MatchedCount);
        Assert.Equal(0, afterBatchMatch.UnmatchedStatementLineCount);

        // Reject double-match on already-matched statement line and book line
        var duplicateStatementEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ApplyManualMatchAsync(
                FullAccessActor,
                new ApplyManualReconciliationMatchCommand(
                    reconciliation.Id,
                    oneToOneLine.Id,
                    [20001L],
                    "Duplicate match attempt"),
                CancellationToken.None));
        Assert.Equal(BankReconciliationEngine.DuplicateMatchErrorCode, duplicateStatementEx.ErrorCode);

        // Also reject double-matching an already-matched book line against a fresh unmatched statement line
        store.SeedBookLine(BankJodGlId, 20005, 10005, new DateOnly(2026, 3, 15), 100.000m, "REF-105", "Extra book line");
        var extraCsv = BuildCsv(
            ("2026-03-05", "Incoming wire REF-101", "REF-101", "0.000", "500.000", "500.000"),
            ("2026-03-15", "Second wire", "REF-105", "0.000", "500.000", "1000.000"));
        var secondImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-03-B",
                new DateOnly(2026, 3, 1),
                new DateOnly(2026, 3, 31),
                0.000m,
                1000.000m,
                extraCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);
        var secondRec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, secondImport.Id, new DateOnly(2026, 3, 31)),
            CancellationToken.None);

        var duplicateBookEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ApplyManualMatchAsync(
                FullAccessActor,
                new ApplyManualReconciliationMatchCommand(
                    secondRec.Id,
                    secondImport.Lines[1].Id,
                    [20001L],
                    "Attempting to reuse already matched book line"),
                CancellationToken.None));
        Assert.Equal(BankReconciliationEngine.DuplicateMatchErrorCode, duplicateBookEx.ErrorCode);
    }

    [Fact]
    public async Task DuplicateBankStatementImportIsRejected()
    {
        var (_, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-DUP", BankJodGlId);

        var csv = BuildCsv(
            ("2026-04-02", "Client deposit", "DEP-401", "0.000", "750.000", "750.000"),
            ("2026-04-10", "Supplier payment", "PAY-402", "250.000", "0.000", "500.000"));

        var command = new ImportBankStatementCommand(
            bank.Id,
            "STMT-2026-04",
            new DateOnly(2026, 4, 1),
            new DateOnly(2026, 4, 30),
            0.000m,
            500.000m,
            csv,
            "Date",
            "Description",
            "Reference",
            "Debit",
            "Credit",
            "Balance");

        var firstImport = await service.ImportBankStatementAsync(FullAccessActor, command, CancellationToken.None);
        Assert.Equal(2, firstImport.LineCount);
        Assert.False(string.IsNullOrWhiteSpace(firstImport.FingerprintSha256));

        var duplicateEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ImportBankStatementAsync(
                FullAccessActor,
                command with { StatementReference = "STMT-2026-04-RESUBMIT" },
                CancellationToken.None));
        Assert.Equal(BankStatementParserRules.DuplicateStatementErrorCode, duplicateEx.ErrorCode);
    }

    [Fact]
    public async Task StaleBankStatementImportOnOrBeforeLastFinalizedEndDateIsRejected()
    {
        var (store, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-STALE", BankJodGlId);

        store.SeedBookLine(BankJodGlId, 30001, 13001, new DateOnly(2026, 1, 15), 1000.000m, "JAN-01", "January receipt");

        var janCsv = BuildCsv(("2026-01-15", "January receipt", "JAN-01", "0.000", "1000.000", "1000.000"));
        var janImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-01",
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 1, 31),
                0.000m,
                1000.000m,
                janCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);

        var rec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, janImport.Id, new DateOnly(2026, 1, 31)),
            CancellationToken.None);

        rec = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(rec.Id, janImport.Lines[0].Id, [30001L], "Matched Jan receipt"),
            CancellationToken.None);

        var finalized = await service.FinalizeReconciliationAsync(
            FullAccessActor,
            new FinalizeBankReconciliationCommand(rec.Id, rec.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(BankReconciliationStatus.Finalized), finalized.Status);

        // Boundary equality: StatementStartDate == lastFinalizedEndDate (2026-01-31)
        var boundaryCsv = BuildCsv(("2026-01-31", "Late Jan entry", "JAN-LATE", "0.000", "50.000", "1050.000"));
        var boundaryEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ImportBankStatementAsync(
                FullAccessActor,
                new ImportBankStatementCommand(
                    bank.Id,
                    "STMT-2026-01-BOUNDARY",
                    new DateOnly(2026, 1, 31),
                    new DateOnly(2026, 2, 15),
                    1000.000m,
                    1050.000m,
                    boundaryCsv,
                    null,
                    null,
                    "Reference",
                    null,
                    null,
                    "Balance"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.StaleStatementErrorCode, boundaryEx.ErrorCode);

        // Overlapping earlier period: StatementStartDate < lastFinalizedEndDate
        var earlierCsv = BuildCsv(("2026-01-20", "Backdated entry", "JAN-OLD", "0.000", "25.000", "1025.000"));
        var earlierEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ImportBankStatementAsync(
                FullAccessActor,
                new ImportBankStatementCommand(
                    bank.Id,
                    "STMT-2026-01-OLD",
                    new DateOnly(2026, 1, 15),
                    new DateOnly(2026, 1, 25),
                    1000.000m,
                    1025.000m,
                    earlierCsv,
                    null,
                    null,
                    "Reference",
                    null,
                    null,
                    "Balance"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.StaleStatementErrorCode, earlierEx.ErrorCode);

        // Fresh period strictly after lastFinalizedEndDate succeeds
        var febCsv = BuildCsv(("2026-02-05", "February receipt", "FEB-01", "0.000", "200.000", "1200.000"));
        var febImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-02",
                new DateOnly(2026, 2, 1),
                new DateOnly(2026, 2, 28),
                1000.000m,
                1200.000m,
                febCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);
        Assert.Equal(1, febImport.LineCount);
    }

    [Fact]
    public async Task UnmatchedOutstandingDepositsAndUnpresentedChequesCarryForwardOnFinalize()
    {
        var (store, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-CF", BankJodGlId);

        // Matched item: +1000.000
        // Unmatched outstanding deposit (deposit in transit): +350.000
        // Unmatched unpresented cheque: -200.000
        // BookBalance = 1150.000; StatementClosingBalance = 1000.000
        // Proof: BookBalance (1150) + UnpresentedCheques (200) - DepositsInTransit (350) == StatementClosingBalance (1000)
        store.SeedBookLine(BankJodGlId, 40001, 14001, new DateOnly(2026, 5, 10), 1000.000m, "DEP-501", "Cleared wire");
        store.SeedBookLine(BankJodGlId, 40002, 14002, new DateOnly(2026, 5, 30), 350.000m, "DEP-502", "Deposit in transit");
        store.SeedBookLine(BankJodGlId, 40003, 14003, new DateOnly(2026, 5, 31), -200.000m, "CHQ-503", "Unpresented supplier cheque");

        var mayCsv = BuildCsv(("2026-05-10", "Cleared wire", "DEP-501", "0.000", "1000.000", "1000.000"));
        var mayImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-05",
                new DateOnly(2026, 5, 1),
                new DateOnly(2026, 5, 31),
                0.000m,
                1000.000m,
                mayCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);

        var rec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, mayImport.Id, new DateOnly(2026, 5, 31)),
            CancellationToken.None);

        rec = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(rec.Id, mayImport.Lines[0].Id, [40001L], "Cleared wire"),
            CancellationToken.None);

        var finalized = await service.FinalizeReconciliationAsync(
            FullAccessActor,
            new FinalizeBankReconciliationCommand(rec.Id, rec.RowVersion),
            CancellationToken.None);

        Assert.Equal(nameof(BankReconciliationStatus.Finalized), finalized.Status);
        Assert.Equal(1150.000m, finalized.BookBalance);
        Assert.Equal(1000.000m, finalized.StatementClosingBalance);
        Assert.Equal(350.000m, finalized.OutstandingDepositsTotal);
        Assert.Equal(200.000m, finalized.UnpresentedChequesTotal);
        Assert.Equal(0.000m, finalized.Difference);
        Assert.Equal(
            finalized.StatementClosingBalance,
            finalized.BookBalance + finalized.UnpresentedChequesTotal - finalized.OutstandingDepositsTotal);

        // Verify the carried-forward items remain unmatched and appear in June's suggestions when they clear the bank
        var juneCsv = BuildCsv(
            ("2026-06-01", "Deposit in transit cleared", "DEP-502", "0.000", "350.000", "1350.000"),
            ("2026-06-02", "Supplier cheque presented", "CHQ-503", "200.000", "0.000", "1150.000"));
        var juneImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-2026-06",
                new DateOnly(2026, 6, 1),
                new DateOnly(2026, 6, 30),
                1000.000m,
                1150.000m,
                juneCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);

        var juneRec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, juneImport.Id, new DateOnly(2026, 6, 30)),
            CancellationToken.None);

        var juneSuggestions = await service.GetMatchSuggestionsAsync(
            FullAccessActor,
            juneRec.Id,
            CancellationToken.None);

        Assert.Contains(juneSuggestions, s => s.JournalEntryLineIds.SequenceEqual([40002L]) && s.Amount == 350.000m);
        Assert.Contains(juneSuggestions, s => s.JournalEntryLineIds.SequenceEqual([40003L]) && s.Amount == -200.000m);
    }

    [Fact]
    public async Task TransferSymmetryProducesBalancedDebitCreditAndHonorsCommandIdIdempotency()
    {
        var (store, service) = CreateHarness();
        var sourceBank = await CreateJodBankAccountAsync(service, "BNK-SRC", BankJodGlId);
        var cashbox = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "CSH-MAIN",
                "Main Office Cashbox",
                TreasuryAccountKind.Cashbox,
                CashboxJodGlId,
                "JOD",
                null,
                null,
                null,
                0m,
                0m,
                null),
            CancellationToken.None);

        var commandId = Guid.Parse("11111111-2222-3333-4444-555555555555");
        var command = new PostTreasuryTransferCommand(
            commandId,
            sourceBank.Id,
            cashbox.Id,
            new DateOnly(2026, 6, 15),
            1250.500m,
            1m,
            "Cash replenishment from main bank");

        var first = await service.PostTransferAsync(FullAccessActor, command, CancellationToken.None);
        var second = await service.PostTransferAsync(FullAccessActor, command, CancellationToken.None);

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.TransferNumber, second.TransferNumber);
        Assert.Equal(first.JournalEntryId, second.JournalEntryId);
        Assert.Equal(nameof(TreasuryTransferStatus.Posted), first.Status);
        Assert.Equal(1250.500m, first.SourceAmount);
        Assert.Equal(1250.500m, first.BaseAmount);
        Assert.NotNull(first.JournalEntryId);
        Assert.Single(store.PostedJournals);

        var journal = store.PostedJournals[0];
        Assert.Equal(journal.DebitBaseAmount, journal.CreditBaseAmount);
        Assert.Equal(1250.500m, journal.DebitBaseAmount);
        Assert.Equal(CashboxJodGlId, journal.DebitGlAccountId);
        Assert.Equal(BankJodGlId, journal.CreditGlAccountId);
    }

    [Fact]
    public async Task ReversalsForTransferAdjustmentAndReconciliationTransitionStateAndRestoreBalances()
    {
        var (store, service) = CreateHarness();
        var sourceBank = await CreateJodBankAccountAsync(service, "BNK-REV-1", BankJodGlId);
        var destBank = await CreateJodBankAccountAsync(service, "BNK-REV-2", BankJod2GlId);

        // 1. Transfer reversal
        var transfer = await service.PostTransferAsync(
            FullAccessActor,
            new PostTreasuryTransferCommand(
                Guid.NewGuid(),
                sourceBank.Id,
                destBank.Id,
                new DateOnly(2026, 7, 5),
                800.000m,
                1m,
                "Inter-bank sweep"),
            CancellationToken.None);

        var reversedTransfer = await service.ReverseTransferAsync(
            FullAccessActor,
            new ReverseTreasuryTransferCommand(
                transfer.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 7, 6),
                "Duplicate sweep instruction",
                transfer.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(TreasuryTransferStatus.Reversed), reversedTransfer.Status);
        Assert.Equal(2, store.PostedJournals.Count);
        Assert.Equal(BankJodGlId, store.PostedJournals[1].DebitGlAccountId);
        Assert.Equal(BankJod2GlId, store.PostedJournals[1].CreditGlAccountId);
        Assert.Equal(800.000m, store.PostedJournals[1].DebitBaseAmount);

        // 2. Adjustment reversal
        var adjustment = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostTreasuryAdjustmentCommand(
                Guid.NewGuid(),
                sourceBank.Id,
                BankChargesExpenseGlId,
                TreasuryAdjustmentKind.BankCharge,
                new DateOnly(2026, 7, 7),
                15.000m,
                1m,
                "Monthly wire fee"),
            CancellationToken.None);

        var reversedAdjustment = await service.ReverseAdjustmentAsync(
            FullAccessActor,
            new ReverseTreasuryAdjustmentCommand(
                adjustment.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 7, 8),
                "Bank waived monthly fee",
                adjustment.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(TreasuryTransferStatus.Reversed), reversedAdjustment.Status);
        Assert.Equal(4, store.PostedJournals.Count);
        Assert.Equal(15.000m, store.PostedJournals[3].DebitBaseAmount);

        // 3. Reconciliation reversal
        store.SeedBookLine(BankJodGlId, 50001, 15001, new DateOnly(2026, 7, 10), 600.000m, "JUL-01", "July settlement");
        var csv = BuildCsv(("2026-07-10", "July settlement", "JUL-01", "0.000", "600.000", "600.000"));
        var stmt = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                sourceBank.Id,
                "STMT-2026-07",
                new DateOnly(2026, 7, 1),
                new DateOnly(2026, 7, 31),
                0.000m,
                600.000m,
                csv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);

        var rec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(sourceBank.Id, stmt.Id, new DateOnly(2026, 7, 31)),
            CancellationToken.None);
        rec = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(rec.Id, stmt.Lines[0].Id, [50001L], "Matched July settlement"),
            CancellationToken.None);
        var finalized = await service.FinalizeReconciliationAsync(
            FullAccessActor,
            new FinalizeBankReconciliationCommand(rec.Id, rec.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(BankReconciliationStatus.Finalized), finalized.Status);

        var reversedRec = await service.ReverseReconciliationAsync(
            FullAccessActor,
            new ReverseBankReconciliationCommand(
                finalized.Id,
                "Correction required for July cut-off",
                finalized.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(BankReconciliationStatus.Reversed), reversedRec.Status);
        Assert.Equal(0, reversedRec.MatchedCount);
        Assert.Equal(1, reversedRec.UnmatchedStatementLineCount);

        // Reversing a non-finalized reconciliation is rejected
        var conflictEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.ReverseReconciliationAsync(
                FullAccessActor,
                new ReverseBankReconciliationCommand(
                    reversedRec.Id,
                    "Second reversal attempt",
                    reversedRec.RowVersion),
                CancellationToken.None));
        Assert.Equal(TreasuryService.ReconciliationStatusConflictErrorCode, conflictEx.ErrorCode);
    }

    [Fact]
    public async Task ForeignCurrencyTransferAndAdjustmentApplyMidpointRoundingToEvenToThreeDecimals()
    {
        var (store, service) = CreateHarness();
        var usdBank = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-USD",
                "USD Operating Bank",
                TreasuryAccountKind.BankAccount,
                BankUsdGlId,
                "USD",
                "Arab Bank",
                "JO94CBJO0010000000000131000302",
                "ARABJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);

        var jodBank = await CreateJodBankAccountAsync(service, "BNK-JOD", BankJodGlId);

        // 100.50 USD * 0.709000000000 = 71.2545 JOD -> MidpointRounding.ToEven rounds to 71.254 (4 is even)
        var fxTransfer = await service.PostTransferAsync(
            FullAccessActor,
            new PostTreasuryTransferCommand(
                Guid.NewGuid(),
                usdBank.Id,
                jodBank.Id,
                new DateOnly(2026, 8, 12),
                100.50m,
                0.709000000000m,
                "USD to JOD conversion transfer"),
            CancellationToken.None);

        Assert.Equal("USD", fxTransfer.SourceCurrencyCode);
        Assert.Equal(100.50m, fxTransfer.SourceAmount);
        Assert.Equal(0.709000000000m, fxTransfer.ExchangeRate);
        Assert.Equal(71.254m, fxTransfer.BaseAmount);
        Assert.Equal(
            Math.Round(100.50m * 0.709000000000m, 3, MidpointRounding.ToEven),
            fxTransfer.BaseAmount);
        Assert.Equal(71.254m, store.PostedJournals[0].DebitBaseAmount);
        Assert.Equal(71.254m, store.PostedJournals[0].CreditBaseAmount);

        // 101.50 USD * 0.709000000000 = 71.9635 JOD -> MidpointRounding.ToEven rounds to 71.964 (3 is odd -> rounds up to 4)
        var fxAdjustment = await service.PostAdjustmentAsync(
            FullAccessActor,
            new PostTreasuryAdjustmentCommand(
                Guid.NewGuid(),
                usdBank.Id,
                BankInterestIncomeGlId,
                TreasuryAdjustmentKind.BankInterest,
                new DateOnly(2026, 8, 13),
                101.50m,
                0.709000000000m,
                "USD bank interest credit"),
            CancellationToken.None);

        Assert.Equal("USD", fxAdjustment.CurrencyCode);
        Assert.Equal(101.50m, fxAdjustment.Amount);
        Assert.Equal(0.709000000000m, fxAdjustment.ExchangeRate);
        Assert.Equal(71.964m, fxAdjustment.BaseAmount);
        Assert.Equal(
            Math.Round(101.50m * 0.709000000000m, 3, MidpointRounding.ToEven),
            fxAdjustment.BaseAmount);
        Assert.Equal(71.964m, store.PostedJournals[1].DebitBaseAmount);
        Assert.Equal(71.964m, store.PostedJournals[1].CreditBaseAmount);
    }

    [Fact]
    public async Task ReconciliationZeroDifferenceProofCashPositionForecastAndPdcLifecycle()
    {
        var (store, service) = CreateHarness();
        var jodBank = await CreateJodBankAccountAsync(service, "BNK-MAIN", BankJodGlId);
        var usdBank = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-USD-CP",
                "USD Treasury Account",
                TreasuryAccountKind.BankAccount,
                BankUsdGlId,
                "USD",
                "Housing Bank",
                "JO12HBHO0000000000001234567890",
                "HBHOJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);
        var pettyCash = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "PC-HQ",
                "HQ Petty Cash Fund",
                TreasuryAccountKind.PettyCashFund,
                PettyCashJodGlId,
                "JOD",
                null,
                null,
                null,
                0m,
                500.000m,
                UserId),
            CancellationToken.None);

        // Part A: Unbalanced reconciliation is rejected, then balanced proof succeeds with Difference == 0
        store.SeedBookLine(BankJodGlId, 60001, 16001, new DateOnly(2026, 9, 5), 2000.000m, "SEP-01", "Opening deposit");
        store.SeedBookLine(BankJodGlId, 60002, 16002, new DateOnly(2026, 9, 28), 300.000m, "SEP-DIT", "Deposit in transit");
        store.SeedBookLine(BankJodGlId, 60003, 16003, new DateOnly(2026, 9, 29), -125.000m, "SEP-CHQ", "Unpresented cheque");

        // Statement has an unrecorded -10.000 bank charge, so closing balance is 1990.000 while matched book is 2000.000
        var sepCsv = BuildCsv(
            ("2026-09-05", "Opening deposit", "SEP-01", "0.000", "2000.000", "2000.000"),
            ("2026-09-30", "Bank service fee", "FEE-01", "10.000", "0.000", "1990.000"));
        var sepImport = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                jodBank.Id,
                "STMT-2026-09",
                new DateOnly(2026, 9, 1),
                new DateOnly(2026, 9, 30),
                0.000m,
                1990.000m,
                sepCsv,
                null,
                null,
                "Reference",
                null,
                null,
                "Balance"),
            CancellationToken.None);

        var rec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(jodBank.Id, sepImport.Id, new DateOnly(2026, 9, 30)),
            CancellationToken.None);

        rec = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(rec.Id, sepImport.Lines[0].Id, [60001L], "Matched deposit"),
            CancellationToken.None);

        var unbalancedEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.FinalizeReconciliationAsync(
                FullAccessActor,
                new FinalizeBankReconciliationCommand(rec.Id, rec.RowVersion),
                CancellationToken.None));
        Assert.Equal(BankReconciliationEngine.UnbalancedProofErrorCode, unbalancedEx.ErrorCode);

        // Record the missing bank charge in GL and match it so BookBalance + Unpresented - DepositsInTransit == StatementClosing
        store.SeedBookLine(BankJodGlId, 60004, 16004, new DateOnly(2026, 9, 30), -10.000m, "FEE-01", "Bank service fee");
        rec = await service.ApplyManualMatchAsync(
            FullAccessActor,
            new ApplyManualReconciliationMatchCommand(rec.Id, sepImport.Lines[1].Id, [60004L], "Matched bank fee"),
            CancellationToken.None);

        var finalized = await service.FinalizeReconciliationAsync(
            FullAccessActor,
            new FinalizeBankReconciliationCommand(rec.Id, rec.RowVersion),
            CancellationToken.None);

        Assert.Equal(nameof(BankReconciliationStatus.Finalized), finalized.Status);
        Assert.Equal(0.000m, finalized.Difference);
        Assert.Equal(2165.000m, finalized.BookBalance);
        Assert.Equal(300.000m, finalized.OutstandingDepositsTotal);
        Assert.Equal(125.000m, finalized.UnpresentedChequesTotal);
        Assert.Equal(1990.000m, finalized.StatementClosingBalance);
        Assert.Equal(
            finalized.StatementClosingBalance,
            finalized.BookBalance + finalized.UnpresentedChequesTotal - finalized.OutstandingDepositsTotal);

        // Part B: PDC Lifecycle (Register -> Deposit -> Early-clear blocked -> Matured clear succeeds)
        var asOfDate = new DateOnly(2026, 9, 30);
        var receivedPdc = await service.RegisterChequeAsync(
            FullAccessActor,
            new RegisterChequeCommand(
                jodBank.Id,
                ChequeDirection.Received,
                "PDC-RCV-001",
                PartyId: 301,
                VoucherId: 701,
                IssueDate: new DateOnly(2026, 9, 25),
                MaturityDate: new DateOnly(2026, 10, 5), // +5 days (7-day bucket)
                Amount: 450.000m,
                CurrencyCode: "JOD"),
            CancellationToken.None);

        Assert.True(receivedPdc.IsPostDated);
        Assert.Equal(nameof(ChequeStatus.Registered), receivedPdc.Status);

        var issuedPdc = await service.RegisterChequeAsync(
            FullAccessActor,
            new RegisterChequeCommand(
                jodBank.Id,
                ChequeDirection.Issued,
                "PDC-ISS-001",
                PartyId: 401,
                VoucherId: 702,
                IssueDate: new DateOnly(2026, 9, 28),
                MaturityDate: new DateOnly(2026, 10, 12), // +12 days (14-day bucket)
                Amount: 200.000m,
                CurrencyCode: "JOD"),
            CancellationToken.None);
        Assert.True(issuedPdc.IsPostDated);

        // Part C: Cash Position & Short-Horizon Forecast (Real-time GL + PDC + Open AR/AP)
        // Balances: JOD Bank = 2165.000, USD Bank = 1000.00 (@ 0.709 = 709.000 JOD), Petty Cash = 250.000 -> Total = 3124.000 JOD
        store.SeedBookLine(BankUsdGlId, 60101, 16101, new DateOnly(2026, 9, 10), 1000.00m, "USD-OPEN", "USD balance");
        store.SeedBookLine(PettyCashJodGlId, 60102, 16102, new DateOnly(2026, 9, 10), 250.000m, "PC-OPEN", "Petty cash float");
        store.SetExchangeRate("USD", 0.709000000000m);

        // Open AR/AP documents
        store.SeedOpenDocument(new TreasuryOpenDocumentData(9001, "INV-2026-101", true, new DateOnly(2026, 10, 6), "JOD", 500.000m));   // 7-day bucket inflow
        store.SeedOpenDocument(new TreasuryOpenDocumentData(9002, "BILL-2026-201", false, new DateOnly(2026, 10, 20), "JOD", 300.000m)); // 30-day bucket outflow
        store.SeedOpenDocument(new TreasuryOpenDocumentData(9003, "INV-2026-102", true, new DateOnly(2026, 11, 15), "USD", 100.00m));    // 60-day bucket inflow = 70.900 JOD

        var position = await service.GetCashPositionAsync(FullAccessActor, asOfDate, CancellationToken.None);
        Assert.Equal("JOD", position.BaseCurrencyCode);
        Assert.Equal(3, position.Accounts.Count);
        Assert.Equal(3124.000m, position.TotalBaseCurrencyBalance);
        Assert.Equal(5, position.ForecastBuckets.Count);

        // Bucket 7 days: +450 PDC + 500 AR = +950 inflows, 0 outflows -> 3124 + 950 = 4074.000
        var bucket7 = position.ForecastBuckets[0];
        Assert.Equal(7, bucket7.HorizonDays);
        Assert.Equal(950.000m, bucket7.ExpectedInflows);
        Assert.Equal(0.000m, bucket7.ExpectedOutflows);
        Assert.Equal(4074.000m, bucket7.ProjectedClosingBalance);

        // Bucket 14 days: 0 inflows, 200 issued PDC outflow -> 4074 - 200 = 3874.000
        var bucket14 = position.ForecastBuckets[1];
        Assert.Equal(14, bucket14.HorizonDays);
        Assert.Equal(0.000m, bucket14.ExpectedInflows);
        Assert.Equal(200.000m, bucket14.ExpectedOutflows);
        Assert.Equal(3874.000m, bucket14.ProjectedClosingBalance);

        // Bucket 30 days: 0 inflows, 300 AP outflow -> 3874 - 300 = 3574.000
        var bucket30 = position.ForecastBuckets[2];
        Assert.Equal(30, bucket30.HorizonDays);
        Assert.Equal(300.000m, bucket30.ExpectedOutflows);
        Assert.Equal(3574.000m, bucket30.ProjectedClosingBalance);

        // Bucket 60 days: 70.900 USD AR inflow -> 3574 + 70.900 = 3644.900
        var bucket60 = position.ForecastBuckets[3];
        Assert.Equal(60, bucket60.HorizonDays);
        Assert.Equal(70.900m, bucket60.ExpectedInflows);
        Assert.Equal(3644.900m, bucket60.ProjectedClosingBalance);

        // Now complete PDC lifecycle transitions
        var depositedPdc = await service.TransitionChequeAsync(
            FullAccessActor,
            new TransitionChequeCommand(
                receivedPdc.Id,
                Guid.NewGuid(),
                ChequeStatus.Deposited,
                new DateOnly(2026, 10, 1),
                null,
                "Deposited for collection",
                null,
                receivedPdc.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(ChequeStatus.Deposited), depositedPdc.Status);

        // Early clear before MaturityDate (2026-10-05) is blocked
        var earlyClearEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.TransitionChequeAsync(
                FullAccessActor,
                new TransitionChequeCommand(
                    depositedPdc.Id,
                    Guid.NewGuid(),
                    ChequeStatus.Cleared,
                    new DateOnly(2026, 10, 4),
                    ClearingOffsetGlId,
                    null,
                    null,
                    depositedPdc.RowVersion),
                CancellationToken.None));
        Assert.Equal(ChequeLifecycleRules.EarlyClearingBlockedErrorCode, earlyClearEx.ErrorCode);

        // Clearing on maturity date succeeds
        var clearedPdc = await service.TransitionChequeAsync(
            FullAccessActor,
            new TransitionChequeCommand(
                depositedPdc.Id,
                Guid.NewGuid(),
                ChequeStatus.Cleared,
                new DateOnly(2026, 10, 5),
                ClearingOffsetGlId,
                null,
                null,
                depositedPdc.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(ChequeStatus.Cleared), clearedPdc.Status);
        Assert.NotNull(clearedPdc.ClearingJournalEntryId);

        // Terminal state cannot transition further
        var terminalEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.TransitionChequeAsync(
                FullAccessActor,
                new TransitionChequeCommand(
                    clearedPdc.Id,
                    Guid.NewGuid(),
                    ChequeStatus.Bounced,
                    new DateOnly(2026, 10, 6),
                    null,
                    "Late bounce attempt",
                    null,
                    clearedPdc.RowVersion),
                CancellationToken.None));
        Assert.Equal(ChequeLifecycleRules.TerminalStateImmutableErrorCode, terminalEx.ErrorCode);

        // Verify accounts created for coverage
        Assert.NotEqual(0, usdBank.Id);
        Assert.NotEqual(0, pettyCash.Id);
    }

    [Fact]
    public async Task BankReconciliationSuggestionPerformanceBaselineCompletesWithin2000MsFor500By500Lines()
    {
        var (store, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-PERF", BankJodGlId);

        const int lineCount = 500;
        var startDate = new DateOnly(2026, 1, 1);
        var csvBuilder = new StringBuilder();
        csvBuilder.AppendLine("Date,Description,Reference,Debit,Credit,Balance");

        var runningBalance = 0.000m;
        for (var i = 1; i <= lineCount; i++)
        {
            // Spread across 100 days (5 lines/day) with unique amounts so 1:1 and bounded N:1 candidate sets are deterministic
            var date = startDate.AddDays((i - 1) / 5);
            var amount = 100.000m + (i * 1.005m);
            var reference = $"TXN-{i:D4}";
            var isCredit = i % 2 == 1;

            var signedAmount = isCredit ? amount : -amount;
            runningBalance += signedAmount;

            store.SeedBookLine(
                BankJodGlId,
                70000 + i,
                17000 + i,
                date,
                signedAmount,
                reference,
                $"Book entry {i}");

            var debit = isCredit ? "0.000" : amount.ToString("F3", CultureInfo.InvariantCulture);
            var credit = isCredit ? amount.ToString("F3", CultureInfo.InvariantCulture) : "0.000";
            csvBuilder.AppendLine(
                CultureInfo.InvariantCulture,
                $"{date:yyyy-MM-dd},Statement entry {i},{reference},{debit},{credit},{runningBalance:F3}");
        }

        var imported = await service.ImportBankStatementAsync(
            FullAccessActor,
            new ImportBankStatementCommand(
                bank.Id,
                "STMT-PERF-500",
                startDate,
                startDate.AddDays(120),
                0.000m,
                runningBalance,
                csvBuilder.ToString(),
                "Date",
                "Description",
                "Reference",
                "Debit",
                "Credit",
                "Balance"),
            CancellationToken.None);
        Assert.Equal(lineCount, imported.LineCount);

        var rec = await service.StartReconciliationAsync(
            FullAccessActor,
            new StartBankReconciliationCommand(bank.Id, imported.Id, startDate.AddDays(120)),
            CancellationToken.None);

        var stopwatch = Stopwatch.StartNew();
        var suggestions = await service.GetMatchSuggestionsAsync(
            FullAccessActor,
            rec.Id,
            CancellationToken.None);
        stopwatch.Stop();

        Assert.True(
            suggestions.Count >= lineCount,
            $"Expected at least {lineCount} deterministic suggestions, got {suggestions.Count}.");
        Assert.True(
            stopwatch.ElapsedMilliseconds < 2_000,
            $"500x500 reconciliation matching took {stopwatch.ElapsedMilliseconds} ms, exceeding the 2,000 ms baseline.");
    }

    [Fact]
    public async Task ServerSidePermissionsEnforceViewManageReconcileAndPostBoundaries()
    {
        var (_, service) = CreateHarness();
        var bank1 = await CreateJodBankAccountAsync(service, "BNK-SEC-1", BankJodGlId);
        var bank2 = await CreateJodBankAccountAsync(service, "BNK-SEC-2", BankJod2GlId);

        var cheque = await service.RegisterChequeAsync(
            FullAccessActor,
            new RegisterChequeCommand(
                bank1.Id,
                ChequeDirection.Received,
                "SEC-CHQ-001",
                null,
                null,
                new DateOnly(2026, 10, 1),
                new DateOnly(2026, 10, 1),
                100.000m,
                "JOD"),
            CancellationToken.None);

        // 1. Treasury.View required for read operations
        await AssertPermissionDeniedAsync(() => service.ListAccountsAsync(NoPermissionsActor, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.GetReconciliationAsync(NoPermissionsActor, 1, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.GetMatchSuggestionsAsync(NoPermissionsActor, 1, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ListChequesAsync(NoPermissionsActor, null, null, CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.GetCashPositionAsync(NoPermissionsActor, new DateOnly(2026, 10, 1), CancellationToken.None));

        // 2. Treasury.Manage required for setup, statement import, cheque registration & non-clearing transitions
        await AssertPermissionDeniedAsync(() => service.CreateAccountAsync(
            ViewOnlyActor,
            new CreateTreasuryAccountCommand("BNK-NO", "Unauthorized", TreasuryAccountKind.Cashbox, CashboxJodGlId, "JOD", null, null, null, 0m, 0m, null),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ImportBankStatementAsync(
            ViewOnlyActor,
            new ImportBankStatementCommand(bank1.Id, "REF", new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 31), 0m, 0m, "Date,Description,Debit,Credit", null, null, null, null, null, null),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.RegisterChequeAsync(
            ViewOnlyActor,
            new RegisterChequeCommand(bank1.Id, ChequeDirection.Issued, "UNAUTH-1", null, null, new DateOnly(2026, 10, 1), new DateOnly(2026, 10, 1), 10m, "JOD"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.TransitionChequeAsync(
            ViewOnlyActor,
            new TransitionChequeCommand(cheque.Id, Guid.NewGuid(), ChequeStatus.Deposited, new DateOnly(2026, 10, 1), null, null, null, cheque.RowVersion),
            CancellationToken.None));

        // 3. Treasury.Reconcile required for reconciliation lifecycle
        await AssertPermissionDeniedAsync(() => service.StartReconciliationAsync(
            ManageWithoutReconcileOrPostActor,
            new StartBankReconciliationCommand(bank1.Id, 1, new DateOnly(2026, 10, 31)),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ApplyManualMatchAsync(
            ManageWithoutReconcileOrPostActor,
            new ApplyManualReconciliationMatchCommand(1, 1, [1L], null),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.FinalizeReconciliationAsync(
            ManageWithoutReconcileOrPostActor,
            new FinalizeBankReconciliationCommand(1, "AQID"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ReverseReconciliationAsync(
            ManageWithoutReconcileOrPostActor,
            new ReverseBankReconciliationCommand(1, "Reason", "AQID"),
            CancellationToken.None));

        // 4. Treasury.Post required for transfers, adjustments, reversals, and cheque clearing
        await AssertPermissionDeniedAsync(() => service.PostTransferAsync(
            ReconcileWithoutPostActor,
            new PostTreasuryTransferCommand(Guid.NewGuid(), bank1.Id, bank2.Id, new DateOnly(2026, 10, 1), 50.000m, 1m, "Unauthorized transfer"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ReverseTransferAsync(
            ReconcileWithoutPostActor,
            new ReverseTreasuryTransferCommand(1, Guid.NewGuid(), new DateOnly(2026, 10, 2), "Reason", "AQID"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.PostAdjustmentAsync(
            ReconcileWithoutPostActor,
            new PostTreasuryAdjustmentCommand(Guid.NewGuid(), bank1.Id, BankChargesExpenseGlId, TreasuryAdjustmentKind.BankCharge, new DateOnly(2026, 10, 1), 5.000m, 1m, "Unauthorized fee"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.ReverseAdjustmentAsync(
            ReconcileWithoutPostActor,
            new ReverseTreasuryAdjustmentCommand(1, Guid.NewGuid(), new DateOnly(2026, 10, 2), "Reason", "AQID"),
            CancellationToken.None));
        await AssertPermissionDeniedAsync(() => service.TransitionChequeAsync(
            ReconcileWithoutPostActor,
            new TransitionChequeCommand(cheque.Id, Guid.NewGuid(), ChequeStatus.Cleared, new DateOnly(2026, 10, 1), ClearingOffsetGlId, null, null, cheque.RowVersion),
            CancellationToken.None));
    }

    private static async Task AssertPermissionDeniedAsync(Func<Task> action)
    {
        var ex = await Assert.ThrowsAsync<TreasuryDomainException>(action);
        Assert.Equal(TreasuryService.PermissionDeniedErrorCode, ex.ErrorCode);
    }

    private static (InMemoryTreasuryStore Store, TreasuryService Service) CreateHarness()
    {
        var store = new InMemoryTreasuryStore();
        var service = new TreasuryService(store, TimeProvider.System);
        return (store, service);
    }

    private static Task<TreasuryAccountView> CreateJodBankAccountAsync(
        TreasuryService service,
        string code,
        long glAccountId) =>
        service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                code,
                $"Bank Account {code}",
                TreasuryAccountKind.BankAccount,
                glAccountId,
                "JOD",
                "Arab Bank",
                $"JO94CBJO0010000000000131{glAccountId:D6}",
                "ARABJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);

    [Fact]
    public async Task CrossForeignCurrencyTransferAppliesDistinctSourceAndDestinationExchangeRates()
    {
        var (store, service) = CreateHarness();
        var usdBank = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-USD-XFX",
                "USD Bank",
                TreasuryAccountKind.BankAccount,
                BankUsdGlId,
                "USD",
                "Arab Bank",
                "JO94CBJO0010000000000131999001",
                "ARABJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);
        var eurBank = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-EUR-XFX",
                "EUR Bank",
                TreasuryAccountKind.BankAccount,
                BankEurGlId,
                "EUR",
                "Arab Bank",
                "JO94CBJO0010000000000131999002",
                "ARABJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);

        // Missing destination exchange rate with no registered ExchangeRateRecord must fail closed
        var missingDestRateEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.PostTransferAsync(
                FullAccessActor,
                new PostTreasuryTransferCommand(
                    Guid.NewGuid(),
                    usdBank.Id,
                    eurBank.Id,
                    new DateOnly(2026, 6, 15),
                    1000.00m,
                    0.709m,
                    "USD to EUR without destination rate"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.DestinationExchangeRateRequiredErrorCode, missingDestRateEx.ErrorCode);

        // 1,000 USD @ 0.709 = 709.000 JOD; 709.000 / 0.770 = 920.7792... => 920.78 EUR
        var transfer = await service.PostTransferAsync(
            FullAccessActor,
            new PostTreasuryTransferCommand(
                Guid.NewGuid(),
                usdBank.Id,
                eurBank.Id,
                new DateOnly(2026, 6, 15),
                1000.00m,
                0.709m,
                "USD to EUR cross-currency transfer",
                DestinationExchangeRate: 0.770m),
            CancellationToken.None);

        Assert.Equal(709.000m, transfer.BaseAmount);
        var metadata = Assert.Single(store.TransferMetadata, m => m.TransferId == transfer.Id);
        Assert.Equal(920.78m, metadata.DestinationAmount);
        Assert.Equal(0.770m, metadata.DestinationExchangeRate);
    }

    [Fact]
    public async Task BaseCurrencyTransferAndAdjustmentRejectNonUnitExchangeRateAndForeignMismatch()
    {
        var (store, service) = CreateHarness();
        var bank1 = await CreateJodBankAccountAsync(service, "BNK-FX1", BankJodGlId);
        var bank2 = await CreateJodBankAccountAsync(service, "BNK-FX2", BankJod2GlId);
        var usdBank = await service.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-USD-RATE",
                "USD Bank",
                TreasuryAccountKind.BankAccount,
                BankUsdGlId,
                "USD",
                "Arab Bank",
                "JO94CBJO0010000000000131999003",
                "ARABJOAX",
                0m,
                0m,
                null),
            CancellationToken.None);

        var baseTransferEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.PostTransferAsync(
                FullAccessActor,
                new PostTreasuryTransferCommand(
                    Guid.NewGuid(),
                    bank1.Id,
                    bank2.Id,
                    new DateOnly(2026, 6, 15),
                    100.000m,
                    2.0m,
                    "Invalid base transfer rate"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.BaseCurrencyRateMustBeOneErrorCode, baseTransferEx.ErrorCode);

        var baseAdjEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostTreasuryAdjustmentCommand(
                    Guid.NewGuid(),
                    bank1.Id,
                    BankChargesExpenseGlId,
                    TreasuryAdjustmentKind.BankCharge,
                    new DateOnly(2026, 6, 15),
                    10.000m,
                    1.5m,
                    "Invalid base adjustment rate"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.BaseCurrencyRateMustBeOneErrorCode, baseAdjEx.ErrorCode);

        store.SetExchangeRate("USD", 0.709m);

        var foreignMismatchEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.PostTransferAsync(
                FullAccessActor,
                new PostTreasuryTransferCommand(
                    Guid.NewGuid(),
                    usdBank.Id,
                    bank1.Id,
                    new DateOnly(2026, 6, 15),
                    100.00m,
                    0.750m,
                    "Mismatched USD rate"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.ExchangeRateMismatchErrorCode, foreignMismatchEx.ErrorCode);
    }

    [Fact]
    public async Task TreasuryAdjustmentAndChequeClearingRejectControlAccountsWithoutParty()
    {
        var (_, service) = CreateHarness();
        var bank = await CreateJodBankAccountAsync(service, "BNK-CTRL", BankJodGlId);

        var adjEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.PostAdjustmentAsync(
                FullAccessActor,
                new PostTreasuryAdjustmentCommand(
                    Guid.NewGuid(),
                    bank.Id,
                    ArControlGlId,
                    TreasuryAdjustmentKind.BankCharge,
                    new DateOnly(2026, 6, 15),
                    25.000m,
                    1m,
                    "Control account adjustment"),
                CancellationToken.None));
        Assert.Equal(TreasuryService.ControlAccountNotAllowedErrorCode, adjEx.ErrorCode);

        var cheque = await service.RegisterChequeAsync(
            FullAccessActor,
            new RegisterChequeCommand(
                bank.Id,
                ChequeDirection.Received,
                "CHQ-NOPARTY-01",
                PartyId: null,
                VoucherId: null,
                IssueDate: new DateOnly(2026, 6, 1),
                MaturityDate: new DateOnly(2026, 6, 10),
                Amount: 100.000m,
                CurrencyCode: "JOD"),
            CancellationToken.None);

        var deposited = await service.TransitionChequeAsync(
            FullAccessActor,
            new TransitionChequeCommand(
                cheque.Id,
                Guid.Empty,
                ChequeStatus.Deposited,
                new DateOnly(2026, 6, 5),
                OffsetAccountId: null,
                Reason: null,
                ReplacementChequeNumber: null,
                cheque.RowVersion),
            CancellationToken.None);

        var chequeEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            service.TransitionChequeAsync(
                FullAccessActor,
                new TransitionChequeCommand(
                    deposited.Id,
                    Guid.NewGuid(),
                    ChequeStatus.Cleared,
                    new DateOnly(2026, 6, 10),
                    OffsetAccountId: ArControlGlId,
                    Reason: null,
                    ReplacementChequeNumber: null,
                    deposited.RowVersion),
                CancellationToken.None));
        Assert.Equal(TreasuryService.PartyRequiredForControlAccountErrorCode, chequeEx.ErrorCode);
    }

    private static string BuildCsv(
        params (string Date, string Description, string Reference, string Debit, string Credit, string Balance)[] rows)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Date,Description,Reference,Debit,Credit,Balance");
        foreach (var row in rows)
        {
            sb.AppendLine(
                CultureInfo.InvariantCulture,
                $"{row.Date},{row.Description},{row.Reference},{row.Debit},{row.Credit},{row.Balance}");
        }

        return sb.ToString();
    }

    private sealed record PostedJournalRecord(
        long JournalEntryId,
        DateOnly PostingDate,
        long DebitGlAccountId,
        long CreditGlAccountId,
        decimal DebitBaseAmount,
        decimal CreditBaseAmount,
        string Description);

    [Fact]
    public async Task PostAdjustmentRequiresWorkflowApprovalWhenPolicyIsActive()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryTreasuryStore();
        var setupService = new TreasuryService(store, TimeProvider.System);

        var bank = await setupService.CreateAccountAsync(
            FullAccessActor,
            new CreateTreasuryAccountCommand(
                "BNK-WF-01",
                "Workflow Governed Bank",
                TreasuryAccountKind.BankAccount,
                BankJodGlId,
                "JOD",
                "Arab Bank",
                "JO00ARAB0001",
                null,
                0m,
                0m,
                null),
            ct);

        var policy = new WorkflowPolicyDefinition(
            TreasuryService.AdjustmentWorkflowPolicyKey,
            TreasuryService.AccountWorkflowSubjectType,
            RequireMakerCheckerSeparation: true,
            [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])]);

        var adjustmentDate = new DateOnly(2026, 2, 10);
        var command = new PostTreasuryAdjustmentCommand(
            Guid.NewGuid(),
            bank.Id,
            BankChargesExpenseGlId,
            TreasuryAdjustmentKind.BankCharge,
            adjustmentDate,
            25.000m,
            1m,
            "Monthly bank fee requiring approval");

        var blockedService = new TreasuryService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubTreasuryWorkflowStore(policy, null)));

        var ex = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
            blockedService.PostAdjustmentAsync(FullAccessActor, command, ct));
        Assert.Equal(TreasuryService.WorkflowApprovalRequiredErrorCode, ex.ErrorCode);

        var binding = TreasuryService.BuildAdjustmentWorkflowBinding(
            bank.Id,
            BankChargesExpenseGlId,
            TreasuryAdjustmentKind.BankCharge,
            adjustmentDate,
            25.000m);
        var approvedSnapshot = new WorkflowSnapshot(
            Id: 501,
            CompanyId: CompanyId,
            PolicyKey: TreasuryService.AdjustmentWorkflowPolicyKey,
            SubjectType: TreasuryService.AccountWorkflowSubjectType,
            SubjectId: bank.Id,
            State: WorkflowState.Approved,
            Amount: 25.000m,
            MakerUserId: UserId,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

        var approvedService = new TreasuryService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubTreasuryWorkflowStore(policy, approvedSnapshot)));

        var posted = await approvedService.PostAdjustmentAsync(FullAccessActor, command, ct);
        Assert.Equal("Posted", posted.Status);
        Assert.Equal(25.000m, posted.Amount);
    }

    private sealed class StubTreasuryWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string policyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);
        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string policyKey, string subjectType, long subjectId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);
        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);
        public Task<WorkflowStoreWriteResult> SubmitAsync(long companyId, Guid correlationId, DateTime occurredAtUtc, WorkflowSubmissionMutation mutation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryTreasuryStore : ITreasuryStore
    {
        private long _nextId = 1;
        private long _nextJournalId = 90000;
        private long _rowVersionSeq = 1;

        private readonly Dictionary<string, TreasuryCurrencyInfo> _currencies = new(StringComparer.OrdinalIgnoreCase)
        {
            ["JOD"] = new("JOD", 3, true),
            ["USD"] = new("USD", 2, true),
            ["EUR"] = new("EUR", 2, true)
        };

        private readonly Dictionary<long, TreasuryGlAccountInfo> _glAccounts = new()
        {
            [BankJodGlId] = new(BankJodGlId, "1111", "Main Bank JOD", true, true, false, false, true, false),
            [BankJod2GlId] = new(BankJod2GlId, "1112", "Secondary Bank JOD", true, true, false, false, true, false),
            [BankUsdGlId] = new(BankUsdGlId, "1113", "Main Bank USD", true, true, false, false, true, false),
            [CashboxJodGlId] = new(CashboxJodGlId, "1101", "Main Cashbox JOD", true, true, false, false, false, true),
            [PettyCashJodGlId] = new(PettyCashJodGlId, "1102", "HQ Petty Cash JOD", true, true, false, false, false, true),
            [BankChargesExpenseGlId] = new(BankChargesExpenseGlId, "5210", "Bank Charges Expense", true, true, false, false, false, false),
            [BankInterestIncomeGlId] = new(BankInterestIncomeGlId, "4210", "Bank Interest Income", true, true, false, false, false, false),
            [ClearingOffsetGlId] = new(ClearingOffsetGlId, "2110", "Cheques Clearing Control", true, true, false, false, false, false),
            [BankEurGlId] = new(BankEurGlId, "1114", "Main Bank EUR", true, true, false, false, true, false),
            [ArControlGlId] = new(ArControlGlId, "1201", "Accounts Receivable Control", true, true, true, true, false, false)
        };

        private readonly Dictionary<long, TreasuryAccountRecord> _accounts = [];
        private readonly Dictionary<long, BankStatementImportRecord> _statementImports = [];
        private readonly Dictionary<long, List<BankStatementLineRecord>> _statementLinesByImport = [];
        private readonly Dictionary<long, BankReconciliationRecord> _reconciliations = [];
        private readonly Dictionary<long, List<BankReconciliationMatchRecord>> _matchesByReconciliation = [];
        private readonly Dictionary<long, List<MutableBookLine>> _bookLinesByGlAccount = [];
        private readonly Dictionary<long, ChequeRegisterRecord> _cheques = [];
        private readonly Dictionary<long, TreasuryTransferRecord> _transfers = [];
        private readonly Dictionary<Guid, long> _transferByCommandId = [];
        private readonly Dictionary<long, TreasuryAdjustmentRecord> _adjustments = [];
        private readonly Dictionary<Guid, long> _adjustmentByCommandId = [];
        private readonly List<TreasuryOpenDocumentData> _openDocuments = [];
        private readonly Dictionary<string, decimal> _latestRatesToBase = new(StringComparer.OrdinalIgnoreCase);

        public List<PostedJournalRecord> PostedJournals { get; } = [];

        public void SeedBookLine(
            long glAccountId,
            long journalEntryLineId,
            long journalEntryId,
            DateOnly postingDate,
            decimal signedAmount,
            string? referenceNo,
            string description)
        {
            if (!_bookLinesByGlAccount.TryGetValue(glAccountId, out var list))
            {
                list = [];
                _bookLinesByGlAccount[glAccountId] = list;
            }

            list.Add(new MutableBookLine(
                journalEntryLineId,
                journalEntryId,
                postingDate,
                signedAmount,
                referenceNo,
                description));
        }

        public void SeedOpenDocument(TreasuryOpenDocumentData doc) => _openDocuments.Add(doc);

        public void SetExchangeRate(string currencyCode, decimal rateToBase) =>
            _latestRatesToBase[currencyCode.Trim().ToUpperInvariant()] = rateToBase;

        public Task<TreasuryCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<TreasuryCompanyContext?>(
                companyId == CompanyId ? new TreasuryCompanyContext(CompanyId, "JOD", 3) : null);

        public Task<TreasuryCurrencyInfo?> GetCurrencyAsync(long companyId, string currencyCode, CancellationToken cancellationToken) =>
            Task.FromResult(_currencies.TryGetValue(currencyCode, out var info) ? info : null);

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(_latestRatesToBase.TryGetValue(transactionCurrencyCode, out var rate) ? (decimal?)rate : null);

        public Task<TreasuryGlAccountInfo?> GetGlAccountAsync(long companyId, long glAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(_glAccounts.TryGetValue(glAccountId, out var info) ? info : null);

        public Task<TreasuryAccountRecord?> GetTreasuryAccountByIdAsync(long companyId, long treasuryAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(
                _accounts.TryGetValue(treasuryAccountId, out var account) && account.CompanyId == companyId
                    ? account
                    : null);

        public Task<TreasuryAccountRecord?> GetTreasuryAccountByGlAccountIdAsync(long companyId, long glAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(_accounts.Values.SingleOrDefault(a => a.CompanyId == companyId && a.GlAccountId == glAccountId));

        public Task<IReadOnlyList<TreasuryAccountRecord>> ListTreasuryAccountsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<TreasuryAccountRecord>>(
                _accounts.Values.Where(a => a.CompanyId == companyId).OrderBy(a => a.Id).ToArray());

        public Task<TreasuryAccountRecord> CreateTreasuryAccountAsync(
            TreasuryAccountRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            record.Id = _nextId++;
            record.RowVersion = NextRowVersion();
            _accounts[record.Id] = record;
            return Task.FromResult(record);
        }

        public Task<DateOnly?> GetLastFinalizedStatementEndDateAsync(
            long companyId,
            long treasuryAccountId,
            CancellationToken cancellationToken)
        {
            var dates = _reconciliations.Values
                .Where(r => r.CompanyId == companyId
                            && r.TreasuryAccountId == treasuryAccountId
                            && (BankReconciliationStatus)r.Status == BankReconciliationStatus.Finalized)
                .Select(r => _statementImports[r.BankStatementImportId].StatementEndDate)
                .ToArray();

            return Task.FromResult<DateOnly?>(dates.Length == 0 ? null : dates.Max());
        }

        public Task<IReadOnlyList<string>> GetStatementFingerprintsAsync(
            long companyId,
            long treasuryAccountId,
            CancellationToken cancellationToken)
        {
            var fingerprints = _statementImports.Values
                .Where(i => i.CompanyId == companyId && i.TreasuryAccountId == treasuryAccountId)
                .Select(i => i.FingerprintSha256)
                .ToArray();
            return Task.FromResult<IReadOnlyList<string>>(fingerprints);
        }

        public Task<(BankStatementImportRecord Import, IReadOnlyList<BankStatementLineRecord> Lines)> ImportBankStatementAsync(
            BankStatementImportRecord importRecord,
            IReadOnlyList<BankStatementLineRecord> lines,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            importRecord.Id = _nextId++;
            importRecord.RowVersion = NextRowVersion();
            _statementImports[importRecord.Id] = importRecord;

            var savedLines = new List<BankStatementLineRecord>(lines.Count);
            foreach (var line in lines)
            {
                line.Id = _nextId++;
                line.BankStatementImportId = importRecord.Id;
                line.RowVersion = NextRowVersion();
                savedLines.Add(line);
            }

            _statementLinesByImport[importRecord.Id] = savedLines;
            return Task.FromResult((importRecord, (IReadOnlyList<BankStatementLineRecord>)savedLines));
        }

        public Task<BankStatementImportRecord?> GetBankStatementImportAsync(
            long companyId,
            long importId,
            CancellationToken cancellationToken) =>
            Task.FromResult(
                _statementImports.TryGetValue(importId, out var import) && import.CompanyId == companyId
                    ? import
                    : null);

        public Task<BankReconciliationRecord> StartReconciliationAsync(
            BankReconciliationRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            record.Id = _nextId++;
            record.RowVersion = NextRowVersion();
            _reconciliations[record.Id] = record;
            _matchesByReconciliation[record.Id] = [];
            return Task.FromResult(record);
        }

        public Task<TreasuryReconciliationBundle?> GetReconciliationBundleAsync(
            long companyId,
            long reconciliationId,
            CancellationToken cancellationToken)
        {
            if (!_reconciliations.TryGetValue(reconciliationId, out var rec) || rec.CompanyId != companyId)
            {
                return Task.FromResult<TreasuryReconciliationBundle?>(null);
            }

            var account = _accounts[rec.TreasuryAccountId];
            var import = _statementImports[rec.BankStatementImportId];
            var lines = _statementLinesByImport[rec.BankStatementImportId];
            var matches = _matchesByReconciliation[rec.Id];
            return Task.FromResult<TreasuryReconciliationBundle?>(
                new TreasuryReconciliationBundle(rec, account, import, lines, matches));
        }

        public Task<IReadOnlyList<TreasuryBookLineData>> GetBookLinesForReconciliationAsync(
            long companyId,
            long glAccountId,
            DateOnly upToDate,
            string accountCurrencyCode,
            string baseCurrencyCode,
            CancellationToken cancellationToken)
        {
            if (!_bookLinesByGlAccount.TryGetValue(glAccountId, out var lines))
            {
                return Task.FromResult<IReadOnlyList<TreasuryBookLineData>>([]);
            }

            var result = lines
                .Where(l => l.PostingDate <= upToDate)
                .Select(l => new TreasuryBookLineData(
                    l.JournalEntryLineId,
                    l.JournalEntryId,
                    l.PostingDate,
                    l.SignedAmount,
                    l.ReferenceNo,
                    l.Description,
                    l.IsMatched))
                .ToArray();
            return Task.FromResult<IReadOnlyList<TreasuryBookLineData>>(result);
        }

        public Task<decimal> GetGlBookBalanceAsync(
            long companyId,
            long glAccountId,
            DateOnly upToDate,
            string accountCurrencyCode,
            string baseCurrencyCode,
            CancellationToken cancellationToken)
        {
            if (!_bookLinesByGlAccount.TryGetValue(glAccountId, out var lines))
            {
                return Task.FromResult(0m);
            }

            return Task.FromResult(lines.Where(l => l.PostingDate <= upToDate).Sum(l => l.SignedAmount));
        }

        public Task<TreasuryReconciliationBundle> ApplyManualMatchAsync(
            long companyId,
            long reconciliationId,
            long statementLineId,
            IReadOnlyList<BankReconciliationMatchRecord> matches,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null,
            byte[]? expectedRowVersion = null)
        {
            var rec = _reconciliations[reconciliationId];
            var account = _accounts[rec.TreasuryAccountId];
            var statementLines = _statementLinesByImport[rec.BankStatementImportId];
            var targetStatementLine = statementLines.Single(l => l.Id == statementLineId);
            targetStatementLine.Status = (int)BankStatementLineStatus.Matched;
            targetStatementLine.RowVersion = NextRowVersion();

            var bookLines = _bookLinesByGlAccount[account.GlAccountId];
            var recMatches = _matchesByReconciliation[reconciliationId];

            foreach (var match in matches)
            {
                match.Id = _nextId++;
                recMatches.Add(match);
                var bookLine = bookLines.Single(b => b.JournalEntryLineId == match.JournalEntryLineId);
                bookLine.IsMatched = true;
            }

            rec.RowVersion = NextRowVersion();
            return Task.FromResult(new TreasuryReconciliationBundle(
                rec,
                account,
                _statementImports[rec.BankStatementImportId],
                statementLines,
                recMatches));
        }

        public Task<TreasuryReconciliationBundle> FinalizeReconciliationAsync(
            long companyId,
            long reconciliationId,
            decimal bookBalance,
            decimal statementClosingBalance,
            decimal outstandingDepositsTotal,
            decimal unpresentedChequesTotal,
            decimal difference,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset finalizedAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            var rec = _reconciliations[reconciliationId];
            EnsureRowVersionMatches(rec.RowVersion, expectedRowVersion);

            rec.BookBalance = bookBalance;
            rec.StatementClosingBalance = statementClosingBalance;
            rec.OutstandingDepositsTotal = outstandingDepositsTotal;
            rec.UnpresentedChequesTotal = unpresentedChequesTotal;
            rec.Difference = difference;
            rec.Status = (int)BankReconciliationStatus.Finalized;
            rec.FinalizedAtUtc = finalizedAtUtc;
            rec.FinalizedByUserId = userId;
            rec.UpdatedAtUtc = finalizedAtUtc;
            rec.RowVersion = NextRowVersion();

            return Task.FromResult(new TreasuryReconciliationBundle(
                rec,
                _accounts[rec.TreasuryAccountId],
                _statementImports[rec.BankStatementImportId],
                _statementLinesByImport[rec.BankStatementImportId],
                _matchesByReconciliation[rec.Id]));
        }

        public Task<TreasuryReconciliationBundle> ReverseReconciliationAsync(
            long companyId,
            long reconciliationId,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset reversedAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            var rec = _reconciliations[reconciliationId];
            EnsureRowVersionMatches(rec.RowVersion, expectedRowVersion);

            var account = _accounts[rec.TreasuryAccountId];
            var statementLines = _statementLinesByImport[rec.BankStatementImportId];
            var recMatches = _matchesByReconciliation[rec.Id];

            foreach (var match in recMatches)
            {
                var stLine = statementLines.SingleOrDefault(l => l.Id == match.BankStatementLineId);
                if (stLine is not null)
                {
                    stLine.Status = (int)BankStatementLineStatus.Unmatched;
                    stLine.RowVersion = NextRowVersion();
                }

                if (_bookLinesByGlAccount.TryGetValue(account.GlAccountId, out var bookLines))
                {
                    var bookLine = bookLines.SingleOrDefault(b => b.JournalEntryLineId == match.JournalEntryLineId);
                    if (bookLine is not null)
                    {
                        bookLine.IsMatched = false;
                    }
                }
            }

            recMatches.Clear();
            rec.Status = (int)BankReconciliationStatus.Reversed;
            rec.UpdatedAtUtc = reversedAtUtc;
            rec.RowVersion = NextRowVersion();

            return Task.FromResult(new TreasuryReconciliationBundle(
                rec,
                account,
                _statementImports[rec.BankStatementImportId],
                statementLines,
                recMatches));
        }

        public Task<ChequeRegisterRecord> RegisterChequeAsync(
            ChequeRegisterRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            record.Id = _nextId++;
            record.RowVersion = NextRowVersion();
            _cheques[record.Id] = record;
            return Task.FromResult(record);
        }

        public Task<ChequeRegisterRecord?> GetChequeByIdAsync(long companyId, long chequeId, CancellationToken cancellationToken) =>
            Task.FromResult(
                _cheques.TryGetValue(chequeId, out var cheque) && cheque.CompanyId == companyId
                    ? cheque
                    : null);

        public Task<IReadOnlyList<ChequeRegisterRecord>> ListChequesAsync(
            long companyId,
            long? treasuryAccountId,
            ChequeStatus? status,
            CancellationToken cancellationToken)
        {
            var query = _cheques.Values.Where(c => c.CompanyId == companyId);
            if (treasuryAccountId.HasValue)
            {
                query = query.Where(c => c.TreasuryAccountId == treasuryAccountId.Value);
            }

            if (status.HasValue)
            {
                query = query.Where(c => c.Status == (int)status.Value);
            }

            return Task.FromResult<IReadOnlyList<ChequeRegisterRecord>>(query.OrderBy(c => c.Id).ToArray());
        }

        public Task<ChequeRegisterRecord> TransitionChequeAsync(
            long companyId,
            long chequeId,
            Guid commandId,
            ChequeStatus targetStatus,
            DateOnly actionDate,
            long? offsetAccountId,
            string? reason,
            string? replacementChequeNumber,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            var cheque = _cheques[chequeId];
            EnsureRowVersionMatches(cheque.RowVersion, expectedRowVersion);

            cheque.Status = (int)targetStatus;
            cheque.UpdatedAtUtc = occurredAtUtc;
            cheque.RowVersion = NextRowVersion();

            if (targetStatus == ChequeStatus.Bounced)
            {
                cheque.BounceReason = reason;
            }
            else if (targetStatus == ChequeStatus.Cleared && offsetAccountId.HasValue)
            {
                var account = _accounts[cheque.TreasuryAccountId];
                var journalId = ++_nextJournalId;
                cheque.ClearingJournalEntryId = journalId;

                var isReceived = (ChequeDirection)cheque.Direction == ChequeDirection.Received;
                PostedJournals.Add(new PostedJournalRecord(
                    journalId,
                    actionDate,
                    isReceived ? account.GlAccountId : offsetAccountId.Value,
                    isReceived ? offsetAccountId.Value : account.GlAccountId,
                    cheque.Amount,
                    cheque.Amount,
                    $"Cheque clearing {cheque.ChequeNumber}"));
            }

            return Task.FromResult(cheque);
        }

        public List<(long TransferId, decimal DestinationAmount, decimal? DestinationExchangeRate, long? FxGainLossAccountId)> TransferMetadata { get; } = [];

        public Task<TreasuryTransferRecord> PostTransferAsync(
            long companyId,
            Guid commandId,
            TreasuryAccountRecord sourceAccount,
            TreasuryAccountRecord destinationAccount,
            DateOnly transferDate,
            decimal sourceAmount,
            decimal destinationAmount,
            decimal exchangeRate,
            decimal baseAmount,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            decimal? destinationExchangeRate = null,
            long? fxGainLossAccountId = null)
        {
            if (_transferByCommandId.TryGetValue(commandId, out var existingId))
            {
                return Task.FromResult(_transfers[existingId]);
            }

            var journalId = ++_nextJournalId;
            PostedJournals.Add(new PostedJournalRecord(
                journalId,
                transferDate,
                destinationAccount.GlAccountId,
                sourceAccount.GlAccountId,
                baseAmount,
                baseAmount,
                description));

            var id = _nextId++;
            var record = new TreasuryTransferRecord
            {
                Id = id,
                CompanyId = companyId,
                TransferNumber = $"TRF-{id:D5}",
                SourceTreasuryAccountId = sourceAccount.Id,
                DestinationTreasuryAccountId = destinationAccount.Id,
                TransferDate = transferDate,
                SourceAmount = sourceAmount,
                SourceCurrencyCode = sourceAccount.CurrencyCode,
                ExchangeRate = exchangeRate,
                BaseAmount = baseAmount,
                JournalEntryId = journalId,
                Status = (int)TreasuryTransferStatus.Posted,
                Description = description,
                CreatedAtUtc = occurredAtUtc,
                UpdatedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };

            _transfers[id] = record;
            _transferByCommandId[commandId] = id;
            TransferMetadata.Add((id, destinationAmount, destinationExchangeRate, fxGainLossAccountId));
            return Task.FromResult(record);
        }

        public Task<TreasuryTransferRecord> ReverseTransferAsync(
            long companyId,
            long transferId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            if (!_transfers.TryGetValue(transferId, out var transfer) || transfer.CompanyId != companyId)
            {
                throw new TreasuryDomainException(TreasuryService.TransferNotFoundErrorCode, $"Transfer {transferId} not found.");
            }

            EnsureRowVersionMatches(transfer.RowVersion, expectedRowVersion);
            TreasuryTransferRules.EnsureValidTransition((TreasuryTransferStatus)transfer.Status, TreasuryTransferStatus.Reversed);

            var source = _accounts[transfer.SourceTreasuryAccountId];
            var dest = _accounts[transfer.DestinationTreasuryAccountId];
            var journalId = ++_nextJournalId;
            PostedJournals.Add(new PostedJournalRecord(
                journalId,
                reversalDate,
                source.GlAccountId,
                dest.GlAccountId,
                transfer.BaseAmount,
                transfer.BaseAmount,
                $"Reversal of {transfer.TransferNumber}: {reason}"));

            transfer.Status = (int)TreasuryTransferStatus.Reversed;
            transfer.UpdatedAtUtc = occurredAtUtc;
            transfer.RowVersion = NextRowVersion();
            return Task.FromResult(transfer);
        }

        public Task<TreasuryAdjustmentRecord> PostAdjustmentAsync(
            long companyId,
            Guid commandId,
            TreasuryAccountRecord account,
            long offsetAccountId,
            TreasuryAdjustmentKind kind,
            DateOnly adjustmentDate,
            decimal amount,
            decimal exchangeRate,
            decimal baseAmount,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            if (_adjustmentByCommandId.TryGetValue(commandId, out var existingId))
            {
                return Task.FromResult(_adjustments[existingId]);
            }

            var isInflow = kind is TreasuryAdjustmentKind.BankInterest or TreasuryAdjustmentKind.PettyCashReplenishment;
            var journalId = ++_nextJournalId;
            PostedJournals.Add(new PostedJournalRecord(
                journalId,
                adjustmentDate,
                isInflow ? account.GlAccountId : offsetAccountId,
                isInflow ? offsetAccountId : account.GlAccountId,
                baseAmount,
                baseAmount,
                description));

            var id = _nextId++;
            var record = new TreasuryAdjustmentRecord
            {
                Id = id,
                CompanyId = companyId,
                AdjustmentNumber = $"ADJ-{id:D5}",
                TreasuryAccountId = account.Id,
                OffsetAccountId = offsetAccountId,
                Kind = (int)kind,
                AdjustmentDate = adjustmentDate,
                Amount = amount,
                CurrencyCode = account.CurrencyCode,
                ExchangeRate = exchangeRate,
                BaseAmount = baseAmount,
                JournalEntryId = journalId,
                Status = (int)TreasuryTransferStatus.Posted,
                Description = description,
                CreatedAtUtc = occurredAtUtc,
                UpdatedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };

            _adjustments[id] = record;
            _adjustmentByCommandId[commandId] = id;
            return Task.FromResult(record);
        }

        public Task<TreasuryAdjustmentRecord> ReverseAdjustmentAsync(
            long companyId,
            long adjustmentId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            if (!_adjustments.TryGetValue(adjustmentId, out var adjustment) || adjustment.CompanyId != companyId)
            {
                throw new TreasuryDomainException(TreasuryService.AdjustmentNotFoundErrorCode, $"Adjustment {adjustmentId} not found.");
            }

            EnsureRowVersionMatches(adjustment.RowVersion, expectedRowVersion);
            TreasuryTransferRules.EnsureValidTransition((TreasuryTransferStatus)adjustment.Status, TreasuryTransferStatus.Reversed);

            var account = _accounts[adjustment.TreasuryAccountId];
            var wasInflow = (TreasuryAdjustmentKind)adjustment.Kind is TreasuryAdjustmentKind.BankInterest
                or TreasuryAdjustmentKind.PettyCashReplenishment;
            var journalId = ++_nextJournalId;
            PostedJournals.Add(new PostedJournalRecord(
                journalId,
                reversalDate,
                wasInflow ? adjustment.OffsetAccountId : account.GlAccountId,
                wasInflow ? account.GlAccountId : adjustment.OffsetAccountId,
                adjustment.BaseAmount,
                adjustment.BaseAmount,
                $"Reversal of {adjustment.AdjustmentNumber}: {reason}"));

            adjustment.Status = (int)TreasuryTransferStatus.Reversed;
            adjustment.UpdatedAtUtc = occurredAtUtc;
            adjustment.RowVersion = NextRowVersion();
            return Task.FromResult(adjustment);
        }

        public Task<TreasuryCashPositionData?> LoadCashPositionDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            if (companyId != CompanyId)
            {
                return Task.FromResult<TreasuryCashPositionData?>(null);
            }

            var accountBalances = _accounts.Values
                .Where(a => a.CompanyId == companyId && a.IsActive)
                .Select(a =>
                {
                    var balance = _bookLinesByGlAccount.TryGetValue(a.GlAccountId, out var lines)
                        ? lines.Where(l => l.PostingDate <= asOfDate).Sum(l => l.SignedAmount)
                        : 0m;
                    return new TreasuryAccountBalanceData(a, balance);
                })
                .ToArray();

            var activeCheques = _cheques.Values
                .Where(c => c.CompanyId == companyId && !ChequeLifecycleRules.IsTerminal((ChequeStatus)c.Status))
                .ToArray();

            var scales = _currencies.ToDictionary(kvp => kvp.Key, kvp => kvp.Value.Scale, StringComparer.OrdinalIgnoreCase);

            return Task.FromResult<TreasuryCashPositionData?>(new TreasuryCashPositionData(
                new TreasuryCompanyContext(CompanyId, "JOD", 3),
                accountBalances,
                activeCheques,
                _openDocuments.ToArray(),
                new Dictionary<string, decimal>(_latestRatesToBase, StringComparer.OrdinalIgnoreCase),
                scales));
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(++_rowVersionSeq);

        private static void EnsureRowVersionMatches(byte[] actual, byte[] expected)
        {
            if (!actual.SequenceEqual(expected))
            {
                throw new TreasuryDomainException(
                    TreasuryService.InvalidRowVersionErrorCode,
                    "Concurrency conflict: RowVersion does not match.");
            }
        }

        private sealed class MutableBookLine(
            long journalEntryLineId,
            long journalEntryId,
            DateOnly postingDate,
            decimal signedAmount,
            string? referenceNo,
            string description)
        {
            public long JournalEntryLineId { get; } = journalEntryLineId;
            public long JournalEntryId { get; } = journalEntryId;
            public DateOnly PostingDate { get; } = postingDate;
            public decimal SignedAmount { get; } = signedAmount;
            public string? ReferenceNo { get; } = referenceNo;
            public string Description { get; } = description;
            public bool IsMatched { get; set; }
        }
    }
}
