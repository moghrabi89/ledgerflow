using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Application.Budgeting;

public sealed record BudgetingActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine = null)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record BudgetLineDraftInput(
    long AccountId,
    long AccountingPeriodId,
    BudgetDimensionSlice? Dimensions,
    decimal PlannedAmount,
    string? Notes = null);

public sealed record AnnualBudgetAllocationInput(
    long AccountId,
    BudgetDimensionSlice? Dimensions,
    decimal AnnualAmount,
    BudgetAllocationMethod Method = BudgetAllocationMethod.Even,
    IReadOnlyList<decimal>? CustomWeights = null,
    string? Notes = null);

public sealed record BudgetRevisionLineDraftInput(
    long AccountId,
    long AccountingPeriodId,
    BudgetDimensionSlice? Dimensions,
    decimal DeltaAmount);

public sealed record CreateBudgetVersionDraftCommand(
    Guid CommandId,
    long FiscalYearId,
    string BudgetCode,
    string NameEn,
    string NameAr,
    BudgetVersionKind Kind,
    decimal WarningThresholdPercent = 85.00m,
    decimal ExceededThresholdPercent = 100.00m,
    string? Notes = null,
    IReadOnlyList<BudgetLineDraftInput>? Lines = null,
    IReadOnlyList<AnnualBudgetAllocationInput>? AnnualAllocations = null);

public sealed record ReplaceBudgetVersionLinesCommand(
    Guid CommandId,
    long BudgetVersionId,
    string? ExpectedRowVersion = null,
    IReadOnlyList<BudgetLineDraftInput>? Lines = null,
    IReadOnlyList<AnnualBudgetAllocationInput>? AnnualAllocations = null,
    string? Notes = null);

public sealed record ApproveBudgetVersionCommand(
    Guid CommandId,
    long BudgetVersionId,
    string? ExpectedRowVersion = null,
    long? WorkflowApprovalRequestId = null,
    string? Reason = null);

public sealed record LockBudgetVersionCommand(
    Guid CommandId,
    long BudgetVersionId,
    string? ExpectedRowVersion = null,
    string? Reason = null);

public sealed record CreateBudgetRevisionDraftCommand(
    Guid CommandId,
    long BudgetVersionId,
    BudgetRevisionKind Kind,
    string Reason,
    IReadOnlyList<BudgetRevisionLineDraftInput> Lines);

public sealed record ApproveBudgetRevisionCommand(
    Guid CommandId,
    long BudgetRevisionId,
    string? ExpectedRowVersion = null,
    long? WorkflowApprovalRequestId = null,
    string? Reason = null);

public sealed record BudgetVarianceQuery(
    long BudgetVersionId,
    int? FromPeriodNo = null,
    int? ToPeriodNo = null,
    long? AccountId = null,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null,
    bool IncludeUnbudgeted = true);

public sealed record RollingForecastQuery(
    long BudgetVersionId,
    int? ClosedThroughPeriodNo = null,
    long? AccountId = null,
    long? BranchId = null,
    long? DepartmentId = null,
    long? CostCenterId = null,
    long? ProjectId = null,
    long? ProfitCenterId = null);

public sealed record BudgetVersionApprovalWorkflowContext(
    long BudgetVersionId,
    string BudgetCode,
    int VersionNumber,
    BudgetVersionKind Kind,
    BudgetVersionStatus Status,
    string ContentSha256,
    byte[] RowVersion);

public sealed record BudgetRevisionApprovalWorkflowContext(
    long BudgetRevisionId,
    long BudgetVersionId,
    int RevisionNo,
    BudgetRevisionKind Kind,
    BudgetRevisionStatus Status,
    decimal NetDeltaAmount,
    byte[] RowVersion);

public sealed record BudgetVersionSummaryDto(
    long Id,
    long CompanyId,
    long FiscalYearId,
    string FiscalYearCode,
    string BudgetCode,
    string NameEn,
    string NameAr,
    BudgetVersionKind Kind,
    int VersionNumber,
    BudgetVersionStatus Status,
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

public sealed record BudgetLineDto(
    long Id,
    long BudgetVersionId,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    long AccountingPeriodId,
    int PeriodNo,
    string PeriodName,
    BudgetDimensionSlice Dimensions,
    string DimensionKey,
    decimal PlannedAmount,
    decimal ApprovedRevisionDelta,
    decimal EffectiveAmount,
    string? Notes);

public sealed record BudgetRevisionLineDto(
    long Id,
    long BudgetRevisionId,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    long AccountingPeriodId,
    int PeriodNo,
    string PeriodName,
    BudgetDimensionSlice Dimensions,
    string DimensionKey,
    decimal PreviousAmount,
    decimal DeltaAmount,
    decimal NewAmount);

public sealed record BudgetRevisionDto(
    long Id,
    long CompanyId,
    long BudgetVersionId,
    int RevisionNo,
    BudgetRevisionKind Kind,
    BudgetRevisionStatus Status,
    decimal NetDeltaAmount,
    string Reason,
    long? WorkflowApprovalRequestId,
    Guid CommandId,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    string RowVersion,
    IReadOnlyList<BudgetRevisionLineDto> Lines);

public sealed record BudgetVersionDetailDto(
    BudgetVersionSummaryDto Summary,
    IReadOnlyList<BudgetLineDto> Lines,
    IReadOnlyList<BudgetRevisionDto> Revisions);

public sealed record BudgetVarianceReportDto(
    long CompanyId,
    long BudgetVersionId,
    string BudgetCode,
    string BudgetNameEn,
    string BudgetNameAr,
    BudgetVersionKind Kind,
    int VersionNumber,
    BudgetVersionStatus Status,
    long FiscalYearId,
    string FiscalYearCode,
    int FromPeriodNo,
    int ToPeriodNo,
    decimal WarningThresholdPercent,
    decimal ExceededThresholdPercent,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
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

public sealed record RollingForecastReportDto(
    long CompanyId,
    long BudgetVersionId,
    string BudgetCode,
    string BudgetNameEn,
    string BudgetNameAr,
    BudgetVersionKind Kind,
    int VersionNumber,
    BudgetVersionStatus Status,
    long FiscalYearId,
    string FiscalYearCode,
    int ClosedThroughPeriodNo,
    string BaseCurrencyCode,
    byte BaseCurrencyScale,
    IReadOnlyList<RollingForecastLineResult> Lines,
    decimal TotalBudget,
    decimal TotalActualToDate,
    decimal TotalRemainingForecast,
    decimal TotalFullYearForecast,
    decimal TotalVarianceToBudget);
