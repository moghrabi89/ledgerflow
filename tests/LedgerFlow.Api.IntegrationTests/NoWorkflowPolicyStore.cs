using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Api.IntegrationTests;

internal sealed class NoWorkflowPolicyStore : IWorkflowStore
{
    public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string policyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<WorkflowPolicyDefinition?>(null); }
    public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<WorkflowSnapshot?>(null); }
    public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string policyKey, string subjectType, long subjectId, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<WorkflowSnapshot?>(null); }
    public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]); }
    public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) { cancellationToken.ThrowIfCancellationRequested(); return Task.FromResult<WorkflowDelegationSnapshot?>(null); }
    public Task<WorkflowStoreWriteResult> SubmitAsync(long companyId, Guid correlationId, DateTime occurredAtUtc, WorkflowSubmissionMutation mutation, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) => throw new NotSupportedException();
    public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) => throw new NotSupportedException();
}
