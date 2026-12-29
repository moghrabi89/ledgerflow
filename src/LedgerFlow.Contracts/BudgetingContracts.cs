namespace LedgerFlow.Contracts;

public sealed record BudgetLineInputContract(
    long AccountId,
    long AccountingPeriodId,
    decimal PlannedAmount,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null,
    string? Notes = null);

public sealed record BudgetAnnualAllocationContract(
    long AccountId,
    decimal AnnualAmount,
    string Method = "Even",
    IReadOnlyList<decimal>? CustomWeights = null,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null,
    string? Notes = null);

public sealed record CreateBudgetVersionDraftRequest(
    Guid CommandId,
    long FiscalYearId,
    string BudgetCode,
    string NameEn,
    string NameAr,
    string Kind,
    decimal WarningThresholdPercent = 85.00m,
    decimal ExceededThresholdPercent = 100.00m,
    string? Notes = null,
    IReadOnlyList<BudgetLineInputContract>? Lines = null,
    IReadOnlyList<BudgetAnnualAllocationContract>? AnnualAllocations = null);

public sealed record ReplaceBudgetVersionLinesRequest(
    Guid CommandId,
    string? ExpectedRowVersion = null,
    IReadOnlyList<BudgetLineInputContract>? Lines = null,
    IReadOnlyList<BudgetAnnualAllocationContract>? AnnualAllocations = null,
    string? Notes = null);

public sealed record ApproveBudgetVersionRequest(
    Guid CommandId,
    string? ExpectedRowVersion = null,
    long? WorkflowApprovalRequestId = null,
    string? Reason = null);

public sealed record LockBudgetVersionRequest(
    Guid CommandId,
    string? ExpectedRowVersion = null,
    string? Reason = null);

public sealed record BudgetRevisionLineInputContract(
    long AccountId,
    long AccountingPeriodId,
    decimal DeltaAmount,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null);

public sealed record CreateBudgetRevisionDraftRequest(
    Guid CommandId,
    string Kind,
    string Reason,
    IReadOnlyList<BudgetRevisionLineInputContract> Lines);

public sealed record ApproveBudgetRevisionRequest(
    Guid CommandId,
    string? ExpectedRowVersion = null,
    long? WorkflowApprovalRequestId = null,
    string? Reason = null);

public sealed record BudgetVersionSummaryResponse(
    long Id,
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    string BudgetCode,
    string NameEn,
    string NameAr,
    string Kind,
    int VersionNumber,
    string Status,
    decimal WarningThresholdPercent,
    decimal ExceededThresholdPercent,
    decimal TotalPlannedAmount,
    decimal EffectiveTotalAmount,
    string? ContentSha256,
    string? Notes,
    long? WorkflowApprovalRequestId,
    Guid CommandId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    long? LockedByUserId,
    DateTimeOffset? LockedAtUtc,
    DateTimeOffset? SupersededAtUtc,
    string RowVersion);

public sealed record BudgetLineResponse(
    long Id,
    long BudgetVersionId,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    string AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    string PeriodName,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
    string DimensionKey,
    decimal PlannedAmount,
    decimal ApprovedRevisionDelta,
    decimal EffectiveAmount,
    string? Notes);

public sealed record BudgetRevisionLineResponse(
    long Id,
    long BudgetRevisionId,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    long AccountingPeriodId,
    int PeriodNo,
    string PeriodName,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
    string DimensionKey,
    decimal PreviousAmount,
    decimal DeltaAmount,
    decimal NewAmount);

public sealed record BudgetRevisionResponse(
    long Id,
    long CompanyId,
    long BudgetVersionId,
    int RevisionNo,
    string Kind,
    string Status,
    decimal NetDeltaAmount,
    string Reason,
    long? WorkflowApprovalRequestId,
    Guid CommandId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    string RowVersion,
    IReadOnlyList<BudgetRevisionLineResponse> Lines);

public sealed record BudgetVersionDetailResponse(
    BudgetVersionSummaryResponse Summary,
    IReadOnlyList<BudgetLineResponse> Lines,
    IReadOnlyList<BudgetRevisionResponse> Revisions);

public sealed record BudgetVarianceLineResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    string AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
    string DimensionKey,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal RawVariance,
    decimal? FavorableVariance,
    decimal? UtilizationPercent,
    string Favorability,
    string ThresholdSeverity,
    bool IsUnbudgetedActual,
    bool IsUnassignedDimension);

public sealed record BudgetVarianceReportResponse(
    long CompanyId,
    long BudgetVersionId,
    string BudgetCode,
    string BudgetNameEn,
    string BudgetNameAr,
    string Kind,
    int VersionNumber,
    string Status,
    long FiscalYearId,
    string FiscalYearCode,
    int FromPeriodNo,
    int ToPeriodNo,
    decimal WarningThresholdPercent,
    decimal ExceededThresholdPercent,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    IReadOnlyList<BudgetVarianceLineResponse> Lines,
    decimal TotalBudget,
    decimal TotalBudgetedActuals,
    decimal TotalUnbudgetedActuals,
    decimal TotalGlActuals,
    decimal ReconciliationDifference,
    int ExceededCount,
    int WarningCount,
    int UnbudgetedCount,
    bool IsReconciled);

public sealed record RollingForecastLineResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    string AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId,
    string DimensionKey,
    bool UsesActual,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal ForecastAmount,
    decimal VarianceToBudget);

public sealed record RollingForecastReportResponse(
    long CompanyId,
    long BudgetVersionId,
    string BudgetCode,
    string BudgetNameEn,
    string BudgetNameAr,
    string Kind,
    int VersionNumber,
    string Status,
    long FiscalYearId,
    string FiscalYearCode,
    int ClosedThroughPeriodNo,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    IReadOnlyList<RollingForecastLineResponse> Lines,
    decimal TotalBudget,
    decimal TotalActualToDate,
    decimal TotalRemainingForecast,
    decimal TotalFullYearForecast,
    decimal TotalVarianceToBudget);

public sealed record BudgetVariancePrintModelResponse(
    ReportPrintContextResponse Context,
    string Purpose,
    BudgetVarianceReportResponse Report);

public sealed record RollingForecastPrintModelResponse(
    ReportPrintContextResponse Context,
    string Purpose,
    RollingForecastReportResponse Report);
