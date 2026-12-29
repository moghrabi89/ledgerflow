using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Application.Budgeting;

public interface IBudgetingStore
{
    Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
        long companyId,
        long? fiscalYearId,
        string? budgetCode,
        BudgetVersionStatus? status,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken);

    Task<BudgetVersionApprovalWorkflowContext?> GetVersionApprovalWorkflowContextAsync(
        long companyId,
        long budgetVersionId,
        CancellationToken cancellationToken);

    Task<BudgetRevisionApprovalWorkflowContext?> GetRevisionApprovalWorkflowContextAsync(
        long companyId,
        long budgetRevisionId,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
        long companyId,
        CreateBudgetVersionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
        long companyId,
        ReplaceBudgetVersionLinesCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BudgetVersionDetailDto> ApproveVersionAsync(
        long companyId,
        ApproveBudgetVersionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        string? expectedContentSha256 = null);

    Task<BudgetVersionDetailDto> LockVersionAsync(
        long companyId,
        LockBudgetVersionCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BudgetRevisionDto> CreateRevisionDraftAsync(
        long companyId,
        CreateBudgetRevisionDraftCommand command,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BudgetRevisionDto> ApproveRevisionAsync(
        long companyId,
        ApproveBudgetRevisionCommand command,
        long? resolvedWorkflowRequestId,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
        long companyId,
        BudgetVarianceQuery query,
        CancellationToken cancellationToken);

    Task<RollingForecastReportDto> GetRollingForecastReportAsync(
        long companyId,
        RollingForecastQuery query,
        CancellationToken cancellationToken);
}
