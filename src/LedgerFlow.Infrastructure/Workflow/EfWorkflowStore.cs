using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LedgerFlow.Infrastructure.Workflow;

public sealed class EfWorkflowStore(string? connectionString)
    : IWorkflowStore, IWorkflowAdministrationStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
        long companyId,
        string policyKey,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var policy = await context.WorkflowPolicies
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == companyId &&
                candidate.PolicyKey == policyKey &&
                candidate.IsActive &&
                candidate.EffectiveFromUtc <= occurredAtUtc &&
                (candidate.EffectiveToUtc == null || candidate.EffectiveToUtc > occurredAtUtc))
            .OrderByDescending(candidate => candidate.EffectiveFromUtc)
            .ThenByDescending(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return policy is null
            ? null
            : await LoadDefinitionAsync(context, policy, cancellationToken);
    }

    public async Task<WorkflowSnapshot?> GetAsync(
        long companyId,
        long workflowId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.WorkflowInstances
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.Id == workflowId,
                cancellationToken);

        return entity is null
            ? null
            : await ToWorkflowSnapshotAsync(context, entity, cancellationToken);
    }

    public async Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var entity = await context.WorkflowInstances
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == companyId &&
                candidate.PolicyKey == policyKey &&
                candidate.SubjectType == subjectType &&
                candidate.SubjectId == subjectId)
            .OrderByDescending(candidate => candidate.SubmittedAtUtc)
            .ThenByDescending(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return entity is null
            ? null
            : await ToWorkflowSnapshotAsync(context, entity, cancellationToken);
    }

    public async Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
        long companyId,
        int limit,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var normalizedLimit = Math.Clamp(limit, 1, 500);
        var entities = await context.WorkflowInstances
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == companyId &&
                candidate.State == (byte)WorkflowState.Submitted)
            .OrderBy(candidate => candidate.SubmittedAtUtc)
            .ThenBy(candidate => candidate.Id)
            .Take(normalizedLimit)
            .ToArrayAsync(cancellationToken);

        var results = new List<WorkflowSnapshot>(entities.Length);
        foreach (var entity in entities)
        {
            results.Add(await ToWorkflowSnapshotAsync(context, entity, cancellationToken));
        }

        return results;
    }

    public async Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
        long companyId,
        long delegateUserId,
        string requiredPermission,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var delegation = await context.WorkflowDelegations
            .AsNoTracking()
            .Where(candidate =>
                candidate.CompanyId == companyId &&
                candidate.DelegateUserId == delegateUserId &&
                candidate.RequiredPermission == requiredPermission &&
                candidate.IsActive &&
                candidate.ValidFromUtc <= occurredAtUtc &&
                candidate.ValidToUtc > occurredAtUtc)
            .OrderBy(candidate => candidate.ValidToUtc)
            .ThenBy(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return delegation is null
            ? null
            : new WorkflowDelegationSnapshot(
                delegation.DelegatorUserId,
                delegation.DelegateUserId,
                delegation.RequiredPermission,
                delegation.ValidFromUtc,
                delegation.ValidToUtc,
                delegation.IsActive);
    }

    public async Task<WorkflowStoreWriteResult> SubmitAsync(
        long companyId,
        Guid correlationId,
        DateTime occurredAtUtc,
        WorkflowSubmissionMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var policy = await context.WorkflowPolicies
            .SingleOrDefaultAsync(
                candidate =>
                    candidate.CompanyId == companyId &&
                    candidate.PolicyKey == mutation.PolicyKey &&
                    candidate.SubjectType == mutation.SubjectType &&
                    candidate.IsActive &&
                    candidate.EffectiveFromUtc <= occurredAtUtc &&
                    (candidate.EffectiveToUtc == null || candidate.EffectiveToUtc > occurredAtUtc),
                cancellationToken);

        if (policy is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        var canonicalAmount = await ResolveCanonicalSubjectAmountAsync(
            context,
            companyId,
            mutation.SubjectType,
            mutation.SubjectId,
            cancellationToken);
        if (canonicalAmount.HasValue && mutation.Amount < canonicalAmount.Value)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        var workflow = new WorkflowInstance
        {
            CompanyId = companyId,
            WorkflowPolicyId = policy.Id,
            PolicyKey = mutation.PolicyKey,
            SubjectType = mutation.SubjectType,
            SubjectId = mutation.SubjectId,
            State = (byte)WorkflowState.Submitted,
            Amount = mutation.Amount,
            MakerUserId = mutation.MakerUserId,
            PayloadVersion = mutation.PayloadVersion,
            PayloadHash = Convert.FromHexString(mutation.PayloadHash),
            CurrentStepSequence = 1,
            RequireMakerCheckerSeparation = mutation.RequireMakerCheckerSeparation,
            SubmittedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc
        };

        context.WorkflowInstances.Add(workflow);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        context.WorkflowInstanceSteps.AddRange(mutation.Steps.Select(step => new WorkflowInstanceStep
        {
            CompanyId = companyId,
            WorkflowInstanceId = workflow.Id,
            Sequence = step.Sequence,
            RequiredPermission = step.RequiredPermission
        }));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = mutation.MakerUserId,
            EventType = "WORKFLOW_SUBMITTED",
            EntityType = "Workflow",
            EntityId = workflow.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                workflow.PolicyKey,
                workflow.SubjectType,
                workflow.SubjectId,
                workflow.State,
                workflow.Amount,
                workflow.PayloadVersion,
                workflow.CurrentStepSequence
            }),
            PayloadHash = workflow.PayloadHash.ToArray()
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        return new(
            WorkflowStoreWriteStatus.Success,
            await ToWorkflowSnapshotAsync(context, workflow, cancellationToken));
    }

    public async Task<WorkflowStoreWriteResult> DecideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowDecisionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var workflow = await context.WorkflowInstances.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == workflowId,
            cancellationToken);

        if (workflow is null)
        {
            return new(WorkflowStoreWriteStatus.NotFound, null);
        }

        if ((WorkflowState)workflow.State != WorkflowState.Submitted ||
            workflow.CurrentStepSequence != mutation.StepSequence)
        {
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        var step = await context.WorkflowInstanceSteps.SingleOrDefaultAsync(
            candidate =>
                candidate.CompanyId == companyId &&
                candidate.WorkflowInstanceId == workflowId &&
                candidate.Sequence == mutation.StepSequence,
            cancellationToken);

        if (step is null || step.Decision is not null)
        {
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        context.Entry(workflow).Property(candidate => candidate.RowVersion).OriginalValue =
            expectedRowVersion;

        var beforeState = workflow.State;
        step.Decision = (byte)mutation.Decision;
        step.DecidedByUserId = mutation.DecidedByUserId;
        step.DelegatedFromUserId = mutation.DelegatedFromUserId;
        step.DecidedAtUtc = mutation.DecidedAtUtc;
        step.Reason = mutation.Reason;

        workflow.State = (byte)mutation.ResultingState;
        workflow.CurrentStepSequence =
            mutation.ResultingState == WorkflowState.Submitted
                ? mutation.StepSequence + 1
                : mutation.StepSequence;
        workflow.UpdatedAtUtc = mutation.DecidedAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = mutation.DecidedByUserId,
            EventType = mutation.Decision switch
            {
                WorkflowDecisionKind.Approve => "WORKFLOW_APPROVED_STEP",
                WorkflowDecisionKind.Reject => "WORKFLOW_REJECTED",
                WorkflowDecisionKind.Return => "WORKFLOW_RETURNED",
                _ => throw new InvalidOperationException("Unknown workflow decision.")
            },
            EntityType = "Workflow",
            EntityId = workflow.Id,
            OccurredAtUtc = mutation.DecidedAtUtc,
            CorrelationId = correlationId,
            Reason = mutation.Reason,
            BeforeJson = JsonSerializer.Serialize(new
            {
                State = beforeState,
                StepSequence = mutation.StepSequence
            }),
            AfterJson = JsonSerializer.Serialize(new
            {
                workflow.State,
                workflow.CurrentStepSequence,
                Decision = mutation.Decision,
                mutation.DelegatedFromUserId
            }),
            PayloadHash = workflow.PayloadHash.ToArray()
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(WorkflowStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new(
            WorkflowStoreWriteStatus.Success,
            await ToWorkflowSnapshotAsync(context, workflow, cancellationToken));
    }

    public async Task<WorkflowStoreWriteResult> OverrideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowOverrideMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var workflow = await context.WorkflowInstances.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == companyId && candidate.Id == workflowId,
            cancellationToken);

        if (workflow is null)
        {
            return new(WorkflowStoreWriteStatus.NotFound, null);
        }

        var currentState = (WorkflowState)workflow.State;
        if (currentState is not WorkflowState.Submitted and not WorkflowState.Returned)
        {
            return new(WorkflowStoreWriteStatus.Conflict, null);
        }

        context.Entry(workflow).Property(candidate => candidate.RowVersion).OriginalValue =
            expectedRowVersion;
        workflow.State = (byte)mutation.ResultingState;
        workflow.UpdatedAtUtc = mutation.OverriddenAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = mutation.OverriddenByUserId,
            EventType = "WORKFLOW_EMERGENCY_OVERRIDE",
            EntityType = "Workflow",
            EntityId = workflow.Id,
            OccurredAtUtc = mutation.OverriddenAtUtc,
            CorrelationId = correlationId,
            Reason = mutation.Reason,
            BeforeJson = JsonSerializer.Serialize(new { State = currentState }),
            AfterJson = JsonSerializer.Serialize(new
            {
                State = mutation.ResultingState,
                EmergencyOverride = true
            }),
            PayloadHash = workflow.PayloadHash.ToArray()
        });

        if (!await SaveMutationAsync(context, transaction, cancellationToken))
        {
            return new(WorkflowStoreWriteStatus.ConcurrencyConflict, null);
        }

        return new(
            WorkflowStoreWriteStatus.Success,
            await ToWorkflowSnapshotAsync(context, workflow, cancellationToken));
    }

    public async Task<IReadOnlyList<WorkflowPolicySnapshot>> ListPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var policies = await context.WorkflowPolicies
            .AsNoTracking()
            .Where(policy => policy.CompanyId == companyId)
            .OrderBy(policy => policy.PolicyKey)
            .ThenByDescending(policy => policy.EffectiveFromUtc)
            .ThenBy(policy => policy.Id)
            .ToArrayAsync(cancellationToken);

        var results = new List<WorkflowPolicySnapshot>(policies.Length);
        foreach (var policy in policies)
        {
            results.Add(await ToPolicySnapshotAsync(context, policy, cancellationToken));
        }

        return results;
    }

    public async Task<WorkflowPolicyStoreResult> CreatePolicyAsync(
        WorkflowActor actor,
        WorkflowPolicyDefinition definition,
        DateTime effectiveFromUtc,
        DateTime? effectiveToUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(definition);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var overlaps = await context.WorkflowPolicies
            .AsNoTracking()
            .AnyAsync(
                candidate =>
                    candidate.CompanyId == actor.CompanyId &&
                    candidate.PolicyKey == definition.PolicyKey &&
                    candidate.IsActive &&
                    (effectiveToUtc == null || candidate.EffectiveFromUtc < effectiveToUtc) &&
                    (candidate.EffectiveToUtc == null || candidate.EffectiveToUtc > effectiveFromUtc),
                cancellationToken);

        if (overlaps)
        {
            return new(WorkflowAdministrationStoreStatus.Conflict, null);
        }

        var policy = new WorkflowPolicy
        {
            CompanyId = actor.CompanyId,
            PolicyKey = definition.PolicyKey,
            SubjectType = definition.SubjectType,
            RequireMakerCheckerSeparation = definition.RequireMakerCheckerSeparation,
            EffectiveFromUtc = effectiveFromUtc,
            EffectiveToUtc = effectiveToUtc,
            IsActive = true,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.WorkflowPolicies.Add(policy);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowAdministrationStoreStatus.Duplicate, null);
        }

        foreach (var routeDefinition in definition.Routes.OrderBy(route => route.MinimumAmountInclusive))
        {
            var route = new WorkflowApprovalRoute
            {
                CompanyId = actor.CompanyId,
                WorkflowPolicyId = policy.Id,
                MinimumAmountInclusive = routeDefinition.MinimumAmountInclusive,
                MaximumAmountExclusive = routeDefinition.MaximumAmountExclusive
            };
            context.WorkflowApprovalRoutes.Add(route);
            await context.SaveChangesAsync(cancellationToken);

            context.WorkflowApprovalRouteSteps.AddRange(
                routeDefinition.Steps.OrderBy(step => step.Sequence).Select(step => new WorkflowApprovalRouteStep
                {
                    CompanyId = actor.CompanyId,
                    WorkflowApprovalRouteId = route.Id,
                    Sequence = step.Sequence,
                    RequiredPermission = step.RequiredPermission
                }));
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "WORKFLOW_POLICY_CREATED",
            EntityType = "WorkflowPolicy",
            EntityId = policy.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            AfterJson = JsonSerializer.Serialize(new
            {
                policy.PolicyKey,
                policy.SubjectType,
                policy.RequireMakerCheckerSeparation,
                policy.EffectiveFromUtc,
                policy.EffectiveToUtc,
                RouteCount = definition.Routes.Count
            })
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowAdministrationStoreStatus.InvalidReference, null);
        }

        return new(
            WorkflowAdministrationStoreStatus.Success,
            await ToPolicySnapshotAsync(context, policy, cancellationToken));
    }

    public async Task<WorkflowPolicyStoreResult> DeactivatePolicyAsync(
        WorkflowActor actor,
        long policyId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var policy = await context.WorkflowPolicies.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == policyId,
            cancellationToken);

        if (policy is null)
        {
            return new(WorkflowAdministrationStoreStatus.NotFound, null);
        }

        if (!policy.IsActive)
        {
            return new(
                WorkflowAdministrationStoreStatus.Success,
                await ToPolicySnapshotAsync(context, policy, cancellationToken));
        }

        context.Entry(policy).Property(candidate => candidate.RowVersion).OriginalValue =
            expectedRowVersion;
        policy.IsActive = false;
        policy.UpdatedByUserId = actor.UserId;
        policy.UpdatedAtUtc = actor.OccurredAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "WORKFLOW_POLICY_DEACTIVATED",
            EntityType = "WorkflowPolicy",
            EntityId = policy.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new { IsActive = true }),
            AfterJson = JsonSerializer.Serialize(new { IsActive = false })
        });

        if (!await SaveAdministrationMutationAsync(context, transaction, cancellationToken))
        {
            return new(WorkflowAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            WorkflowAdministrationStoreStatus.Success,
            await ToPolicySnapshotAsync(context, policy, cancellationToken));
    }

    public async Task<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>> ListDelegationsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await context.WorkflowDelegations
            .AsNoTracking()
            .Where(delegation => delegation.CompanyId == companyId)
            .OrderByDescending(delegation => delegation.ValidFromUtc)
            .ThenBy(delegation => delegation.Id)
            .Select(delegation => new WorkflowDelegationAdministrationSnapshot(
                delegation.Id,
                delegation.DelegatorUserId,
                delegation.DelegateUserId,
                delegation.RequiredPermission,
                delegation.ValidFromUtc,
                delegation.ValidToUtc,
                delegation.IsActive,
                delegation.Reason,
                delegation.RowVersion))
            .ToArrayAsync(cancellationToken);
    }

    public async Task<WorkflowDelegationStoreResult> CreateDelegationAsync(
        WorkflowActor actor,
        CreateWorkflowDelegationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (command.DelegatorUserId != actor.UserId ||
            command.DelegateUserId == actor.UserId ||
            command.DelegatorUserId == command.DelegateUserId ||
            !actor.Permissions.Contains(command.RequiredPermission, StringComparer.Ordinal))
        {
            return new(WorkflowAdministrationStoreStatus.Conflict, null);
        }

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var userIds = new[] { command.DelegatorUserId, command.DelegateUserId }
            .Distinct()
            .OrderBy(id => id)
            .ToArray();
        var validUserIds = await context.Users
            .AsNoTracking()
            .Where(user => user.CompanyId == actor.CompanyId && userIds.Contains(user.Id) && user.IsActive)
            .Select(user => user.Id)
            .OrderBy(id => id)
            .ToArrayAsync(cancellationToken);

        if (!validUserIds.SequenceEqual(userIds))
        {
            return new(WorkflowAdministrationStoreStatus.InvalidReference, null);
        }

        var overlap = await context.WorkflowDelegations
            .AsNoTracking()
            .AnyAsync(
                candidate =>
                    candidate.CompanyId == actor.CompanyId &&
                    candidate.DelegatorUserId == command.DelegatorUserId &&
                    candidate.DelegateUserId == command.DelegateUserId &&
                    candidate.RequiredPermission == command.RequiredPermission &&
                    candidate.IsActive &&
                    candidate.ValidFromUtc < command.ValidToUtc &&
                    candidate.ValidToUtc > command.ValidFromUtc,
                cancellationToken);

        if (overlap)
        {
            return new(WorkflowAdministrationStoreStatus.Conflict, null);
        }

        var delegation = new WorkflowDelegation
        {
            CompanyId = actor.CompanyId,
            DelegatorUserId = command.DelegatorUserId,
            DelegateUserId = command.DelegateUserId,
            RequiredPermission = command.RequiredPermission,
            ValidFromUtc = command.ValidFromUtc,
            ValidToUtc = command.ValidToUtc,
            IsActive = true,
            Reason = command.Reason,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.WorkflowDelegations.Add(delegation);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(WorkflowAdministrationStoreStatus.InvalidReference, null);
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "WORKFLOW_DELEGATION_CREATED",
            EntityType = "WorkflowDelegation",
            EntityId = delegation.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = delegation.Reason,
            AfterJson = JsonSerializer.Serialize(new
            {
                delegation.DelegatorUserId,
                delegation.DelegateUserId,
                delegation.RequiredPermission,
                delegation.ValidFromUtc,
                delegation.ValidToUtc
            })
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new(
            WorkflowAdministrationStoreStatus.Success,
            ToDelegationSnapshot(delegation));
    }

    public async Task<WorkflowDelegationStoreResult> DeactivateDelegationAsync(
        WorkflowActor actor,
        long delegationId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var delegation = await context.WorkflowDelegations.SingleOrDefaultAsync(
            candidate => candidate.CompanyId == actor.CompanyId && candidate.Id == delegationId,
            cancellationToken);

        if (delegation is null)
        {
            return new(WorkflowAdministrationStoreStatus.NotFound, null);
        }

        if (!delegation.IsActive)
        {
            return new(WorkflowAdministrationStoreStatus.Success, ToDelegationSnapshot(delegation));
        }

        context.Entry(delegation).Property(candidate => candidate.RowVersion).OriginalValue =
            expectedRowVersion;
        delegation.IsActive = false;
        delegation.DeactivatedByUserId = actor.UserId;
        delegation.DeactivatedAtUtc = actor.OccurredAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = "WORKFLOW_DELEGATION_DEACTIVATED",
            EntityType = "WorkflowDelegation",
            EntityId = delegation.Id,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(new { IsActive = true }),
            AfterJson = JsonSerializer.Serialize(new { IsActive = false })
        });

        if (!await SaveAdministrationMutationAsync(context, transaction, cancellationToken))
        {
            return new(WorkflowAdministrationStoreStatus.ConcurrencyConflict, null);
        }

        return new(
            WorkflowAdministrationStoreStatus.Success,
            ToDelegationSnapshot(delegation));
    }

    private static async Task<WorkflowPolicySnapshot> ToPolicySnapshotAsync(
        LedgerFlowDbContext context,
        WorkflowPolicy policy,
        CancellationToken cancellationToken) =>
        new(
            policy.Id,
            await LoadDefinitionAsync(context, policy, cancellationToken),
            policy.EffectiveFromUtc,
            policy.EffectiveToUtc,
            policy.IsActive,
            policy.RowVersion.ToArray());

    private static async Task<WorkflowPolicyDefinition> LoadDefinitionAsync(
        LedgerFlowDbContext context,
        WorkflowPolicy policy,
        CancellationToken cancellationToken)
    {
        var routes = await context.WorkflowApprovalRoutes
            .AsNoTracking()
            .Where(route =>
                route.CompanyId == policy.CompanyId &&
                route.WorkflowPolicyId == policy.Id)
            .OrderBy(route => route.MinimumAmountInclusive)
            .ThenBy(route => route.Id)
            .ToArrayAsync(cancellationToken);

        var routeIds = routes.Select(route => route.Id).ToArray();
        var steps = routeIds.Length == 0
            ? []
            : await context.WorkflowApprovalRouteSteps
                .AsNoTracking()
                .Where(step =>
                    step.CompanyId == policy.CompanyId &&
                    routeIds.Contains(step.WorkflowApprovalRouteId))
                .OrderBy(step => step.WorkflowApprovalRouteId)
                .ThenBy(step => step.Sequence)
                .ToArrayAsync(cancellationToken);

        var stepsByRoute = steps
            .GroupBy(step => step.WorkflowApprovalRouteId)
            .ToDictionary(
                group => group.Key,
                group => (IReadOnlyList<WorkflowApprovalStepDefinition>)group
                    .Select(step => new WorkflowApprovalStepDefinition(
                        step.Sequence,
                        step.RequiredPermission))
                    .ToArray());

        return new WorkflowPolicyDefinition(
            policy.PolicyKey,
            policy.SubjectType,
            policy.RequireMakerCheckerSeparation,
            routes
                .Select(route => new WorkflowThresholdRoute(
                    route.MinimumAmountInclusive,
                    route.MaximumAmountExclusive,
                    stepsByRoute.GetValueOrDefault(route.Id, [])))
                .ToArray());
    }

    private static async Task<WorkflowSnapshot> ToWorkflowSnapshotAsync(
        LedgerFlowDbContext context,
        WorkflowInstance workflow,
        CancellationToken cancellationToken)
    {
        var steps = await context.WorkflowInstanceSteps
            .AsNoTracking()
            .Where(step =>
                step.CompanyId == workflow.CompanyId &&
                step.WorkflowInstanceId == workflow.Id)
            .OrderBy(step => step.Sequence)
            .Select(step => new WorkflowStepSnapshot(
                step.Sequence,
                step.RequiredPermission,
                step.Decision == null ? null : (WorkflowDecisionKind?)step.Decision.Value,
                step.DecidedByUserId,
                step.DelegatedFromUserId,
                step.DecidedAtUtc,
                step.Reason))
            .ToArrayAsync(cancellationToken);

        return new WorkflowSnapshot(
            workflow.Id,
            workflow.CompanyId,
            workflow.PolicyKey,
            workflow.SubjectType,
            workflow.SubjectId,
            (WorkflowState)workflow.State,
            workflow.Amount,
            workflow.MakerUserId,
            workflow.PayloadVersion,
            Convert.ToHexString(workflow.PayloadHash).ToLowerInvariant(),
            workflow.CurrentStepSequence,
            workflow.RequireMakerCheckerSeparation,
            steps,
            workflow.RowVersion.ToArray());
    }

    private static WorkflowDelegationAdministrationSnapshot ToDelegationSnapshot(
        WorkflowDelegation delegation) =>
        new(
            delegation.Id,
            delegation.DelegatorUserId,
            delegation.DelegateUserId,
            delegation.RequiredPermission,
            delegation.ValidFromUtc,
            delegation.ValidToUtc,
            delegation.IsActive,
            delegation.Reason,
            delegation.RowVersion.ToArray());

    private static async Task<bool> SaveMutationAsync(
        LedgerFlowDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    private static async Task<bool> SaveAdministrationMutationAsync(
        LedgerFlowDbContext context,
        IDbContextTransaction transaction,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return false;
        }
    }

    private static async Task<decimal?> ResolveCanonicalSubjectAmountAsync(
        LedgerFlowDbContext context,
        long companyId,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        switch (subjectType)
        {
            case "ManualJournal":
            case "JournalEntry":
                {
                    var journal = await context.JournalEntries
                        .AsNoTracking()
                        .Where(entry => entry.CompanyId == companyId && entry.Id == subjectId)
                        .Select(entry => new { entry.TotalDebit, entry.TotalCredit })
                        .SingleOrDefaultAsync(cancellationToken);
                    return journal is null ? null : Math.Max(journal.TotalDebit, journal.TotalCredit);
                }
            case "Voucher":
                return await context.Vouchers
                    .AsNoTracking()
                    .Where(voucher => voucher.CompanyId == companyId && voucher.Id == subjectId)
                    .Select(voucher => (decimal?)voucher.Amount)
                    .SingleOrDefaultAsync(cancellationToken);
            case "SupplierDocument":
                return await context.SupplierDocuments
                    .AsNoTracking()
                    .Where(document => document.CompanyId == companyId && document.Id == subjectId)
                    .Select(document => (decimal?)document.GrossAmount)
                    .SingleOrDefaultAsync(cancellationToken);
            case "CustomerDocument":
                return await context.CustomerDocuments
                    .AsNoTracking()
                    .Where(document => document.CompanyId == companyId && document.Id == subjectId)
                    .Select(document => (decimal?)document.GrossAmount)
                    .SingleOrDefaultAsync(cancellationToken);
            case "PayrollRun":
                return await context.PayrollRuns
                    .AsNoTracking()
                    .Where(run => run.CompanyId == companyId && run.Id == subjectId)
                    .Select(run => (decimal?)(run.TotalGrossSalary + run.TotalEmployerSsc))
                    .SingleOrDefaultAsync(cancellationToken);
            default:
                return null;
        }
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "LedgerFlow persistence is not configured for workflow operations.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
