using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowApprovalGateTests
{
    private const string PolicyKey = "manual-journal";
    private const string SubjectType = "ManualJournal";
    private const string Hash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Theory]
    [InlineData(WorkflowState.Approved, WorkflowApprovalGateStatus.Approved)]
    [InlineData(WorkflowState.Submitted, WorkflowApprovalGateStatus.Pending)]
    [InlineData(WorkflowState.Rejected, WorkflowApprovalGateStatus.Rejected)]
    [InlineData(WorkflowState.Returned, WorkflowApprovalGateStatus.Returned)]
    public async Task GateMapsCurrentExactPayloadState(
        WorkflowState state,
        WorkflowApprovalGateStatus expected)
    {
        var store = new GateStore
        {
            Latest = Workflow(state)
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.Status);
    }

    [Fact]
    public async Task GateRejectsApprovedWorkflowBoundToOlderPayload()
    {
        var store = new GateStore
        {
            Latest = Workflow(WorkflowState.Approved)
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(8, Hash),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowApprovalGateStatus.Stale, result.Status);
    }

    [Fact]
    public async Task GateRejectsApprovedWorkflowWhenApprovedAmountIsLessThanRequiredAmount()
    {
        var store = new GateStore
        {
            Latest = Workflow(WorkflowState.Approved) with { Amount = 1m }
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken,
            requiredAmount: 1_000_000m);

        Assert.Equal(WorkflowApprovalGateStatus.Conflict, result.Status);
        Assert.Contains("less than the required transaction amount", result.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task GateApprovesWorkflowWhenApprovedAmountCoversRequiredAmount()
    {
        var store = new GateStore
        {
            Latest = Workflow(WorkflowState.Approved) with { Amount = 1_000_000m }
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken,
            requiredAmount: 1_000_000m);

        Assert.Equal(WorkflowApprovalGateStatus.Approved, result.Status);
    }

    [Fact]
    public async Task GateRequiresAWorkflowWhenPolicyAppliesButSubjectHasNone()
    {
        var gate = new WorkflowApprovalGate(new GateStore());

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowApprovalGateStatus.Missing, result.Status);
    }

    [Fact]
    public async Task PolicyRequirementIsResolvedFromEffectivePolicy()
    {
        var store = new GateStore
        {
            Policy = new WorkflowPolicyDefinition(
                PolicyKey,
                SubjectType,
                true,
                [
                    new WorkflowThresholdRoute(
                        0m,
                        null,
                        [new WorkflowApprovalStepDefinition(
                            1,
                            "Workflow.Approve.Supervisor")])
                ])
        };
        var gate = new WorkflowApprovalGate(store);

        Assert.True(await gate.IsPolicyRequiredAsync(
            1,
            PolicyKey,
            DateTime.UtcNow,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public void PayloadBindingIsDeterministicAndChangesWithMaterialPayload()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 };

        var first = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["ManualJournal", "100.000", "memo"]);
        var repeated = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["ManualJournal", "100.000", "memo"]);
        var changed = WorkflowPayloadBindingFactory.Create(
            rowVersion,
            ["ManualJournal", "100.000", "changed"]);

        Assert.Equal(first, repeated);
        Assert.Equal(8, first.PayloadVersion);
        Assert.Equal(64, first.PayloadHash.Length);
        Assert.NotEqual(first.PayloadHash, changed.PayloadHash);
    }

    [Fact]
    public void PayloadBindingRejectsNonRowVersionTokens()
    {
        var exception = Assert.Throws<ArgumentException>(() =>
            WorkflowPayloadBindingFactory.Create(
                [1, 2, 3],
                ["ManualJournal"]));

        Assert.Contains(
            "8-byte SQL Server rowversion",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task PolicyRequirementIsFalseWhenNoEffectivePolicyExists()
    {
        var gate = new WorkflowApprovalGate(new GateStore());

        Assert.False(await gate.IsPolicyRequiredAsync(
            1,
            PolicyKey,
            DateTime.UtcNow,
            TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GateReturnsConflictForNonApprovalLifecycleState()
    {
        var store = new GateStore
        {
            Latest = Workflow(WorkflowState.Cancelled)
        };
        var gate = new WorkflowApprovalGate(store);

        var result = await gate.CheckAsync(
            1,
            PolicyKey,
            SubjectType,
            50,
            new WorkflowPayloadBinding(7, Hash),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowApprovalGateStatus.Conflict, result.Status);
        Assert.Contains(
            "Cancelled",
            result.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void PayloadBindingRejectsNullInputs()
    {
        Assert.Throws<ArgumentNullException>(() =>
            WorkflowPayloadBindingFactory.Create(
                null!,
                ["ManualJournal"]));

        Assert.Throws<ArgumentNullException>(() =>
            WorkflowPayloadBindingFactory.Create(
                new byte[8],
                null!));
    }

    [Fact]
    public async Task GateRejectsBlankPolicyAndSubjectIdentity()
    {
        var gate = new WorkflowApprovalGate(new GateStore());

        await Assert.ThrowsAsync<ArgumentException>(() =>
            gate.CheckAsync(
                1,
                " ",
                SubjectType,
                50,
                new WorkflowPayloadBinding(7, Hash),
                TestContext.Current.CancellationToken));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            gate.CheckAsync(
                1,
                PolicyKey,
                " ",
                50,
                new WorkflowPayloadBinding(7, Hash),
                TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GateRejectsNullBinding()
    {
        var gate = new WorkflowApprovalGate(new GateStore());

        await Assert.ThrowsAsync<ArgumentNullException>(() =>
            gate.CheckAsync(
                1,
                PolicyKey,
                SubjectType,
                50,
                null!,
                TestContext.Current.CancellationToken));
    }

    private static WorkflowSnapshot Workflow(WorkflowState state) =>
        new(
            20,
            1,
            PolicyKey,
            SubjectType,
            50,
            state,
            100m,
            10,
            7,
            Hash,
            1,
            true,
            [
                new WorkflowStepSnapshot(
                    1,
                    "Workflow.Approve.Supervisor",
                    null,
                    null,
                    null,
                    null,
                    null)
            ],
            BitConverter.GetBytes(1L));

    private sealed class GateStore : IWorkflowStore
    {
        public WorkflowPolicyDefinition? Policy { get; init; }
        public WorkflowSnapshot? Latest { get; init; }

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(Policy);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Latest is { Id: var id } && id == workflowId ? Latest : null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Latest);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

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
