using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Workflow;

public static class WorkflowPermissionKeys
{
    public const string Submit = PermissionKeys.WorkflowSubmit;
    public const string Decide = PermissionKeys.WorkflowDecide;
    public const string Override = PermissionKeys.WorkflowOverride;
    public const string Delegate = PermissionKeys.WorkflowDelegate;
    public const string ManagePolicies = PermissionKeys.WorkflowManagePolicies;
    public const string View = PermissionKeys.WorkflowView;
}

public sealed record WorkflowActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record SubmitWorkflowCommand(
    string PolicyKey,
    string SubjectType,
    long SubjectId,
    decimal Amount,
    long PayloadVersion,
    string PayloadHash);

public sealed record DecideWorkflowCommand(
    WorkflowDecisionKind Decision,
    long PayloadVersion,
    string PayloadHash,
    byte[] RowVersion,
    string? Reason);

public sealed record EmergencyOverrideWorkflowCommand(
    long PayloadVersion,
    string PayloadHash,
    byte[] RowVersion,
    string Reason);

public sealed record WorkflowStepSnapshot(
    int Sequence,
    string RequiredPermission,
    WorkflowDecisionKind? Decision,
    long? DecidedByUserId,
    long? DelegatedFromUserId,
    DateTime? DecidedAtUtc,
    string? Reason);

public sealed record WorkflowSnapshot(
    long Id,
    long CompanyId,
    string PolicyKey,
    string SubjectType,
    long SubjectId,
    WorkflowState State,
    decimal Amount,
    long MakerUserId,
    long PayloadVersion,
    string PayloadHash,
    int CurrentStepSequence,
    bool RequireMakerCheckerSeparation,
    IReadOnlyList<WorkflowStepSnapshot> Steps,
    byte[] RowVersion);

public sealed record WorkflowDelegationSnapshot(
    long DelegatorUserId,
    long DelegateUserId,
    string RequiredPermission,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    bool IsActive);

public sealed record WorkflowSubmissionMutation(
    string PolicyKey,
    string SubjectType,
    long SubjectId,
    decimal Amount,
    long MakerUserId,
    long PayloadVersion,
    string PayloadHash,
    bool RequireMakerCheckerSeparation,
    IReadOnlyList<WorkflowStepSnapshot> Steps);

public sealed record WorkflowDecisionMutation(
    int StepSequence,
    WorkflowDecisionKind Decision,
    long DecidedByUserId,
    long? DelegatedFromUserId,
    DateTime DecidedAtUtc,
    string? Reason,
    WorkflowState ResultingState);

public sealed record WorkflowOverrideMutation(
    long OverriddenByUserId,
    DateTime OverriddenAtUtc,
    string Reason,
    WorkflowState ResultingState);

public enum WorkflowStoreWriteStatus
{
    Success = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    Conflict = 3
}

public sealed record WorkflowStoreWriteResult(
    WorkflowStoreWriteStatus Status,
    WorkflowSnapshot? Workflow);

public interface IWorkflowStore
{
    Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
        long companyId,
        string policyKey,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);

    Task<WorkflowSnapshot?> GetAsync(
        long companyId,
        long workflowId,
        CancellationToken cancellationToken);

    Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
        long companyId,
        int limit,
        CancellationToken cancellationToken);

    Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
        long companyId,
        long delegateUserId,
        string requiredPermission,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);

    Task<WorkflowStoreWriteResult> SubmitAsync(
        long companyId,
        Guid correlationId,
        DateTime occurredAtUtc,
        WorkflowSubmissionMutation mutation,
        CancellationToken cancellationToken);

    Task<WorkflowStoreWriteResult> DecideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowDecisionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<WorkflowStoreWriteResult> OverrideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowOverrideMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum WorkflowOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5,
    StalePayload = 6,
    InvalidState = 7
}

public sealed record WorkflowOperationResult(
    WorkflowOperationStatus Status,
    WorkflowSnapshot? Workflow,
    IReadOnlyList<string> Errors);

public sealed record WorkflowCollectionResult(
    WorkflowOperationStatus Status,
    IReadOnlyList<WorkflowSnapshot> Workflows,
    IReadOnlyList<string> Errors);

public sealed class WorkflowService(IWorkflowStore store)
{
    public async Task<WorkflowOperationResult> GetAsync(
        WorkflowActor actor,
        long workflowId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.View))
        {
            return Forbidden();
        }

        if (workflowId <= 0)
        {
            return Invalid(["WorkflowId must be greater than zero."]);
        }

        var workflow = await store.GetAsync(actor.CompanyId, workflowId, cancellationToken);
        return workflow is null
            ? NotFound()
            : new WorkflowOperationResult(
                WorkflowOperationStatus.Success,
                workflow,
                []);
    }

    public async Task<WorkflowOperationResult> GetLatestForSubjectAsync(
        WorkflowActor actor,
        string policyKey,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.View))
        {
            return Forbidden();
        }

        var errors = new List<string>();
        ValidateText(policyKey, "PolicyKey", 100, errors);
        ValidateText(subjectType, "SubjectType", 100, errors);
        if (subjectId <= 0)
        {
            errors.Add("SubjectId must be greater than zero.");
        }

        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var workflow = await store.FindLatestBySubjectAsync(
            actor.CompanyId,
            policyKey.Trim(),
            subjectType.Trim(),
            subjectId,
            cancellationToken);

        return workflow is null
            ? NotFound()
            : new WorkflowOperationResult(
                WorkflowOperationStatus.Success,
                workflow,
                []);
    }

    public async Task<WorkflowCollectionResult> ListInboxAsync(
        WorkflowActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Decide))
        {
            return new WorkflowCollectionResult(
                WorkflowOperationStatus.Forbidden,
                [],
                []);
        }

        var submitted = await store.ListSubmittedAsync(
            actor.CompanyId,
            200,
            cancellationToken);
        var eligible = new List<WorkflowSnapshot>();

        foreach (var workflow in submitted)
        {
            var step = ResolveCurrentStep(workflow);
            if (step is null)
            {
                continue;
            }

            if (workflow.RequireMakerCheckerSeparation &&
                workflow.MakerUserId == actor.UserId)
            {
                continue;
            }

            if (actor.Permissions.Contains(step.RequiredPermission))
            {
                eligible.Add(workflow);
                continue;
            }

            var delegation = await ResolveDelegationAsync(
                actor,
                step.RequiredPermission,
                cancellationToken);
            if (delegation is not null)
            {
                eligible.Add(workflow);
            }
        }

        return new WorkflowCollectionResult(
            WorkflowOperationStatus.Success,
            eligible,
            []);
    }

    public async Task<WorkflowOperationResult> SubmitAsync(
        WorkflowActor actor,
        SubmitWorkflowCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Submit))
        {
            return Forbidden();
        }

        var errors = ValidateSubmission(command);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var policyKey = command.PolicyKey.Trim();
        var subjectType = command.SubjectType.Trim();
        var policy = await store.GetEffectivePolicyAsync(
            actor.CompanyId,
            policyKey,
            actor.OccurredAtUtc,
            cancellationToken);

        if (policy is null)
        {
            return Invalid(["No effective workflow policy exists for the requested policy key."]);
        }

        var policyErrors = WorkflowPolicyRules.Validate(policy);
        if (policyErrors.Count > 0)
        {
            return new WorkflowOperationResult(
                WorkflowOperationStatus.Conflict,
                null,
                policyErrors);
        }

        if (!string.Equals(policy.PolicyKey.Trim(), policyKey, StringComparison.Ordinal) ||
            !string.Equals(policy.SubjectType.Trim(), subjectType, StringComparison.Ordinal))
        {
            return Invalid(["The effective workflow policy does not match the requested subject."]);
        }

        var route = WorkflowPolicyRules.ResolveRoute(policy, command.Amount);
        if (route is null)
        {
            return Invalid(["No deterministic approval route matches the requested amount."]);
        }

        var steps = route.Steps
            .OrderBy(step => step.Sequence)
            .Select(step => new WorkflowStepSnapshot(
                step.Sequence,
                step.RequiredPermission.Trim(),
                null,
                null,
                null,
                null,
                null))
            .ToArray();

        var result = await store.SubmitAsync(
            actor.CompanyId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            new WorkflowSubmissionMutation(
                policyKey,
                subjectType,
                command.SubjectId,
                command.Amount,
                actor.UserId,
                command.PayloadVersion,
                command.PayloadHash.ToLowerInvariant(),
                policy.RequireMakerCheckerSeparation,
                steps),
            cancellationToken);

        return MapStoreResult(result);
    }

    public async Task<WorkflowOperationResult> DecideAsync(
        WorkflowActor actor,
        long workflowId,
        DecideWorkflowCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Decide))
        {
            return Forbidden();
        }

        var errors = ValidateDecision(workflowId, command);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var workflow = await store.GetAsync(actor.CompanyId, workflowId, cancellationToken);
        if (workflow is null)
        {
            return NotFound();
        }

        if (workflow.State != WorkflowState.Submitted)
        {
            return InvalidState("Only a submitted workflow can receive an approval decision.");
        }

        if (!PayloadMatches(workflow, command.PayloadVersion, command.PayloadHash))
        {
            return new WorkflowOperationResult(
                WorkflowOperationStatus.StalePayload,
                workflow,
                ["The approval is bound to an older payload version. Resubmission is required."]);
        }

        var step = ResolveCurrentStep(workflow);
        if (step is null)
        {
            return new WorkflowOperationResult(
                WorkflowOperationStatus.Conflict,
                workflow,
                ["Workflow step state is inconsistent and cannot be advanced."]);
        }

        if (command.Decision == WorkflowDecisionKind.Approve &&
            workflow.RequireMakerCheckerSeparation &&
            workflow.MakerUserId == actor.UserId)
        {
            return Forbidden("The workflow creator cannot approve their own submission.");
        }

        var delegation = await ResolveDelegationAsync(
            actor,
            step.RequiredPermission,
            cancellationToken);

        if (!actor.Permissions.Contains(step.RequiredPermission) && delegation is null)
        {
            return Forbidden("The actor does not satisfy the current approval step.");
        }

        var resultingState = command.Decision switch
        {
            WorkflowDecisionKind.Approve when workflow.CurrentStepSequence == workflow.Steps.Count =>
                WorkflowState.Approved,
            WorkflowDecisionKind.Approve =>
                WorkflowState.Submitted,
            WorkflowDecisionKind.Reject =>
                WorkflowState.Rejected,
            WorkflowDecisionKind.Return =>
                WorkflowState.Returned,
            _ => throw new InvalidOperationException("Unknown workflow decision.")
        };

        var result = await store.DecideAsync(
            actor.CompanyId,
            workflowId,
            actor.CorrelationId,
            new WorkflowDecisionMutation(
                step.Sequence,
                command.Decision,
                actor.UserId,
                delegation?.DelegatorUserId,
                actor.OccurredAtUtc,
                NormalizeOptional(command.Reason),
                resultingState),
            command.RowVersion,
            cancellationToken);

        return MapStoreResult(result);
    }

    public async Task<WorkflowOperationResult> EmergencyOverrideAsync(
        WorkflowActor actor,
        long workflowId,
        EmergencyOverrideWorkflowCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Override))
        {
            return Forbidden();
        }

        var errors = ValidateOverride(workflowId, command);
        if (errors.Count > 0)
        {
            return Invalid(errors);
        }

        var workflow = await store.GetAsync(actor.CompanyId, workflowId, cancellationToken);
        if (workflow is null)
        {
            return NotFound();
        }

        if (workflow.State is not WorkflowState.Submitted and not WorkflowState.Returned)
        {
            return InvalidState("Emergency override is valid only for Submitted or Returned workflows.");
        }

        if (!PayloadMatches(workflow, command.PayloadVersion, command.PayloadHash))
        {
            return new WorkflowOperationResult(
                WorkflowOperationStatus.StalePayload,
                workflow,
                ["Emergency override cannot approve a stale payload version."]);
        }

        var result = await store.OverrideAsync(
            actor.CompanyId,
            workflowId,
            actor.CorrelationId,
            new WorkflowOverrideMutation(
                actor.UserId,
                actor.OccurredAtUtc,
                command.Reason.Trim(),
                WorkflowState.Approved),
            command.RowVersion,
            cancellationToken);

        return MapStoreResult(result);
    }

    private async Task<WorkflowDelegationSnapshot?> ResolveDelegationAsync(
        WorkflowActor actor,
        string requiredPermission,
        CancellationToken cancellationToken)
    {
        if (actor.Permissions.Contains(requiredPermission))
        {
            return null;
        }

        var delegation = await store.FindDelegationAsync(
            actor.CompanyId,
            actor.UserId,
            requiredPermission,
            actor.OccurredAtUtc,
            cancellationToken);

        if (delegation is null ||
            !delegation.IsActive ||
            delegation.DelegateUserId != actor.UserId ||
            !string.Equals(delegation.RequiredPermission, requiredPermission, StringComparison.Ordinal) ||
            delegation.ValidFromUtc > actor.OccurredAtUtc ||
            delegation.ValidToUtc <= actor.OccurredAtUtc)
        {
            return null;
        }

        return delegation;
    }

    private static WorkflowStepSnapshot? ResolveCurrentStep(WorkflowSnapshot workflow)
    {
        if (workflow.CurrentStepSequence <= 0 ||
            workflow.CurrentStepSequence > workflow.Steps.Count)
        {
            return null;
        }

        var matches = workflow.Steps
            .Where(step =>
                step.Sequence == workflow.CurrentStepSequence &&
                step.Decision is null)
            .ToArray();

        return matches.Length == 1 ? matches[0] : null;
    }

    private static List<string> ValidateSubmission(SubmitWorkflowCommand command)
    {
        var errors = new List<string>();

        ValidateText(command.PolicyKey, "PolicyKey", 100, errors);
        ValidateText(command.SubjectType, "SubjectType", 100, errors);

        if (command.SubjectId <= 0)
        {
            errors.Add("SubjectId must be greater than zero.");
        }

        if (command.Amount < 0m)
        {
            errors.Add("Amount cannot be negative.");
        }

        errors.AddRange(
            WorkflowPayloadVersionRules.Validate(
                command.PayloadVersion,
                command.PayloadHash));

        return errors;
    }

    private static List<string> ValidateDecision(
        long workflowId,
        DecideWorkflowCommand command)
    {
        var errors = new List<string>();

        if (workflowId <= 0)
        {
            errors.Add("WorkflowId must be greater than zero.");
        }

        if (!Enum.IsDefined(command.Decision))
        {
            errors.Add("Decision is invalid.");
        }

        if (command.RowVersion is not { Length: 8 })
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        if (command.Decision is WorkflowDecisionKind.Reject or WorkflowDecisionKind.Return &&
            string.IsNullOrWhiteSpace(command.Reason))
        {
            errors.Add("Reason is required when rejecting or returning a workflow.");
        }

        if (command.Reason?.Trim().Length > 1000)
        {
            errors.Add("Reason must not exceed 1000 characters.");
        }

        errors.AddRange(
            WorkflowPayloadVersionRules.Validate(
                command.PayloadVersion,
                command.PayloadHash));

        return errors;
    }

    private static List<string> ValidateOverride(
        long workflowId,
        EmergencyOverrideWorkflowCommand command)
    {
        var errors = new List<string>();

        if (workflowId <= 0)
        {
            errors.Add("WorkflowId must be greater than zero.");
        }

        if (command.RowVersion is not { Length: 8 })
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            errors.Add("Emergency override requires an explicit reason.");
        }
        else if (command.Reason.Trim().Length > 1000)
        {
            errors.Add("Reason must not exceed 1000 characters.");
        }

        errors.AddRange(
            WorkflowPayloadVersionRules.Validate(
                command.PayloadVersion,
                command.PayloadHash));

        return errors;
    }

    private static bool PayloadMatches(
        WorkflowSnapshot workflow,
        long payloadVersion,
        string payloadHash) =>
        workflow.PayloadVersion == payloadVersion &&
        string.Equals(
            workflow.PayloadHash,
            payloadHash,
            StringComparison.OrdinalIgnoreCase);

    private static WorkflowOperationResult MapStoreResult(
        WorkflowStoreWriteResult result) =>
        result.Status switch
        {
            WorkflowStoreWriteStatus.Success when result.Workflow is not null =>
                new WorkflowOperationResult(
                    WorkflowOperationStatus.Success,
                    result.Workflow,
                    []),
            WorkflowStoreWriteStatus.NotFound =>
                NotFound(),
            WorkflowStoreWriteStatus.ConcurrencyConflict =>
                new WorkflowOperationResult(
                    WorkflowOperationStatus.ConcurrencyConflict,
                    null,
                    []),
            WorkflowStoreWriteStatus.Conflict =>
                new WorkflowOperationResult(
                    WorkflowOperationStatus.Conflict,
                    null,
                    []),
            _ => throw new InvalidOperationException("Unknown workflow store result.")
        };

    private static void ValidateText(
        string? value,
        string fieldName,
        int maximumLength,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
            return;
        }

        if (value.Trim().Length > maximumLength)
        {
            errors.Add($"{fieldName} must not exceed {maximumLength} characters.");
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }

    private static WorkflowOperationResult Forbidden(string? message = null) =>
        new(
            WorkflowOperationStatus.Forbidden,
            null,
            message is null ? [] : [message]);

    private static WorkflowOperationResult Invalid(IReadOnlyList<string> errors) =>
        new(WorkflowOperationStatus.ValidationFailed, null, errors);

    private static WorkflowOperationResult NotFound() =>
        new(WorkflowOperationStatus.NotFound, null, []);

    private static WorkflowOperationResult InvalidState(string error) =>
        new(WorkflowOperationStatus.InvalidState, null, [error]);
}
