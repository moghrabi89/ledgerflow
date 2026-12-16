using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AccountingPrintTemplateTests
{
    [Fact]
    public void VoucherTemplateUsesServerTotalsAndThreeDecimalFormatting()
    {
        var context = DocumentContext("ReceiptVoucher");
        var accountCash = Account(110, "1110", "Cash", "النقدية");
        var accountAr = Account(120, "1120", "Accounts Receivable", "الذمم المدينة");
        var party = Party(500, "C0001", "Customer", "Al Noor Trading", "شركة النور للتجارة");

        var model = new VoucherDocumentPrintModelResponse(
            context,
            10,
            "Receipt",
            "RV-2026-000001",
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            "Posted",
            accountCash,
            party,
            "Al Noor Trading",
            "REC-10",
            "BankTransfer",
            "Customer receipt",
            500.000m,
            20,
            "RV-2026-000001",
            User(1, "Prepared User"),
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            User(2, "Posted User"),
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            [
                new VoucherAllocationPrintLineResponse(
                    1,
                    accountAr,
                    party,
                    "Allocation",
                    "INV-1",
                    499.999m)
            ],
            [
                new AccountingDocumentPrintLineResponse(
                    1,
                    accountCash,
                    null,
                    "Server line",
                    null,
                    1.000m,
                    0m),
                new AccountingDocumentPrintLineResponse(
                    2,
                    accountAr,
                    party,
                    "Server line",
                    null,
                    0m,
                    1.000m)
            ],
            500.000m,
            500.000m);

        var layout = AccountingDocumentPrintTemplates.Voucher(model, "0.1.0");

        Assert.Equal("Receipt Voucher", layout.Title);
        Assert.Equal("RV-2026-000001", layout.Subtitle);
        Assert.Same(PrintPageProfiles.A4Portrait, layout.PageProfile);

        var keyValues = layout.Blocks
            .OfType<PrintKeyValueBlock>()
            .SelectMany(block => block.Items)
            .ToArray();
        Assert.Contains(
            keyValues,
            item => item.Label == "Amount" && item.Value == "500.000 JOD");
        Assert.Contains(
            keyValues,
            item => item.Label == "Total Debit" && item.Value == "500.000 JOD");
        Assert.Contains(
            keyValues,
            item => item.Label == "Total Credit" && item.Value == "500.000 JOD");

        var tables = layout.Blocks.OfType<PrintTableBlock>().ToArray();
        Assert.Equal(2, tables.Length);
        Assert.Contains(
            tables.SelectMany(table => table.Rows).SelectMany(row => row),
            value => value == "499.999 JOD");
        Assert.Contains(
            tables.SelectMany(table => table.Rows).SelectMany(row => row),
            value => value == "1.000 JOD");
        Assert.Contains(
            tables.SelectMany(table => table.Rows).SelectMany(row => row),
            value => value.Contains("الذمم المدينة", StringComparison.Ordinal));
    }

    [Fact]
    public void ReversalJournalTemplatePreservesOriginalIdentityAndReason()
    {
        var context = DocumentContext("ReversalJournal");
        var cash = Account(110, "1110", "Cash", "النقدية");
        var model = new JournalDocumentPrintModelResponse(
            context,
            30,
            "RX-2026-000001",
            "Reversal",
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            "JV-2026-000100",
            "Reverse adjustment",
            "Posted",
            25,
            "Incorrect account classification",
            User(1, "Prepared User"),
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            User(2, "Posted User"),
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            [
                new AccountingDocumentPrintLineResponse(
                    1,
                    cash,
                    null,
                    "Reverse cash",
                    null,
                    0m,
                    100.000m)
            ],
            100.000m,
            100.000m);

        var layout = AccountingDocumentPrintTemplates.Journal(model, "0.1.0");

        Assert.Equal("Reversal Journal", layout.Title);
        var items = layout.Blocks
            .OfType<PrintKeyValueBlock>()
            .SelectMany(block => block.Items)
            .ToArray();
        Assert.Contains(
            items,
            item => item.Label == "Reversal of Journal ID" && item.Value == "25");
        Assert.Contains(
            items,
            item => item.Label == "Reversal Reason" &&
                    item.Value == "Incorrect account classification");
        Assert.Contains(
            items,
            item => item.Label == "Total Debit" && item.Value == "100.000 JOD");
    }

    [Fact]
    public void TrialBalanceTemplateUsesLandscapeAndServerGrandTotals()
    {
        var context = ReportContext("TrialBalance");
        var report = new TrialBalanceReportResponse(
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            10.000m,
            10.000m,
            200.000m,
            200.000m,
            125.000m,
            125.000m,
            0.000m,
            [
                new TrialBalanceRowResponse(
                    110,
                    "1110",
                    "Cash",
                    "النقدية",
                    "Debit",
                    1.000m,
                    0m,
                    2.000m,
                    0m,
                    3.000m,
                    0m)
            ]);

        var layout = ReportPrintTemplates.TrialBalance(
            new TrialBalancePrintModelResponse(context, report),
            "0.1.0");

        Assert.Same(PrintPageProfiles.A4Landscape, layout.PageProfile);
        var items = layout.Blocks
            .OfType<PrintKeyValueBlock>()
            .SelectMany(block => block.Items)
            .ToArray();
        Assert.Contains(
            items,
            item => item.Label == "Period Debit" && item.Value == "200.000 JOD");
        Assert.Contains(
            items,
            item => item.Label == "Difference" && item.Value == "0.000 JOD");

        var tableValues = layout.Blocks
            .OfType<PrintTableBlock>()
            .SelectMany(block => block.Rows)
            .SelectMany(row => row)
            .ToArray();
        Assert.Contains("2.000 JOD", tableValues);
        Assert.Contains(
            tableValues,
            value => value.Contains("النقدية", StringComparison.Ordinal));
    }

    [Fact]
    public void EveryReportPrintModelHasATemplateAdapter()
    {
        var generalJournalContext = ReportContext("GeneralJournal");
        var generalJournal = ReportPrintTemplates.GeneralJournal(
            new GeneralJournalPrintModelResponse(
                generalJournalContext,
                new GeneralJournalReportResponse(
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    0m,
                    0m,
                    [])),
            "0.1.0");

        var ledgerContext = ReportContext("GeneralLedger");
        var generalLedger = ReportPrintTemplates.GeneralLedger(
            new GeneralLedgerPrintModelResponse(
                ledgerContext,
                new GeneralLedgerReportResponse(
                    110,
                    "1110",
                    "Cash",
                    "النقدية",
                    "Debit",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    new ReportBalanceResponse(1m, "Debit"),
                    2m,
                    2m,
                    new ReportBalanceResponse(1m, "Debit"),
                    [])),
            "0.1.0");

        var accountContext = ReportContext("AccountStatement");
        var accountStatement = ReportPrintTemplates.AccountStatement(
            new AccountStatementPrintModelResponse(
                accountContext,
                new AccountStatementReportResponse(
                    110,
                    "1110",
                    "Cash",
                    "النقدية",
                    "Debit",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    new ReportBalanceResponse(0m, "Debit"),
                    0m,
                    0m,
                    new ReportBalanceResponse(0m, "Debit"),
                    [])),
            "0.1.0");

        var partyContext = ReportContext("CustomerStatement");
        var partyStatement = ReportPrintTemplates.PartyStatement(
            new PartyStatementPrintModelResponse(
                partyContext,
                new PartyStatementReportResponse(
                    "Customer",
                    500,
                    "C0001",
                    "Customer",
                    "Al Noor Trading",
                    "شركة النور للتجارة",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    new ReportBalanceResponse(0m, "Debit"),
                    0m,
                    0m,
                    new ReportBalanceResponse(0m, "Debit"),
                    [])),
            "0.1.0");

        var reconciliationContext = ReportContext("AccountsReceivableReconciliation");
        var reconciliation = ReportPrintTemplates.Reconciliation(
            new ControlAccountReconciliationPrintModelResponse(
                reconciliationContext,
                new ControlAccountReconciliationReportResponse(
                    "AccountsReceivable",
                    new ReportBalanceResponse(0m, "Debit"),
                    new ReportBalanceResponse(0m, "Debit"),
                    0m,
                    [])),
            "0.1.0");

        Assert.Equal("General Journal", generalJournal.Title);
        Assert.Equal("General Ledger", generalLedger.Title);
        Assert.Equal("Account Statement", accountStatement.Title);
        Assert.Equal("Customer Statement", partyStatement.Title);
        Assert.Equal("Accounts Receivable Reconciliation", reconciliation.Title);
        Assert.Same(PrintPageProfiles.A4Landscape, generalJournal.PageProfile);
        Assert.Same(PrintPageProfiles.A4Portrait, generalLedger.PageProfile);
        Assert.Same(PrintPageProfiles.A4Portrait, accountStatement.PageProfile);
        Assert.Same(PrintPageProfiles.A4Portrait, partyStatement.PageProfile);
        Assert.Same(PrintPageProfiles.A4Landscape, reconciliation.PageProfile);
    }

    [Fact]
    public void TemplateAdaptersRejectUnknownDocumentClassifications()
    {
        var voucher = new VoucherDocumentPrintModelResponse(
            DocumentContext("Voucher"),
            10,
            "Unknown",
            "XX-2026-000001",
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            "Posted",
            Account(110, "1110", "Cash", "النقدية"),
            null,
            null,
            null,
            "Cash",
            "Unsupported",
            1.000m,
            20,
            "XX-2026-000001",
            User(1, "Prepared User"),
            new DateTime(2026, 12, 7, 8, 0, 0, DateTimeKind.Utc),
            User(2, "Posted User"),
            new DateTime(2026, 12, 7, 8, 5, 0, DateTimeKind.Utc),
            [],
            [],
            1.000m,
            1.000m);

        Assert.Throws<InvalidOperationException>(
            () => AccountingDocumentPrintTemplates.Voucher(voucher, "0.1.0"));

        var reconciliation = new ControlAccountReconciliationPrintModelResponse(
            ReportContext("Reconciliation"),
            new ControlAccountReconciliationReportResponse(
                "Unknown",
                new ReportBalanceResponse(0m, "Zero"),
                new ReportBalanceResponse(0m, "Zero"),
                0m,
                []));

        Assert.Throws<InvalidOperationException>(
            () => ReportPrintTemplates.Reconciliation(reconciliation, "0.1.0"));
    }

    private static AccountingDocumentPrintContextResponse DocumentContext(string documentType) =>
        new(
            new DocumentPrintCompanyResponse(
                1,
                "LFT",
                "LedgerFlow Test Company",
                "شركة ليدجرفلو التجريبية",
                "TAX-1",
                "COMP-1",
                "JOD",
                3),
            documentType,
            new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc),
            User(3, "Print User"),
            false);

    private static ReportPrintContextResponse ReportContext(string reportType) =>
        new(
            1,
            "LFT",
            "LedgerFlow Test Company",
            "شركة ليدجرفلو التجريبية",
            "JOD",
            3,
            reportType,
            new DateTime(2026, 12, 7, 10, 30, 0, DateTimeKind.Utc),
            3);

    private static DocumentPrintAccountResponse Account(
        long id,
        string code,
        string nameEn,
        string nameAr) =>
        new(id, code, nameEn, nameAr);

    private static DocumentPrintPartyResponse Party(
        long id,
        string code,
        string type,
        string nameEn,
        string nameAr) =>
        new(id, code, type, nameEn, nameAr);

    private static DocumentPrintUserResponse User(long id, string displayName) =>
        new(id, displayName);
}
