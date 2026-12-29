using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Application.Budgeting;

public sealed class BudgetingService(
    IBudgetingStore store,
    WorkflowApprovalGate? workflowApprovalGate = null,
    TimeProvider? timeProvider = null) : IBudgetingService
{
    public const string PermissionDeniedErrorCode = "BUDGET_PERMISSION_DENIED";
    public const string ResourceNotFoundErrorCode = "BUDGET_RESOURCE_NOT_FOUND";
    public const string InvalidCommandErrorCode = "BUDGET_INVALID_COMMAND";
    public const string WorkflowApprovalRequiredErrorCode = "BUDGET_WORKFLOW_APPROVAL_REQUIRED";
    public const string ContentDriftErrorCode = "BUDGET_CONTENT_DRIFT";

    public const string VersionApproveWorkflowPolicyKey = "budget-version-approve";
    public const string VersionApproveWorkflowSubjectType = "BudgetVersion";

    public const string RevisionApproveWorkflowPolicyKey = "budget-revision-approve";
    public const string RevisionApproveWorkflowSubjectType = "BudgetRevision";

    private readonly IBudgetingStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static WorkflowPayloadBinding BuildVersionApprovalWorkflowBinding(
        BudgetVersionApprovalWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (string.IsNullOrWhiteSpace(context.ContentSha256))
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "A non-empty ContentSha256 is required to bind a budget version approval workflow.");
        }

        return WorkflowPayloadBindingFactory.Create(
            context.RowVersion,
            [
                context.BudgetVersionId.ToString(CultureInfo.InvariantCulture),
                context.BudgetCode.Trim(),
                context.VersionNumber.ToString(CultureInfo.InvariantCulture),
                context.Kind.ToString(),
                context.Status.ToString(),
                context.ContentSha256.Trim().ToLowerInvariant()
            ]);
    }

    public static WorkflowPayloadBinding BuildRevisionApprovalWorkflowBinding(
        BudgetRevisionApprovalWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WorkflowPayloadBindingFactory.Create(
            context.RowVersion,
            [
                context.BudgetRevisionId.ToString(CultureInfo.InvariantCulture),
                context.BudgetVersionId.ToString(CultureInfo.InvariantCulture),
                context.RevisionNo.ToString(CultureInfo.InvariantCulture),
                context.Kind.ToString(),
                context.Status.ToString(),
                context.NetDeltaAmount.ToString("0.0000", CultureInfo.InvariantCulture)
            ]);
    }

    public Task<IReadOnlyList<BudgetVersionSummaryDto>> ListVersionsAsync(
        BudgetingActor actor,
        long? fiscalYearId,
        string? budgetCode,
        BudgetVersionStatus? status,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.BudgetingView);

        if (fiscalYearId.HasValue)
        {
            EnsurePositiveId(fiscalYearId.Value, "FiscalYearId");
        }

        if (status.HasValue && !Enum.IsDefined(status.Value))
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                $"Budget version status '{status.Value}' is invalid.");
        }

        return _store.ListVersionsAsync(
            actor.CompanyId,
            fiscalYearId,
            budgetCode,
            status,
            cancellationToken);
    }

    public Task<BudgetVersionDetailDto?> GetVersionDetailAsync(
        BudgetingActor actor,
        long budgetVersionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.BudgetingView);
        EnsurePositiveId(budgetVersionId, "BudgetVersionId");

        return _store.GetVersionDetailAsync(actor.CompanyId, budgetVersionId, cancellationToken);
    }

    public Task<BudgetVersionDetailDto> CreateVersionDraftAsync(
        BudgetingActor actor,
        CreateBudgetVersionDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingManage);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.FiscalYearId, "FiscalYearId");

        var code = command.BudgetCode?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(code) || code.Length > 64)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "BudgetCode is required and must not exceed 64 characters.");
        }

        var nameEn = command.NameEn?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(nameEn) || nameEn.Length > 200)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "NameEn is required and must not exceed 200 characters.");
        }

        var nameAr = command.NameAr?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(nameAr) || nameAr.Length > 200)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "NameAr is required and must not exceed 200 characters.");
        }

        if (!Enum.IsDefined(command.Kind))
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                $"Budget version kind '{command.Kind}' is invalid.");
        }

        if (command.WarningThresholdPercent <= 0m ||
            command.ExceededThresholdPercent < command.WarningThresholdPercent)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                "Warning threshold must be positive and less than or equal to the exceeded threshold.");
        }

        if (command.Notes is not null && command.Notes.Trim().Length > 1000)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "Notes must not exceed 1000 characters.");
        }

        return _store.CreateVersionDraftAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<BudgetVersionDetailDto> ReplaceVersionDraftLinesAsync(
        BudgetingActor actor,
        ReplaceBudgetVersionLinesCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingManage);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.BudgetVersionId, "BudgetVersionId");

        if (command.Notes is not null && command.Notes.Trim().Length > 1000)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "Notes must not exceed 1000 characters.");
        }

        return _store.ReplaceVersionDraftLinesAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public async Task<BudgetVersionDetailDto> ApproveVersionAsync(
        BudgetingActor actor,
        ApproveBudgetVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingApprove);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.BudgetVersionId, "BudgetVersionId");

        var occurredAtUtc = _timeProvider.GetUtcNow();
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;
        string? expectedContentSha256 = null;

        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                VersionApproveWorkflowPolicyKey,
                occurredAtUtc.UtcDateTime,
                cancellationToken);

            var context = await _store.GetVersionApprovalWorkflowContextAsync(
                actor.CompanyId,
                command.BudgetVersionId,
                cancellationToken);

            if (context is not null && context.Status == BudgetVersionStatus.Draft)
            {
                expectedContentSha256 = context.ContentSha256;

                var binding = BuildVersionApprovalWorkflowBinding(context);
                var gateResult = await _workflowApprovalGate.CheckAsync(
                    actor.CompanyId,
                    VersionApproveWorkflowPolicyKey,
                    VersionApproveWorkflowSubjectType,
                    context.BudgetVersionId,
                    binding,
                    cancellationToken);

                if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                    gateResult.Workflow is not null)
                {
                    resolvedWorkflowRequestId = gateResult.Workflow.Id;
                }
                else if (isPolicyRequired)
                {
                    throw new BudgetingDomainException(
                        WorkflowApprovalRequiredErrorCode,
                        gateResult.Message ?? "An approved workflow is required to approve this budget version.");
                }
            }
            else if (context is null)
            {
                throw new BudgetingDomainException(
                    ResourceNotFoundErrorCode,
                    $"Budget version {command.BudgetVersionId} was not found.");
            }
        }

        return await _store.ApproveVersionAsync(
            actor.CompanyId,
            command,
            resolvedWorkflowRequestId,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken,
            expectedContentSha256);
    }

    public Task<BudgetVersionDetailDto> LockVersionAsync(
        BudgetingActor actor,
        LockBudgetVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingLock);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.BudgetVersionId, "BudgetVersionId");

        return _store.LockVersionAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<BudgetRevisionDto> CreateRevisionDraftAsync(
        BudgetingActor actor,
        CreateBudgetRevisionDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingManage);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.BudgetVersionId, "BudgetVersionId");

        if (!Enum.IsDefined(command.Kind))
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                $"Budget revision kind '{command.Kind}' is invalid.");
        }

        var reason = command.Reason?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "Revision reason is required and must not exceed 500 characters.");
        }

        if (command.Lines is null || command.Lines.Count == 0)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                "Budget revision must contain at least one line.");
        }

        return _store.CreateRevisionDraftAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public async Task<BudgetRevisionDto> ApproveRevisionAsync(
        BudgetingActor actor,
        ApproveBudgetRevisionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.BudgetingApprove);
        EnsureValidCommandId(command.CommandId);
        EnsurePositiveId(command.BudgetRevisionId, "BudgetRevisionId");

        var occurredAtUtc = _timeProvider.GetUtcNow();
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;

        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                RevisionApproveWorkflowPolicyKey,
                occurredAtUtc.UtcDateTime,
                cancellationToken);

            var context = await _store.GetRevisionApprovalWorkflowContextAsync(
                actor.CompanyId,
                command.BudgetRevisionId,
                cancellationToken);

            if (context is not null && context.Status == BudgetRevisionStatus.Draft)
            {
                var binding = BuildRevisionApprovalWorkflowBinding(context);
                var gateResult = await _workflowApprovalGate.CheckAsync(
                    actor.CompanyId,
                    RevisionApproveWorkflowPolicyKey,
                    RevisionApproveWorkflowSubjectType,
                    context.BudgetRevisionId,
                    binding,
                    cancellationToken);

                if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                    gateResult.Workflow is not null)
                {
                    resolvedWorkflowRequestId = gateResult.Workflow.Id;
                }
                else if (isPolicyRequired)
                {
                    throw new BudgetingDomainException(
                        WorkflowApprovalRequiredErrorCode,
                        gateResult.Message ?? "An approved workflow is required to approve this budget revision.");
                }
            }
            else if (context is null)
            {
                throw new BudgetingDomainException(
                    ResourceNotFoundErrorCode,
                    $"Budget revision {command.BudgetRevisionId} was not found.");
            }
        }

        return await _store.ApproveRevisionAsync(
            actor.CompanyId,
            command,
            resolvedWorkflowRequestId,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<BudgetVarianceReportDto> GetBudgetVarianceReportAsync(
        BudgetingActor actor,
        BudgetVarianceQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.BudgetingView);
        EnsurePositiveId(query.BudgetVersionId, "BudgetVersionId");
        ValidateVarianceQuery(query);

        return _store.GetBudgetVarianceReportAsync(actor.CompanyId, query, cancellationToken);
    }

    public Task<RollingForecastReportDto> GetRollingForecastReportAsync(
        BudgetingActor actor,
        RollingForecastQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.BudgetingView);
        EnsurePositiveId(query.BudgetVersionId, "BudgetVersionId");
        ValidateRollingForecastQuery(query);

        return _store.GetRollingForecastReportAsync(actor.CompanyId, query, cancellationToken);
    }

    private static void ValidateVarianceQuery(BudgetVarianceQuery query)
    {
        if (query.FromPeriodNo.HasValue && query.FromPeriodNo.Value < 1)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                "FromPeriodNo must be at least 1.");
        }

        if (query.ToPeriodNo.HasValue && query.ToPeriodNo.Value < 1)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                "ToPeriodNo must be at least 1.");
        }

        if (query.FromPeriodNo.HasValue &&
            query.ToPeriodNo.HasValue &&
            query.ToPeriodNo.Value < query.FromPeriodNo.Value)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                $"ToPeriodNo ({query.ToPeriodNo.Value}) cannot precede FromPeriodNo ({query.FromPeriodNo.Value}).");
        }

        ValidateOptionalPositiveId(query.AccountId, "AccountId");
        ValidateOptionalPositiveId(query.BranchId, "BranchId");
        ValidateOptionalPositiveId(query.DepartmentId, "DepartmentId");
        ValidateOptionalPositiveId(query.CostCenterId, "CostCenterId");
        ValidateOptionalPositiveId(query.ProjectId, "ProjectId");
        ValidateOptionalPositiveId(query.ProfitCenterId, "ProfitCenterId");
    }

    private static void ValidateRollingForecastQuery(RollingForecastQuery query)
    {
        if (query.ClosedThroughPeriodNo.HasValue && query.ClosedThroughPeriodNo.Value < 0)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                "ClosedThroughPeriodNo cannot be negative.");
        }

        ValidateOptionalPositiveId(query.AccountId, "AccountId");
        ValidateOptionalPositiveId(query.BranchId, "BranchId");
        ValidateOptionalPositiveId(query.DepartmentId, "DepartmentId");
        ValidateOptionalPositiveId(query.CostCenterId, "CostCenterId");
        ValidateOptionalPositiveId(query.ProjectId, "ProjectId");
        ValidateOptionalPositiveId(query.ProfitCenterId, "ProfitCenterId");
    }

    private static void EnsurePermission(BudgetingActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new BudgetingDomainException(
                PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this budgeting operation.");
        }
    }

    private static void EnsurePositiveId(long id, string name)
    {
        if (id < 1)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                $"{name} must be a positive identifier.");
        }
    }

    private static void ValidateOptionalPositiveId(long? id, string name)
    {
        if (id.HasValue && id.Value < 1)
        {
            throw new BudgetingDomainException(
                BudgetingRules.InvalidInputErrorCode,
                $"{name} must be a positive identifier.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new BudgetingDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required for idempotent budgeting mutations.");
        }
    }
}
