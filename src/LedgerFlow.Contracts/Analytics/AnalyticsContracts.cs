namespace LedgerFlow.Contracts;

public sealed record AnalyticsFinancialInputsResponse(
    decimal CurrentAssets,
    decimal Inventory,
    decimal TotalAssets,
    decimal CurrentLiabilities,
    decimal TotalLiabilities,
    decimal TotalEquity,
    decimal Revenue,
    decimal CostOfGoodsSold,
    decimal OperatingExpenses,
    decimal NetIncome,
    decimal EndingReceivables,
    decimal EndingPayables,
    decimal AverageInventory,
    int PeriodDays,
    decimal BudgetTotal,
    decimal BudgetActualTotal,
    byte CurrencyScale);

public sealed record AnalyticsKpiEvaluationResponse(
    string KpiCode,
    string Category,
    string NameEn,
    string NameAr,
    string FormulaDocumentation,
    string Unit,
    decimal? Value,
    string IndicatorClassification,
    string AlertStatus,
    decimal? TargetValue,
    decimal? WarningThreshold,
    decimal? CriticalThreshold);

public sealed record AnalyticsKpiScorecardResponse(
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
    AnalyticsFinancialInputsResponse Inputs,
    IReadOnlyList<AnalyticsKpiEvaluationResponse> Kpis);

public sealed record AnalyticsPeriodTrendPointResponse(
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

public sealed record AnalyticsMultiPeriodTrendResponse(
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
    IReadOnlyList<AnalyticsPeriodTrendPointResponse> Periods);

public sealed record AnalyticsDimensionalSliceRowResponse(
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

public sealed record AnalyticsDimensionalBreakdownResponse(
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    string DimensionType,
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
    IReadOnlyList<AnalyticsDimensionalSliceRowResponse> Slices);

public sealed record AnalyticsKpiTargetResponse(
    long Id,
    long CompanyId,
    long? FiscalYearId,
    string KpiCode,
    string Direction,
    decimal TargetValue,
    decimal WarningThreshold,
    decimal CriticalThreshold,
    string Status,
    string? Notes,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? UpdatedByUserId,
    DateTime? UpdatedAtUtc,
    Guid CommandId,
    string RowVersionBase64);

public sealed record UpsertAnalyticsKpiTargetRequest(
    Guid CommandId,
    long? FiscalYearId,
    string KpiCode,
    string Direction,
    decimal TargetValue,
    decimal WarningThreshold,
    decimal CriticalThreshold,
    string? Notes = null,
    string? ExpectedRowVersionBase64 = null);

public sealed record ArchiveAnalyticsKpiTargetRequest(
    string RowVersionBase64,
    string? Notes = null);

public sealed record AnalyticsSavedReportFilterRequest(
    long? FiscalYearId = null,
    long? AccountingPeriodId = null,
    DateOnly? FromDate = null,
    DateOnly? ToDate = null,
    string? DimensionType = null,
    long? DimensionId = null,
    IReadOnlyList<string>? KpiCodes = null);

public sealed record SaveAnalyticsReportRequest(
    Guid CommandId,
    string ReportCode,
    string NameEn,
    string NameAr,
    string Kind,
    AnalyticsSavedReportFilterRequest? Filters = null,
    bool IsShared = true,
    string? Description = null,
    string? ExpectedRowVersionBase64 = null);

public sealed record LockAnalyticsSavedReportRequest(
    string RowVersionBase64);

public sealed record AnalyticsSavedReportResponse(
    long Id,
    long CompanyId,
    string ReportCode,
    string NameEn,
    string NameAr,
    string Kind,
    string Status,
    string DefinitionJson,
    bool IsShared,
    string? Description,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? UpdatedByUserId,
    DateTime? UpdatedAtUtc,
    Guid CommandId,
    string RowVersionBase64);

public sealed record GenerateAnalyticsManagementPackRequest(
    Guid CommandId,
    long? FiscalYearId = null,
    long? AccountingPeriodId = null,
    DateOnly? AsOfDate = null,
    string? TitleEn = null,
    string? TitleAr = null,
    string? Notes = null);

public sealed record AnalyticsManagementPackSummaryResponse(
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

public sealed record AnalyticsManagementPackDetailResponse(
    AnalyticsManagementPackSummaryResponse Summary,
    string ManifestJson);

public sealed record AnalyticsManagementPackVerificationResponse(
    long PackId,
    long CompanyId,
    string PackCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record AnalyticsPrintContextResponse(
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

public sealed record AnalyticsExecutiveScorecardPrintModelResponse(
    AnalyticsPrintContextResponse Context,
    string Purpose,
    AnalyticsKpiScorecardResponse Scorecard);

public sealed record AnalyticsManagementPackPrintModelResponse(
    AnalyticsPrintContextResponse Context,
    string Purpose,
    AnalyticsManagementPackSummaryResponse PackSummary,
    AnalyticsManagementPackVerificationResponse Verification);
