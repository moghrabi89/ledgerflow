namespace LedgerFlow.Application.Closing;

public interface IPeriodCloseService
{
    Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
        PeriodCloseActor actor,
        EvaluatePeriodCloseChecklistQuery query,
        CancellationToken cancellationToken);

    Task<ClosingWorkspaceSummary> GetWorkspaceSummaryAsync(
        PeriodCloseActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
        PeriodCloseActor actor,
        long? fiscalYearId,
        long? accountingPeriodId,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
        PeriodCloseActor actor,
        long periodCloseRunId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
        PeriodCloseActor actor,
        long? fiscalYearId,
        CancellationToken cancellationToken);

    Task<OpeningBalanceSnapshotView> GetOpeningBalanceSnapshotAsync(
        PeriodCloseActor actor,
        long yearEndCloseRunId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
        PeriodCloseActor actor,
        long? periodCloseRunId,
        long? yearEndCloseRunId,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
        PeriodCloseActor actor,
        SoftClosePeriodCommand command,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> HardClosePeriodAsync(
        PeriodCloseActor actor,
        HardClosePeriodCommand command,
        CancellationToken cancellationToken);

    Task<PeriodCloseRunSummary> ReopenPeriodAsync(
        PeriodCloseActor actor,
        ReopenPeriodCommand command,
        CancellationToken cancellationToken);

    Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
        PeriodCloseActor actor,
        ExecuteYearEndCloseCommand command,
        CancellationToken cancellationToken);

    Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
        PeriodCloseActor actor,
        ReverseYearEndCloseCommand command,
        CancellationToken cancellationToken);
}
