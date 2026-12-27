namespace LedgerFlow.Contracts;

public sealed record ManualChecklistItemRequest(
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    bool IsCompleted,
    string? Summary = null);

public sealed record EvaluateChecklistRequest(
    IReadOnlyList<ManualChecklistItemRequest>? ManualChecklistItems = null);

public sealed record PeriodCloseChecklistItemResponse(
    string Category,
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    decimal VarianceAmount,
    int OpenExceptionCount,
    bool IsCompleted,
    string Status,
    string Summary);

public sealed record PeriodCloseChecklistResponse(
    long FiscalYearId,
    string FiscalYearCode,
    string FiscalYearStatus,
    bool IsFiscalYearClosed,
    long AccountingPeriodId,
    short PeriodNumber,
    string PeriodName,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    string PeriodStatus,
    bool AllowSoftClose,
    bool CanSoftClose,
    bool CanHardClose,
    int BlockingCount,
    int WarningCount,
    IReadOnlyList<PeriodCloseChecklistItemResponse> Items);

public sealed record SoftClosePeriodRequest(
    Guid CommandId,
    string? Notes = null,
    IReadOnlyList<ManualChecklistItemRequest>? ManualChecklistItems = null);

public sealed record HardClosePeriodRequest(
    Guid CommandId,
    string? Notes = null,
    IReadOnlyList<ManualChecklistItemRequest>? ManualChecklistItems = null);

public sealed record ReopenPeriodRequest(
    Guid CommandId,
    string Reason,
    long? WorkflowApprovalRequestId = null);

public sealed record ExecuteYearEndCloseRequest(
    Guid CommandId,
    long FiscalYearId,
    long RetainedEarningsAccountId,
    string? Notes = null);

public sealed record ReverseYearEndCloseRequest(
    Guid CommandId,
    string Reason);

public sealed record PeriodCloseRunResponse(
    long Id,
    long CompanyId,
    long FiscalYearId,
    long AccountingPeriodId,
    string Mode,
    string Status,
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
    IReadOnlyList<PeriodCloseChecklistItemResponse> Items);

public sealed record YearEndCloseRunResponse(
    long Id,
    long CompanyId,
    long FiscalYearId,
    long RetainedEarningsAccountId,
    long? ClosingJournalEntryId,
    string? ClosingJournalNo,
    long? ReversalJournalEntryId,
    string? ReversalJournalNo,
    string Status,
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

public sealed record OpeningBalanceSnapshotLineResponse(
    long Id,
    long AccountId,
    string AccountCode,
    string AccountName,
    string AccountClass,
    decimal OpeningDebit,
    decimal OpeningCredit);

public sealed record OpeningBalanceSnapshotResponse(
    long YearEndCloseRunId,
    long FiscalYearId,
    string SnapshotSha256,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    int AccountCount,
    IReadOnlyList<OpeningBalanceSnapshotLineResponse> Lines);

public sealed record PeriodCloseAuditEvidenceResponse(
    long Id,
    long? PeriodCloseRunId,
    long? YearEndCloseRunId,
    string EvidenceType,
    string Summary,
    string ContentSha256,
    string PayloadJson,
    long CapturedByUserId,
    DateTimeOffset CapturedAtUtc);

public sealed record ClosingPeriodOverviewItemResponse(
    long PeriodId,
    short PeriodNumber,
    string PeriodName,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    DateTime? LockedAtUtc,
    long? LockedByUserId,
    string? LockReason,
    long? LatestCloseRunId,
    string? LatestCloseMode,
    string? LatestCloseStatus,
    string RowVersion);

public sealed record ClosingWorkspaceSummaryResponse(
    long FiscalYearId,
    string FiscalYearCode,
    DateOnly StartDate,
    DateOnly EndDate,
    string FiscalYearStatus,
    DateTime? ClosedAtUtc,
    long? ClosedByUserId,
    bool AllowSoftClose,
    bool HasActiveYearEndClose,
    YearEndCloseRunResponse? ActiveYearEndClose,
    IReadOnlyList<ClosingPeriodOverviewItemResponse> Periods,
    IReadOnlyList<PeriodCloseRunResponse> RecentCloseRuns,
    IReadOnlyList<YearEndCloseRunResponse> YearEndCloseRuns);
