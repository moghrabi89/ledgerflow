namespace LedgerFlow.Application.Closing;

public interface IPeriodCloseStore
{
    Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
        long companyId,
        EvaluatePeriodCloseChecklistQuery query,
        CancellationToken cancellationToken);

    Task<ClosingWorkspaceSummary?> GetWorkspaceSummaryAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
        long companyId,
        long? fiscalYearId,
        long? accountingPeriodId,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
        long companyId,
        long periodCloseRunId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
        long companyId,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<OpeningBalanceSnapshotView?> GetOpeningBalanceSnapshotAsync(
        long companyId,
        long yearEndCloseRunId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
        long companyId,
        long? periodCloseRunId,
        long? yearEndCloseRunId,
        CancellationToken cancellationToken);

    Task<PeriodReopenContext?> GetPeriodReopenContextAsync(
        long companyId,
        long accountingPeriodId,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
        long companyId,
        SoftClosePeriodCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> HardClosePeriodAsync(
        long companyId,
        HardClosePeriodCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> ReopenPeriodAsync(
        long companyId,
        ReopenPeriodCommand command,
        bool hasApprovedReopenWorkflow,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        byte[]? expectedRowVersion = null);

    Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
        long companyId,
        ExecuteYearEndCloseCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
        long companyId,
        ReverseYearEndCloseCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);
}
