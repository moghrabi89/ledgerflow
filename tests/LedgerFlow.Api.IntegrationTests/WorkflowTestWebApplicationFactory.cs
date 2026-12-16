using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class WorkflowTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestWorkflowStore WorkflowStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IWorkflowStore>();
            services.RemoveAll<IWorkflowAdministrationStore>();
            services.RemoveAll<WorkflowService>();
            services.RemoveAll<WorkflowAdministrationService>();
            services.AddSingleton<IWorkflowStore>(WorkflowStore);
            services.AddSingleton<IWorkflowAdministrationStore>(WorkflowStore);
            services.AddSingleton<WorkflowService>();
            services.AddSingleton<WorkflowAdministrationService>();
        });
    }
}

public sealed class TestWorkflowStore : IWorkflowStore, IWorkflowAdministrationStore
{
    private readonly object _gate = new();
    private readonly List<WorkflowPolicySnapshot> _policies = [];
    private readonly List<WorkflowDelegationAdministrationSnapshot> _delegations = [];
    private readonly Dictionary<long, WorkflowSnapshot> _workflows = [];
    private long _nextWorkflowId = 100;
    private long _nextPolicyId = 200;
    private long _nextDelegationId = 300;

    public TestWorkflowStore()
    {
        var definition = new WorkflowPolicyDefinition(
            "manual-journal",
            "ManualJournal",
            true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [
                        new WorkflowApprovalStepDefinition(
                            1,
                            "Workflow.Approve.Supervisor")
                    ])
            ]);
        _policies.Add(new WorkflowPolicySnapshot(
            1,
            definition,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            null,
            true,
            BitConverter.GetBytes(1L)));
    }

    public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
        long companyId,
        string policyKey,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var policy = _policies
                .Where(item =>
                    item.IsActive &&
                    string.Equals(item.Definition.PolicyKey, policyKey, StringComparison.Ordinal) &&
                    item.EffectiveFromUtc <= occurredAtUtc &&
                    (item.EffectiveToUtc is null || item.EffectiveToUtc > occurredAtUtc))
                .OrderByDescending(item => item.EffectiveFromUtc)
                .FirstOrDefault();
            return Task.FromResult(policy?.Definition);
        }
    }

    public Task<WorkflowSnapshot?> GetAsync(
        long companyId,
        long workflowId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                _workflows.TryGetValue(workflowId, out var workflow) &&
                workflow.CompanyId == companyId
                    ? workflow
                    : null);
        }
    }

    public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult(
                _workflows.Values
                    .Where(workflow =>
                        workflow.CompanyId == companyId &&
                        workflow.SubjectId == subjectId &&
                        string.Equals(workflow.PolicyKey, policyKey, StringComparison.Ordinal) &&
                        string.Equals(workflow.SubjectType, subjectType, StringComparison.Ordinal))
                    .OrderByDescending(workflow => workflow.Id)
                    .FirstOrDefault());
        }
    }

    public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
        long companyId,
        int limit,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<WorkflowSnapshot> result = _workflows.Values
                .Where(workflow =>
                    workflow.CompanyId == companyId &&
                    workflow.State == WorkflowState.Submitted)
                .OrderBy(workflow => workflow.Id)
                .Take(Math.Clamp(limit, 1, 500))
                .ToArray();
            return Task.FromResult(result);
        }
    }

    public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
        long companyId,
        long delegateUserId,
        string requiredPermission,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var delegation = _delegations
                .Where(item =>
                    item.DelegateUserId == delegateUserId &&
                    item.IsActive &&
                    string.Equals(item.RequiredPermission, requiredPermission, StringComparison.Ordinal) &&
                    item.ValidFromUtc <= occurredAtUtc &&
                    item.ValidToUtc > occurredAtUtc)
                .OrderBy(item => item.ValidToUtc)
                .FirstOrDefault();

            return Task.FromResult(
                delegation is null
                    ? null
                    : new WorkflowDelegationSnapshot(
                        delegation.DelegatorUserId,
                        delegation.DelegateUserId,
                        delegation.RequiredPermission,
                        delegation.ValidFromUtc,
                        delegation.ValidToUtc,
                        delegation.IsActive));
        }
    }

    public Task<WorkflowStoreWriteResult> SubmitAsync(
        long companyId,
        Guid correlationId,
        DateTime occurredAtUtc,
        WorkflowSubmissionMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var id = _nextWorkflowId++;
            var workflow = new WorkflowSnapshot(
                id,
                companyId,
                mutation.PolicyKey,
                mutation.SubjectType,
                mutation.SubjectId,
                WorkflowState.Submitted,
                mutation.Amount,
                mutation.MakerUserId,
                mutation.PayloadVersion,
                mutation.PayloadHash,
                1,
                mutation.RequireMakerCheckerSeparation,
                mutation.Steps,
                BitConverter.GetBytes(1L));
            _workflows[id] = workflow;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                workflow));
        }
    }

    public Task<WorkflowStoreWriteResult> DecideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowDecisionMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_workflows.TryGetValue(workflowId, out var workflow) ||
                workflow.CompanyId != companyId)
            {
                return Task.FromResult(new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.NotFound,
                    null));
            }

            if (!workflow.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var steps = workflow.Steps.Select(step =>
                step.Sequence == mutation.StepSequence
                    ? step with
                    {
                        Decision = mutation.Decision,
                        DecidedByUserId = mutation.DecidedByUserId,
                        DelegatedFromUserId = mutation.DelegatedFromUserId,
                        DecidedAtUtc = mutation.DecidedAtUtc,
                        Reason = mutation.Reason
                    }
                    : step).ToArray();

            var updated = workflow with
            {
                State = mutation.ResultingState,
                CurrentStepSequence = mutation.ResultingState == WorkflowState.Submitted
                    ? mutation.StepSequence + 1
                    : mutation.StepSequence,
                Steps = steps,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _workflows[workflowId] = updated;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                updated));
        }
    }

    public Task<WorkflowStoreWriteResult> OverrideAsync(
        long companyId,
        long workflowId,
        Guid correlationId,
        WorkflowOverrideMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_workflows.TryGetValue(workflowId, out var workflow) ||
                workflow.CompanyId != companyId)
            {
                return Task.FromResult(new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.NotFound,
                    null));
            }

            if (!workflow.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = workflow with
            {
                State = mutation.ResultingState,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _workflows[workflowId] = updated;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                updated));
        }
    }

    public Task<IReadOnlyList<WorkflowPolicySnapshot>> ListPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<WorkflowPolicySnapshot>>(_policies.ToArray());
        }
    }

    public Task<WorkflowPolicyStoreResult> CreatePolicyAsync(
        WorkflowActor actor,
        WorkflowPolicyDefinition definition,
        DateTime effectiveFromUtc,
        DateTime? effectiveToUtc,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var policy = new WorkflowPolicySnapshot(
                _nextPolicyId++,
                definition,
                effectiveFromUtc,
                effectiveToUtc,
                true,
                BitConverter.GetBytes(1L));
            _policies.Add(policy);
            return Task.FromResult(new WorkflowPolicyStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                policy));
        }
    }

    public Task<WorkflowPolicyStoreResult> DeactivatePolicyAsync(
        WorkflowActor actor,
        long policyId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var index = _policies.FindIndex(item => item.Id == policyId);
            if (index < 0)
            {
                return Task.FromResult(new WorkflowPolicyStoreResult(
                    WorkflowAdministrationStoreStatus.NotFound,
                    null));
            }

            var policy = _policies[index];
            var updated = policy with
            {
                IsActive = false,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _policies[index] = updated;
            return Task.FromResult(new WorkflowPolicyStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                updated));
        }
    }

    public Task<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>> ListDelegationsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>>(
                _delegations.ToArray());
        }
    }

    public Task<WorkflowDelegationStoreResult> CreateDelegationAsync(
        WorkflowActor actor,
        CreateWorkflowDelegationCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var delegation = new WorkflowDelegationAdministrationSnapshot(
                _nextDelegationId++,
                command.DelegatorUserId,
                command.DelegateUserId,
                command.RequiredPermission,
                command.ValidFromUtc,
                command.ValidToUtc,
                true,
                command.Reason,
                BitConverter.GetBytes(1L));
            _delegations.Add(delegation);
            return Task.FromResult(new WorkflowDelegationStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                delegation));
        }
    }

    public Task<WorkflowDelegationStoreResult> DeactivateDelegationAsync(
        WorkflowActor actor,
        long delegationId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var index = _delegations.FindIndex(item => item.Id == delegationId);
            if (index < 0)
            {
                return Task.FromResult(new WorkflowDelegationStoreResult(
                    WorkflowAdministrationStoreStatus.NotFound,
                    null));
            }

            var delegation = _delegations[index];
            var updated = delegation with
            {
                IsActive = false,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _delegations[index] = updated;
            return Task.FromResult(new WorkflowDelegationStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                updated));
        }
    }
}
