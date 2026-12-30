using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Analytics;

namespace LedgerFlow.Application.Printing;

public static class AnalyticsPrintIssueCodes
{
    public const string CompanyProfileMissing = "ANALYTICS_PRINT_COMPANY_PROFILE_MISSING";
    public const string CompanyPolicyInvalid = "ANALYTICS_PRINT_COMPANY_POLICY_INVALID";
}

public static class AnalyticsPrintDocumentTypes
{
    public const string ExecutiveBiScorecard = "ExecutiveBiScorecard";
    public const string AnalyticsManagementPackSummary = "AnalyticsManagementPackSummary";
}

public enum AnalyticsPrintOutputPurpose
{
    Print = 0,
    Export = 1
}

public enum AnalyticsPrintOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    Conflict = 3,
    IntegrityFault = 4
}

public sealed record AnalyticsPrintIssue(
    string Code,
    string Message);

public sealed record AnalyticsPrintActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc);

public sealed record AnalyticsPrintContext(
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
    bool IsStatutoryStatement,
    string IndicatorClassification,
    string DisclaimerEn,
    string DisclaimerAr,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record AnalyticsExecutiveScorecardPrintSnapshot(
    AnalyticsPrintContext Context,
    AnalyticsKpiScorecardSnapshot Scorecard);

public sealed record AnalyticsManagementPackPrintSnapshot(
    AnalyticsPrintContext Context,
    AnalyticsManagementPackSummarySnapshot PackSummary,
    AnalyticsManagementPackVerificationSnapshot Verification);

public sealed record AnalyticsPrintResult<T>(
    AnalyticsPrintOperationStatus Status,
    T? Value,
    IReadOnlyList<AnalyticsPrintIssue> Issues);

public sealed class AnalyticsPrintModelService(
    CompanySettingsService companySettingsService,
    IAnalyticsService analyticsService,
    TimeProvider timeProvider)
{
    public async Task<AnalyticsPrintResult<AnalyticsExecutiveScorecardPrintSnapshot>> ExecutiveScorecardAsync(
        AnalyticsPrintActor actor,
        AnalyticsScorecardQuery query,
        CancellationToken cancellationToken,
        AnalyticsPrintOutputPurpose purpose = AnalyticsPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<AnalyticsExecutiveScorecardPrintSnapshot>();
        }

        var analyticsActor = ToAnalyticsActor(actor);
        var scorecardResult = await analyticsService.GetKpiScorecardAsync(analyticsActor, query, cancellationToken);
        if (scorecardResult.Status != AnalyticsOperationStatus.Success || scorecardResult.Value is null)
        {
            return MapAnalyticsFailure<AnalyticsExecutiveScorecardPrintSnapshot>(
                scorecardResult.Status,
                scorecardResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            AnalyticsPrintDocumentTypes.ExecutiveBiScorecard,
            "Executive BI KPI Scorecard (Operational Indicator — Not a Statutory Financial Statement)",
            "بطاقة مؤشرات الأداء التنفيذية (مؤشر تشغيلي — ليست قائمة مالية قانونية)",
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<AnalyticsExecutiveScorecardPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new AnalyticsExecutiveScorecardPrintSnapshot(
            contextResult.Context,
            scorecardResult.Value));
    }

    public async Task<AnalyticsPrintResult<AnalyticsManagementPackPrintSnapshot>> ManagementPackSummaryAsync(
        AnalyticsPrintActor actor,
        long packId,
        CancellationToken cancellationToken,
        AnalyticsPrintOutputPurpose purpose = AnalyticsPrintOutputPurpose.Print)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, purpose))
        {
            return Forbidden<AnalyticsManagementPackPrintSnapshot>();
        }

        var analyticsActor = ToAnalyticsActor(actor);
        var packResult = await analyticsService.GetManagementPackAsync(analyticsActor, packId, cancellationToken);
        if (packResult.Status != AnalyticsOperationStatus.Success || packResult.Value is null)
        {
            return MapAnalyticsFailure<AnalyticsManagementPackPrintSnapshot>(
                packResult.Status,
                packResult.Issues);
        }

        var verifyResult = await analyticsService.VerifyManagementPackAsync(analyticsActor, packId, cancellationToken);
        if (verifyResult.Status != AnalyticsOperationStatus.Success || verifyResult.Value is null)
        {
            return MapAnalyticsFailure<AnalyticsManagementPackPrintSnapshot>(
                verifyResult.Status,
                verifyResult.Issues);
        }

        var contextResult = await ResolveContextAsync(
            actor,
            AnalyticsPrintDocumentTypes.AnalyticsManagementPackSummary,
            "Executive Management BI Pack (Operational Indicator — Not a Statutory Financial Statement)",
            "حزمة التقارير الإدارية التنفيذية (مؤشر تشغيلي — ليست قائمة مالية قانونية)",
            cancellationToken);

        if (contextResult.Issue is not null || contextResult.Context is null)
        {
            return IntegrityFault<AnalyticsManagementPackPrintSnapshot>(
                contextResult.Issue!.Code,
                contextResult.Issue.Message);
        }

        return Success(new AnalyticsManagementPackPrintSnapshot(
            contextResult.Context,
            packResult.Value.Summary,
            verifyResult.Value));
    }

    private async Task<(AnalyticsPrintContext? Context, AnalyticsPrintIssue? Issue)> ResolveContextAsync(
        AnalyticsPrintActor actor,
        string documentType,
        string titleEn,
        string titleAr,
        CancellationToken cancellationToken)
    {
        var company = await companySettingsService.GetCompanyAsync(actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return (null, new AnalyticsPrintIssue(
                AnalyticsPrintIssueCodes.CompanyProfileMissing,
                "The authenticated company profile is unavailable for analytics document output."));
        }

        if (!string.Equals(company.BaseCurrencyCode, "JOD", StringComparison.Ordinal) ||
            company.CurrencyScale != 3)
        {
            return (null, new AnalyticsPrintIssue(
                AnalyticsPrintIssueCodes.CompanyPolicyInvalid,
                "The company output policy is not the approved JOD three-decimal policy."));
        }

        var context = new AnalyticsPrintContext(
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
            IsStatutoryStatement: false,
            IndicatorClassification: AnalyticsRules.OperationalIndicatorClassification,
            DisclaimerEn: AnalyticsRules.NonStatutoryDisclaimerEn,
            DisclaimerAr: AnalyticsRules.NonStatutoryDisclaimerAr,
            TaxRegistrationNo: company.TaxRegistrationNo,
            NationalOrCompanyNo: company.NationalOrCompanyNo,
            ReportHeaderEn: company.ReportHeaderEn,
            ReportHeaderAr: company.ReportHeaderAr,
            ReportLogoAssetName: company.ReportLogoAssetName);

        return (context, null);
    }

    private static bool HasPermission(
        AnalyticsPrintActor actor,
        AnalyticsPrintOutputPurpose purpose)
    {
        if (!actor.Permissions.Contains(PermissionKeys.AnalyticsView) &&
            !actor.Permissions.Contains(PermissionKeys.ReportsView))
        {
            return false;
        }

        return purpose switch
        {
            AnalyticsPrintOutputPurpose.Print => actor.Permissions.Contains(PermissionKeys.ReportsPrint),
            AnalyticsPrintOutputPurpose.Export =>
                actor.Permissions.Contains(PermissionKeys.AnalyticsExport) ||
                actor.Permissions.Contains(PermissionKeys.ReportsExport),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "Unknown analytics print output purpose.")
        };
    }

    private static AnalyticsActor ToAnalyticsActor(AnalyticsPrintActor actor) =>
        new(
            actor.CompanyId,
            actor.UserId,
            actor.Permissions,
            actor.CorrelationId,
            actor.OccurredAtUtc);

    private static AnalyticsPrintResult<TOut> MapAnalyticsFailure<TOut>(
        AnalyticsOperationStatus analyticsStatus,
        IReadOnlyList<AnalyticsIssue> issues)
    {
        var status = analyticsStatus switch
        {
            AnalyticsOperationStatus.Forbidden => AnalyticsPrintOperationStatus.Forbidden,
            AnalyticsOperationStatus.NotFound => AnalyticsPrintOperationStatus.NotFound,
            AnalyticsOperationStatus.Conflict or AnalyticsOperationStatus.ConcurrencyConflict =>
                AnalyticsPrintOperationStatus.Conflict,
            _ => AnalyticsPrintOperationStatus.IntegrityFault
        };

        return new AnalyticsPrintResult<TOut>(
            status,
            default,
            issues.Select(i => new AnalyticsPrintIssue(i.Code, i.Message)).ToArray());
    }

    private static AnalyticsPrintResult<T> Success<T>(T value) =>
        new(AnalyticsPrintOperationStatus.Success, value, []);

    private static AnalyticsPrintResult<T> Forbidden<T>() =>
        new(AnalyticsPrintOperationStatus.Forbidden, default, []);

    private static AnalyticsPrintResult<T> IntegrityFault<T>(string code, string message) =>
        new(AnalyticsPrintOperationStatus.IntegrityFault, default, [new AnalyticsPrintIssue(code, message)]);
}
