using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowReuseServiceTests
{
    private const string Hash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task InboxReturnsDirectAndDelegatedWorkButExcludesMakerOwnedWorkflow()
    {
        var store = new InboxStore
        {
            Submitted =
            [
                Workflow(1, makerUserId: 10, PermissionKeys.WorkflowApproveSupervisor),
                Workflow(2, makerUserId: 11, PermissionKeys.WorkflowApproveManager),
                Workflow(3, makerUserId: 20, PermissionKeys.WorkflowApproveSupervisor)
            ],
            Delegation = new WorkflowDelegationSnapshot(
                30,
                20,
                PermissionKeys.WorkflowApproveManager,
                Utc(11),
                Utc(13),
                true)
        };
        var service = new WorkflowService(store);
        var actor = Actor(
            20,
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowApproveSupervisor);

        var result = await service.ListInboxAsync(
            actor,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Success, result.Status);
        Assert.Equal([1L, 2L], result.Workflows.Select(item => item.Id).ToArray());
        Assert.True(store.DelegationQueries > 0);
    }

    [Fact]
    public async Task InboxRequiresDecisionPermissionBeforeStoreRead()
    {
        var store = new InboxStore
        {
            Submitted = [Workflow(1, 10, PermissionKeys.WorkflowApproveSupervisor)]
        };
        var service = new WorkflowService(store);

        var result = await service.ListInboxAsync(
            Actor(20, PermissionKeys.WorkflowView),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, result.Status);
        Assert.Empty(result.Workflows);
        Assert.Equal(0, store.ListQueries);
    }

    [Fact]
    public async Task LatestSubjectLookupValidatesPermissionAndReturnsCurrentWorkflow()
    {
        var store = new InboxStore
        {
            Latest = Workflow(9, 10, PermissionKeys.WorkflowApproveSupervisor)
        };
        var service = new WorkflowService(store);

        var forbidden = await service.GetLatestForSubjectAsync(
            Actor(20),
            "manual-journal",
            "ManualJournal",
            500,
            TestContext.Current.CancellationToken);
        var found = await service.GetLatestForSubjectAsync(
            Actor(20, PermissionKeys.WorkflowView),
            " manual-journal ",
            " ManualJournal ",
            500,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowOperationStatus.Success, found.Status);
        Assert.Equal(9, found.Workflow?.Id);
        Assert.Equal(("manual-journal", "ManualJournal", 500L), store.LastSubjectQuery);
    }

    [Fact]
    public async Task LatestSubjectLookupRejectsMalformedIdentityWithoutStoreRead()
    {
        var store = new InboxStore();
        var service = new WorkflowService(store);

        var result = await service.GetLatestForSubjectAsync(
            Actor(20, PermissionKeys.WorkflowView),
            " ",
            "ManualJournal",
            0,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.ValidationFailed, result.Status);
        Assert.Equal(0, store.SubjectQueries);
    }

    private static WorkflowActor Actor(long userId, params string[] permissions) =>
        new(
            1,
            userId,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("ab896c72-519e-40cf-a8e5-c6f813d90a03"),
            Utc(12));

    private static WorkflowSnapshot Workflow(
        long id,
        long makerUserId,
        string requiredPermission) =>
        new(
            id,
            1,
            "manual-journal",
            "ManualJournal",
            id == 9 ? 500 : id * 100,
            WorkflowState.Submitted,
            100m,
            makerUserId,
            1,
            Hash,
            1,
            true,
            [
                new WorkflowStepSnapshot(
                    1,
                    requiredPermission,
                    null,
                    null,
                    null,
                    null,
                    null)
            ],
            BitConverter.GetBytes(id));

    private static DateTime Utc(int hour) =>
        new(2026, 12, 8, hour, 0, 0, DateTimeKind.Utc);

    private sealed class InboxStore : IWorkflowStore
    {
        public IReadOnlyList<WorkflowSnapshot> Submitted { get; init; } = [];
        public WorkflowSnapshot? Latest { get; init; }
        public WorkflowDelegationSnapshot? Delegation { get; init; }
        public int ListQueries { get; private set; }
        public int SubjectQueries { get; private set; }
        public int DelegationQueries { get; private set; }
        public (string PolicyKey, string SubjectType, long SubjectId) LastSubjectQuery { get; private set; }

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(null);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Submitted.Concat(Latest is null ? [] : [Latest])
                .FirstOrDefault(item => item.Id == workflowId && item.CompanyId == companyId));

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken)
        {
            SubjectQueries++;
            LastSubjectQuery = (policyKey, subjectType, subjectId);
            return Task.FromResult(
                Latest is not null &&
                Latest.CompanyId == companyId &&
                Latest.SubjectId == subjectId &&
                string.Equals(Latest.PolicyKey, policyKey, StringComparison.Ordinal) &&
                string.Equals(Latest.SubjectType, subjectType, StringComparison.Ordinal)
                    ? Latest
                    : null);
        }

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken)
        {
            ListQueries++;
            return Task.FromResult<IReadOnlyList<WorkflowSnapshot>>(
                Submitted
                    .Where(item => item.CompanyId == companyId)
                    .Take(limit)
                    .ToArray());
        }

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken)
        {
            DelegationQueries++;
            return Task.FromResult(
                Delegation is not null &&
                Delegation.DelegateUserId == delegateUserId &&
                string.Equals(
                    Delegation.RequiredPermission,
                    requiredPermission,
                    StringComparison.Ordinal)
                    ? Delegation
                    : null);
        }

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowDecisionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowOverrideMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
