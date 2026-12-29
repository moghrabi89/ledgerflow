using System.Globalization;
using System.Windows;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Printing;

public static class CompliancePrintTemplates
{
    public static PrintLayoutDocument ExecutiveSummary(
        ComplianceExecutivePrintModelResponse model,
        string applicationVersion,
        string? cultureName = null)
    {
        ArgumentNullException.ThrowIfNull(model);
        ArgumentNullException.ThrowIfNull(model.Dashboard);
        ValidateContext(model.Context, applicationVersion);

        var isArabic = IsArabicCulture(cultureName);
        var dashboard = model.Dashboard;

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Executive Compliance Posture", "ملخص وضع الامتثال والتدقيق التنفيذي"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Evaluation Date", "تاريخ التقييم"), Date(dashboard.EvaluationDate)),
                new PrintKeyValueItem(L(isArabic, "Audit Chain Seals", "أختام سلسلة التدقيق"), Int(dashboard.TotalAuditSeals)),
                new PrintKeyValueItem(
                    L(isArabic, "Latest Seal Sequence", "آخر تسلسل ختم"),
                    dashboard.LatestSealSequenceNo?.ToString(CultureInfo.InvariantCulture) ?? "-"),
                new PrintKeyValueItem(L(isArabic, "Unsealed Audit Events", "أحداث التدقيق غير المختومة"), Int(dashboard.UnsealedAuditEventCount)),
                new PrintKeyValueItem(L(isArabic, "Open Findings", "الملاحظات المفتوحة"), Int(dashboard.OpenFindingsCount)),
                new PrintKeyValueItem(L(isArabic, "Critical / High Open", "ملاحظات حرجة / عالية مفتوحة"), $"{Int(dashboard.CriticalOpenFindingsCount)} / {Int(dashboard.HighOpenFindingsCount)}"),
                new PrintKeyValueItem(L(isArabic, "Acknowledged / Resolved", "مؤكدة / معالجة"), $"{Int(dashboard.AcknowledgedFindingsCount)} / {Int(dashboard.ResolvedFindingsCount)}"),
                new PrintKeyValueItem(L(isArabic, "Active Attestations", "الإقرارات السارية"), Int(dashboard.ActiveAttestationsCount)),
                new PrintKeyValueItem(L(isArabic, "Expiring / Expired Attestations", "إقرارات قريبة الانتهاء / منتهية"), $"{Int(dashboard.ExpiringAttestationsCount)} / {Int(dashboard.ExpiredAttestationsCount)}"),
                new PrintKeyValueItem(L(isArabic, "Retention Policies / Legal Holds", "سياسات الاحتفاظ / التحفظ القانوني"), $"{Int(dashboard.ActiveRetentionPoliciesCount)} / {Int(dashboard.ActiveLegalHoldsCount)}"),
                new PrintKeyValueItem(L(isArabic, "Evidence Packs / Document Versions", "حزم الأدلة / نسخ المستندات"), $"{Int(dashboard.EvidencePacksCount)} / {Int(dashboard.DocumentEvidenceVersionsCount)}")
            ]),
            new PrintParagraphBlock(
                L(isArabic, "Professional Readiness Checkpoints", "نقاط التحقق من الجاهزية المهنية"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Checkpoint", "نقطة التحقق"), 0.9d),
                new PrintTableColumn(L(isArabic, "Title", "العنوان"), 1.6d),
                new PrintTableColumn(L(isArabic, "Readiness", "الجاهزية"), 1.2d),
                new PrintTableColumn(L(isArabic, "Active", "نشط"), 0.6d),
                new PrintTableColumn(L(isArabic, "Valid Until", "صالح حتى"), 0.9d),
                new PrintTableColumn(L(isArabic, "Authority Ref.", "المرجع التنظيمي"), 1.3d),
                new PrintTableColumn(L(isArabic, "Attested By", "المعتمد"), 1.2d)
            ],
            dashboard.Checkpoints.Select(cp => (IReadOnlyList<string>)
            [
                cp.CheckpointKey,
                cp.Title,
                cp.Readiness,
                BoolLabel(isArabic, cp.IsActive),
                cp.ValidUntil.HasValue ? Date(cp.ValidUntil.Value) : "-",
                string.IsNullOrWhiteSpace(cp.AuthorityReference) ? "-" : cp.AuthorityReference,
                string.IsNullOrWhiteSpace(cp.AttestedBy) ? "-" : cp.AttestedBy
            ]).ToArray()),
            new PrintParagraphBlock(
                L(isArabic, "Open Compliance Findings", "ملاحظات الامتثال المفتوحة"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Code", "الرمز"), 0.9d),
                new PrintTableColumn(L(isArabic, "Category", "الفئة"), 1.1d),
                new PrintTableColumn(L(isArabic, "Severity", "الخطورة"), 0.8d),
                new PrintTableColumn(L(isArabic, "Status", "الحالة"), 0.8d),
                new PrintTableColumn(L(isArabic, "Subject", "الموضوع"), 1.1d),
                new PrintTableColumn(L(isArabic, "Title", "الوصف"), 2.0d),
                new PrintTableColumn(L(isArabic, "Detected (UTC)", "تاريخ الرصد"), 1.1d)
            ],
            model.OpenFindings.Select(f => (IReadOnlyList<string>)
            [
                f.FindingCode,
                f.Category,
                f.Severity,
                f.Status,
                f.SubjectId.HasValue
                    ? $"{f.SubjectType} #{f.SubjectId.Value.ToString(CultureInfo.InvariantCulture)}"
                    : f.SubjectType,
                f.Title,
                TimestampUtc(f.DetectedAtUtc)
            ]).ToArray()),
            new PrintParagraphBlock(
                L(isArabic, "Active Professional Attestations", "الإقرارات المهنية السارية"),
                PrintParagraphRole.SectionHeading),
            new PrintTableBlock(
            [
                new PrintTableColumn(L(isArabic, "Code", "الرمز"), 1.0d),
                new PrintTableColumn(L(isArabic, "Checkpoint", "نقطة التحقق"), 0.9d),
                new PrintTableColumn(L(isArabic, "Authority Ref.", "المرجع التنظيمي"), 1.4d),
                new PrintTableColumn(L(isArabic, "Attested By", "المعتمد"), 1.3d),
                new PrintTableColumn(L(isArabic, "Valid Until", "صالح حتى"), 0.9d),
                new PrintTableColumn(L(isArabic, "External Sign-Off", "اعتماد خارجي"), 0.9d)
            ],
            model.ActiveAttestations.Select(att => (IReadOnlyList<string>)
            [
                att.AttestationCode,
                att.CheckpointKey,
                att.AuthorityReference,
                att.AttestedBy,
                Date(att.ValidUntil),
                BoolLabel(isArabic, att.IsExternalProfessionalSignOff)
            ]).ToArray())
        };

        return CreateDocument(
            model.Context,
            applicationVersion,
            cultureName,
            subtitle: $"{Date(dashboard.EvaluationDate)} | {L(isArabic, "Seals", "الأختام")}: {Int(dashboard.TotalAuditSeals)} | {L(isArabic, "Open Findings", "الملاحظات المفتوحة")}: {Int(dashboard.OpenFindingsCount)}",
            pageProfile: PrintPageProfiles.A4Landscape,
            blocks: blocks,
            traceIdentity: $"COMPLIANCE-EXEC-{dashboard.CompanyId.ToString(CultureInfo.InvariantCulture)}-{dashboard.EvaluationDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity(
                "ComplianceExecutiveSummary",
                dashboard.CompanyId,
                Date(dashboard.EvaluationDate)));
    }

    public static PrintLayoutDocument EvidencePackSummary(
        ComplianceEvidencePackPrintModelResponse model,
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

        var blocks = new List<PrintLayoutBlock>
        {
            new PrintParagraphBlock(
                L(isArabic, "Auditor Evidence Pack Summary", "ملخص حزمة أدلة المدقق"),
                PrintParagraphRole.SectionHeading),
            new PrintKeyValueBlock(
            [
                new PrintKeyValueItem(L(isArabic, "Pack Code", "رمز الحزمة"), pack.PackCode),
                new PrintKeyValueItem(
                    L(isArabic, "Fiscal Year ID", "معرّف السنة المالية"),
                    pack.FiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? "-"),
                new PrintKeyValueItem(L(isArabic, "Window From (UTC)", "من تاريخ (UTC)"), TimestampUtc(pack.FromUtc)),
                new PrintKeyValueItem(L(isArabic, "Window To (UTC)", "إلى تاريخ (UTC)"), TimestampUtc(pack.ToUtc)),
                new PrintKeyValueItem(L(isArabic, "Audit Events Included", "أحداث التدقيق المشمولة"), Int(pack.AuditEventCount)),
                new PrintKeyValueItem(L(isArabic, "Audit Chain Seals", "أختام سلسلة التدقيق"), Int(pack.SealCount)),
                new PrintKeyValueItem(L(isArabic, "Compliance Findings", "ملاحظات الامتثال"), Int(pack.FindingCount)),
                new PrintKeyValueItem(L(isArabic, "Document Evidence Count", "عدد أدلة المستندات"), Int(pack.DocumentEvidenceCount)),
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
            subtitle: $"{pack.PackCode} | {TimestampUtc(pack.FromUtc)} - {TimestampUtc(pack.ToUtc)}",
            pageProfile: PrintPageProfiles.A4Portrait,
            blocks: blocks,
            traceIdentity: $"COMPLIANCE-PACK-{pack.Id.ToString(CultureInfo.InvariantCulture)}",
            auditIdentity: new PrintAuditIdentity("AuditEvidencePack", pack.Id, pack.PackCode));
    }

    private static PrintLayoutDocument CreateDocument(
        CompliancePrintContextResponse context,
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
        CompliancePrintContextResponse context,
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

    private static string Date(DateOnly date) =>
        date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string TimestampUtc(DateTime utc) =>
        utc.ToString("yyyy-MM-dd HH:mm 'UTC'", CultureInfo.InvariantCulture);
}
