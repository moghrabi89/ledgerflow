using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Application.Ifrs;

public sealed class IfrsReadinessService(
    IIfrsReadinessStore store,
    WorkflowApprovalGate? workflowApprovalGate = null,
    TimeProvider? timeProvider = null) : IIfrsReadinessService
{
    public const string PermissionDeniedErrorCode = "IFRS_PERMISSION_DENIED";
    public const string ResourceNotFoundErrorCode = "IFRS_RESOURCE_NOT_FOUND";
    public const string InvalidCommandErrorCode = "IFRS_INVALID_COMMAND";
    public const string WorkflowApprovalRequiredErrorCode = "IFRS_WORKFLOW_APPROVAL_REQUIRED";

    public const string PolicyActivateWorkflowPolicyKey = "ifrs-policy-activate";
    public const string PolicyActivateWorkflowSubjectType = "AccountingPolicyVersion";

    public const string MappingActivateWorkflowPolicyKey = "ifrs-mapping-activate";
    public const string MappingActivateWorkflowSubjectType = "ReportMappingVersion";

    public const string LegalClaimDisclaimer =
        "IFRS-readiness controls implemented; external PR-IFRS / PR-MARKET sign-off required before any statutory IFRS compliance claim.";

    private readonly IIfrsReadinessStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public static WorkflowPayloadBinding BuildPolicyActivationWorkflowBinding(
        PolicyActivationWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WorkflowPayloadBindingFactory.Create(
            context.RowVersion,
            [
                context.PolicyVersionId.ToString(CultureInfo.InvariantCulture),
                context.PolicyCode.Trim(),
                context.EntityProfile.ToString(),
                context.VersionNumber.ToString(CultureInfo.InvariantCulture),
                context.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                context.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                context.Status.ToString()
            ]);
    }

    public static WorkflowPayloadBinding BuildMappingActivationWorkflowBinding(
        MappingActivationWorkflowContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        return WorkflowPayloadBindingFactory.Create(
            context.RowVersion,
            [
                context.ReportMappingVersionId.ToString(CultureInfo.InvariantCulture),
                context.MappingCode.Trim(),
                context.EntityProfile.ToString(),
                context.VersionNumber.ToString(CultureInfo.InvariantCulture),
                context.EffectiveFrom.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                context.EffectiveTo?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                context.Status.ToString()
            ]);
    }

    public Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
        IfrsReadinessActor actor,
        long? fiscalYearId,
        DateOnly? asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        if (fiscalYearId.HasValue)
        {
            EnsurePositiveId(fiscalYearId.Value, "FiscalYearId");
        }

        var effectiveDate = asOfDate ?? DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        return _store.GetWorkspaceSummaryAsync(
            actor.CompanyId,
            fiscalYearId,
            effectiveDate,
            LegalClaimDisclaimer,
            cancellationToken);
    }

    public Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
        IfrsReadinessActor actor,
        string? policyCode,
        IfrsEntityReportingProfile? entityProfile,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        if (entityProfile.HasValue && !Enum.IsDefined(entityProfile.Value))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                $"Entity reporting profile '{entityProfile.Value}' is invalid.");
        }

        return _store.ListPolicyVersionsAsync(
            actor.CompanyId,
            policyCode,
            entityProfile,
            cancellationToken);
    }

    public Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
        IfrsReadinessActor actor,
        long policyVersionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);
        EnsurePositiveId(policyVersionId, "PolicyVersionId");

        return _store.GetPolicyVersionAsync(actor.CompanyId, policyVersionId, cancellationToken);
    }

    public Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
        IfrsReadinessActor actor,
        CreatePolicyVersionDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsManagePolicies);
        EnsureValidCommandId(command.CommandId);

        return _store.CreatePolicyVersionDraftAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
        IfrsReadinessActor actor,
        UpdatePolicyVersionDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsManagePolicies);
        EnsurePositiveId(command.PolicyVersionId, "PolicyVersionId");
        EnsureValidCommandId(command.CommandId);
        EnsureRowVersion(command.RowVersion);

        return _store.UpdatePolicyVersionDraftAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public async Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
        IfrsReadinessActor actor,
        ActivatePolicyVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsActivate);
        EnsurePositiveId(command.PolicyVersionId, "PolicyVersionId");
        EnsureValidCommandId(command.CommandId);
        EnsureRowVersion(command.RowVersion);

        var occurredAtUtc = _timeProvider.GetUtcNow();
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;

        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                PolicyActivateWorkflowPolicyKey,
                occurredAtUtc.UtcDateTime,
                cancellationToken);

            var context = await _store.GetPolicyActivationWorkflowContextAsync(
                actor.CompanyId,
                command.PolicyVersionId,
                cancellationToken);

            if (context is not null &&
                context.Status == PolicyVersionStatus.Draft &&
                context.RowVersion.Length == 8)
            {
                var binding = BuildPolicyActivationWorkflowBinding(context);
                var gateResult = await _workflowApprovalGate.CheckAsync(
                    actor.CompanyId,
                    PolicyActivateWorkflowPolicyKey,
                    PolicyActivateWorkflowSubjectType,
                    context.PolicyVersionId,
                    binding,
                    cancellationToken);

                if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                    gateResult.Workflow is not null)
                {
                    resolvedWorkflowRequestId = gateResult.Workflow.Id;
                }
                else if (isPolicyRequired)
                {
                    throw new IfrsDomainException(
                        WorkflowApprovalRequiredErrorCode,
                        gateResult.Message ?? "An approved workflow is required to activate this accounting policy version.");
                }
            }
            else if (isPolicyRequired && context is null)
            {
                throw new IfrsDomainException(
                    ResourceNotFoundErrorCode,
                    $"Accounting policy version {command.PolicyVersionId} was not found.");
            }
        }

        return await _store.ActivatePolicyVersionAsync(
            actor.CompanyId,
            command,
            resolvedWorkflowRequestId,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
        IfrsReadinessActor actor,
        string policyCode,
        IfrsEntityReportingProfile entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        if (string.IsNullOrWhiteSpace(policyCode))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "Policy code is required to resolve an effective policy version.");
        }

        if (!Enum.IsDefined(entityProfile))
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                $"Entity reporting profile '{entityProfile}' is invalid.");
        }

        if (asOfDate == default)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "As-of date is required to resolve an effective policy version.");
        }

        return _store.ResolveEffectivePolicyAsync(
            actor.CompanyId,
            policyCode.Trim(),
            entityProfile,
            asOfDate,
            cancellationToken);
    }

    public Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
        IfrsReadinessActor actor,
        string? mappingCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        return _store.ListReportMappingVersionsAsync(
            actor.CompanyId,
            mappingCode,
            cancellationToken);
    }

    public Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
        IfrsReadinessActor actor,
        long reportMappingVersionId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);
        EnsurePositiveId(reportMappingVersionId, "ReportMappingVersionId");

        return _store.GetReportMappingVersionAsync(
            actor.CompanyId,
            reportMappingVersionId,
            cancellationToken);
    }

    public Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
        IfrsReadinessActor actor,
        CreateReportMappingVersionDraftCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsManageMappings);
        EnsureValidCommandId(command.CommandId);

        return _store.CreateReportMappingVersionDraftAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
        IfrsReadinessActor actor,
        long reportMappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);
        EnsurePositiveId(reportMappingVersionId, "ReportMappingVersionId");
        EnsurePositiveId(fiscalYearId, "FiscalYearId");

        return _store.EvaluateReportMappingCompletenessAsync(
            actor.CompanyId,
            reportMappingVersionId,
            fiscalYearId,
            cancellationToken);
    }

    public async Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
        IfrsReadinessActor actor,
        ActivateReportMappingVersionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsActivate);
        EnsurePositiveId(command.ReportMappingVersionId, "ReportMappingVersionId");
        EnsurePositiveId(command.FiscalYearId, "FiscalYearId");
        EnsureValidCommandId(command.CommandId);
        EnsureRowVersion(command.RowVersion);

        var occurredAtUtc = _timeProvider.GetUtcNow();
        long? resolvedWorkflowRequestId = command.WorkflowApprovalRequestId;

        if (_workflowApprovalGate is not null)
        {
            var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
                actor.CompanyId,
                MappingActivateWorkflowPolicyKey,
                occurredAtUtc.UtcDateTime,
                cancellationToken);

            var context = await _store.GetMappingActivationWorkflowContextAsync(
                actor.CompanyId,
                command.ReportMappingVersionId,
                cancellationToken);

            if (context is not null &&
                context.Status == ReportMappingVersionStatus.Draft &&
                context.RowVersion.Length == 8)
            {
                var binding = BuildMappingActivationWorkflowBinding(context);
                var gateResult = await _workflowApprovalGate.CheckAsync(
                    actor.CompanyId,
                    MappingActivateWorkflowPolicyKey,
                    MappingActivateWorkflowSubjectType,
                    context.ReportMappingVersionId,
                    binding,
                    cancellationToken);

                if (gateResult.Status == WorkflowApprovalGateStatus.Approved &&
                    gateResult.Workflow is not null)
                {
                    resolvedWorkflowRequestId = gateResult.Workflow.Id;
                }
                else if (isPolicyRequired)
                {
                    throw new IfrsDomainException(
                        WorkflowApprovalRequiredErrorCode,
                        gateResult.Message ?? "An approved workflow is required to activate this report mapping version.");
                }
            }
            else if (isPolicyRequired && context is null)
            {
                throw new IfrsDomainException(
                    ResourceNotFoundErrorCode,
                    $"Report mapping version {command.ReportMappingVersionId} was not found.");
            }
        }

        return await _store.ActivateReportMappingVersionAsync(
            actor.CompanyId,
            command,
            resolvedWorkflowRequestId,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
        IfrsReadinessActor actor,
        DateOnly? asOfDate,
        string? authorityCode,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        var evaluationDate = asOfDate ?? DateOnly.FromDateTime(_timeProvider.GetUtcNow().UtcDateTime);
        return _store.ListAuthorityVerificationsAsync(
            actor.CompanyId,
            evaluationDate,
            authorityCode,
            cancellationToken);
    }

    public Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
        IfrsReadinessActor actor,
        RecordAuthorityVerificationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsActivate);
        EnsureValidCommandId(command.CommandId);

        var occurredAtUtc = _timeProvider.GetUtcNow();
        var evaluationDate = DateOnly.FromDateTime(occurredAtUtc.UtcDateTime);

        return _store.RecordAuthorityVerificationAsync(
            actor.CompanyId,
            command,
            evaluationDate,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);
    }

    public Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
        IfrsReadinessActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);

        if (asOfDate == default)
        {
            throw new IfrsDomainException(
                IfrsReadinessRules.InvalidInputErrorCode,
                "As-of date is required to evaluate the production activation gate.");
        }

        return _store.EvaluateProductionActivationGateAsync(
            actor.CompanyId,
            asOfDate,
            cancellationToken);
    }

    public Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
        IfrsReadinessActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.IfrsView);
        EnsurePositiveId(fiscalYearId, "FiscalYearId");

        return _store.GetIfrs18ReadinessAssessmentAsync(
            actor.CompanyId,
            fiscalYearId,
            cancellationToken);
    }

    public Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
        IfrsReadinessActor actor,
        SaveIfrs18ReadinessAssessmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.IfrsActivate);
        EnsurePositiveId(command.FiscalYearId, "FiscalYearId");
        EnsureValidCommandId(command.CommandId);

        return _store.SaveIfrs18ReadinessAssessmentAsync(
            actor.CompanyId,
            command,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    private static void EnsurePermission(IfrsReadinessActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new IfrsDomainException(
                PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this IFRS readiness operation.");
        }
    }

    private static void EnsurePositiveId(long id, string name)
    {
        if (id < 1)
        {
            throw new IfrsDomainException(
                InvalidCommandErrorCode,
                $"{name} must be a positive identifier.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new IfrsDomainException(
                InvalidCommandErrorCode,
                "A non-empty CommandId is required for idempotent IFRS readiness operations.");
        }
    }

    private static void EnsureRowVersion(string rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            throw new IfrsDomainException(
                InvalidCommandErrorCode,
                "A non-empty RowVersion concurrency token is required.");
        }
    }
}
