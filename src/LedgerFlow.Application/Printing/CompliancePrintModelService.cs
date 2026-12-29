using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Compliance;

namespace LedgerFlow.Application.Printing;

public static class CompliancePrintIssueCodes
{
    public const string CompanyProfileMissing = "COMPLIANCE_PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "COMPLIANCE_PRINT_COMPANY_POLICY_INVALID";
}

public static class CompliancePrintDocumentTypes
{
    public const string ExecutiveComplianceSummary = "ExecutiveComplianceSummary";
    public const string AuditEvidencePackSummary = "AuditEvidencePackSummary";
}

public enum CompliancePrintOutputPurpose
{
    Print = 0,
    Export = 1
}

public enum CompliancePrintOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    IntegrityFault = 4
}

public sealed record CompliancePrintIssue(
    string Code,
    string Message);

public sealed record CompliancePrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc);

public sealed record CompliancePrintContext(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string DocumentType,
    string TitleEn,
    string TitleAr,
    DateTime GeneratedAtUtc,
    long GeneratedByUserId,
    bool IsOfficial,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record ComplianceExecutiveSummaryPrintSnapshot(
    CompliancePrintContext Context,
    ComplianceDashboardSnapshot Dashboard,
    IReadOnlyList<ComplianceFindingSnapshot> OpenFindings,
    IReadOnlyList<ComplianceAttestationSnapshot> ActiveAttestations);

public sealed record AuditEvidencePackPrintSnapshot(
    CompliancePrintContext Context,
    AuditEvidencePackSummarySnapshot PackSummary,
    AuditEvidencePackVerificationSnapshot Verification);

public sealed record CompliancePrintResult<T>(
    CompliancePrintOperationStatus Status,
    T? Value,
    IReadOnlyList<CompliancePrintIssue> Issues);

public sealed class CompliancePrintModelService(
    CompanySettingsService companySettingsService,
    IAuditComplianceService complianceService,
    TimeProvider timeProvider)
{
    public async Task<CompliancePrintResult<ComplianceExecutiveSummaryPrintSnapshot>> ExecutiveSummaryAsync(
        CompliancePrintActor actor,
        CancellationToken cancellationToken,
        CompliancePrintOutputPurpose purpose = CompliancePrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasExecutiveSummaryPermission(actor, purpose))
        {
            return Forbidden<ComplianceExecutiveSummaryPrintSnapshot>();
        }

        var complianceActor = ToComplianceActor(actor);
        var dashboardResult = await complianceService.GetDashboardAsync(complianceActor, cancellationToken);
        if (dashboardResult.Status != ComplianceOperationStatus.Success || dashboardResult.Value is null)
        {
            return MapComplianceFailure<ComplianceExecutiveSummaryPrintSnapshot>(
                dashboardResult.Status,
                dashboardResult.Issues);
        }

        var openFindingsResult = await complianceService.ListFindingsAsync(
            complianceActor,
            new ComplianceFindingQuery(Status: ComplianceFindingStatus.Open),
            cancellationToken);
        if (openFindingsResult.Status != ComplianceOperationStatus.Success || openFindingsResult.Value is null)
        {
            return MapComplianceFailure<ComplianceExecutiveSummaryPrintSnapshot>(
                openFindingsResult.Status,
                openFindingsResult.Issues);
        }

        var activeAttestationsResult = await complianceService.ListAttestationsAsync(
            complianceActor,
            new ComplianceAttestationQuery(Status: ComplianceAttestationStatus.Active),
            cancellationToken);
        if (activeAttestationsResult.Status != ComplianceOperationStatus.Success || activeAttestationsResult.Value is null)
        {
            return MapComplianceFailure<ComplianceExecutiveSummaryPrintSnapshot>(
                activeAttestationsResult.Status,
                activeAttestationsResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            CompliancePrintDocumentTypes.ExecutiveComplianceSummary,
            "Executive Compliance Summary",
            "ملخص الامتثال التنفيذي",
            isOfficial: true,
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<ComplianceExecutiveSummaryPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        var orderedFindings = openFindingsResult.Value
            .OrderByDescending(f => f.Severity)
            .ThenBy(f => f.FindingCode, StringComparer.Ordinal)
            .ToArray();

        var orderedAttestations = activeAttestationsResult.Value
            .OrderBy(a => a.CheckpointKey, StringComparer.Ordinal)
            .ThenBy(a => a.AttestationCode, StringComparer.Ordinal)
            .ToArray();

        return Success(new ComplianceExecutiveSummaryPrintSnapshot(
            contextResult.Context,
            dashboardResult.Value,
            orderedFindings,
            orderedAttestations));
    }

    public async Task<CompliancePrintResult<AuditEvidencePackPrintSnapshot>> EvidencePackSummaryAsync(
        CompliancePrintActor actor,
        long packId,
        CancellationToken cancellationToken,
        CompliancePrintOutputPurpose purpose = CompliancePrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasEvidencePackPermission(actor, purpose))
        {
            return Forbidden<AuditEvidencePackPrintSnapshot>();
        }

        var complianceActor = ToComplianceActor(actor);
        var packResult = await complianceService.GetEvidencePackAsync(complianceActor, packId, cancellationToken);
        if (packResult.Status != ComplianceOperationStatus.Success || packResult.Value is null)
        {
            return MapComplianceFailure<AuditEvidencePackPrintSnapshot>(
                packResult.Status,
                packResult.Issues);
        }

        var verifyResult = await complianceService.VerifyEvidencePackAsync(complianceActor, packId, cancellationToken);
        if (verifyResult.Status != ComplianceOperationStatus.Success || verifyResult.Value is null)
        {
            return MapComplianceFailure<AuditEvidencePackPrintSnapshot>(
                verifyResult.Status,
                verifyResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            CompliancePrintDocumentTypes.AuditEvidencePackSummary,
            "Audit Evidence Pack Summary",
            "ملخص حزمة أدلة التدقيق",
            isOfficial: verifyResult.Value.IsManifestHashValid,
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<AuditEvidencePackPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new AuditEvidencePackPrintSnapshot(
            contextResult.Context,
            packResult.Value.Summary,
            verifyResult.Value));
    }

    private async Task<(CompliancePrintContext? Context, CompliancePrintIssue? Issue)> ResolveContextAsync(
        CompliancePrintActor actor,
        string documentType,
        string titleEn,
        string titleAr,
        bool isOfficial,
        CancellationToken cancellationToken)
    {
        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return (null, new CompliancePrintIssue(
                CompliancePrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for compliance document output."));
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return (null, new CompliancePrintIssue(
                CompliancePrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy."));
        }

        var context = new CompliancePrintContext(
            CompanyId: company.Id,
            CompanyCode: company.Code,
            CompanyNameEn: company.NameEn,
            CompanyNameAr: company.NameAr,
            BaseCurrencyCode: company.BaseCurrencyCode,
            CurrencyScale: company.CurrencyScale,
            DocumentType: documentType,
            TitleEn: titleEn,
            TitleAr: titleAr,
            GeneratedAtUtc: timeProvider.GetUtcNow().UtcDateTime,
            GeneratedByUserId: actor.UserId,
            IsOfficial: isOfficial,
            TaxRegistrationNo: company.TaxRegistrationNo,
            NationalOrCompanyNo: company.NationalOrCompanyNo,
            ReportHeaderEn: company.ReportHeaderEn,
            ReportHeaderAr: company.ReportHeaderAr,
            ReportLogoAssetName: company.ReportLogoAssetName);

        return (context, null);
    }

    private static bool HasExecutiveSummaryPermission(
        CompliancePrintActor actor,
        CompliancePrintOutputPurpose purpose)
    {
        if (!actor.Permissions.Contains(PermissionKeys.ComplianceView))
        {
            return false;
        }

        return HasOutputPurposePermission(actor, purpose);
    }

    private static bool HasEvidencePackPermission(
        CompliancePrintActor actor,
        CompliancePrintOutputPurpose purpose)
    {
        if (!actor.Permissions.Contains(PermissionKeys.AuditView) &&
            !actor.Permissions.Contains(PermissionKeys.ComplianceView))
        {
            return false;
        }

        return HasOutputPurposePermission(actor, purpose);
    }

    private static bool HasOutputPurposePermission(
        CompliancePrintActor actor,
        CompliancePrintOutputPurpose purpose)
    {
        var outputPermission = purpose switch
        {
            CompliancePrintOutputPurpose.Print => PermissionKeys.ReportsPrint,
            CompliancePrintOutputPurpose.Export => PermissionKeys.ReportsExport,
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown compliance print output purpose.")
        };

        return actor.Permissions.Contains(outputPermission);
    }

    private static ComplianceActor ToComplianceActor(CompliancePrintActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static CompliancePrintResult<TOut> MapComplianceFailure<TOut>(
        ComplianceOperationStatus complianceStatus,
        IReadOnlyList<ComplianceIssue> issues)
    {
        var status = complianceStatus switch
        {
            ComplianceOperationStatus.Forbidden => CompliancePrintOperationStatus.Forbidden,
            ComplianceOperationStatus.NotFound => CompliancePrintOperationStatus.NotFound,
            ComplianceOperationStatus.Conflict or ComplianceOperationStatus.ConcurrencyConflict =>
                CompliancePrintOperationStatus.Conflict,
            _ => CompliancePrintOperationStatus.IntegrityFault
        };

        return new CompliancePrintResult<TOut>(
            status,
            default,
            issues.Select(i => new CompliancePrintIssue(i.Code, i.Message)).ToArray());
    }

    private static CompliancePrintResult<T> Success<T>(T value) =>
        new(CompliancePrintOperationStatus.Success, value, []);

    private static CompliancePrintResult<T> Forbidden<T>() =>
        new(CompliancePrintOperationStatus.Forbidden, default, []);

    private static CompliancePrintResult<T> IntegrityFault<T>(string code, string message) =>
        new(CompliancePrintOperationStatus.IntegrityFault, default, [new CompliancePrintIssue(code, message)]);
}
