using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Application.Analytics;

public sealed record AnalyticsActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine = null);

public enum AnalyticsOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record AnalyticsIssue(
    string Code,
    string Message);

public static class AnalyticsIssueCodes
{
    public const string ValidationFailed = "ANALYTICS_VALIDATION_FAILED";
    public const string ResourceNotFound = "ANALYTICS_RESOURCE_NOT_FOUND";
    public const string Conflict = "ANALYTICS_CONFLICT";
    public const string ConcurrencyConflict = "ANALYTICS_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "ANALYTICS_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "ANALYTICS_COMMAND_IN_PROGRESS";
    public const string InvalidFiscalYear = "ANALYTICS_INVALID_FISCAL_YEAR";
    public const string InvalidPeriod = "ANALYTICS_INVALID_PERIOD";
    public const string InvalidDimension = "ANALYTICS_INVALID_DIMENSION";
    public const string TargetAlreadyArchived = "ANALYTICS_TARGET_ALREADY_ARCHIVED";
    public const string ReportAlreadyLocked = "ANALYTICS_REPORT_ALREADY_LOCKED";
    public const string DomainRuleViolation = "ANALYTICS_DOMAIN_RULE_VIOLATION";
}

public sealed record AnalyticsResult<T>(
    AnalyticsOperationStatus Status,
    T? Value,
    IReadOnlyList<AnalyticsIssue> Issues);

public sealed record AnalyticsKpiScorecardSnapshot(
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    long? AccountingPeriodId,
    DateOnly FromDate,
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string IndicatorClassification,
    string DisclaimerEn,
    string DisclaimerAr,
    DateTime GeneratedAtUtc,
    int HealthyCount,
    int WarningCount,
    int CriticalCount,
    int NotComputableCount,
    AnalyticsFinancialInputs Inputs,
    IReadOnlyList<AnalyticsKpiEvaluation> Kpis);

public sealed record AnalyticsPeriodTrendPoint(
    long AccountingPeriodId,
    short PeriodNo,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal Revenue,
    decimal CostOfGoodsSold,
    decimal OperatingExpenses,
    decimal GrossProfit,
    decimal NetIncome,
    decimal? GrossMarginPct,
    decimal? NetProfitMarginPct,
    decimal BudgetAmount);

public sealed record AnalyticsMultiPeriodTrendSnapshot(
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string IndicatorClassification,
    string DisclaimerEn,
    string DisclaimerAr,
    DateTime GeneratedAtUtc,
    decimal TotalRevenue,
    decimal TotalCostOfGoodsSold,
    decimal TotalOperatingExpenses,
    decimal TotalNetIncome,
    decimal TotalBudget,
    IReadOnlyList<AnalyticsPeriodTrendPoint> Periods);

public sealed record AnalyticsDimensionalSliceRow(
    long? DimensionId,
    string DimensionCode,
    string DimensionNameEn,
    string? DimensionNameAr,
    bool IsUnassigned,
    decimal Revenue,
    decimal Expenses,
    decimal NetContribution,
    decimal? ShareOfRevenuePct,
    decimal? ShareOfExpensesPct);

public sealed record AnalyticsDimensionalBreakdownSnapshot(
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    OrganizationalDimensionType DimensionType,
    DateOnly FromDate,
    DateOnly ToDate,
    string BaseCurrencyCode,
    byte CurrencyScale,
    bool IsDimensionalSubset,
    string IndicatorClassification,
    string DisclaimerEn,
    string DisclaimerAr,
    DateTime GeneratedAtUtc,
    decimal TotalRevenue,
    decimal TotalExpenses,
    decimal TotalNetContribution,
    IReadOnlyList<AnalyticsDimensionalSliceRow> Slices);

public sealed record AnalyticsKpiTargetSnapshot(
    long Id,
    long CompanyId,
    long? FiscalYearId,
    string KpiCode,
    AnalyticsKpiDirection Direction,
    decimal TargetValue,
    decimal WarningThreshold,
    decimal CriticalThreshold,
    AnalyticsKpiTargetStatus Status,
    string? Notes,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? UpdatedByUserId,
    DateTime? UpdatedAtUtc,
    Guid CommandId,
    byte[] RowVersion);

public sealed record AnalyticsSavedReportFilterDefinition(
    long? FiscalYearId = null,
    long? AccountingPeriodId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    OrganizationalDimensionType? DimensionType = null,
    long? DimensionId = null,
    IReadOnlyList<string>? KpiCodes = null);

public sealed record AnalyticsSavedReportSnapshot(
    long Id,
    long CompanyId,
    string ReportCode,
    string NameEn,
    string NameAr,
    AnalyticsSavedReportKind Kind,
    AnalyticsSavedReportStatus Status,
    string DefinitionJson,
    bool IsShared,
    string? Description,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? UpdatedByUserId,
    DateTime? UpdatedAtUtc,
    Guid CommandId,
    byte[] RowVersion);

public sealed record AnalyticsManagementPackSummarySnapshot(
    long Id,
    long CompanyId,
    string PackCode,
    long FiscalYearId,
    long? AccountingPeriodId,
    DateOnly AsOfDate,
    string TitleEn,
    string TitleAr,
    int KpiCount,
    int WarningCount,
    int CriticalCount,
    string ManifestSha256Hex,
    long GeneratedByUserId,
    DateTime GeneratedAtUtc,
    string? Notes,
    Guid CommandId);

public sealed record AnalyticsManagementPackDetailSnapshot(
    AnalyticsManagementPackSummarySnapshot Summary,
    string ManifestJson);

public sealed record AnalyticsManagementPackVerificationSnapshot(
    long PackId,
    long CompanyId,
    string PackCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record AnalyticsCsvExportPayload(
    string FileName,
    string ContentType,
    byte[] ContentBytes);

public sealed record AnalyticsScorecardQuery(
    long? FiscalYearId = null,
    long? AccountingPeriodId = null,
    DateOnly? AsOfDate = null);

public sealed record AnalyticsTrendQuery(
    long? FiscalYearId = null);

public sealed record AnalyticsDimensionalBreakdownQuery(
    OrganizationalDimensionType DimensionType,
    long? FiscalYearId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null);

public sealed record AnalyticsKpiTargetQuery(
    long? FiscalYearId = null,
    AnalyticsKpiTargetStatus? Status = null);

public sealed record UpsertAnalyticsKpiTargetCommand(
    Guid CommandId,
    long? FiscalYearId,
    string KpiCode,
    AnalyticsKpiDirection Direction,
    decimal TargetValue,
    decimal WarningThreshold,
    decimal CriticalThreshold,
    string? Notes = null,
    byte[]? ExpectedRowVersion = null);

public sealed record ArchiveAnalyticsKpiTargetCommand(
    byte[] ExpectedRowVersion,
    string? Notes = null);

public sealed record AnalyticsSavedReportQuery(
    AnalyticsSavedReportKind? Kind = null,
    AnalyticsSavedReportStatus? Status = null);

public sealed record SaveAnalyticsReportDefinitionCommand(
    Guid CommandId,
    string ReportCode,
    string NameEn,
    string NameAr,
    AnalyticsSavedReportKind Kind,
    AnalyticsSavedReportFilterDefinition Filters,
    bool IsShared = true,
    string? Description = null,
    byte[]? ExpectedRowVersion = null);

public sealed record LockAnalyticsSavedReportCommand(
    byte[] ExpectedRowVersion);

public sealed record GenerateAnalyticsManagementPackCommand(
    Guid CommandId,
    long? FiscalYearId = null,
    long? AccountingPeriodId = null,
    DateOnly? AsOfDate = null,
    string? TitleEn = null,
    string? TitleAr = null,
    string? Notes = null);

public interface IAnalyticsStore
{
    Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
        long companyId,
        AnalyticsScorecardQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
        long companyId,
        AnalyticsTrendQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
        long companyId,
        AnalyticsDimensionalBreakdownQuery query,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AnalyticsKpiTargetSnapshot>> ListKpiTargetsAsync(
        long companyId,
        AnalyticsKpiTargetQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
        AnalyticsActor actor,
        UpsertAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
        AnalyticsActor actor,
        long targetId,
        ArchiveAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AnalyticsSavedReportSnapshot>> ListSavedReportsAsync(
        long companyId,
        AnalyticsSavedReportQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
        AnalyticsActor actor,
        SaveAnalyticsReportDefinitionCommand command,
        string canonicalDefinitionJson,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
        AnalyticsActor actor,
        long reportId,
        LockAnalyticsSavedReportCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>> ListManagementPacksAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<AnalyticsManagementPackDetailSnapshot?> GetManagementPackAsync(
        long companyId,
        long packId,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
        AnalyticsActor actor,
        GenerateAnalyticsManagementPackCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsManagementPackVerificationSnapshot?> VerifyManagementPackAsync(
        long companyId,
        long packId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken);
}

public interface IAnalyticsService
{
    Task<AnalyticsResult<AnalyticsKpiScorecardSnapshot>> GetKpiScorecardAsync(
        AnalyticsActor actor,
        AnalyticsScorecardQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsMultiPeriodTrendSnapshot>> GetMultiPeriodTrendAsync(
        AnalyticsActor actor,
        AnalyticsTrendQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsDimensionalBreakdownSnapshot>> GetDimensionalBreakdownAsync(
        AnalyticsActor actor,
        AnalyticsDimensionalBreakdownQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsCsvExportPayload>> ExportScorecardCsvAsync(
        AnalyticsActor actor,
        AnalyticsScorecardQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsCsvExportPayload>> ExportTrendCsvAsync(
        AnalyticsActor actor,
        AnalyticsTrendQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<IReadOnlyList<AnalyticsKpiTargetSnapshot>>> ListKpiTargetsAsync(
        AnalyticsActor actor,
        AnalyticsKpiTargetQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> UpsertKpiTargetAsync(
        AnalyticsActor actor,
        UpsertAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsKpiTargetSnapshot>> ArchiveKpiTargetAsync(
        AnalyticsActor actor,
        long targetId,
        ArchiveAnalyticsKpiTargetCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<IReadOnlyList<AnalyticsSavedReportSnapshot>>> ListSavedReportsAsync(
        AnalyticsActor actor,
        AnalyticsSavedReportQuery query,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> SaveReportDefinitionAsync(
        AnalyticsActor actor,
        SaveAnalyticsReportDefinitionCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsSavedReportSnapshot>> LockSavedReportAsync(
        AnalyticsActor actor,
        long reportId,
        LockAnalyticsSavedReportCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<IReadOnlyList<AnalyticsManagementPackSummarySnapshot>>> ListManagementPacksAsync(
        AnalyticsActor actor,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GetManagementPackAsync(
        AnalyticsActor actor,
        long packId,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsManagementPackDetailSnapshot>> GenerateManagementPackAsync(
        AnalyticsActor actor,
        GenerateAnalyticsManagementPackCommand command,
        CancellationToken cancellationToken);

    Task<AnalyticsResult<AnalyticsManagementPackVerificationSnapshot>> VerifyManagementPackAsync(
        AnalyticsActor actor,
        long packId,
        CancellationToken cancellationToken);
}
