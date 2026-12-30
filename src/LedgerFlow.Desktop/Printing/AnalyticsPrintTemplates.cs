using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class AnalyticsPrintTemplates
{
    public static PrintLayoutDocument ExecutiveScorecard(
        AnalyticsExecutiveScorecardPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Scorecard);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var scorecard = model.Scorecard;
        var disclaimer = isArabic ? model.Context.DisclaimerAr : model.Context.DisclaimerEn;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Operational Indicator Notice (Non-Statutory)", "إشعار المؤشر التشغيلي (غير قانوني)"),
                PrintParagraphRole.SectionHeading),
            new PrintParagraphBlock(disclaimer, PrintParagraphRole.Body),
            new PrintParagraphBlock(
                L(isArabic, "Executive BI KPI Scorecard Summary", "ملخص بطاقة مؤشرات الأداء التنفيذية"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Classification", "التصنيف"), model.Context.IndicatorClassification),
                new PrintKeyValueItem(L(isArabic, "Statutory Statement", "قائمة مالية قانونية"), BoolLabel(isArabic, model.Context.IsStatutoryStatement)),
                new PrintKeyValueItem(L(isArabic, "Fiscal Year", "السنة المالية"), scorecard.FiscalYearCode),
                new PrintKeyValueItem(L(isArabic, "Period Window", "نطاق الفترة"), $"{Date(scorecard.FromDate)} - {Date(scorecard.AsOfDate)}"),
                new PrintKeyValueItem(L(isArabic, "Base Currency", "العملة الأساسية"), scorecard.BaseCurrencyCode),
                new PrintKeyValueItem(L(isArabic, "Healthy KPIs", "المؤشرات السليمة"), Int(scorecard.HealthyCount)),
                new PrintKeyValueItem(L(isArabic, "Warning KPIs", "مؤشرات التحذير"), Int(scorecard.WarningCount)),
                new PrintKeyValueItem(L(isArabic, "Critical KPIs", "المؤشرات الحرجة"), Int(scorecard.CriticalCount)),
                new PrintKeyValueItem(L(isArabic, "Not Computable", "غير قابلة للاحتساب"), Int(scorecard.NotComputableCount)),
                new PrintKeyValueItem(L(isArabic, "Revenue", "الإيرادات"), Amount(scorecard.Inputs.Revenue, scorecard.CurrencyScale)),
                new PrintKeyValueItem(L(isArabic, "Net Income", "صافي الدخل"), Amount(scorecard.Inputs.NetIncome, scorecard.CurrencyScale)),
                new PrintKeyValueItem(L(isArabic, "Total Assets", "إجمالي الأصول"), Amount(scorecard.Inputs.TotalAssets, scorecard.CurrencyScale))
            ]),
            new PrintParagraphBlock(
                L(isArabic, "KPI Evaluations & Thresholds", "تقييمات مؤشرات الأداء والحدود"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Code", "الرمز"), 1.0d),
                new PrintTableColumn(L(isArabic, "KPI", "المؤشر"), 1.8d),
                new PrintTableColumn(L(isArabic, "Category", "الفئة"), 1.0d),
                new PrintTableColumn(L(isArabic, "Value", "القيمة"), 0.9d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Unit", "الوحدة"), 0.7d),
                new PrintTableColumn(L(isArabic, "Alert Status", "حالة التنبيه"), 0.9d),
                new PrintTableColumn(L(isArabic, "Target", "المستهدف"), 0.9d, TextAlignment.Right),
                new PrintTableColumn(L(isArabic, "Warning / Critical", "تحذير / حرج"), 1.2d, TextAlignment.Right)
            ],
            scorecard.Kpis.Select(kpi => (IReadOnlyList<string>)
            [
                kpi.KpiCode,
                isArabic && !string.IsNullOrWhiteSpace(kpi.NameAr) ? kpi.NameAr : kpi.NameEn,
                kpi.Category,
                FormatNullableDecimal(kpi.Value),
                kpi.Unit,
                kpi.AlertStatus,
                FormatNullableDecimal(kpi.TargetValue),
                $"{FormatNullableDecimal(kpi.WarningThreshold)} / {FormatNullableDecimal(kpi.CriticalThreshold)}"
            ]).ToArray())
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{scorecard.FiscalYearCode} | {Date(scorecard.AsOfDate)} | {L(isArabic, "Non-Statutory Operational Indicator", "مؤشر تشغيلي غير قانوني")}",
            pageProfile: PrintPageProfiles.A4Landscape,
            blocks: blocks,
            traceIdentity: $"ANALYTICS-SCORECARD-{scorecard.CompanyId.ToString(CultureInfo.InvariantCulture)}-{scorecard.AsOfDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity(
                "AnalyticsExecutiveScorecard",
                scorecard.FiscalYearId,
                Date(scorecard.AsOfDate)));
    }

    public static PrintLayoutDocument ManagementPackSummary(
        AnalyticsManagementPackPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.PackSummary);
        ArgumentNullException.ThrowIfNull(model.Verification);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var pack = model.PackSummary;
        var verification = model.Verification;
        var disclaimer = isArabic ? model.Context.DisclaimerAr : model.Context.DisclaimerEn;
        var packTitle = isArabic && !string.IsNullOrWhiteSpace(pack.TitleAr) ? pack.TitleAr : pack.TitleEn;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Operational Indicator Notice (Non-Statutory)", "إشعار المؤشر التشغيلي (غير قانوني)"),
                PrintParagraphRole.SectionHeading),
            new PrintParagraphBlock(disclaimer, PrintParagraphRole.Body),
            new PrintParagraphBlock(
                L(isArabic, "Management BI Pack Summary", "ملخص حزمة التقارير الإدارية التنفيذية"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Classification", "التصنيف"), model.Context.IndicatorClassification),
                new PrintKeyValueItem(L(isArabic, "Statutory Statement", "قائمة مالية قانونية"), BoolLabel(isArabic, model.Context.IsStatutoryStatement)),
                new PrintKeyValueItem(L(isArabic, "Pack Code", "رمز الحزمة"), pack.PackCode),
                new PrintKeyValueItem(L(isArabic, "Pack Title", "عنوان الحزمة"), packTitle),
                new PrintKeyValueItem(L(isArabic, "Fiscal Year ID", "معرّف السنة المالية"), pack.FiscalYearId.ToString(CultureInfo.InvariantCulture)),
                new PrintKeyValueItem(
                    L(isArabic, "Accounting Period ID", "معرّف الفترة المحاسبية"),
                    pack.AccountingPeriodId?.ToString(CultureInfo.InvariantCulture) ?? "-"),
                new PrintKeyValueItem(L(isArabic, "As-Of Date", "كما في تاريخ"), Date(pack.AsOfDate)),
                new PrintKeyValueItem(L(isArabic, "KPIs Included", "المؤشرات المشمولة"), Int(pack.KpiCount)),
                new PrintKeyValueItem(L(isArabic, "Warning / Critical KPIs", "مؤشرات التحذير / الحرجة"), $"{Int(pack.WarningCount)} / {Int(pack.CriticalCount)}"),
                new PrintKeyValueItem(L(isArabic, "Generated At (UTC)", "تاريخ الإنشاء (UTC)"), TimestampUtc(pack.GeneratedAtUtc)),
                new PrintKeyValueItem(
                    L(isArabic, "Notes", "ملاحظات"),
                    string.IsNullOrWhiteSpace(pack.Notes) ? "-" : pack.Notes)
            ]),
            new PrintParagraphBlock(
                L(isArabic, "Cryptographic Manifest Verification", "التحقق التشفيري من البيان"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(
                    L(isArabic, "Integrity Status", "حالة السلامة التشفيرية"),
                    verification.IsManifestHashValid
                        ? L(isArabic, "Verified (SHA-256 Match)", "موثق (تطابق SHA-256)")
                        : L(isArabic, "Verification Failed", "فشل التحقق")),
                new PrintKeyValueItem(L(isArabic, "Verified At (UTC)", "تاريخ التحقق (UTC)"), TimestampUtc(verification.VerifiedAtUtc)),
                new PrintKeyValueItem(L(isArabic, "Expected Manifest SHA-256", "بصمة البيان المتوقعة"), verification.ExpectedManifestSha256Hex),
                new PrintKeyValueItem(L(isArabic, "Computed Manifest SHA-256", "بصمة البيان المحسوبة"), verification.ComputedManifestSha256Hex),
                new PrintKeyValueItem(
                    L(isArabic, "Failure Reason", "سبب الفشل"),
                    string.IsNullOrWhiteSpace(verification.FailureReason) ? "-" : verification.FailureReason)
            ])
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{pack.PackCode} | {Date(pack.AsOfDate)} | {L(isArabic, "Non-Statutory Operational Indicator", "مؤشر تشغيلي غير قانوني")}",
            pageProfile: PrintPageProfiles.A4Portrait,
            blocks: blocks,
            traceIdentity: $"ANALYTICS-PACK-{pack.Id.ToString(CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity("AnalyticsManagementPack", pack.Id, pack.PackCode));
    }

    private static PrintLayoutDocument CreateDocument(
        AnalyticsPrintContextResponse context,
        string applicationVersion,
        string? cultureName,
        string subtitle,
        PrintPageProfile pageProfile,
        IReadOnlyList<PrintLayoutBlock> blocks,
        string traceIdentity,
        PrintAuditIdentity auditIdentity)
    {
        var isArabic = IsArabicCulture(cultureName);
        var effectiveCulture = isArabic ? "ar-JO" : "en-US";
        var title = isArabic && !string.IsNullOrWhiteSpace(context.TitleAr)
            ? context.TitleAr
            : context.TitleEn;
        var header = isArabic && !string.IsNullOrWhiteSpace(context.ReportHeaderAr)
            ? context.ReportHeaderAr
            : context.ReportHeaderEn;

        var identityParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(context.TaxRegistrationNo))
        {
            identityParts.Add($"{L(isArabic, "Tax No.", "الرقم الضريبي")}: {context.TaxRegistrationNo}");
        }

        if (!string.IsNullOrWhiteSpace(context.NationalOrCompanyNo))
        {
            identityParts.Add($"{L(isArabic, "Company No.", "الرقم الوطني للمنشأة")}: {context.NationalOrCompanyNo}");
        }

        return new PrintLayoutDocument(
            CompanyNameEn: context.CompanyNameEn,
            CompanyNameAr: context.CompanyNameAr,
            Title: title,
            Subtitle: subtitle,
            GeneratedAtUtc: context.GeneratedAtUtc,
            GeneratedBy: context.GeneratedByUserId.ToString(CultureInfo.InvariantCulture),
            ApplicationVersion: applicationVersion,
            IsReprint: false,
            PageProfile: pageProfile,
            Blocks: blocks,
            TraceIdentity: traceIdentity,
            AuditIdentity: auditIdentity,
            CultureName: effectiveCulture,
            ContentFlowDirection: isArabic ? FlowDirection.RightToLeft : FlowDirection.LeftToRight,
            CompanyHeader: header,
            CompanyLogoAssetName: context.ReportLogoAssetName,
            CompanyIdentityLine: identityParts.Count == 0 ? null : string.Join(" | ", identityParts));
    }

    private static void ValidateContext(
        AnalyticsPrintContextResponse context,
        string applicationVersion)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(applicationVersion);
    }

    private static bool IsArabicCulture(string? cultureName) =>
        !string.IsNullOrWhiteSpace(cultureName) &&
        cultureName.StartsWith("ar", StringComparison.OrdinalIgnoreCase);

    private static string L(bool isArabic, string english, string arabic) =>
        isArabic ? arabic : english;

    private static string BoolLabel(bool isArabic, bool value) =>
        value ? L(isArabic, "Yes", "نعم") : L(isArabic, "No", "لا");

    private static string Int(int value) =>
        value.ToString(CultureInfo.InvariantCulture);

    private static string Amount(decimal value, byte scale) =>
        value.ToString($"N{scale}", CultureInfo.InvariantCulture);

    private static string FormatNullableDecimal(decimal? value) =>
        value.HasValue ? value.Value.ToString("N2", CultureInfo.InvariantCulture) : "-";

    private static string Date(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string TimestampUtc(DateTime utc) =>
        utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
