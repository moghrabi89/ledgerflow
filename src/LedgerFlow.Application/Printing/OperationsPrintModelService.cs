using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Operations;

namespace LedgerFlow.Application.Printing;

public static class OperationsPrintIssueCodes
{
    public const string CompanyProfileMissing = "OPERATIONS_PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "OPERATIONS_PRINT_COMPANY_POLICY_INVALID";
}

public static class OperationsPrintDocumentTypes
{
    public const string RehearsalCertificate = "OperationalRehearsalCertificate";
    public const string ReadinessSummary = "OperationalReadinessSummary";
}

public enum OperationsPrintOutputPurpose
{
    Print = 0,
    Export = 1
}

public enum OperationsPrintOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    IntegrityFault = 4
}

public sealed record OperationsPrintIssue(
    string Code,
    string Message);

public sealed record OperationsPrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc);

public sealed record OperationsPrintContext(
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
    bool ProductionDeploymentClaim,
    string DisclaimerEn,
    string DisclaimerAr,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record OperationsRehearsalCertificatePrintSnapshot(
    OperationsPrintContext Context,
    OperationalRehearsalRunSnapshot Rehearsal);

public sealed record OperationsReadinessSummaryPrintSnapshot(
    OperationsPrintContext Context,
    EnterpriseHealthCapacitySnapshot HealthCapacity,
    IReadOnlyList<OperationalReleaseHistoryItem> RecentReleases);

public sealed record OperationsPrintResult<T>(
    OperationsPrintOperationStatus Status,
    T? Value,
    IReadOnlyList<OperationsPrintIssue> Issues);

public sealed class OperationsPrintModelService(
    CompanySettingsService companySettingsService,
    IEnterpriseOperationsService operationsService,
    TimeProvider timeProvider)
{
    public async Task<OperationsPrintResult<OperationsRehearsalCertificatePrintSnapshot>> RehearsalCertificateAsync(
        OperationsPrintActor actor,
        long rehearsalId,
        CancellationToken cancellationToken,
        OperationsPrintOutputPurpose purpose = OperationsPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<OperationsRehearsalCertificatePrintSnapshot>();
        }

        var opsActor = ToOperationsActor(actor);
        var rehearsalResult = await operationsService.GetRehearsalAsync(opsActor, rehearsalId, cancellationToken);
        if (rehearsalResult.Status != OperationsOperationStatus.Success || rehearsalResult.Value is null)
        {
            return MapOperationsFailure<OperationsRehearsalCertificatePrintSnapshot>(
                rehearsalResult.Status,
                rehearsalResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            OperationsPrintDocumentTypes.RehearsalCertificate,
            "Operational Rehearsal Verification Certificate (Controlled Environment — Not a Target-Environment Production Claim)",
            "شهادة التحقق من التمرين التشغيلي (بيئة مضبوطة — ليست إقرار نشر إنتاجي في البيئة المستهدفة)",
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<OperationsRehearsalCertificatePrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new OperationsRehearsalCertificatePrintSnapshot(
            contextResult.Context,
            rehearsalResult.Value));
    }

    public async Task<OperationsPrintResult<OperationsReadinessSummaryPrintSnapshot>> ReadinessSummaryAsync(
        OperationsPrintActor actor,
        CancellationToken cancellationToken,
        OperationsPrintOutputPurpose purpose = OperationsPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<OperationsReadinessSummaryPrintSnapshot>();
        }

        var opsActor = ToOperationsActor(actor);
        var healthResult = await operationsService.GetHealthCapacityAsync(opsActor, cancellationToken);
        if (healthResult.Status != OperationsOperationStatus.Success || healthResult.Value is null)
        {
            return MapOperationsFailure<OperationsReadinessSummaryPrintSnapshot>(
                healthResult.Status,
                healthResult.Issues);
        }

        var releasesResult = await operationsService.ListReleaseHistoryAsync(opsActor, cancellationToken);
        if (releasesResult.Status != OperationsOperationStatus.Success || releasesResult.Value is null)
        {
            return MapOperationsFailure<OperationsReadinessSummaryPrintSnapshot>(
                releasesResult.Status,
                releasesResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            OperationsPrintDocumentTypes.ReadinessSummary,
            "Enterprise Operational Readiness & Capacity Summary (Not a Target-Environment Production Claim)",
            "ملخص الجاهزية التشغيلية والسعة للمؤسسة (ليس إقرار نشر إنتاجي في البيئة المستهدفة)",
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<OperationsReadinessSummaryPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new OperationsReadinessSummaryPrintSnapshot(
            contextResult.Context,
            healthResult.Value,
            releasesResult.Value));
    }

    private async Task<(OperationsPrintContext? Context, OperationsPrintIssue? Issue)> ResolveContextAsync(
        OperationsPrintActor actor,
        string documentType,
        string titleEn,
        string titleAr,
        CancellationToken cancellationToken)
    {
        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return (null, new OperationsPrintIssue(
                OperationsPrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for operations document output."));
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return (null, new OperationsPrintIssue(
                OperationsPrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy."));
        }

        var context = new OperationsPrintContext(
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
            ProductionDeploymentClaim: false,
            DisclaimerEn: OperationsRules.TargetEnvironmentDisclaimerEn,
            DisclaimerAr: OperationsRules.TargetEnvironmentDisclaimerAr,
            TaxRegistrationNo: company.TaxRegistrationNo,
            NationalOrCompanyNo: company.NationalOrCompanyNo,
            ReportHeaderEn: company.ReportHeaderEn,
            ReportHeaderAr: company.ReportHeaderAr,
            ReportLogoAssetName: company.ReportLogoAssetName);

        return (context, null);
    }

    private static bool HasPermission(
        OperationsPrintActor actor,
        OperationsPrintOutputPurpose purpose)
    {
        if (!actor.Permissions.Contains(PermissionKeys.OperationsView))
        {
            return false;
        }

        return purpose switch
        {
            OperationsPrintOutputPurpose.Print =>
                actor.Permissions.Contains(PermissionKeys.ReportsPrint) ||
                actor.Permissions.Contains(PermissionKeys.OperationsManage),
            OperationsPrintOutputPurpose.Export =>
                actor.Permissions.Contains(PermissionKeys.OperationsDiagnosticsExport) ||
                actor.Permissions.Contains(PermissionKeys.ReportsExport) ||
                actor.Permissions.Contains(PermissionKeys.OperationsManage),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown operations print output purpose.")
        };
    }

    private static OperationsActor ToOperationsActor(OperationsPrintActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static OperationsPrintResult<TOut> MapOperationsFailure<TOut>(
        OperationsOperationStatus operationsStatus,
        IReadOnlyList<OperationsIssue> issues)
    {
        var status = operationsStatus switch
        {
            OperationsOperationStatus.Forbidden => OperationsPrintOperationStatus.Forbidden,
            OperationsOperationStatus.NotFound => OperationsPrintOperationStatus.NotFound,
            OperationsOperationStatus.Conflict or OperationsOperationStatus.ConcurrencyConflict =>
                OperationsPrintOperationStatus.Conflict,
            _ => OperationsPrintOperationStatus.IntegrityFault
        };

        return new OperationsPrintResult<TOut>(
            status,
            default,
            issues.Select(i => new OperationsPrintIssue(i.Code, i.Message)).ToArray());
    }

    private static OperationsPrintResult<T> Success<T>(T value) =>
        new(OperationsPrintOperationStatus.Success, value, []);

    private static OperationsPrintResult<T> Forbidden<T>() =>
        new(OperationsPrintOperationStatus.Forbidden, default, []);

    private static OperationsPrintResult<T> IntegrityFault<T>(string code, string message) =>
        new(OperationsPrintOperationStatus.IntegrityFault, default, [new OperationsPrintIssue(code, message)]);
}
