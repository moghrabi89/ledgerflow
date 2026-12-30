using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class OperationsPrintTemplates
{
    public static PrintLayoutDocument ReadinessSummary(
        OperationsReadinessSummaryPrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.HealthCapacity);
        ArgumentNullException.ThrowIfNull(model.RecentReleases);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var health = model.HealthCapacity;
        var disclaimer = isArabic ? model.Context.DisclaimerAr : model.Context.DisclaimerEn;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Target-Environment Disclaimer (Not a Production Deployment Claim)", "إخلاء مسؤولية بيئة التشغيل المستهدفة (ليس ادعاء نشر إنتاجي)"),
                PrintParagraphRole.SectionHeading),
            new PrintParagraphBlock(disclaimer, PrintParagraphRole.Body),
            new PrintParagraphBlock(
                L(isArabic, "Enterprise Operational Health & Capacity Summary", "ملخص الصحة التشغيلية والسعة المؤسسية"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Production Deployment Claim", "ادعاء نشر إنتاجي"), BoolLabel(isArabic, model.Context.ProductionDeploymentClaim)),
                new PrintKeyValueItem(L(isArabic, "SLA Compliance Status", "حالة الامتثال لاتفاقية مستوى الخدمة"), health.ComplianceStatus),
                new PrintKeyValueItem(L(isArabic, "Database Reachable", "إمكانية الوصول لقاعدة البيانات"), BoolLabel(isArabic, health.DatabaseReachable)),
                new PrintKeyValueItem(L(isArabic, "Schema Compatible", "توافق المخطط"), BoolLabel(isArabic, health.SchemaCompatible)),
                new PrintKeyValueItem(L(isArabic, "Expected Schema Version", "إصدار المخطط المتوقع"), health.ExpectedSchemaVersion),
                new PrintKeyValueItem(L(isArabic, "Applied Schema Version", "إصدار المخطط المطبّق"), health.AppliedSchemaVersion),
                new PrintKeyValueItem(L(isArabic, "Maintenance Mode", "وضع الصيانة"), BoolLabel(isArabic, health.MaintenanceModeEnabled)),
                new PrintKeyValueItem(L(isArabic, "Database Size (MB)", "حجم قاعدة البيانات (ميجابايت)"), Int(health.DatabaseSizeMb)),
                new PrintKeyValueItem(L(isArabic, "Integrity Issues", "مشكلات السلامة"), Int(health.IntegrityIssueCount)),
                new PrintKeyValueItem(L(isArabic, "Outbox Pending / Failed", "صندوق الصادر المعلّق / الفاشل"), $"{Int(health.PendingOutboxCount)} / {Int(health.FailedOutboxCount)}"),
                new PrintKeyValueItem(
                    L(isArabic, "Last Passed Rehearsal Age (Days)", "عمر آخر تجربة ناجحة (أيام)"),
                    NullableInt(health.LastPassedRehearsalAgeDays)),
                new PrintKeyValueItem(
                    L(isArabic, "Last Measured RPO / RTO (s)", "آخر RPO / RTO مقاس (ثانية)"),
                    $"{NullableInt(health.LastMeasuredRpoSeconds)} / {NullableInt(health.LastMeasuredRtoSeconds)}"),
                new PrintKeyValueItem(
                    L(isArabic, "Active SLA Policy", "سياسة SLA النشطة"),
                    health.ActiveSlaPolicy?.PolicyCode ?? "-"),
                new PrintKeyValueItem(
                    L(isArabic, "Latest Audit Seal Seq", "آخر تسلسل ختم تدقيق"),
                    health.LatestAuditSealSequenceNo?.ToString(CultureInfo.InvariantCulture) ?? "-")
            ])
        };

        if (health.ComplianceFindings.Count > 0)
        {
            blocks.Add(new PrintParagraphBlock(
                L(isArabic, "SLA Compliance Findings", "ملاحظات الامتثال لاتفاقية مستوى الخدمة"),
                PrintParagraphRole.SectionHeading));
            blocks.Add(new PrintTableBlock(
                [
                    new PrintTableColumn(L(isArabic, "#", "#"), 0.4d, TextAlignment.Right),
                    new PrintTableColumn(L(isArabic, "Finding", "الملاحظة"), 4.6d)
                ],
                health.ComplianceFindings.Select((finding, index) => (IReadOnlyList<string>)
                [
                    (index + 1).ToString(CultureInfo.InvariantCulture),
                    finding
                ]).ToArray()));
        }

        blocks.Add(new PrintParagraphBlock(
            L(isArabic, "Recent Installed Release History", "سجل الإصدارات المثبّتة الحديثة"),
            PrintParagraphRole.SectionHeading));

        blocks.Add(new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "App Version", "إصدار التطبيق"), 1.0d),
                new PrintTableColumn(L(isArabic, "API Version", "إصدار الواجهة"), 0.9d),
                new PrintTableColumn(L(isArabic, "Schema Version", "إصدار المخطط"), 1.4d),
                new PrintTableColumn(L(isArabic, "Git Commit", "معرّف الإيداع"), 1.1d),
                new PrintTableColumn(L(isArabic, "Installed At (UTC)", "تاريخ التثبيت (UTC)"), 1.2d),
                new PrintTableColumn(L(isArabic, "Notes", "ملاحظات"), 1.4d)
            ],
            model.RecentReleases.Select(release => (IReadOnlyList<string>)
            [
                release.ApplicationVersion,
                release.ApiVersion,
                release.SchemaVersion,
                ShortHash(release.GitCommitSha),
                TimestampUtc(release.InstalledAtUtc),
                string.IsNullOrWhiteSpace(release.OperatorNotes) ? "-" : release.OperatorNotes
            ]).ToArray()));

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{health.ComplianceStatus} | {L(isArabic, "ProductionDeploymentClaim=false (Target Environment Required)", "ادعاء النشر الإنتاجي=لا (يتطلب التحقق في بيئة العميل المستهدفة)")}",
            pageProfile: PrintPageProfiles.A4Landscape,
            blocks: blocks,
            traceIdentity: $"OPERATIONS-READINESS-{health.CompanyId.ToString(CultureInfo.InvariantCulture)}-{health.GeneratedAtUtc.ToString("yyyyMMddHHmm", CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity(
                "OperationsReadinessSummary",
                health.CompanyId,
                health.ComplianceStatus));
    }

    public static PrintLayoutDocument RehearsalCertificate(
        OperationsRehearsalCertificatePrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Rehearsal);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var rehearsal = model.Rehearsal;
        var disclaimer = isArabic ? model.Context.DisclaimerAr : model.Context.DisclaimerEn;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Target-Environment Disclaimer (Not a Production Deployment Claim)", "إخلاء مسؤولية بيئة التشغيل المستهدفة (ليس ادعاء نشر إنتاجي)"),
                PrintParagraphRole.SectionHeading),
            new PrintParagraphBlock(disclaimer, PrintParagraphRole.Body),
            new PrintParagraphBlock(
                L(isArabic, "Operational Rehearsal Attestation Certificate", "شهادة توثيق تجربة تشغيلية"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Production Deployment Claim", "ادعاء نشر إنتاجي"), BoolLabel(isArabic, model.Context.ProductionDeploymentClaim)),
                new PrintKeyValueItem(L(isArabic, "Run Code", "رمز التجربة"), rehearsal.RunCode),
                new PrintKeyValueItem(L(isArabic, "Rehearsal Kind", "نوع التجربة"), rehearsal.Kind),
                new PrintKeyValueItem(L(isArabic, "Outcome", "النتيجة"), rehearsal.Outcome),
                new PrintKeyValueItem(L(isArabic, "Application Version", "إصدار التطبيق"), rehearsal.ApplicationVersion),
                new PrintKeyValueItem(L(isArabic, "Schema Version", "إصدار المخطط"), rehearsal.SchemaVersion),
                new PrintKeyValueItem(L(isArabic, "Git Commit SHA", "معرّف إيداع Git"), rehearsal.GitCommitSha),
                new PrintKeyValueItem(L(isArabic, "Artifact SHA-256", "بصمة الحزمة SHA-256"), rehearsal.ArtifactSha256),
                new PrintKeyValueItem(L(isArabic, "Recorded At (UTC)", "تاريخ التسجيل (UTC)"), TimestampUtc(rehearsal.RecordedAtUtc)),
                new PrintKeyValueItem(L(isArabic, "Recorded By User ID", "سُجّل بواسطة المستخدم"), rehearsal.RecordedByUserId.ToString(CultureInfo.InvariantCulture))
            ]),
            new PrintParagraphBlock(
                L(isArabic, "Measured Recovery & Reconciliation Evidence", "أدلة الاستعادة والمطابقة المقاسة"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Measured RPO (Seconds)", "RPO المقاس (ثانية)"), Int(rehearsal.MeasuredRpoSeconds)),
                new PrintKeyValueItem(L(isArabic, "Measured RTO (Seconds)", "RTO المقاس (ثانية)"), Int(rehearsal.MeasuredRtoSeconds)),
                new PrintKeyValueItem(L(isArabic, "Integrity Issue Count", "عدد مشكلات السلامة"), Int(rehearsal.IntegrityIssueCount)),
                new PrintKeyValueItem(L(isArabic, "Trial Balance Diff", "فرق ميزان المراجعة"), Amount(rehearsal.TrialBalanceDiff, model.Context.CurrencyScale)),
                new PrintKeyValueItem(L(isArabic, "AR Reconciliation Diff", "فرق مطابقة الذمم المدينة"), Amount(rehearsal.ArReconciliationDiff, model.Context.CurrencyScale)),
                new PrintKeyValueItem(L(isArabic, "AP Reconciliation Diff", "فرق مطابقة الذمم الدائنة"), Amount(rehearsal.ApReconciliationDiff, model.Context.CurrencyScale)),
                new PrintKeyValueItem(L(isArabic, "Document Recovery Passed", "اجتياز استعادة المستندات"), BoolLabel(isArabic, rehearsal.DocumentRecoveryPassed)),
                new PrintKeyValueItem(L(isArabic, "Privacy Reconciliation Passed", "اجتياز مطابقة الخصوصية"), BoolLabel(isArabic, rehearsal.PrivacyReconciliationPassed)),
                new PrintKeyValueItem(L(isArabic, "Evidence SHA-256", "بصمة الدليل SHA-256"), rehearsal.EvidenceSha256Hex),
                new PrintKeyValueItem(L(isArabic, "Operator Notes", "ملاحظات المشغّل"), string.IsNullOrWhiteSpace(rehearsal.Notes) ? "-" : rehearsal.Notes)
            ])
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{rehearsal.RunCode} | {rehearsal.Kind} | {rehearsal.Outcome} | {L(isArabic, "ProductionDeploymentClaim=false", "ادعاء النشر الإنتاجي=لا")}",
            pageProfile: PrintPageProfiles.A4Portrait,
            blocks: blocks,
            traceIdentity: $"OPERATIONS-REHEARSAL-{rehearsal.Id.ToString(CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity("OperationsRehearsalCertificate", rehearsal.Id, rehearsal.RunCode));
    }

    private static PrintLayoutDocument CreateDocument(
        OperationsPrintContextResponse context,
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
        OperationsPrintContextResponse context,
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

    private static string NullableInt(int? value) =>
        value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "-";

    private static string Amount(decimal value, byte scale) =>
        value.ToString($"N{scale}", CultureInfo.InvariantCulture);

    private static string TimestampUtc(DateTime utc) =>
        utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);

    private static string ShortHash(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "-";
        }

        var trimmed = value.Trim();
        return trimmed.Length <= 12 ? trimmed : trimmed[..12];
    }
}
