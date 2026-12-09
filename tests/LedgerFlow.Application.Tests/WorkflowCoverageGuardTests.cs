using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowCoverageGuardTests
{
    private const string Hash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public void PayloadBindingRejectsNonRowVersionTokens()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            WorkflowPayloadBindingFactory.Create(
                [1, 2, 3],
                ["payload"]));

        Assert.Contains("8-byte SQL Server rowversion", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void PayloadBindingIsDeterministicAndSensitiveToCanonicalPayload()
    {
        byte[] rowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

        var first = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["A", null, "100.000"]);
        var second = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["A", null, "100.000"]);
        var changed = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["A", null, "101.000"]);

        Assert.Equal(2, first.PayloadVersion);
        Assert.Equal(first, second);
        Assert.NotEqual(first.PayloadHash, changed.PayloadHash);
        Assert.Equal(64, first.PayloadHash.Length);
    }

    [Fact]
    public async Task ApprovalGateReturnsConflictForNonActionableExactPayloadState()
    {
        var store = new CoverageStore
        {
            Latest = Workflow(
                20,
                makerUserId: 10,
                state: WorkflowState.Draft,
                PermissionKeys.WorkflowApproveSupervisor)
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            "manual-journal",
            "ManualJournal",
            20,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowApprovalGateStatus.Conflict, result.Status);
        Assert.Contains("Draft", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task LatestSubjectLookupEnforcesPermissionAndValidatesIdentity()
    {
        var store = new CoverageStore
        {
            Latest = Workflow(
                20,
                makerUserId: 10,
                state: WorkflowState.Submitted,
                PermissionKeys.WorkflowApproveSupervisor)
        };
        var service = new WorkflowService(store);

        var forbidden = await service.GetLatestForSubjectAsync(
            Actor(),
            "manual-journal",
            "ManualJournal",
            20,
            TestContext.Current.CancellationToken);

        var invalid = await service.GetLatestForSubjectAsync(
            Actor(PermissionKeys.WorkflowView),
            " ",
            " ",
            0,
            TestContext.Current.CancellationToken);

        var found = await service.GetLatestForSubjectAsync(
            Actor(PermissionKeys.WorkflowView),
            " manual-journal ",
            " ManualJournal ",
            20,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowOperationStatus.ValidationFailed, invalid.Status);
        Assert.True(invalid.Errors.Count >= 3);
        Assert.Equal(WorkflowOperationStatus.Success, found.Status);
        Assert.Equal(20, found.Workflow?.SubjectId);
        Assert.Equal(1, store.LatestLookups);
    }

    [Fact]
    public async Task InboxAppliesMakerCheckerDirectPermissionAndDelegation()
    {
        var store = new CoverageStore
        {
            Submitted =
            [
                Workflow(
                    1,
                    makerUserId: 99,
                    state: WorkflowState.Submitted,
                    PermissionKeys.WorkflowApproveSupervisor),
                Workflow(
                    2,
                    makerUserId: 10,
                    state: WorkflowState.Submitted,
                    PermissionKeys.WorkflowApproveSupervisor),
                Workflow(
                    3,
                    makerUserId: 10,
                    state: WorkflowState.Submitted,
                    PermissionKeys.WorkflowApproveManager),
                Workflow(
                    4,
                    makerUserId: 10,
                    state: WorkflowState.Submitted,
                    PermissionKeys.WorkflowApproveManager,
                    currentStepSequence: 2)
            ],
            DelegatedPermission = PermissionKeys.WorkflowApproveManager
        };
        var service = new WorkflowService(store);
        var actor = Actor(
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowApproveSupervisor);

        var result = await service.ListInboxAsync(
            actor,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Success, result.Status);
        Assert.Equal([2L, 3L], result.Workflows.Select(item => item.SubjectId).ToArray());
        Assert.True(store.DelegationLookups >= 1);
    }

    private static WorkflowActor Actor(params string[] permissions) =>
        new(
            1,
            99,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("50d9d973-244f-47fe-b92d-e157eeea3190"),
            new DateTime(2026, 12, 9, 4, 0, 0, DateTimeKind.Utc));

    private static WorkflowSnapshot Workflow(
        long subjectId,
        long makerUserId,
        WorkflowState state,
        string requiredPermission,
        int currentStepSequence = 1) =>
        new(
            subjectId + 100,
            1,
            "manual-journal",
            "ManualJournal",
            subjectId,
            state,
            100m,
            makerUserId,
            7,
            Hash,
            currentStepSequence,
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
            BitConverter.GetBytes(subjectId + 1));

    private sealed class CoverageStore : IWorkflowStore
    {
        public WorkflowSnapshot? Latest { get; init; }
        public IReadOnlyList<WorkflowSnapshot> Submitted { get; init; } = [];
        public string? DelegatedPermission { get; init; }

        public int LatestLookups { get; private set; }
        public int DelegationLookups { get; private set; }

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
            Task.FromResult(
                Latest is { } workflow &&
                workflow.CompanyId == companyId &&
                workflow.Id == workflowId
                    ? workflow
                    : null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LatestLookups++;
            return Task.FromResult(
                Latest is { } workflow &&
                workflow.CompanyId == companyId &&
                workflow.SubjectId == subjectId &&
                string.Equals(workflow.PolicyKey, policyKey, StringComparison.Ordinal) &&
                string.Equals(workflow.SubjectType, subjectType, StringComparison.Ordinal)
                    ? workflow
                    : null);
        }

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult<IReadOnlyList<WorkflowSnapshot>>(
                Submitted
                    .Where(workflow => workflow.CompanyId == companyId)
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
            cancellationToken.ThrowIfCancellationRequested();
            DelegationLookups++;

            return Task.FromResult<WorkflowDelegationSnapshot?>(
                string.Equals(
                    requiredPermission,
                    DelegatedPermission,
                    StringComparison.Ordinal)
                    ? new WorkflowDelegationSnapshot(
                        10,
                        delegateUserId,
                        requiredPermission,
                        occurredAtUtc.AddHours(-1),
                        occurredAtUtc.AddHours(1),
                        true)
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
