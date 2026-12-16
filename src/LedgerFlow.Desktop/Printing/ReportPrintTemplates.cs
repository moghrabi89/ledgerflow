using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class ReportPrintTemplates
{
    public static PrintLayoutDocument GeneralJournal(
        GeneralJournalPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var blocks = new PrintLayoutBlock[]
        {
            PeriodBlock(report.FromDate, report.ToDate),
            new PrintTableBlock(
            [
                new PrintTableColumn("Date", 0.85d),
                new PrintTableColumn("Journal", 1d),
                new PrintTableColumn("Source", 0.85d),
                new PrintTableColumn("Account", 1.7d),
                new PrintTableColumn("Party", 1.4d),
                new PrintTableColumn("Reference", 1.05d),
                new PrintTableColumn("Description", 1.8d),
                new PrintTableColumn("Debit", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Credit", 0.9d, TextAlignment.Right)
            ],
            report.Lines
                .Select(line => (IReadOnlyList<string>)
                [
                    Date(line.PostingDate),
                    line.JournalNo,
                    line.SourceType,
                    AccountDisplay(
                        line.AccountCode,
                        line.AccountNameEn,
                        line.AccountNameAr),
                    PartyDisplay(
                        line.PartyCode,
                        line.PartyNameEn,
                        line.PartyNameAr),
                    Display(line.ReferenceNo),
                    line.Description,
                    Money(line.Debit, model.Context),
                    Money(line.Credit, model.Context)
                ])
                .ToArray()),
            new PrintParagraphBlock("Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Total Debit", Money(report.TotalDebit, model.Context)),
                new PrintKeyValueItem("Total Credit", Money(report.TotalCredit, model.Context))
            ])
        };

        return Layout(
            model.Context,
            "General Journal",
            $"{Date(report.FromDate)} to {Date(report.ToDate)}",
            PrintPageProfiles.A4Landscape,
            applicationVersion,
            blocks,
            cultureName);
    }

    public static PrintLayoutDocument GeneralLedger(
        GeneralLedgerPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var blocks = LedgerLikeBlocks(
            report.AccountCode,
            report.AccountNameEn,
            report.AccountNameAr,
            report.NormalBalance,
            report.FromDate,
            report.ToDate,
            report.OpeningBalance,
            report.PeriodDebit,
            report.PeriodCredit,
            report.ClosingBalance,
            report.Lines,
            model.Context);

        return Layout(
            model.Context,
            "General Ledger",
            AccountDisplay(report.AccountCode, report.AccountNameEn, report.AccountNameAr),
            PrintPageProfiles.A4Portrait,
            applicationVersion,
            blocks,
            cultureName);
    }

    public static PrintLayoutDocument TrialBalance(
        TrialBalancePrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var blocks = new PrintLayoutBlock[]
        {
            PeriodBlock(report.FromDate, report.ToDate),
            new PrintTableBlock(
            [
                new PrintTableColumn("Account", 2d),
                new PrintTableColumn("Opening Dr", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Opening Cr", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Period Dr", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Period Cr", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Closing Dr", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Closing Cr", 0.9d, TextAlignment.Right)
            ],
            report.Rows
                .Select(row => (IReadOnlyList<string>)
                [
                    AccountDisplay(row.AccountCode, row.AccountNameEn, row.AccountNameAr),
                    Money(row.OpeningDebit, model.Context),
                    Money(row.OpeningCredit, model.Context),
                    Money(row.PeriodDebit, model.Context),
                    Money(row.PeriodCredit, model.Context),
                    Money(row.ClosingDebit, model.Context),
                    Money(row.ClosingCredit, model.Context)
                ])
                .ToArray()),
            new PrintParagraphBlock("Grand Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Opening Debit", Money(report.TotalOpeningDebit, model.Context)),
                new PrintKeyValueItem("Opening Credit", Money(report.TotalOpeningCredit, model.Context)),
                new PrintKeyValueItem("Period Debit", Money(report.TotalPeriodDebit, model.Context)),
                new PrintKeyValueItem("Period Credit", Money(report.TotalPeriodCredit, model.Context)),
                new PrintKeyValueItem("Closing Debit", Money(report.TotalClosingDebit, model.Context)),
                new PrintKeyValueItem("Closing Credit", Money(report.TotalClosingCredit, model.Context)),
                new PrintKeyValueItem("Difference", Money(report.Difference, model.Context))
            ])
        };

        return Layout(
            model.Context,
            "Trial Balance",
            $"{Date(report.FromDate)} to {Date(report.ToDate)}",
            PrintPageProfiles.A4Landscape,
            applicationVersion,
            blocks,
            cultureName);
    }

    public static PrintLayoutDocument AccountStatement(
        AccountStatementPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var blocks = LedgerLikeBlocks(
            report.AccountCode,
            report.AccountNameEn,
            report.AccountNameAr,
            report.NormalBalance,
            report.FromDate,
            report.ToDate,
            report.OpeningBalance,
            report.PeriodDebit,
            report.PeriodCredit,
            report.ClosingBalance,
            report.Lines,
            model.Context);

        return Layout(
            model.Context,
            "Account Statement",
            AccountDisplay(report.AccountCode, report.AccountNameEn, report.AccountNameAr),
            PrintPageProfiles.A4Portrait,
            applicationVersion,
            blocks,
            cultureName);
    }

    public static PrintLayoutDocument PartyStatement(
        PartyStatementPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var blocks = new PrintLayoutBlock[]
        {
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Statement Type", report.StatementType),
                new PrintKeyValueItem(
                    "Party",
                    PartyDisplay(report.PartyCode, report.PartyNameEn, report.PartyNameAr)),
                new PrintKeyValueItem("Party Type", report.PartyType),
                new PrintKeyValueItem("From", Date(report.FromDate)),
                new PrintKeyValueItem("To", Date(report.ToDate)),
                new PrintKeyValueItem("Opening", Balance(report.OpeningBalance, model.Context))
            ]),
            new PrintParagraphBlock("Transactions", PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn("Date", 0.85d),
                new PrintTableColumn("Journal", 1d),
                new PrintTableColumn("Account", 1.6d),
                new PrintTableColumn("Reference", 1d),
                new PrintTableColumn("Description", 1.75d),
                new PrintTableColumn("Debit", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Credit", 0.9d, TextAlignment.Right),
                new PrintTableColumn("Running", 1.05d, TextAlignment.Right)
            ],
            report.Lines
                .Select(line => (IReadOnlyList<string>)
                [
                    Date(line.PostingDate),
                    line.JournalNo,
                    AccountDisplay(line.AccountCode, line.AccountNameEn, line.AccountNameAr),
                    Display(line.ReferenceNo),
                    line.Description,
                    Money(line.Debit, model.Context),
                    Money(line.Credit, model.Context),
                    Balance(line.RunningBalance, model.Context)
                ])
                .ToArray()),
            new PrintParagraphBlock("Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Period Debit", Money(report.PeriodDebit, model.Context)),
                new PrintKeyValueItem("Period Credit", Money(report.PeriodCredit, model.Context)),
                new PrintKeyValueItem("Closing", Balance(report.ClosingBalance, model.Context))
            ])
        };

        return Layout(
            model.Context,
            $"{report.StatementType} Statement",
            PartyDisplay(report.PartyCode, report.PartyNameEn, report.PartyNameAr),
            PrintPageProfiles.A4Portrait,
            applicationVersion,
            blocks,
            cultureName);
    }

    public static PrintLayoutDocument Reconciliation(
        ControlAccountReconciliationPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ValidateContext(model.Context, applicationVersion);

        var report = model.Report;
        var isReceivable = string.Equals(
            report.ControlAccountType,
            "AccountsReceivable",
            StringComparison.Ordinal);
        var isPayable = string.Equals(
            report.ControlAccountType,
            "AccountsPayable",
            StringComparison.Ordinal);
        if (!isReceivable && !isPayable)
        {
            throw new InvalidOperationException(
                "Reconciliation print model contains an unsupported ControlAccountType.");
        }

        var title = isReceivable
            ? "Accounts Receivable Reconciliation"
            : "Accounts Payable Reconciliation";

        var blocks = new PrintLayoutBlock[]
        {
            new PrintTableBlock(
            [
                new PrintTableColumn("Account", 2d),
                new PrintTableColumn("Normal Balance", 1d),
                new PrintTableColumn("General Ledger", 1.25d, TextAlignment.Right),
                new PrintTableColumn("Subledger", 1.25d, TextAlignment.Right),
                new PrintTableColumn("Difference", 1d, TextAlignment.Right)
            ],
            report.Rows
                .Select(row => (IReadOnlyList<string>)
                [
                    AccountDisplay(row.AccountCode, row.AccountNameEn, row.AccountNameAr),
                    row.NormalBalance,
                    Balance(row.GeneralLedgerBalance, model.Context),
                    Balance(row.SubledgerBalance, model.Context),
                    Money(row.Difference, model.Context)
                ])
                .ToArray()),
            new PrintParagraphBlock("Reconciliation Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(
                    "General Ledger",
                    Balance(report.GeneralLedgerBalance, model.Context)),
                new PrintKeyValueItem(
                    "Subledger",
                    Balance(report.SubledgerBalance, model.Context)),
                new PrintKeyValueItem(
                    "Difference",
                    Money(report.Difference, model.Context))
            ])
        };

        return Layout(
            model.Context,
            title,
            report.ControlAccountType,
            PrintPageProfiles.A4Landscape,
            applicationVersion,
            blocks,
            cultureName);
    }

    private static IReadOnlyList<PrintLayoutBlock> LedgerLikeBlocks(
        string accountCode,
        string accountNameEn,
        string? accountNameAr,
        string normalBalance,
        DateOnly fromDate,
        DateOnly toDate,
        ReportBalanceResponse openingBalance,
        decimal periodDebit,
        decimal periodCredit,
        ReportBalanceResponse closingBalance,
        IReadOnlyList<GeneralLedgerLineResponse> lines,
        ReportPrintContextResponse context) =>
    [
        new PrintKeyValueBlock(
        [
            new PrintKeyValueItem(
                "Account",
                AccountDisplay(accountCode, accountNameEn, accountNameAr)),
            new PrintKeyValueItem("Normal Balance", normalBalance),
            new PrintKeyValueItem("From", Date(fromDate)),
            new PrintKeyValueItem("To", Date(toDate)),
            new PrintKeyValueItem("Opening", Balance(openingBalance, context))
        ]),
        new PrintParagraphBlock("Transactions", PrintParagraphRole.SectionHeading),
        new PrintTableBlock(
        [
            new PrintTableColumn("Date", 0.85d),
            new PrintTableColumn("Journal", 1d),
            new PrintTableColumn("Party", 1.35d),
            new PrintTableColumn("Reference", 1d),
            new PrintTableColumn("Description", 1.7d),
            new PrintTableColumn("Debit", 0.85d, TextAlignment.Right),
            new PrintTableColumn("Credit", 0.85d, TextAlignment.Right),
            new PrintTableColumn("Running", 1d, TextAlignment.Right)
        ],
        lines
            .Select(line => (IReadOnlyList<string>)
            [
                Date(line.PostingDate),
                line.JournalNo,
                PartyDisplay(line.PartyCode, line.PartyNameEn, line.PartyNameAr),
                Display(line.ReferenceNo),
                line.Description,
                Money(line.Debit, context),
                Money(line.Credit, context),
                Balance(line.RunningBalance, context)
            ])
            .ToArray()),
        new PrintParagraphBlock("Totals", PrintParagraphRole.SectionHeading),
        new PrintKeyValueBlock(
        [
            new PrintKeyValueItem("Period Debit", Money(periodDebit, context)),
            new PrintKeyValueItem("Period Credit", Money(periodCredit, context)),
            new PrintKeyValueItem("Closing", Balance(closingBalance, context))
        ])
    ];

    private static PrintKeyValueBlock PeriodBlock(DateOnly fromDate, DateOnly toDate) =>
        new(
        [
            new PrintKeyValueItem("From", Date(fromDate)),
            new PrintKeyValueItem("To", Date(toDate))
        ]);

    private static PrintLayoutDocument Layout(
        ReportPrintContextResponse context,
        string title,
        string subtitle,
        PrintPageProfile profile,
        string applicationVersion,
        IReadOnlyList<PrintLayoutBlock> blocks,
        string? cultureName) =>
        FinancialOutputLocalizer.Apply(
        new(
            context.CompanyNameEn,
            context.CompanyNameAr,
            title,
            subtitle,
            context.GeneratedAtUtc,
            $"User #{context.GeneratedByUserId.ToString(CultureInfo.InvariantCulture)}",
            applicationVersion,
            false,
            profile,
            blocks,
            $"Report:{context.ReportType}:{context.GeneratedAtUtc.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture)}"),
            context,
            cultureName);

    private static void ValidateContext(
        ReportPrintContextResponse context,
        string applicationVersion)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);

        if (!string.Equals(context.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            context.CurrencyScale != 3)
        {
            throw new InvalidOperationException(
                "Report templates require the approved JOD three-decimal print policy.");
        }
    }

    private static string Money(decimal value, ReportPrintContextResponse context) =>
        $"{value.ToString("0.000", CultureInfo.InvariantCulture)} {context.BaseCurrencyCode}";

    private static string Balance(
        ReportBalanceResponse balance,
        ReportPrintContextResponse context) =>
        $"{Money(balance.Amount, context)} {balance.Side}";

    private static string AccountDisplay(
        string code,
        string nameEn,
        string? nameAr) =>
        string.IsNullOrWhiteSpace(nameAr)
            ? $"{code} — {nameEn}"
            : $"{code} — {nameEn} / {nameAr}";

    private static string PartyDisplay(
        string? code,
        string? nameEn,
        string? nameAr)
    {
        if (string.IsNullOrWhiteSpace(code) && string.IsNullOrWhiteSpace(nameEn))
        {
            return "—";
        }

        var identity = string.IsNullOrWhiteSpace(code)
            ? nameEn ?? "—"
            : string.IsNullOrWhiteSpace(nameEn)
                ? code
                : $"{code} — {nameEn}";
        return string.IsNullOrWhiteSpace(nameAr)
            ? identity
            : $"{identity} / {nameAr}";
    }

    private static string Display(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string Date(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
