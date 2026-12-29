using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Application.Budgeting;

public interface IBudgetingService
{
    Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
        BudgetingActor actor,
        long? fiscalYearId,
        string? budgetCode,
        BudgetVersionStatus? status,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
        BudgetingActor actor,
        long budgetVersionId,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
        BudgetingActor actor,
        CreateBudgetVersionDraftCommand command,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
        BudgetingActor actor,
        ReplaceBudgetVersionLinesCommand command,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> ApproveVersionAsync(
        BudgetingActor actor,
        ApproveBudgetVersionCommand command,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> LockVersionAsync(
        BudgetingActor actor,
        LockBudgetVersionCommand command,
        CancellationToken cancellationToken);

    Task<BudgetRevisionDto> CreateRevisionDraftAsync(
        BudgetingActor actor,
        CreateBudgetRevisionDraftCommand command,
        CancellationToken cancellationToken);

    Task<BudgetRevisionDto> ApproveRevisionAsync(
        BudgetingActor actor,
        ApproveBudgetRevisionCommand command,
        CancellationToken cancellationToken);

    Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
        BudgetingActor actor,
        BudgetVarianceQuery query,
        CancellationToken cancellationToken);

    Task<RollingForecastReportDto> GetRollingForecastReportAsync(
        BudgetingActor actor,
        RollingForecastQuery query,
        CancellationToken cancellationToken);
}
