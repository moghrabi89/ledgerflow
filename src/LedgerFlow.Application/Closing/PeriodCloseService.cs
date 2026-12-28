using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Application.Closing;

public sealed class PeriodCloseService(
    IPeriodCloseStore store,
    WorkflowApprovalGate? workflowApprovalGate = null,
    TimeProvider? timeProvider = null) : IPeriodCloseService
{
    public const string PermissionDeniedErrorCode = "CLOSE_PERMISSION_DENIED";
    public const string ResourceNotFoundErrorCode = "CLOSE_RESOURCE_NOT_FOUND";
    public const string InvalidCommandErrorCode = "CLOSE_INVALID_COMMAND";
    public const string PeriodReopenWorkflowPolicyKey = "period-close-reopen";
    public const string PeriodReopenWorkflowSubjectType = "AccountingPeriod";

    private readonly IPeriodCloseStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static WorkflowPayloadBinding BuildReopenWorkflowBinding(PeriodReopenContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WorkflowPayloadBindingFactory.Create(
            context.RowVersion,
            [
                context.FiscalYearId.ToString(CultureInfo.InvariantCulture),
                context.AccountingPeriodId.ToString(CultureInfo.InvariantCulture),
                context.PeriodNumber.ToString(CultureInfo.InvariantCulture),
                context.Status.ToString()
            ]);
    }

    public Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
        PeriodCloseActor actor,
        EvaluatePeriodCloseChecklistQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);
        EnsurePermission(actor, PermissionKeys.ClosingView);
        EnsurePositiveId(query.AccountingPeriodId, "AccountingPeriodId");

        return _store.EvaluateChecklistAsync(actor.CompanyId, query, cancellationToken);
    }

    public async Task<ClosingWorkspaceSummary> GetWorkspaceSummaryAsync(
        PeriodCloseActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);
        EnsurePositiveId(fiscalYearId, "FiscalYearId");

        var summary = await _store.GetWorkspaceSummaryAsync(
            actor.CompanyId,
            fiscalYearId,
            cancellationToken);
        if (summary is null)
        {
            throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Fiscal year {fiscalYearId} was not found.");
        }

        return summary;
    }

    public Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
        PeriodCloseActor actor,
        long? fiscalYearId,
        long? accountingPeriodId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);

        return _store.ListPeriodCloseRunsAsync(
            actor.CompanyId,
            fiscalYearId,
            accountingPeriodId,
            cancellationToken);
    }

    public Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
        PeriodCloseActor actor,
        long periodCloseRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);
        EnsurePositiveId(periodCloseRunId, "PeriodCloseRunId");

        return _store.GetPeriodCloseRunAsync(
            actor.CompanyId,
            periodCloseRunId,
            cancellationToken);
    }

    public Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
        PeriodCloseActor actor,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);

        return _store.ListYearEndCloseRunsAsync(
            actor.CompanyId,
            fiscalYearId,
            cancellationToken);
    }

    public async Task<OpeningBalanceSnapshotView> GetOpeningBalanceSnapshotAsync(
        PeriodCloseActor actor,
        long yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);
        EnsurePositiveId(yearEndCloseRunId, "YearEndCloseRunId");

        var snapshot = await _store.GetOpeningBalanceSnapshotAsync(
            actor.CompanyId,
            yearEndCloseRunId,
            cancellationToken);
        if (snapshot is null)
        {
            throw new PeriodCloseDomainException(
                ResourceNotFoundErrorCode,
                $"Year-end close run {yearEndCloseRunId} was not found.");
        }

        return snapshot;
    }

    public Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
        PeriodCloseActor actor,
        long? periodCloseRunId,
        long? yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.ClosingView);

        if (!periodCloseRunId.HasValue && !yearEndCloseRunId.HasValue)
        {
            throw new PeriodCloseDomainException(
                InvalidCommandErrorCode,
                "Either PeriodCloseRunId or YearEndCloseRunId must be supplied to query audit evidence.");
        }

        return _store.ListAuditEvidenceAsync(
            actor.CompanyId,
            periodCloseRunId,
            yearEndCloseRunId,
            cancellationToken);
    }

    public Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
        PeriodCloseActor actor,
        SoftClosePeriodCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.ClosingManage);
        EnsurePositiveId(command.AccountingPeriodId, "AccountingPeriodId");
        EnsureValidCommandId(command.CommandId);

        return _store.SoftClosePeriodAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<PeriodCloseRunSummary> HardClosePeriodAsync(
        PeriodCloseActor actor,
        HardClosePeriodCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.ClosingManage);
        EnsurePositiveId(command.AccountingPeriodId, "AccountingPeriodId");
        EnsureValidCommandId(command.CommandId);

        return _store.HardClosePeriodAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public async Task<PeriodCloseRunSummary> ReopenPeriodAsync(
        PeriodCloseActor actor,
        ReopenPeriodCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.ClosingReopen);
        EnsurePositiveId(command.AccountingPeriodId, "AccountingPeriodId");
        EnsureValidCommandId(command.CommandId);

        var hasApprovedWorkflow = false;
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;

        var reopenContext = await _store.GetPeriodReopenContextAsync(
            actor.CompanyId,
            command.AccountingPeriodId,
            cancellationToken);

        if (reopenContext is not null &&
            reopenContext.Status == AccountingPeriodStatus.Locked &&
            _workflowApprovalGate is not null &&
            reopenContext.RowVersion.Length == 8)
        {
            var binding = BuildReopenWorkflowBinding(reopenContext);
            var gateResult = await _workflowApprovalGate.CheckAsync(
                actor.CompanyId,
                PeriodReopenWorkflowPolicyKey,
                PeriodReopenWorkflowSubjectType,
                reopenContext.AccountingPeriodId,
                binding,
                cancellationToken);

            if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                gateResult.Workflow is not null)
            {
                hasApprovedWorkflow = true;
                resolvedWorkflowRequestId ??= gateResult.Workflow.Id;
            }
        }

        return await _store.ReopenPeriodAsync(
            actor.CompanyId,
            command,
            hasApprovedWorkflow,
            resolvedWorkflowRequestId,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken,
            expectedRowVersion: hasApprovedWorkflow ? reopenContext?.RowVersion : null);
    }

    public Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
        PeriodCloseActor actor,
        ExecuteYearEndCloseCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.ClosingYearEnd);
        EnsurePositiveId(command.FiscalYearId, "FiscalYearId");
        EnsurePositiveId(command.RetainedEarningsAccountId, "RetainedEarningsAccountId");
        EnsureValidCommandId(command.CommandId);

        return _store.ExecuteYearEndCloseAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
        PeriodCloseActor actor,
        ReverseYearEndCloseCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.ClosingYearEnd);
        EnsurePositiveId(command.YearEndCloseRunId, "YearEndCloseRunId");
        EnsureValidCommandId(command.CommandId);

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new PeriodCloseDomainException(
                InvalidCommandErrorCode,
                "A reversal reason is required to reverse a year-end close.");
        }

        return _store.ReverseYearEndCloseAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    private static void EnsurePermission(PeriodCloseActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new PeriodCloseDomainException(
                PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this closing operation.");
        }
    }

    private static void EnsurePositiveId(long id, string name)
    {
        if (id < 1)
        {
            throw new PeriodCloseDomainException(
                InvalidCommandErrorCode,
                $"{name} must be a positive identifier.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new PeriodCloseDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required for idempotent closing operations.");
        }
    }
}
