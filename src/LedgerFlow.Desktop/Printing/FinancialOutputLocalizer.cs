using System.Globalization;
using System.Text.RegularExpressions;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static partial class FinancialOutputLocalizer
{
    public const string EnglishCultureName = "en-US";
    public const string ArabicCultureName = "ar-JO";

    private static readonly IReadOnlyDictionary<string, string> ArabicText =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["General Journal"] = "دفتر اليومية العام",
            ["General Ledger"] = "دفتر الأستاذ العام",
            ["Trial Balance"] = "ميزان المراجعة",
            ["Account Statement"] = "كشف حساب",
            ["Customer Statement"] = "كشف عميل",
            ["Supplier Statement"] = "كشف مورد",
            ["Accounts Receivable Reconciliation"] = "مطابقة الذمم المدينة",
            ["Accounts Payable Reconciliation"] = "مطابقة الذمم الدائنة",
            ["Receipt Voucher"] = "سند قبض",
            ["Payment Voucher"] = "سند صرف",
            ["Reversal Journal"] = "قيد عكسي",
            ["Journal Voucher"] = "سند قيد",
            ["Document"] = "المستند",
            ["Document Type"] = "نوع المستند",
            ["Official No"] = "الرقم الرسمي",
            ["Status"] = "الحالة",
            ["Document Date"] = "تاريخ المستند",
            ["Posting Date"] = "تاريخ الترحيل",
            ["Received From"] = "مستلم من",
            ["Paid To"] = "مدفوع إلى",
            ["Cash / Bank"] = "النقد / البنك",
            ["Payment Method"] = "طريقة الدفع",
            ["Reference"] = "المرجع",
            ["Description"] = "الوصف",
            ["Amount"] = "المبلغ",
            ["Linked Journal"] = "القيد المرتبط",
            ["Counterpart Allocation"] = "توزيع الطرف المقابل",
            ["Accounting Effect"] = "الأثر المحاسبي",
            ["Accounting Lines"] = "سطور القيد",
            ["Totals"] = "الإجماليات",
            ["Grand Totals"] = "الإجماليات الكلية",
            ["Reconciliation Totals"] = "إجماليات المطابقة",
            ["Prepared / Posted / Printed"] = "الإعداد / الترحيل / الطباعة",
            ["Prepared By"] = "أعده",
            ["Posted By"] = "رحله",
            ["Printed By"] = "طبعه",
            ["Reversal of Journal ID"] = "معرّف القيد المعكوس",
            ["Reversal Reason"] = "سبب العكس",
            ["Line"] = "السطر",
            ["Date"] = "التاريخ",
            ["Journal"] = "القيد",
            ["Source"] = "المصدر",
            ["Account"] = "الحساب",
            ["Party"] = "الطرف",
            ["Debit"] = "مدين",
            ["Credit"] = "دائن",
            ["Total Debit"] = "إجمالي المدين",
            ["Total Credit"] = "إجمالي الدائن",
            ["Opening Dr"] = "افتتاحي مدين",
            ["Opening Cr"] = "افتتاحي دائن",
            ["Period Dr"] = "حركة مدين",
            ["Period Cr"] = "حركة دائن",
            ["Closing Dr"] = "ختامي مدين",
            ["Closing Cr"] = "ختامي دائن",
            ["Opening Debit"] = "افتتاحي مدين",
            ["Opening Credit"] = "افتتاحي دائن",
            ["Period Debit"] = "حركة مدين",
            ["Period Credit"] = "حركة دائن",
            ["Closing Debit"] = "ختامي مدين",
            ["Closing Credit"] = "ختامي دائن",
            ["Difference"] = "الفرق",
            ["Statement Type"] = "نوع الكشف",
            ["Party Type"] = "نوع الطرف",
            ["From"] = "من",
            ["To"] = "إلى",
            ["Opening"] = "الرصيد الافتتاحي",
            ["Transactions"] = "الحركات",
            ["Running"] = "الرصيد الجاري",
            ["Closing"] = "الرصيد الختامي",
            ["Normal Balance"] = "طبيعة الرصيد",
            ["Subledger"] = "دفتر الأستاذ المساعد",
            ["Customer"] = "عميل",
            ["Supplier"] = "مورد",
            ["Posted"] = "مرحّل",
            ["Reversed"] = "معكوس",
            ["Receipt"] = "قبض",
            ["Payment"] = "صرف",
            ["Reversal"] = "عكس",
            ["Manual"] = "يدوي",
            ["Cash"] = "نقدي",
            ["BankTransfer"] = "تحويل بنكي",
            ["Cheque"] = "شيك",
            ["Card"] = "بطاقة",
            ["Both"] = "عميل ومورد",
            ["AccountsReceivable"] = "ذمم مدينة",
            ["AccountsPayable"] = "ذمم دائنة",
            ["ManualJournal"] = "قيد يدوي",
            ["ReceiptVoucher"] = "سند قبض",
            ["PaymentVoucher"] = "سند صرف",
            ["ReversalJournal"] = "قيد عكسي",
            ["Journal Type"] = "نوع القيد",
            ["Prepared By Signature: ____________________    Checked By: ____________________    Received By: ____________________"] =
                "توقيع المُعد: ____________________    تدقيق: ____________________    توقيع المستلم: ____________________",
            ["Prepared By Signature: ____________________    Checked By: ____________________    Approved By: ____________________"] =
                "توقيع المُعد: ____________________    تدقيق: ____________________    اعتماد: ____________________"
        };

    public static PrintLayoutDocument Apply(
        PrintLayoutDocument layout,
        ReportPrintContextResponse context,
        string? cultureName)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(context);

        var localizer = new OutputCulture(cultureName);
        return ApplyCore(
            layout,
            localizer,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo);
    }

    public static PrintLayoutDocument Apply(
        PrintLayoutDocument layout,
        AccountingDocumentPrintContextResponse context,
        string? cultureName)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(context.Company);

        var localizer = new OutputCulture(cultureName);
        return ApplyCore(
            layout,
            localizer,
            context.Company.ReportHeaderEn,
            context.Company.ReportHeaderAr,
            context.Company.ReportLogoAssetName,
            context.Company.TaxRegistrationNo,
            context.Company.NationalOrCompanyNo);
    }

    private static PrintLayoutDocument ApplyCore(
        PrintLayoutDocument layout,
        OutputCulture localizer,
        string? headerEn,
        string? headerAr,
        string? logoAssetName,
        string? taxRegistrationNo,
        string? nationalOrCompanyNo)
    {
        var blocks = layout.Blocks.Select(block => LocalizeBlock(block, localizer)).ToArray();
        return layout with
        {
            Title = localizer.Text(layout.Title),
            Subtitle = localizer.LocalizeValue(layout.Subtitle),
            GeneratedBy = localizer.LocalizeValue(layout.GeneratedBy) ?? layout.GeneratedBy,
            Blocks = blocks,
            CultureName = localizer.Culture.Name,
            ContentFlowDirection = localizer.IsArabic
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight,
            CompanyHeader = localizer.PreferredHeader(headerEn, headerAr),
            CompanyLogoAssetName = logoAssetName,
            CompanyIdentityLine = localizer.CompanyIdentityLine(
                taxRegistrationNo,
                nationalOrCompanyNo)
        };
    }

    private static PrintLayoutBlock LocalizeBlock(
        PrintLayoutBlock block,
        OutputCulture localizer) =>
        block switch
        {
            PrintParagraphBlock paragraph => paragraph with
            {
                Text = localizer.Text(paragraph.Text)
            },
            PrintKeyValueBlock keyValues => new PrintKeyValueBlock(
                keyValues.Items
                    .Select(item => new PrintKeyValueItem(
                        localizer.Text(item.Label),
                        localizer.LocalizeValue(item.Value) ?? "—"))
                    .ToArray()),
            PrintTableBlock table => new PrintTableBlock(
                table.Columns
                    .Select(column => new PrintTableColumn(
                        localizer.Text(column.Header),
                        column.WidthWeight,
                        localizer.IsArabic && column.Alignment == TextAlignment.Left
                            ? TextAlignment.Right
                            : column.Alignment))
                    .ToArray(),
                table.Rows
                    .Select(row => (IReadOnlyList<string>)row
                        .Select(value => localizer.LocalizeValue(value) ?? "—")
                        .ToArray())
                    .ToArray()),
            _ => throw new InvalidOperationException(
                $"Unsupported financial output block {block.GetType().FullName}.")
        };

    private sealed class OutputCulture
    {
        public OutputCulture(string? cultureName)
        {
            var selected = string.IsNullOrWhiteSpace(cultureName)
                ? CultureInfo.CurrentUICulture.Name
                : cultureName.Trim();

            if (!string.Equals(selected, ArabicCultureName, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(selected, EnglishCultureName, StringComparison.OrdinalIgnoreCase))
            {
                selected = EnglishCultureName;
            }

            Culture = CultureInfo.GetCultureInfo(selected);
            IsArabic = string.Equals(
                Culture.Name,
                ArabicCultureName,
                StringComparison.OrdinalIgnoreCase);
        }

        public CultureInfo Culture { get; }

        public bool IsArabic { get; }

        public string Text(string value)
        {
            if (!IsArabic || string.IsNullOrEmpty(value))
            {
                return value;
            }

            if (ArabicText.TryGetValue(value, out var translated))
            {
                return translated;
            }

            if (value.EndsWith(" Statement", StringComparison.Ordinal))
            {
                var prefix = value[..^" Statement".Length];
                return $"{Text(prefix)} كشف";
            }

            return value;
        }

        public string? LocalizeValue(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return value;
            }

            if (!IsArabic)
            {
                return value;
            }

            if (ArabicText.TryGetValue(value, out var translated))
            {
                return translated;
            }

            var range = DateRangeRegex().Match(value);
            if (range.Success &&
                DateOnly.TryParseExact(
                    range.Groups["from"].Value,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var from) &&
                DateOnly.TryParseExact(
                    range.Groups["to"].Value,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var to))
            {
                return $"{FormatDate(from)} إلى {FormatDate(to)}";
            }

            if (DateOnly.TryParseExact(
                    value,
                    "yyyy-MM-dd",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.None,
                    out var date))
            {
                return FormatDate(date);
            }

            var money = MoneyRegex().Match(value);
            if (money.Success &&
                decimal.TryParse(
                    money.Groups["amount"].Value,
                    NumberStyles.Number | NumberStyles.AllowLeadingSign,
                    CultureInfo.InvariantCulture,
                    out var amount))
            {
                var side = money.Groups["side"].Success
                    ? $" {Text(money.Groups["side"].Value)}"
                    : string.Empty;
                return $"{amount.ToString("0.000", Culture)} د.أ{side}";
            }

            var at = value.IndexOf(" at ", StringComparison.Ordinal);
            if (at > 0 &&
                DateTime.TryParseExact(
                    value[(at + 4)..],
                    "yyyy-MM-dd HH:mm:ss 'UTC'",
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var timestamp))
            {
                return $"{value[..at]} في {timestamp.ToString("g", Culture)} UTC";
            }

            if (value.StartsWith("User #", StringComparison.Ordinal))
            {
                return $"المستخدم #{value[6..]}";
            }

            var identitySeparator = value.IndexOf(" — ", StringComparison.Ordinal);
            var bilingualSeparator = identitySeparator < 0
                ? -1
                : value.IndexOf(" / ", identitySeparator + 3, StringComparison.Ordinal);
            if (identitySeparator > 0 && bilingualSeparator > identitySeparator)
            {
                var code = value[..identitySeparator];
                var english = value[(identitySeparator + 3)..bilingualSeparator];
                var arabic = value[(bilingualSeparator + 3)..];
                if (ContainsArabic(arabic))
                {
                    return $"{code} — {arabic} / {english}";
                }
            }

            return Text(value);
        }

        public string? PreferredHeader(string? headerEn, string? headerAr)
        {
            var preferred = IsArabic ? headerAr : headerEn;
            var fallback = IsArabic ? headerEn : headerAr;
            return Normalize(preferred) ?? Normalize(fallback);
        }

        public string? CompanyIdentityLine(
            string? taxRegistrationNo,
            string? nationalOrCompanyNo)
        {
            var parts = new List<string>();
            if (!string.IsNullOrWhiteSpace(taxRegistrationNo))
            {
                parts.Add(IsArabic
                    ? $"الرقم الضريبي: {taxRegistrationNo.Trim()}"
                    : $"Tax Registration No: {taxRegistrationNo.Trim()}");
            }

            if (!string.IsNullOrWhiteSpace(nationalOrCompanyNo))
            {
                parts.Add(IsArabic
                    ? $"الرقم الوطني/رقم الشركة: {nationalOrCompanyNo.Trim()}"
                    : $"National / Company No: {nationalOrCompanyNo.Trim()}");
            }

            return parts.Count == 0 ? null : string.Join(" | ", parts);
        }

        private string FormatDate(DateOnly value) =>
            value.ToString("d", Culture);

        private static bool ContainsArabic(string value) =>
            value.Any(character => character is >= '\u0600' and <= '\u06FF');

        private static string? Normalize(string? value)
        {
            var normalized = value?.Trim();
            return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
        }
    }

    [GeneratedRegex(
        @"^(?<amount>-?\d+(?:\.\d{3})) JOD(?: (?<side>Debit|Credit))?$",
        RegexOptions.CultureInvariant)]
    private static partial Regex MoneyRegex();

    [GeneratedRegex(
        @"^(?<from>\d{4}-\d{2}-\d{2}) to (?<to>\d{4}-\d{2}-\d{2})$",
        RegexOptions.CultureInvariant)]
    private static partial Regex DateRangeRegex();
}
