using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class FinancialStatementPrintTemplates
{
    public static PrintLayoutDocument Package(
        FinancialStatementPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Package);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var package = model.Package;
        var disclaimer = string.IsNullOrWhiteSpace(model.LegalClaimDisclaimer)
            ? package.LegalClaimDisclaimer
            : model.LegalClaimDisclaimer;

        var blocks = new List<PrintLayoutBlock>();

        if (!string.IsNullOrWhiteSpace(disclaimer))
        {
            blocks.Add(new PrintParagraphBlock(disclaimer, PrintParagraphRole.Emphasis));
        }

        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Reporting Period & Governance Lineage", "فترة التقرير وسلسلة الحوكمة"),
            PrintParagraphRole.SectionHeading));
        blocks.Add(BuildMetadataBlock(model, package, isArabic));

        if (package.Warnings.Count > 0)
        {
            blocks.Add(new PrintParagraphBlock(
                L(isArabic, "Warnings & Presentation Notices", "التنبيهات وملاحظات العرض"),
                PrintParagraphRole.SectionHeading));
            foreach (var warning in package.Warnings)
            {
                blocks.Add(new PrintParagraphBlock(warning, PrintParagraphRole.Emphasis));
            }
        }

        // 1. Statement of Financial Position (SOFP)
        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Statement of Financial Position (SOFP)", "قائمة المركز المالي"),
            PrintParagraphRole.SectionHeading));
        blocks.Add(BuildStatementLinesTable(package.Sofp.Lines, package.HasComparative, model.Context, isArabic));
        blocks.Add(new PrintKeyValueBlock(
        [
            new PrintKeyValueItem(L(isArabic, "Total Assets", "إجمالي الأصول"), Money(package.Sofp.TotalAssets, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Total Liabilities", "إجمالي الالتزامات"), Money(package.Sofp.TotalLiabilities, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Total Equity", "إجمالي حقوق الملكية"), Money(package.Sofp.TotalEquity, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Accounting Equation Difference", "فرق المعادلة المحاسبية"), Money(package.Sofp.AccountingEquationDifference, model.Context)),
            new PrintKeyValueItem(
                L(isArabic, "Equation Status", "حالة توازن المعادلة"),
                package.Sofp.IsBalanced
                    ? L(isArabic, "Balanced", "متوازنة")
                    : L(isArabic, "Out of Balance", "غير متوازنة"))
        ]));

        // 2. Statement of Profit or Loss and OCI (SOPL & OCI)
        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Statement of Profit or Loss & Other Comprehensive Income", "قائمة الأرباح أو الخسائر والدخل الشامل الآخر"),
            PrintParagraphRole.SectionHeading));
        blocks.Add(BuildStatementLinesTable(package.Sopl.Lines, package.HasComparative, model.Context, isArabic));
        blocks.Add(new PrintKeyValueBlock(
        [
            new PrintKeyValueItem(L(isArabic, "Total Revenue", "إجمالي الإيرادات"), Money(package.Sopl.TotalRevenue, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Total Expenses", "إجمالي المصروفات"), Money(package.Sopl.TotalExpenses, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Net Income", "صافي الدخل"), Money(package.Sopl.NetIncome, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Other Comprehensive Income", "الدخل الشامل الآخر"), Money(package.Sopl.OtherComprehensiveIncome, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Total Comprehensive Income", "إجمالي الدخل الشامل"), Money(package.Sopl.TotalComprehensiveIncome, model.Context))
        ]));

        // 3. Statement of Changes in Equity (SOCE)
        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Statement of Changes in Equity (SOCE)", "قائمة التغيرات في حقوق الملكية"),
            PrintParagraphRole.SectionHeading));
        blocks.Add(new PrintKeyValueBlock(
        [
            new PrintKeyValueItem(L(isArabic, "Opening Equity", "حقوق الملكية الافتتاحية"), Money(package.Soce.OpeningEquity, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Net Income", "صافي الدخل"), Money(package.Soce.NetIncome, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Other Comprehensive Income", "الدخل الشامل الآخر"), Money(package.Soce.OtherComprehensiveIncome, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Other Equity Movements", "حركات حقوق الملكية الأخرى"), Money(package.Soce.OtherEquityMovements, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Closing Equity", "حقوق الملكية الختامية"), Money(package.Soce.ClosingEquity, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Reconciliation Difference to SOFP", "فرق المطابقة مع قائمة المركز المالي"), Money(package.Soce.ReconciliationDifferenceToSofp, model.Context)),
            new PrintKeyValueItem(
                L(isArabic, "SOFP Tie-Out Status", "حالة المطابقة مع المركز المالي"),
                package.Soce.IsReconciled
                    ? L(isArabic, "Reconciled", "متطابقة")
                    : L(isArabic, "Unreconciled", "غير متطابقة"))
        ]));

        // 4. Statement of Cash Flows
        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Statement of Cash Flows", "قائمة التدفقات النقدية"),
            PrintParagraphRole.SectionHeading));
        blocks.Add(BuildCashFlowTable(package.CashFlows.Lines, package.HasComparative, model.Context, isArabic));
        blocks.Add(new PrintKeyValueBlock(
        [
            new PrintKeyValueItem(L(isArabic, "Operating Cash Flow", "التدفقات النقدية التشغيلية"), Money(package.CashFlows.OperatingCashFlow, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Investing Cash Flow", "التدفقات النقدية الاستثمارية"), Money(package.CashFlows.InvestingCashFlow, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Financing Cash Flow", "التدفقات النقدية التمويلية"), Money(package.CashFlows.FinancingCashFlow, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Net Change in Cash", "صافي التغير في النقد"), Money(package.CashFlows.NetChangeInCash, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Opening Cash", "النقد الافتتاحي"), Money(package.CashFlows.OpeningCash, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Closing Cash", "النقد الختامي"), Money(package.CashFlows.ClosingCash, model.Context)),
            new PrintKeyValueItem(L(isArabic, "SOFP Cash & Bank Total", "إجمالي النقد والبنوك في المركز المالي"), Money(package.CashFlows.SofpCashAndBankTotal, model.Context)),
            new PrintKeyValueItem(L(isArabic, "Cash Reconciliation Difference", "فرق مطابقة النقد"), Money(package.CashFlows.ReconciliationDifference, model.Context)),
            new PrintKeyValueItem(
                L(isArabic, "Cash Flow Status", "حالة مطابقة التدفقات النقدية"),
                package.CashFlows.IsReconciled
                    ? L(isArabic, "Reconciled", "متطابقة")
                    : L(isArabic, "Unreconciled", "غير متطابقة"))
        ]));

        // 5. Active Accounting Policies & Subledger Disclosures
        if (package.Notes is not null)
        {
            blocks.Add(new PrintParagraphBlock(
                L(isArabic, "Active Accounting Policies & Subledger Disclosures", "السياسات المحاسبية النشطة وإفصاحات الدفاتر المساعدة"),
                PrintParagraphRole.SectionHeading));

            if (package.Notes.ActivePolicies.Count > 0)
            {
                blocks.Add(new PrintTableBlock(
                [
                    new PrintTableColumn(L(isArabic, "Policy Code", "رمز السياسة"), 1.0d),
                    new PrintTableColumn(L(isArabic, "Title", "العنوان"), 1.8d),
                    new PrintTableColumn(L(isArabic, "Standard", "المعيار"), 1.1d),
                    new PrintTableColumn(L(isArabic, "Version", "الإصدار"), 0.7d, TextAlignment.Right),
                    new PrintTableColumn(L(isArabic, "Effective From", "ساري من"), 1.0d)
                ],
                package.Notes.ActivePolicies
                    .Select(policy => (IReadOnlyList<string>)
                    [
                        policy.PolicyCode,
                        policy.Title,
                        $"{policy.StandardReference} ({policy.StandardVersion})",
                        policy.VersionNumber.ToString(CultureInfo.InvariantCulture),
                        Date(policy.EffectiveFrom)
                    ])
                    .ToArray()));
            }

            var ppe = package.Notes.PropertyPlantAndEquipment;
            var inventory = package.Notes.Inventory;
            var closeStatus = package.Notes.PeriodCloseStatus;
            blocks.Add(new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Production Activation Gate", "بوابة التفعيل الإنتاجي"), package.Notes.ProductionActivationGate.Status),
                new PrintKeyValueItem(L(isArabic, "PPE Active Assets", "الأصول الثابتة النشطة"), ppe.ActiveAssetCount.ToString(CultureInfo.InvariantCulture)),
                new PrintKeyValueItem(L(isArabic, "PPE Net Book Value", "صافي القيمة الدفترية للأصول الثابتة"), Money(ppe.NetBookValueBase, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Inventory Stocked Items", "أصناف المخزون المتوفرة"), inventory.StockedItemCount.ToString(CultureInfo.InvariantCulture)),
                new PrintKeyValueItem(L(isArabic, "Inventory Carrying Value", "القيمة الدفترية للمخزون"), Money(inventory.TotalCarryingValueBase, model.Context)),
                new PrintKeyValueItem(L(isArabic, "Inventory Valuation Method", "طريقة تقييم المخزون"), Display(inventory.ActiveValuationMethod)),
                new PrintKeyValueItem(L(isArabic, "Cash & Bank Accounts Disclosed", "حسابات النقد والبنوك المفصح عنها"), package.Notes.CashAndBankAccounts.Count.ToString(CultureInfo.InvariantCulture)),
                new PrintKeyValueItem(
                    L(isArabic, "Period Close Status", "حالة إقفال الفترات"),
                    $"{closeStatus.HardClosedPeriodCount}H / {closeStatus.SoftClosedPeriodCount}S / {closeStatus.OpenPeriodCount}O")
            ]));
        }

        var profile = package.HasComparative
            ? PrintPageProfiles.A4Landscape
            : PrintPageProfiles.A4Portrait;

        var title = L(isArabic, "Financial Statements Package", "حزمة القوائم المالية");
        var subtitle = $"{package.FiscalYearCode}: {Date(package.FromDate)} to {Date(package.ToDate)}";

        var layout = new PrintLayoutDocument(
            model.Context.CompanyNameEn,
            model.Context.CompanyNameAr,
            title,
            subtitle,
            model.Context.GeneratedAtUtc,
            $"User #{model.Context.GeneratedByUserId.ToString(CultureInfo.InvariantCulture)}",
            applicationVersion,
            false,
            profile,
            blocks,
            $"Report:{model.Context.ReportType}:{package.ContentSha256}");

        return FinancialOutputLocalizer.Apply(layout, model.Context, cultureName);
    }

    private static PrintKeyValueBlock BuildMetadataBlock(
        FinancialStatementPrintModelResponse model,
        FinancialStatementPackageResponse package,
        bool isArabic)
    {
        var items = new List<PrintKeyValueItem>
        {
            new(L(isArabic, "Fiscal Year", "السنة المالية"), package.FiscalYearCode),
            new(L(isArabic, "Reporting Period", "فترة التقرير"), $"{Date(package.FromDate)} to {Date(package.ToDate)}"),
            new(L(isArabic, "Entity Profile", "ملف المنشأة"), package.EntityProfile),
            new(L(isArabic, "Mapping Version", "إصدار مخطط الربط"), $"{package.MappingCode} v{package.MappingVersionNumber.ToString(CultureInfo.InvariantCulture)}"),
            new(L(isArabic, "Mapping Completeness SHA-256", "بصمة اكتمال مخطط الربط SHA-256"), Display(package.MappingCompletenessSha256)),
            new(L(isArabic, "Package Content SHA-256", "بصمة محتوى الحزمة SHA-256"), Display(package.ContentSha256)),
            new(L(isArabic, "Output Purpose", "غرض الإخراج"), Display(model.Purpose))
        };

        if (package.HasComparative &&
            package.ComparativeFromDate.HasValue &&
            package.ComparativeToDate.HasValue)
        {
            items.Insert(2, new PrintKeyValueItem(
                L(isArabic, "Comparative Period", "الفترة المقارنة"),
                $"{Display(package.ComparativeFiscalYearCode)}: {Date(package.ComparativeFromDate.Value)} to {Date(package.ComparativeToDate.Value)}"));
        }

        if (package.IsDimensionalSubset)
        {
            items.Add(new PrintKeyValueItem(
                L(isArabic, "Dimension Scope", "نطاق البعد التنظيمي"),
                $"{package.DimensionKind}: {Display(package.DimensionLabel)}"));
        }

        return new PrintKeyValueBlock(items);
    }

    private static PrintTableBlock BuildStatementLinesTable(
        IReadOnlyList<FinancialStatementLineResponse> lines,
        bool hasComparative,
        ReportPrintContextResponse context,
        bool isArabic)
    {
        var columns = hasComparative
            ? new PrintTableColumn[]
            {
                new(L(isArabic, "Code", "الرمز"), 0.85d),
                new(L(isArabic, "Line Item", "البند"), 2.3d),
                new(L(isArabic, "Current", "الفترة الحالية"), 1.05d, TextAlignment.Right),
                new(L(isArabic, "Comparative", "الفترة المقارنة"), 1.05d, TextAlignment.Right),
                new(L(isArabic, "Variance", "الفرق"), 1.0d, TextAlignment.Right)
            }
            : new PrintTableColumn[]
            {
                new(L(isArabic, "Code", "الرمز"), 0.95d),
                new(L(isArabic, "Line Item", "البند"), 3.1d),
                new(L(isArabic, "Current", "الفترة الحالية"), 1.25d, TextAlignment.Right)
            };

        var rows = lines
            .Select(line =>
            {
                var label = LocalizedLineName(line.NameEn, line.NameAr, isArabic);
                if (hasComparative)
                {
                    return (IReadOnlyList<string>)
                    [
                        line.LineCode,
                        label,
                        Money(line.CurrentAmount, context),
                        line.ComparativeAmount.HasValue ? Money(line.ComparativeAmount.Value, context) : "—",
                        line.VarianceAmount.HasValue ? Money(line.VarianceAmount.Value, context) : "—"
                    ];
                }

                return (IReadOnlyList<string>)
                [
                    line.LineCode,
                    label,
                    Money(line.CurrentAmount, context)
                ];
            })
            .ToArray();

        return new PrintTableBlock(columns, rows);
    }

    private static PrintTableBlock BuildCashFlowTable(
        IReadOnlyList<CashFlowLineResponse> lines,
        bool hasComparative,
        ReportPrintContextResponse context,
        bool isArabic)
    {
        var columns = hasComparative
            ? new PrintTableColumn[]
            {
                new(L(isArabic, "Section", "القسم"), 0.95d),
                new(L(isArabic, "Code", "الرمز"), 0.8d),
                new(L(isArabic, "Line Item", "البند"), 2.1d),
                new(L(isArabic, "Current", "الفترة الحالية"), 1.05d, TextAlignment.Right),
                new(L(isArabic, "Comparative", "الفترة المقارنة"), 1.05d, TextAlignment.Right),
                new(L(isArabic, "Variance", "الفرق"), 1.0d, TextAlignment.Right)
            }
            : new PrintTableColumn[]
            {
                new(L(isArabic, "Section", "القسم"), 1.05d),
                new(L(isArabic, "Code", "الرمز"), 0.85d),
                new(L(isArabic, "Line Item", "البند"), 2.6d),
                new(L(isArabic, "Current", "الفترة الحالية"), 1.2d, TextAlignment.Right)
            };

        var rows = lines
            .Select(line =>
            {
                var label = LocalizedLineName(line.NameEn, line.NameAr, isArabic);
                if (hasComparative)
                {
                    return (IReadOnlyList<string>)
                    [
                        line.Section,
                        line.LineCode,
                        label,
                        Money(line.CurrentAmount, context),
                        line.ComparativeAmount.HasValue ? Money(line.ComparativeAmount.Value, context) : "—",
                        line.VarianceAmount.HasValue ? Money(line.VarianceAmount.Value, context) : "—"
                    ];
                }

                return (IReadOnlyList<string>)
                [
                    line.Section,
                    line.LineCode,
                    label,
                    Money(line.CurrentAmount, context)
                ];
            })
            .ToArray();

        return new PrintTableBlock(columns, rows);
    }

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
                "Financial statement templates require the approved JOD three-decimal print policy.");
        }
    }

    private static bool IsArabicCulture(string? cultureName)
    {
        var effective = string.IsNullOrWhiteSpace(cultureName)
            ? CultureInfo.CurrentUICulture.Name
            : cultureName.Trim();
        return string.Equals(effective, FinancialOutputLocalizer.ArabicCultureName, StringComparison.OrdinalIgnoreCase);
    }

    private static string L(bool isArabic, string english, string arabic) =>
        isArabic ? arabic : english;

    private static string LocalizedLineName(string nameEn, string? nameAr, bool isArabic) =>
        isArabic && !string.IsNullOrWhiteSpace(nameAr) ? nameAr.Trim() : nameEn;

    private static string Money(decimal value, ReportPrintContextResponse context) =>
        $"{value.ToString("0.000", CultureInfo.InvariantCulture)} {context.BaseCurrencyCode}";

    private static string Display(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "—" : value;

    private static string Date(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
