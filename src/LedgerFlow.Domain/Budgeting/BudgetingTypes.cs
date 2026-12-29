using System.Globalization;
using LedgerFlow.Domain.Accounting;

namespace LedgerFlow.Domain.Budgeting;

public enum BudgetVersionKind
{
    OriginalBudget = 1,
    RevisedBudget = 2,
    RollingForecast = 3,
    Scenario = 4
}

public enum BudgetVersionStatus
{
    Draft = 1,
    Approved = 2,
    Locked = 3,
    Superseded = 4
}

public enum BudgetAllocationMethod
{
    Even = 1,
    CustomWeights = 2
}

public enum BudgetRevisionKind
{
    Transfer = 1,
    Supplementary = 2,
    Reduction = 3
}

public enum BudgetRevisionStatus
{
    Draft = 1,
    Approved = 2
}

public enum VarianceFavorability
{
    Neutral = 0,
    Favorable = 1,
    Unfavorable = 2
}

public enum BudgetThresholdSeverity
{
    WithinBudget = 0,
    Warning = 1,
    Exceeded = 2,
    Unbudgeted = 3
}

public sealed record BudgetDimensionSlice(
    long? BranchId,
    long? DepartmentId,
    long? CostCenterId,
    long? ProjectId,
    long? ProfitCenterId)
{
    public static BudgetDimensionSlice Unassigned { get; } = new(null, null, null, null, null);

    public bool IsUnassigned =>
        BranchId == null &&
        DepartmentId == null &&
        CostCenterId == null &&
        ProjectId == null &&
        ProfitCenterId == null;

    public string ToDimensionKey() =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"B:{BranchId ?? 0}|D:{DepartmentId ?? 0}|C:{CostCenterId ?? 0}|P:{ProjectId ?? 0}|R:{ProfitCenterId ?? 0}");
}

public sealed record BudgetLineInput(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    bool IsPostingAccount,
    bool IsActive,
    long AccountingPeriodId,
    int PeriodNo,
    BudgetDimensionSlice Dimensions,
    decimal PlannedAmount);

public sealed record BudgetRevisionLineInput(
    long AccountId,
    long AccountingPeriodId,
    BudgetDimensionSlice Dimensions,
    decimal CurrentAmount,
    decimal DeltaAmount);

public sealed record BudgetActualEntryInput(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    bool IsPeriodClosed,
    BudgetDimensionSlice Dimensions,
    decimal ActualAmount);

public sealed record BudgetVarianceLineResult(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    BudgetDimensionSlice Dimensions,
    string DimensionKey,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal RawVariance,
    decimal? FavorableVariance,
    decimal? UtilizationPercent,
    VarianceFavorability Favorability,
    BudgetThresholdSeverity ThresholdSeverity,
    bool IsUnbudgetedActual,
    bool IsUnassignedDimension);

public sealed record BudgetVarianceReportResult(
    IReadOnlyList<BudgetVarianceLineResult> Lines,
    decimal TotalBudget,
    decimal TotalBudgetedActuals,
    decimal TotalUnbudgetedActuals,
    decimal TotalGlActuals,
    decimal ReconciliationDifference,
    int ExceededCount,
    int WarningCount,
    int UnbudgetedCount,
    bool IsReconciled);

public sealed record RollingForecastLineResult(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    BudgetDimensionSlice Dimensions,
    string DimensionKey,
    bool UsesActual,
    decimal BudgetAmount,
    decimal ActualAmount,
    decimal ForecastAmount,
    decimal VarianceToBudget);

public sealed record RollingForecastResult(
    IReadOnlyList<RollingForecastLineResult> Lines,
    decimal TotalBudget,
    decimal TotalActualToDate,
    decimal TotalRemainingForecast,
    decimal TotalFullYearForecast,
    decimal TotalVarianceToBudget);
