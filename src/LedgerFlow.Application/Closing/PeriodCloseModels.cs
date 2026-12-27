using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Application.Closing;

public sealed record PeriodCloseActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record ManualChecklistItemInput(
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    bool IsCompleted,
    string? Summary = null);

public sealed record EvaluatePeriodCloseChecklistQuery(
    long AccountingPeriodId,
    IReadOnlyList<ManualChecklistItemInput>? ManualChecklistItems = null);

public sealed record PeriodCloseChecklistItemView(
    CloseChecklistCategory Category,
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    decimal VarianceAmount,
    int OpenExceptionCount,
    bool IsCompleted,
    CloseChecklistItemStatus Status,
    string Summary);

public sealed record PeriodCloseChecklistResult(
    long FiscalYearId,
    string FiscalYearCode,
    FiscalYearStatus FiscalYearStatus,
    bool IsFiscalYearClosed,
    long AccountingPeriodId,
    short PeriodNumber,
    string PeriodName,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    AccountingPeriodStatus PeriodStatus,
    bool AllowSoftClose,
    bool CanSoftClose,
    bool CanHardClose,
    int BlockingCount,
    int WarningCount,
    IReadOnlyList<PeriodCloseChecklistItemView> Items);

public sealed record SoftClosePeriodCommand(
    long AccountingPeriodId,
    Guid CommandId,
    string? Notes = null,
    IReadOnlyList<ManualChecklistItemInput>? ManualChecklistItems = null);

public sealed record HardClosePeriodCommand(
    long AccountingPeriodId,
    Guid CommandId,
    string? Notes = null,
    IReadOnlyList<ManualChecklistItemInput>? ManualChecklistItems = null);

public sealed record ReopenPeriodCommand(
    long AccountingPeriodId,
    Guid CommandId,
    string Reason,
    long? WorkflowApprovalRequestId = null);

public sealed record ExecuteYearEndCloseCommand(
    long FiscalYearId,
    long RetainedEarningsAccountId,
    Guid CommandId,
    string? Notes = null);

public sealed record ReverseYearEndCloseCommand(
    long YearEndCloseRunId,
    Guid CommandId,
    string Reason);

public sealed record PeriodCloseRunSummary(
    long Id,
    long CompanyId,
    long FiscalYearId,
    long AccountingPeriodId,
    PeriodCloseMode Mode,
    PeriodCloseRunStatus Status,
    Guid CommandId,
    int BlockingCount,
    int WarningCount,
    long InitiatedByUserId,
    DateTimeOffset InitiatedAtUtc,
    long? CompletedByUserId,
    DateTimeOffset? CompletedAtUtc,
    long? ReopenedByUserId,
    DateTimeOffset? ReopenedAtUtc,
    string? ReopenReason,
    long? ReopenWorkflowRequestId,
    string? Notes,
    string RowVersion,
    IReadOnlyList<PeriodCloseChecklistItemView> Items);

public sealed record YearEndCloseRunSummary(
    long Id,
    long CompanyId,
    long FiscalYearId,
    long RetainedEarningsAccountId,
    long? ClosingJournalEntryId,
    string? ClosingJournalNo,
    long? ReversalJournalEntryId,
    string? ReversalJournalNo,
    YearEndCloseStatus Status,
    decimal NetIncome,
    decimal TotalDebit,
    decimal TotalCredit,
    string SnapshotSha256,
    Guid CommandId,
    long ClosedByUserId,
    DateTimeOffset ClosedAtUtc,
    long? ReversedByUserId,
    DateTimeOffset? ReversedAtUtc,
    string? ReversalReason,
    int OpeningBalanceAccountCount,
    string RowVersion);

public sealed record OpeningBalanceSnapshotLineView(
    long Id,
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    decimal OpeningDebit,
    decimal OpeningCredit);

public sealed record OpeningBalanceSnapshotView(
    long YearEndCloseRunId,
    long FiscalYearId,
    string SnapshotSha256,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    int AccountCount,
    IReadOnlyList<OpeningBalanceSnapshotLineView> Lines);

public sealed record PeriodCloseEvidenceView(
    long Id,
    long? PeriodCloseRunId,
    long? YearEndCloseRunId,
    CloseEvidenceType EvidenceType,
    string Summary,
    string ContentSha256,
    string PayloadJson,
    long CapturedByUserId,
    DateTimeOffset CapturedAtUtc);

public sealed record ClosingPeriodOverviewItem(
    long PeriodId,
    short PeriodNumber,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    AccountingPeriodStatus Status,
    DateTime? LockedAtUtc,
    long? LockedByUserId,
    string? LockReason,
    long? LatestCloseRunId,
    PeriodCloseMode? LatestCloseMode,
    PeriodCloseRunStatus? LatestCloseStatus,
    string RowVersion);

public sealed record ClosingWorkspaceSummary(
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly StartDate,
    DateOnly EndDate,
    FiscalYearStatus FiscalYearStatus,
    DateTime? ClosedAtUtc,
    long? ClosedByUserId,
    bool AllowSoftClose,
    bool HasActiveYearEndClose,
    YearEndCloseRunSummary? ActiveYearEndClose,
    IReadOnlyList<ClosingPeriodOverviewItem> Periods,
    IReadOnlyList<PeriodCloseRunSummary> RecentCloseRuns,
    IReadOnlyList<YearEndCloseRunSummary> YearEndCloseRuns);

public sealed record PeriodReopenContext(
    long FiscalYearId,
    long AccountingPeriodId,
    short PeriodNumber,
    AccountingPeriodStatus Status,
    byte[] RowVersion);
