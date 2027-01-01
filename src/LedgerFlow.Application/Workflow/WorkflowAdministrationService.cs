using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Workflow;

public sealed record WorkflowPolicySnapshot(
    long Id,
    WorkflowPolicyDefinition Definition,
    DateTime EffectiveFromUtc,
    DateTime? EffectiveToUtc,
    bool IsActive,
    byte[] RowVersion);

public sealed record WorkflowDelegationAdministrationSnapshot(
    long Id,
    long DelegatorUserId,
    long DelegateUserId,
    string RequiredPermission,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    bool IsActive,
    string Reason,
    byte[] RowVersion);

public sealed record CreateWorkflowPolicyCommand(
    WorkflowPolicyDefinition Definition,
    DateTime EffectiveFromUtc,
    DateTime? EffectiveToUtc);

public sealed record DeactivateWorkflowPolicyCommand(
    string Reason,
    byte[] RowVersion);

public sealed record CreateWorkflowDelegationCommand(
    long DelegatorUserId,
    long DelegateUserId,
    string RequiredPermission,
    DateTime ValidFromUtc,
    DateTime ValidToUtc,
    string Reason);

public sealed record DeactivateWorkflowDelegationCommand(
    string Reason,
    byte[] RowVersion);

public enum WorkflowAdministrationStoreStatus
{
    Success = 0,
    NotFound = 1,
    Duplicate = 2,
    ConcurrencyConflict = 3,
    InvalidReference = 4,
    Conflict = 5
}

public sealed record WorkflowPolicyStoreResult(
    WorkflowAdministrationStoreStatus Status,
    WorkflowPolicySnapshot? Policy);

public sealed record WorkflowDelegationStoreResult(
    WorkflowAdministrationStoreStatus Status,
    WorkflowDelegationAdministrationSnapshot? Delegation);

public interface IWorkflowAdministrationStore
{
    Task<IReadOnlyList<WorkflowPolicySnapshot>> ListPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<WorkflowPolicyStoreResult> CreatePolicyAsync(
        WorkflowActor actor,
        WorkflowPolicyDefinition definition,
        DateTime effectiveFromUtc,
        DateTime? effectiveToUtc,
        CancellationToken cancellationToken);

    Task<WorkflowPolicyStoreResult> DeactivatePolicyAsync(
        WorkflowActor actor,
        long policyId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>> ListDelegationsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<WorkflowDelegationStoreResult> CreateDelegationAsync(
        WorkflowActor actor,
        CreateWorkflowDelegationCommand command,
        CancellationToken cancellationToken);

    Task<WorkflowDelegationStoreResult> DeactivateDelegationAsync(
        WorkflowActor actor,
        long delegationId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum WorkflowAdministrationOperationStatus
{
    Success = 0,
    Forbidden = 1,
    ValidationFailed = 2,
    NotFound = 3,
    Duplicate = 4,
    ConcurrencyConflict = 5,
    InvalidReference = 6,
    Conflict = 7
}

public sealed record WorkflowPoliciesResult(
    WorkflowAdministrationOperationStatus Status,
    IReadOnlyList<WorkflowPolicySnapshot> Policies,
    IReadOnlyList<string> Errors);

public sealed record WorkflowPolicyResult(
    WorkflowAdministrationOperationStatus Status,
    WorkflowPolicySnapshot? Policy,
    IReadOnlyList<string> Errors);

public sealed record WorkflowDelegationsResult(
    WorkflowAdministrationOperationStatus Status,
    IReadOnlyList<WorkflowDelegationAdministrationSnapshot> Delegations,
    IReadOnlyList<string> Errors);

public sealed record WorkflowDelegationResult(
    WorkflowAdministrationOperationStatus Status,
    WorkflowDelegationAdministrationSnapshot? Delegation,
    IReadOnlyList<string> Errors);

public sealed class WorkflowAdministrationService(IWorkflowAdministrationStore store)
{
    private static readonly HashSet<string> ApprovalPermissions =
        PermissionKeys.All
            .Where(permission => permission.StartsWith("Workflow.Approve.", StringComparison.Ordinal))
            .ToHashSet(StringComparer.Ordinal);

    public async Task<WorkflowPoliciesResult> ListPoliciesAsync(
        WorkflowActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.ManagePolicies))
        {
            return new(WorkflowAdministrationOperationStatus.Forbidden, [], []);
        }

        return new(
            WorkflowAdministrationOperationStatus.Success,
            await store.ListPoliciesAsync(actor.CompanyId, cancellationToken),
            []);
    }

    public async Task<WorkflowPolicyResult> CreatePolicyAsync(
        WorkflowActor actor,
        CreateWorkflowPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Definition);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.ManagePolicies))
        {
            return ForbiddenPolicy();
        }

        var errors = WorkflowPolicyRules.Validate(command.Definition).ToList();
        ValidateEffectiveDates(command.EffectiveFromUtc, command.EffectiveToUtc, errors);

        foreach (var permission in command.Definition.Routes
                     .SelectMany(route => route.Steps)
                     .Select(step => step.RequiredPermission)
                     .Distinct(StringComparer.Ordinal))
        {
            if (!ApprovalPermissions.Contains(permission))
            {
                errors.Add($"Unknown workflow approval permission: {permission}.");
            }
        }

        if (errors.Count > 0)
        {
            return InvalidPolicy(errors);
        }

        return MapPolicyStoreResult(await store.CreatePolicyAsync(
            actor,
            NormalizeDefinition(command.Definition),
            command.EffectiveFromUtc,
            command.EffectiveToUtc,
            cancellationToken));
    }

    public async Task<WorkflowPolicyResult> DeactivatePolicyAsync(
        WorkflowActor actor,
        long policyId,
        DeactivateWorkflowPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.ManagePolicies))
        {
            return ForbiddenPolicy();
        }

        var errors = ValidateStateChange(policyId, command.Reason, command.RowVersion, "PolicyId");
        if (errors.Count > 0)
        {
            return InvalidPolicy(errors);
        }

        return MapPolicyStoreResult(await store.DeactivatePolicyAsync(
            actor,
            policyId,
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<WorkflowDelegationsResult> ListDelegationsAsync(
        WorkflowActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Delegate))
        {
            return new(WorkflowAdministrationOperationStatus.Forbidden, [], []);
        }

        return new(
            WorkflowAdministrationOperationStatus.Success,
            await store.ListDelegationsAsync(actor.CompanyId, cancellationToken),
            []);
    }

    public async Task<WorkflowDelegationResult> CreateDelegationAsync(
        WorkflowActor actor,
        CreateWorkflowDelegationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Delegate))
        {
            return ForbiddenDelegation();
        }

        var errors = new List<string>();
        if (command.DelegatorUserId <= 0)
        {
            errors.Add("DelegatorUserId must be greater than zero.");
        }

        if (command.DelegateUserId <= 0)
        {
            errors.Add("DelegateUserId must be greater than zero.");
        }

        if (command.DelegatorUserId == command.DelegateUserId ||
            command.DelegateUserId == actor.UserId)
        {
            errors.Add("Delegator and delegate must be different users; self-delegation is not permitted.");
        }

        if (!ApprovalPermissions.Contains(command.RequiredPermission))
        {
            errors.Add("RequiredPermission must be a known workflow approval permission.");
        }

        if (command.ValidToUtc <= command.ValidFromUtc)
        {
            errors.Add("ValidToUtc must be later than ValidFromUtc.");
        }

        if (command.ValidToUtc <= actor.OccurredAtUtc)
        {
            errors.Add("Delegation cannot already be expired when it is created.");
        }

        ValidateReason(command.Reason, errors);

        if (errors.Count > 0)
        {
            return InvalidDelegation(errors);
        }

        if (command.DelegatorUserId != actor.UserId)
        {
            return new(
                WorkflowAdministrationOperationStatus.Forbidden,
                null,
                ["Users may only delegate their own approval authority."]);
        }

        if (!actor.Permissions.Contains(command.RequiredPermission, StringComparer.Ordinal))
        {
            return new(
                WorkflowAdministrationOperationStatus.Forbidden,
                null,
                ["Users may only delegate approval permissions that they hold."]);
        }

        var normalized = command with
        {
            RequiredPermission = command.RequiredPermission.Trim(),
            Reason = command.Reason.Trim()
        };

        return MapDelegationStoreResult(await store.CreateDelegationAsync(
            actor,
            normalized,
            cancellationToken));
    }

    public async Task<WorkflowDelegationResult> DeactivateDelegationAsync(
        WorkflowActor actor,
        long delegationId,
        DeactivateWorkflowDelegationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(WorkflowPermissionKeys.Delegate))
        {
            return ForbiddenDelegation();
        }

        var errors = ValidateStateChange(
            delegationId,
            command.Reason,
            command.RowVersion,
            "DelegationId");
        if (errors.Count > 0)
        {
            return InvalidDelegation(errors);
        }

        return MapDelegationStoreResult(await store.DeactivateDelegationAsync(
            actor,
            delegationId,
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    private static WorkflowPolicyDefinition NormalizeDefinition(WorkflowPolicyDefinition definition) =>
        new(
            definition.PolicyKey.Trim(),
            definition.SubjectType.Trim(),
            definition.RequireMakerCheckerSeparation,
            definition.Routes
                .OrderBy(route => route.MinimumAmountInclusive)
                .Select(route => new WorkflowThresholdRoute(
                    route.MinimumAmountInclusive,
                    route.MaximumAmountExclusive,
                    route.Steps
                        .OrderBy(step => step.Sequence)
                        .Select(step => new WorkflowApprovalStepDefinition(
                            step.Sequence,
                            step.RequiredPermission.Trim()))
                        .ToArray()))
                .ToArray());

    private static void ValidateEffectiveDates(
        DateTime effectiveFromUtc,
        DateTime? effectiveToUtc,
        List<string> errors)
    {
        if (effectiveFromUtc == default)
        {
            errors.Add("EffectiveFromUtc is required.");
        }

        if (effectiveToUtc is { } effectiveTo && effectiveTo <= effectiveFromUtc)
        {
            errors.Add("EffectiveToUtc must be later than EffectiveFromUtc.");
        }
    }

    private static List<string> ValidateStateChange(
        long id,
        string reason,
        byte[] rowVersion,
        string idName)
    {
        var errors = new List<string>();
        if (id <= 0)
        {
            errors.Add($"{idName} must be greater than zero.");
        }

        ValidateReason(reason, errors);
        if (rowVersion is not { Length: 8 })
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static void ValidateReason(string? reason, List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            errors.Add("Reason is required.");
        }
        else if (reason.Trim().Length > 1000)
        {
            errors.Add("Reason must not exceed 1000 characters.");
        }
    }

    private static WorkflowPolicyResult MapPolicyStoreResult(WorkflowPolicyStoreResult result) =>
        result.Status switch
        {
            WorkflowAdministrationStoreStatus.Success when result.Policy is not null =>
                new(WorkflowAdministrationOperationStatus.Success, result.Policy, []),
            WorkflowAdministrationStoreStatus.NotFound =>
                new(WorkflowAdministrationOperationStatus.NotFound, null, []),
            WorkflowAdministrationStoreStatus.Duplicate =>
                new(WorkflowAdministrationOperationStatus.Duplicate, null, []),
            WorkflowAdministrationStoreStatus.ConcurrencyConflict =>
                new(WorkflowAdministrationOperationStatus.ConcurrencyConflict, null, []),
            WorkflowAdministrationStoreStatus.InvalidReference =>
                new(WorkflowAdministrationOperationStatus.InvalidReference, null, []),
            WorkflowAdministrationStoreStatus.Conflict =>
                new(WorkflowAdministrationOperationStatus.Conflict, null, []),
            _ => throw new InvalidOperationException("Unknown workflow policy store result.")
        };

    private static WorkflowDelegationResult MapDelegationStoreResult(WorkflowDelegationStoreResult result) =>
        result.Status switch
        {
            WorkflowAdministrationStoreStatus.Success when result.Delegation is not null =>
                new(WorkflowAdministrationOperationStatus.Success, result.Delegation, []),
            WorkflowAdministrationStoreStatus.NotFound =>
                new(WorkflowAdministrationOperationStatus.NotFound, null, []),
            WorkflowAdministrationStoreStatus.Duplicate =>
                new(WorkflowAdministrationOperationStatus.Duplicate, null, []),
            WorkflowAdministrationStoreStatus.ConcurrencyConflict =>
                new(WorkflowAdministrationOperationStatus.ConcurrencyConflict, null, []),
            WorkflowAdministrationStoreStatus.InvalidReference =>
                new(WorkflowAdministrationOperationStatus.InvalidReference, null, []),
            WorkflowAdministrationStoreStatus.Conflict =>
                new(WorkflowAdministrationOperationStatus.Conflict, null, []),
            _ => throw new InvalidOperationException("Unknown workflow delegation store result.")
        };

    private static WorkflowPolicyResult ForbiddenPolicy() =>
        new(WorkflowAdministrationOperationStatus.Forbidden, null, []);

    private static WorkflowPolicyResult InvalidPolicy(IReadOnlyList<string> errors) =>
        new(WorkflowAdministrationOperationStatus.ValidationFailed, null, errors);

    private static WorkflowDelegationResult ForbiddenDelegation() =>
        new(WorkflowAdministrationOperationStatus.Forbidden, null, []);

    private static WorkflowDelegationResult InvalidDelegation(IReadOnlyList<string> errors) =>
        new(WorkflowAdministrationOperationStatus.ValidationFailed, null, errors);
}
