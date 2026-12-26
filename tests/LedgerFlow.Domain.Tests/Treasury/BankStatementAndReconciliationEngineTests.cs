using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Domain.Tests.Treasury;

public sealed class BankStatementAndReconciliationEngineTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    private static readonly BankStatementColumnProfile StandardProfile = new(
        DateColumn: "ValueDate",
        DescriptionColumn: "Details",
        ReferenceColumn: "Ref",
        DebitColumn: "Withdrawal",
        CreditColumn: "Deposit",
        BalanceColumn: "Balance",
        DateFormat: "yyyy-MM-dd");

    [Fact]
    public void StatementParserNormalizesLinesValidatesArithmeticAndProducesDeterministicFingerprint()
    {
        var accountId = Guid.Parse("11111111-1111-1111-1111-111111111111");
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["ValueDate", "Details", "Ref", "Withdrawal", "Deposit", "Balance"],
            ["2026-12-02", "  Customer   Wire  ", " INV-101 ", "", "500.000", "1500.000"],
            ["2026-12-05", "Supplier Payment", "PV-22", "125.250", "", "1374.750"]
        ];

        var request = new BankStatementImportRequest(
            accountId,
            "JOD",
            3,
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            OpeningBalance: 1000.000m,
            ClosingBalance: 1374.750m,
            StandardProfile,
            rows,
            LastFinalizedStatementEndDate: new DateOnly(2026, 11, 30));

        var first = BankStatementParserRules.EnsureValidStatement(request);
        var second = BankStatementParserRules.EnsureValidStatement(request);

        Assert.Equal(2, first.Lines.Count);
        Assert.Equal("Customer Wire", first.Lines[0].Description);
        Assert.Equal("INV-101", first.Lines[0].Reference);
        Assert.Equal(500.000m, first.Lines[0].SignedAmount);
        Assert.Equal(-125.250m, first.Lines[1].SignedAmount);
        Assert.Equal(125.250m, first.TotalDebits);
        Assert.Equal(500.000m, first.TotalCredits);
        Assert.Equal(64, first.FingerprintSha256.Length);
        Assert.Equal(first.FingerprintSha256, second.FingerprintSha256);

        // Duplicate fingerprint detection
        var duplicateEval = BankStatementParserRules.ParseAndValidate(
            request with { ExistingFingerprints = [first.FingerprintSha256] });

        Assert.False(duplicateEval.IsValid);
        Assert.Equal(BankStatementParserRules.DuplicateStatementErrorCode, duplicateEval.ErrorCode);
    }

    [Fact]
    public void StatementParserRejectsStaleOrOverlappingPeriodAndArithmeticMismatch()
    {
        var accountId = Guid.NewGuid();
        IReadOnlyList<IReadOnlyList<string>> rows =
        [
            ["ValueDate", "Details", "Ref", "Withdrawal", "Deposit", "Balance"],
            ["2026-12-05", "Deposit", "DEP-1", "", "100.000", "1100.000"]
        ];

        var staleEval = BankStatementParserRules.ParseAndValidate(new BankStatementImportRequest(
            accountId,
            "JOD",
            3,
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            OpeningBalance: 1000.000m,
            ClosingBalance: 1100.000m,
            StandardProfile,
            rows,
            LastFinalizedStatementEndDate: new DateOnly(2026, 12, 1)));

        Assert.False(staleEval.IsValid);
        Assert.Equal(BankStatementParserRules.StaleStatementPeriodErrorCode, staleEval.ErrorCode);

        var mismatchEval = BankStatementParserRules.ParseAndValidate(new BankStatementImportRequest(
            accountId,
            "JOD",
            3,
            new DateOnly(2026, 12, 2),
            new DateOnly(2026, 12, 31),
            OpeningBalance: 1000.000m,
            ClosingBalance: 1100.500m,
            StandardProfile,
            rows,
            LastFinalizedStatementEndDate: new DateOnly(2026, 12, 1)));

        Assert.False(mismatchEval.IsValid);
        Assert.Equal(BankStatementParserRules.ArithmeticMismatchErrorCode, mismatchEval.ErrorCode);
    }

    [Fact]
    public void AutoMatchSuggestionsDetectExactOneToOneAndDeterministicManyToOneBatches()
    {
        var stmtExactId = Guid.Parse("00000000-0000-0000-0000-000000000001");
        var stmtBatchId = Guid.Parse("00000000-0000-0000-0000-000000000002");

        var bookExactId = Guid.Parse("00000000-0000-0000-0000-000000000101");
        var bookBatch1Id = Guid.Parse("00000000-0000-0000-0000-000000000102");
        var bookBatch2Id = Guid.Parse("00000000-0000-0000-0000-000000000103");
        var bookBatch3Id = Guid.Parse("00000000-0000-0000-0000-000000000104");

        var statements = new[]
        {
            new ReconciliationStatementLine(
                stmtExactId,
                new DateOnly(2026, 12, 10),
                -250.000m,
                "PV-778",
                "Supplier wire",
                BankStatementLineStatus.Unmatched),
            new ReconciliationStatementLine(
                stmtBatchId,
                new DateOnly(2026, 12, 12),
                600.000m,
                "BATCH-12",
                "POS Settlement Batch",
                BankStatementLineStatus.Unmatched)
        };

        var books = new[]
        {
            new ReconciliationBookLine(
                bookExactId,
                new DateOnly(2026, 12, 10),
                -250.000m,
                "PV-778",
                "Payment Voucher 778",
                IsMatched: false),
            new ReconciliationBookLine(
                bookBatch1Id,
                new DateOnly(2026, 12, 11),
                150.000m,
                "BATCH-12",
                "Receipt 1",
                IsMatched: false),
            new ReconciliationBookLine(
                bookBatch2Id,
                new DateOnly(2026, 12, 11),
                200.000m,
                "BATCH-12",
                "Receipt 2",
                IsMatched: false),
            new ReconciliationBookLine(
                bookBatch3Id,
                new DateOnly(2026, 12, 12),
                250.000m,
                "BATCH-12",
                "Receipt 3",
                IsMatched: false)
        };

        var suggestions = BankReconciliationEngine.SuggestMatches(statements, books);

        var oneToOne = Assert.Single(suggestions, s => s.MatchKind == ReconciliationMatchKind.OneToOne);
        Assert.Equal(stmtExactId, oneToOne.StatementLineId);
        Assert.Equal([bookExactId], oneToOne.BookLineIds);
        Assert.Equal(100, oneToOne.Score);
        Assert.Contains("1:1", oneToOne.EvidenceReason, StringComparison.Ordinal);

        var manyToOne = Assert.Single(suggestions, s => s.MatchKind == ReconciliationMatchKind.ManyToOne);
        Assert.Equal(stmtBatchId, manyToOne.StatementLineId);
        Assert.Equal([bookBatch1Id, bookBatch2Id, bookBatch3Id], manyToOne.BookLineIds);
        Assert.Equal(600.000m, manyToOne.MatchedAmount);
        Assert.Equal(92, manyToOne.Score);
        Assert.Contains("N:1", manyToOne.EvidenceReason, StringComparison.Ordinal);

        // Verify deterministic ordering across repeated runs with shuffled input
        var reversedSuggestions = BankReconciliationEngine.SuggestMatches(
            statements.Reverse().ToArray(),
            books.Reverse().ToArray());
        Assert.Equal(
            suggestions.Select(s => (s.StatementLineId, s.MatchKind, s.Score, string.Join(',', s.BookLineIds))),
            reversedSuggestions.Select(s => (s.StatementLineId, s.MatchKind, s.Score, string.Join(',', s.BookLineIds))));
    }

    [Fact]
    public void ManualMatchValidationRejectsDuplicateMatchesAndAmountMismatches()
    {
        var stmt = new ReconciliationStatementLine(
            Guid.NewGuid(),
            new DateOnly(2026, 12, 12),
            350.000m,
            "DEP-9",
            "Batch Deposit",
            BankStatementLineStatus.Unmatched);

        var book1 = new ReconciliationBookLine(
            Guid.NewGuid(),
            new DateOnly(2026, 12, 12),
            150.000m,
            "DEP-9",
            "RV-1",
            IsMatched: false);

        var book2 = new ReconciliationBookLine(
            Guid.NewGuid(),
            new DateOnly(2026, 12, 12),
            200.000m,
            "DEP-9",
            "RV-2",
            IsMatched: false);

        // Valid N:1 manual match
        BankReconciliationEngine.EnsureValidManualMatch(stmt, [book1, book2]);

        // Duplicate matched statement line
        var dupStmtEx = Assert.Throws<TreasuryDomainException>(() =>
            BankReconciliationEngine.EnsureValidManualMatch(
                stmt,
                [book1, book2],
                alreadyMatchedStatementLineIds: new HashSet<Guid> { stmt.StatementLineId }));
        Assert.Equal(BankReconciliationEngine.DuplicateMatchErrorCode, dupStmtEx.ErrorCode);

        // Duplicate matched book line
        var dupBookEx = Assert.Throws<TreasuryDomainException>(() =>
            BankReconciliationEngine.EnsureValidManualMatch(
                stmt,
                [book1 with { IsMatched = true }, book2]));
        Assert.Equal(BankReconciliationEngine.DuplicateMatchErrorCode, dupBookEx.ErrorCode);

        // Sum mismatch
        var mismatchEx = Assert.Throws<TreasuryDomainException>(() =>
            BankReconciliationEngine.EnsureValidManualMatch(
                stmt,
                [book1, book2 with { SignedAmount = 199.000m }]));
        Assert.Equal(BankReconciliationEngine.MatchAmountMismatchErrorCode, mismatchEx.ErrorCode);
    }

    [Fact]
    public void ReconciliationProofComputesZeroDifferenceCarryForwardAndRejectsUnbalancedProof()
    {
        var deposit = new ReconciliationCarryForwardItem(
            Guid.NewGuid(),
            ReconciliationCarryForwardKind.OutstandingDeposit,
            new DateOnly(2026, 12, 30),
            "DEP-99",
            "Late deposit in transit",
            300.000m);

        var cheque = new ReconciliationCarryForwardItem(
            Guid.NewGuid(),
            ReconciliationCarryForwardKind.UnpresentedCheque,
            new DateOnly(2026, 12, 28),
            "CHQ-55",
            "Supplier cheque not yet presented",
            120.000m);

        // Adjusted book = 1000 + 250 = 1250
        // Adjusted bank = 1070 + 300 - 120 = 1250
        var balancedProof = BankReconciliationEngine.EvaluateProof(
            openingBookBalance: 1000.000m,
            periodBookMovements: 250.000m,
            outstandingDeposits: [deposit],
            unpresentedCheques: [cheque],
            statementClosingBalance: 1070.000m,
            currencyScale: 3);

        Assert.True(balancedProof.IsBalanced);
        Assert.Equal(1250.000m, balancedProof.AdjustedBookBalance);
        Assert.Equal(1250.000m, balancedProof.AdjustedBankBalance);
        Assert.Equal(0.000m, balancedProof.Difference);
        Assert.Equal(2, balancedProof.CarryForwardItems.Count);
        Assert.Equal(cheque.ItemId, balancedProof.CarryForwardItems[0].ItemId);
        Assert.Equal(deposit.ItemId, balancedProof.CarryForwardItems[1].ItemId);

        BankReconciliationEngine.EnsureBalancedProof(balancedProof);

        var unbalancedProof = BankReconciliationEngine.EvaluateProof(
            openingBookBalance: 1000.000m,
            periodBookMovements: 250.000m,
            outstandingDeposits: [deposit],
            unpresentedCheques: [cheque],
            statementClosingBalance: 1065.000m,
            currencyScale: 3);

        Assert.False(unbalancedProof.IsBalanced);
        Assert.Equal(5.000m, unbalancedProof.Difference);

        var ex = Assert.Throws<TreasuryDomainException>(() =>
            BankReconciliationEngine.EnsureBalancedProof(unbalancedProof));
        Assert.Equal(BankReconciliationEngine.UnbalancedProofErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void CashPositionAndForecastCalculatesConsolidatedBalancesAndShortHorizonBuckets()
    {
        var asOf = new DateOnly(2026, 12, 1);
        var usdToJod = new ExchangeRateQuote("USD", "JOD", 0.709m, asOf, "CBJ-DAILY", "CBJ-2026-12-01");

        var accounts = new[]
        {
            new TreasuryAccountBalanceSnapshot(
                Guid.NewGuid(),
                "BANK-JOD",
                "JOD Operating Bank",
                TreasuryAccountKind.BankAccount,
                Jod,
                10_000.000m),
            new TreasuryAccountBalanceSnapshot(
                Guid.NewGuid(),
                "BANK-USD",
                "USD Operating Bank",
                TreasuryAccountKind.BankAccount,
                Usd,
                2_000.00m,
                usdToJod),
            new TreasuryAccountBalanceSnapshot(
                Guid.NewGuid(),
                "CASH-MAIN",
                "Main Cashbox",
                TreasuryAccountKind.Cashbox,
                Jod,
                1_500.000m),
            new TreasuryAccountBalanceSnapshot(
                Guid.NewGuid(),
                "PC-HQ",
                "HQ Petty Cash",
                TreasuryAccountKind.PettyCashFund,
                Jod,
                300.000m)
        };

        var pdcs = new[]
        {
            new ForecastChequeItem(
                Guid.NewGuid(),
                "PDC-R1",
                ChequeDirection.Received,
                ChequeStatus.Registered,
                asOf.AddDays(5),
                Jod,
                1_000.000m),
            new ForecastChequeItem(
                Guid.NewGuid(),
                "PDC-I1",
                ChequeDirection.Issued,
                ChequeStatus.Registered,
                asOf.AddDays(12),
                Jod,
                400.000m),
            // Terminal cheque must be excluded from forecast
            new ForecastChequeItem(
                Guid.NewGuid(),
                "PDC-CLEARED",
                ChequeDirection.Received,
                ChequeStatus.Cleared,
                asOf.AddDays(3),
                Jod,
                9_999.000m)
        };

        var openDocs = new[]
        {
            new ForecastOpenDocumentItem(
                Guid.NewGuid(),
                "INV-001",
                IsReceivable: true,
                asOf.AddDays(20),
                Usd,
                1_000.00m,
                usdToJod),
            new ForecastOpenDocumentItem(
                Guid.NewGuid(),
                "BILL-001",
                IsReceivable: false,
                asOf.AddDays(45),
                Jod,
                600.000m),
            new ForecastOpenDocumentItem(
                Guid.NewGuid(),
                "INV-002",
                IsReceivable: true,
                asOf.AddDays(80),
                Jod,
                500.000m),
            // Beyond 90-day horizon is excluded from short-horizon buckets
            new ForecastOpenDocumentItem(
                Guid.NewGuid(),
                "INV-003",
                IsReceivable: true,
                asOf.AddDays(120),
                Jod,
                800.000m)
        };

        var report = CashPositionAndForecastRules.Calculate(asOf, Jod, accounts, pdcs, openDocs);

        // Bank = 10000 + (2000 * 0.709 = 1418) = 11418
        Assert.Equal(11_418.000m, report.TotalBankBalanceBase);
        Assert.Equal(1_500.000m, report.TotalCashboxBalanceBase);
        Assert.Equal(300.000m, report.TotalPettyCashBalanceBase);
        Assert.Equal(13_218.000m, report.TotalConsolidatedBalanceBase);
        Assert.Equal(4, report.AccountPositions.Count);

        Assert.Equal([7, 14, 30, 60, 90], report.ForecastBuckets.Select(b => b.HorizonDays).ToArray());

        // 7-day bucket: +1000 PDC-R1 => 14218
        var b7 = report.ForecastBuckets[0];
        Assert.Equal(1_000.000m, b7.ReceivedPdcInflowsBase);
        Assert.Equal(14_218.000m, b7.ProjectedClosingBalanceBase);

        // 14-day bucket: -400 PDC-I1 => 13818
        var b14 = report.ForecastBuckets[1];
        Assert.Equal(400.000m, b14.IssuedPdcOutflowsBase);
        Assert.Equal(13_818.000m, b14.ProjectedClosingBalanceBase);

        // 30-day bucket: +709 AR (1000 USD * 0.709) => 14527
        var b30 = report.ForecastBuckets[2];
        Assert.Equal(709.000m, b30.OpenArInflowsBase);
        Assert.Equal(14_527.000m, b30.ProjectedClosingBalanceBase);

        // 60-day bucket: -600 AP => 13927
        var b60 = report.ForecastBuckets[3];
        Assert.Equal(600.000m, b60.OpenApOutflowsBase);
        Assert.Equal(13_927.000m, b60.ProjectedClosingBalanceBase);

        // 90-day bucket: +500 AR => 14427
        var b90 = report.ForecastBuckets[4];
        Assert.Equal(500.000m, b90.OpenArInflowsBase);
        Assert.Equal(14_427.000m, b90.ProjectedClosingBalanceBase);
    }
}
