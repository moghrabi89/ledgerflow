using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Domain.Closing;

public enum PeriodCloseMode : byte
{
    SoftClose = 1,
    HardClose = 2
}

public enum PeriodCloseRunStatus : byte
{
    InProgress = 1,
    Completed = 2,
    Reopened = 3,
    Blocked = 4
}

public enum CloseChecklistCategory : byte
{
    TrialBalance = 1,
    AccountsReceivable = 2,
    AccountsPayable = 3,
    BankingAndTreasury = 4,
    Inventory = 5,
    FixedAssets = 6,
    Tax = 7,
    EInvoicing = 8,
    PendingWorkflows = 9,
    ManualChecklist = 10,
    PayrollReconciliation = 11
}

public enum CloseChecklistItemStatus : byte
{
    Passed = 1,
    Blocked = 2,
    Warning = 3,
    PendingManual = 4,
    CompletedManual = 5
}

public enum YearEndCloseStatus : byte
{
    Completed = 1,
    Reversed = 2
}

public enum CloseEvidenceType : byte
{
    ChecklistSummary = 1,
    ReconciliationSnapshot = 2,
    OpeningBalanceSnapshot = 3,
    YearEndClosingJournal = 4,
    ReopenAuthorization = 5
}

public sealed record CloseReconciliationCheckInput(
    CloseChecklistCategory Category,
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    decimal VarianceAmount,
    int OpenExceptionCount,
    bool IsCompleted,
    string Summary);

public sealed record CloseChecklistEvaluatedItem(
    CloseChecklistCategory Category,
    string Code,
    string Name,
    bool IsMandatoryBlocker,
    decimal VarianceAmount,
    int OpenExceptionCount,
    bool IsCompleted,
    CloseChecklistItemStatus Status,
    string Summary);

public sealed record CloseChecklistEvaluationResult(
    bool CanSoftClose,
    bool CanHardClose,
    int BlockingCount,
    int WarningCount,
    IReadOnlyList<CloseChecklistEvaluatedItem> Items);

public sealed record PeriodSequenceSnapshot(
    long PeriodId,
    short PeriodNumber,
    AccountingPeriodStatus Status,
    bool IsYearClosed,
    bool HasActiveYearEndClose);

public sealed record PeriodCloseTransitionRequest(
    long TargetPeriodId,
    PeriodCloseMode TargetMode,
    bool AllowSoftClose,
    CloseChecklistEvaluationResult? ChecklistEvaluation,
    IReadOnlyList<PeriodSequenceSnapshot> FiscalYearPeriods);

public sealed record PeriodReopenTransitionRequest(
    long TargetPeriodId,
    string? ReopenReason,
    bool HasApprovedReopenWorkflow,
    IReadOnlyList<PeriodSequenceSnapshot> FiscalYearPeriods);

public sealed record RetainedEarningsAccountSpec(
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    bool IsPostable,
    bool IsActive);

public sealed record ProfitAndLossAccountBalance(
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    decimal NetDebit,
    decimal NetCredit)
{
    /// <summary>
    /// Signed net balance: positive indicates a debit balance, negative indicates a credit balance.
    /// </summary>
    public decimal NetBalance => NetDebit - NetCredit;
}

public sealed record YearEndClosingLinePlan(
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountName,
    decimal Debit,
    decimal Credit,
    string Description,
    bool IsRetainedEarningsLine);

public sealed record YearEndClosingJournalPlan(
    bool HasClosingJournal,
    decimal NetIncome,
    decimal TotalDebit,
    decimal TotalCredit,
    long RetainedEarningsAccountId,
    IReadOnlyList<YearEndClosingLinePlan> Lines);

public sealed record BalanceSheetAccountBalance(
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    decimal ClosingDebit,
    decimal ClosingCredit);

public sealed record OpeningBalanceSnapshotLine(
    long AccountId,
    string AccountCode,
    string AccountName,
    AccountClass AccountClass,
    decimal OpeningDebit,
    decimal OpeningCredit);

public sealed record OpeningBalanceSnapshotPlan(
    long FiscalYearId,
    long NextFiscalYearId,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    int AccountCount,
    string ContentSha256,
    IReadOnlyList<OpeningBalanceSnapshotLine> Lines);
