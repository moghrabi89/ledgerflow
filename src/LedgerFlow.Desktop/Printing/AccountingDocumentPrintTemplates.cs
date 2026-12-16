using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class AccountingDocumentPrintTemplates
{
    public static PrintLayoutDocument Voucher(
        VoucherDocumentPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);
        ValidateMoneyPolicy(model.Context);

        var isReceipt = string.Equals(
            model.VoucherType,
            "Receipt",
            StringComparison.Ordinal);
        var isPayment = string.Equals(
            model.VoucherType,
            "Payment",
            StringComparison.Ordinal);
        if (!isReceipt && !isPayment)
        {
            throw new InvalidOperationException(
                "Voucher print model contains an unsupported VoucherType.");
        }

        var title = isReceipt ? "Receipt Voucher" : "Payment Voucher";
        var counterpartyLabel = isReceipt ? "Received From" : "Paid To";
        var counterparty = model.PrimaryParty is not null
            ? PartyDisplay(model.PrimaryParty)
            : Display(model.CounterpartyName);

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock("Document", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Document Type", title),
                new PrintKeyValueItem("Official No", model.VoucherNo),
                new PrintKeyValueItem("Status", model.Status),
                new PrintKeyValueItem("Document Date", Date(model.DocumentDate)),
                new PrintKeyValueItem("Posting Date", Date(model.PostingDate)),
                new PrintKeyValueItem(counterpartyLabel, counterparty),
                new PrintKeyValueItem("Cash / Bank", AccountDisplay(model.CashBankAccount)),
                new PrintKeyValueItem("Payment Method", model.PaymentMethod),
                new PrintKeyValueItem("Reference", Display(model.ReferenceNo)),
                new PrintKeyValueItem("Description", Display(model.Description)),
                new PrintKeyValueItem("Amount", Money(model.Amount, model.Context)),
                new PrintKeyValueItem("Linked Journal", model.JournalNo)
            ]),
            new PrintParagraphBlock("Counterpart Allocation", PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn("Line", 0.55d, TextAlignment.Right),
                new PrintTableColumn("Account", 1.7d),
                new PrintTableColumn("Party", 1.4d),
                new PrintTableColumn("Description", 2d),
                new PrintTableColumn("Reference", 1.2d),
                new PrintTableColumn("Amount", 1d, TextAlignment.Right)
            ],
            model.Allocations
                .OrderBy(line => line.LineNo)
                .Select(line => (IReadOnlyList<string>)
                [
                    line.LineNo.ToString(CultureInfo.InvariantCulture),
                    AccountDisplay(line.Account),
                    line.Party is null ? "—" : PartyDisplay(line.Party),
                    Display(line.Description),
                    Display(line.ReferenceNo),
                    Money(line.Amount, model.Context)
                ])
                .ToArray()),
            new PrintParagraphBlock("Accounting Effect", PrintParagraphRole.SectionHeading),
            AccountingLines(model.AccountingLines, model.Context),
            new PrintParagraphBlock("Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Total Debit", Money(model.TotalDebit, model.Context)),
                new PrintKeyValueItem("Total Credit", Money(model.TotalCredit, model.Context))
            ]),
            new PrintParagraphBlock("Prepared / Posted / Printed", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(
                    "Prepared By",
                    $"{UserDisplay(model.PreparedBy)} at {Timestamp(model.PreparedAtUtc)}"),
                new PrintKeyValueItem(
                    "Posted By",
                    $"{UserDisplay(model.PostedBy)} at {Timestamp(model.PostedAtUtc)}"),
                new PrintKeyValueItem(
                    "Printed By",
                    $"{UserDisplay(model.Context.GeneratedBy)} at {Timestamp(model.Context.GeneratedAtUtc)}")
            ]),
            new PrintParagraphBlock(
                "Prepared By Signature: ____________________    Checked By: ____________________    Received By: ____________________",
                PrintParagraphRole.Emphasis)
        };

        return Layout(
            model.Context,
            title,
            model.VoucherNo,
            applicationVersion,
            blocks,
            $"Voucher:{model.VoucherId.ToString(CultureInfo.InvariantCulture)}:{model.VoucherNo}",
            new PrintAuditIdentity("Voucher", model.VoucherId, model.VoucherNo),
            cultureName);
    }

    public static PrintLayoutDocument Journal(
        JournalDocumentPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);
        ValidateMoneyPolicy(model.Context);

        var isReversal = string.Equals(model.JournalType, "Reversal", StringComparison.Ordinal);
        var title = isReversal ? "Reversal Journal" : "Journal Voucher";

        var documentItems = new List<PrintKeyValueItem>
        {
            new("Document Type", title),
            new("Official No", model.JournalNo),
            new("Journal Type", model.JournalType),
            new("Status", model.Status),
            new("Document Date", Date(model.DocumentDate)),
            new("Posting Date", Date(model.PostingDate)),
            new("Reference", Display(model.ReferenceNo)),
            new("Description", Display(model.Description))
        };

        if (isReversal)
        {
            documentItems.Add(
                new PrintKeyValueItem(
                    "Reversal of Journal ID",
                    model.ReversalOfJournalEntryId?.ToString(CultureInfo.InvariantCulture) ?? "—"));
            documentItems.Add(
                new PrintKeyValueItem(
                    "Reversal Reason",
                    Display(model.ReversalReason)));
        }

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock("Document", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(documentItems),
            new PrintParagraphBlock("Accounting Lines", PrintParagraphRole.SectionHeading),
            AccountingLines(model.AccountingLines, model.Context),
            new PrintParagraphBlock("Totals", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem("Total Debit", Money(model.TotalDebit, model.Context)),
                new PrintKeyValueItem("Total Credit", Money(model.TotalCredit, model.Context))
            ]),
            new PrintParagraphBlock("Prepared / Posted / Printed", PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(
                    "Prepared By",
                    $"{UserDisplay(model.PreparedBy)} at {Timestamp(model.PreparedAtUtc)}"),
                new PrintKeyValueItem(
                    "Posted By",
                    $"{UserDisplay(model.PostedBy)} at {Timestamp(model.PostedAtUtc)}"),
                new PrintKeyValueItem(
                    "Printed By",
                    $"{UserDisplay(model.Context.GeneratedBy)} at {Timestamp(model.Context.GeneratedAtUtc)}")
            ]),
            new PrintParagraphBlock(
                "Prepared By Signature: ____________________    Checked By: ____________________    Approved By: ____________________",
                PrintParagraphRole.Emphasis)
        };

        return Layout(
            model.Context,
            title,
            model.JournalNo,
            applicationVersion,
            blocks,
            $"Journal:{model.JournalEntryId.ToString(CultureInfo.InvariantCulture)}:{model.JournalNo}",
            new PrintAuditIdentity("JournalEntry", model.JournalEntryId, model.JournalNo),
            cultureName);
    }

    private static PrintTableBlock AccountingLines(
        IReadOnlyList<AccountingDocumentPrintLineResponse> lines,
        AccountingDocumentPrintContextResponse context) =>
        new(
        [
            new PrintTableColumn("Line", 0.5d, TextAlignment.Right),
            new PrintTableColumn("Account", 1.7d),
            new PrintTableColumn("Party", 1.35d),
            new PrintTableColumn("Description", 1.85d),
            new PrintTableColumn("Reference", 1.15d),
            new PrintTableColumn("Debit", 0.95d, TextAlignment.Right),
            new PrintTableColumn("Credit", 0.95d, TextAlignment.Right)
        ],
        lines
            .OrderBy(line => line.LineNo)
            .Select(line => (IReadOnlyList<string>)
            [
                line.LineNo.ToString(CultureInfo.InvariantCulture),
                AccountDisplay(line.Account),
                line.Party is null ? "—" : PartyDisplay(line.Party),
                Display(line.Description),
                Display(line.ReferenceNo),
                Money(line.Debit, context),
                Money(line.Credit, context)
            ])
            .ToArray());

    private static PrintLayoutDocument Layout(
        AccountingDocumentPrintContextResponse context,
        string title,
        string subtitle,
        string applicationVersion,
        IReadOnlyList<PrintLayoutBlock> blocks,
        string traceIdentity,
        PrintAuditIdentity auditIdentity,
        string? cultureName) =>
        FinancialOutputLocalizer.Apply(
        new(
            context.Company.CompanyNameEn,
            context.Company.CompanyNameAr,
            title,
            subtitle,
            context.GeneratedAtUtc,
            UserDisplay(context.GeneratedBy),
            applicationVersion,
            context.IsReprint,
            PrintPageProfiles.A4Portrait,
            blocks,
            traceIdentity,
            auditIdentity),
            context,
            cultureName);

    private static void ValidateMoneyPolicy(
        AccountingDocumentPrintContextResponse context)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Company);

        if (!string.Equals(
                context.Company.BaseCurrencyCode,
                "JOD",
                StringComparison.Ordinal) ||
            context.Company.CurrencyScale != 3)
        {
            throw new InvalidOperationException(
                "Accounting document templates require the approved JOD three-decimal print policy.");
        }
    }

    private static string Money(
        decimal value,
        AccountingDocumentPrintContextResponse context) =>
        $"{value.ToString("0.000", CultureInfo.InvariantCulture)} {context.Company.BaseCurrencyCode}";

    private static string AccountDisplay(DocumentPrintAccountResponse account) =>
        string.IsNullOrWhiteSpace(account.AccountNameAr)
            ? $"{account.AccountCode} — {account.AccountNameEn}"
            : $"{account.AccountCode} — {account.AccountNameEn} / {account.AccountNameAr}";

    private static string PartyDisplay(DocumentPrintPartyResponse party) =>
        string.IsNullOrWhiteSpace(party.PartyNameAr)
            ? $"{party.PartyCode} — {party.PartyNameEn}"
            : $"{party.PartyCode} — {party.PartyNameEn} / {party.PartyNameAr}";

    private static string UserDisplay(DocumentPrintUserResponse user) =>
        $"{user.DisplayName} (#{user.UserId.ToString(CultureInfo.InvariantCulture)})";

    private static string Display(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string Date(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Timestamp(DateTime value) =>
        value.ToUniversalTime().ToString("yyyy-MM-dd HH:mm:ss 'UTC'", CultureInfo.InvariantCulture);
}
