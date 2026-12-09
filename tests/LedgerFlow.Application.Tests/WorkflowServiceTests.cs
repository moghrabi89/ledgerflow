using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowServiceTests
{
    private const string SupervisorPermission = "Workflow.Approve.Supervisor";
    private const string ManagerPermission = "Workflow.Approve.Manager";
    private const string PayloadHash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private const string ChangedPayloadHash =
        "bbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbbb";

    [Fact]
    public async Task CreatorCannotApproveOwnSubmissionWhenPolicyRequiresSeparation()
    {
        var store = StoreWithSubmittedWorkflow();
        var service = new WorkflowService(store);

        var result = await service.DecideAsync(
            Actor(10, WorkflowPermissionKeys.Decide, SupervisorPermission),
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task StalePayloadIsRejectedBeforeApprovalPersistence()
    {
        var store = StoreWithSubmittedWorkflow();
        var service = new WorkflowService(store);

        var result = await service.DecideAsync(
            Actor(20, WorkflowPermissionKeys.Decide, SupervisorPermission),
            50,
            Decision() with
            {
                PayloadVersion = 2,
                PayloadHash = ChangedPayloadHash
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.StalePayload, result.Status);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task AmountThresholdSelectsAndSnapshotsExactApprovalChain()
    {
        var store = new RecordingWorkflowStore
        {
            EffectivePolicy = Policy()
        };
        var service = new WorkflowService(store);

        var result = await service.SubmitAsync(
            Actor(10, WorkflowPermissionKeys.Submit),
            new SubmitWorkflowCommand(
                "manual-journal",
                "ManualJournal",
                700,
                1500m,
                1,
                PayloadHash),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Success, result.Status);
        Assert.NotNull(store.LastSubmission);
        Assert.Equal(2, store.LastSubmission!.Steps.Count);
        Assert.Equal(
            SupervisorPermission,
            store.LastSubmission.Steps[0].RequiredPermission);
        Assert.Equal(
            ManagerPermission,
            store.LastSubmission.Steps[1].RequiredPermission);
    }

    [Fact]
    public async Task ExpiredDelegationCannotSatisfyApprovalStep()
    {
        var store = StoreWithSubmittedWorkflow();
        store.Delegation = new WorkflowDelegationSnapshot(
            30,
            20,
            SupervisorPermission,
            new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 8, 11, 59, 59, DateTimeKind.Utc),
            true);

        var service = new WorkflowService(store);

        var result = await service.DecideAsync(
            Actor(20, WorkflowPermissionKeys.Decide),
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task ActiveDelegationRecordsDelegatorAndAllowsApproval()
    {
        var store = StoreWithSubmittedWorkflow();
        store.Delegation = new WorkflowDelegationSnapshot(
            30,
            20,
            SupervisorPermission,
            new DateTime(2026, 12, 8, 10, 0, 0, DateTimeKind.Utc),
            new DateTime(2026, 12, 8, 18, 0, 0, DateTimeKind.Utc),
            true);

        var service = new WorkflowService(store);

        var result = await service.DecideAsync(
            Actor(20, WorkflowPermissionKeys.Decide),
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Success, result.Status);
        Assert.Equal(1, store.DecideCalls);
        Assert.Equal(30, store.LastDecision?.DelegatedFromUserId);
    }

    [Fact]
    public async Task ConcurrentApprovalConflictIsReturnedWithoutBypass()
    {
        var store = StoreWithSubmittedWorkflow();
        store.NextDecisionStatus = WorkflowStoreWriteStatus.ConcurrencyConflict;
        var service = new WorkflowService(store);

        var result = await service.DecideAsync(
            Actor(20, WorkflowPermissionKeys.Decide, SupervisorPermission),
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowOperationStatus.ConcurrencyConflict,
            result.Status);
        Assert.Equal(1, store.DecideCalls);
    }

    [Fact]
    public async Task EmergencyOverrideRequiresDedicatedPermissionAndExplicitReason()
    {
        var store = StoreWithSubmittedWorkflow();
        var service = new WorkflowService(store);

        var forbidden = await service.EmergencyOverrideAsync(
            Actor(20, WorkflowPermissionKeys.Decide, SupervisorPermission),
            50,
            Override("Operational emergency"),
            TestContext.Current.CancellationToken);

        var missingReason = await service.EmergencyOverrideAsync(
            Actor(20, WorkflowPermissionKeys.Override),
            50,
            Override(" "),
            TestContext.Current.CancellationToken);

        var allowed = await service.EmergencyOverrideAsync(
            Actor(20, WorkflowPermissionKeys.Override),
            50,
            Override("Approved under documented emergency control"),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(
            WorkflowOperationStatus.ValidationFailed,
            missingReason.Status);
        Assert.Equal(WorkflowOperationStatus.Success, allowed.Status);
        Assert.Equal(1, store.OverrideCalls);
        Assert.Equal(
            "Approved under documented emergency control",
            store.LastOverride?.Reason);
    }

    private static RecordingWorkflowStore StoreWithSubmittedWorkflow() =>
        new()
        {
            EffectivePolicy = Policy(),
            Current = SubmittedWorkflow()
        };

    private static WorkflowPolicyDefinition Policy() =>
        new(
            "manual-journal",
            "ManualJournal",
            true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    1000m,
                    [new WorkflowApprovalStepDefinition(1, SupervisorPermission)]),
                new WorkflowThresholdRoute(
                    1000m,
                    null,
                    [
                        new WorkflowApprovalStepDefinition(1, SupervisorPermission),
                        new WorkflowApprovalStepDefinition(2, ManagerPermission)
                    ])
            ]);

    private static WorkflowSnapshot SubmittedWorkflow() =>
        new(
            50,
            1,
            "manual-journal",
            "ManualJournal",
            700,
            WorkflowState.Submitted,
            500m,
            10,
            1,
            PayloadHash,
            1,
            true,
            [
                new WorkflowStepSnapshot(
                    1,
                    SupervisorPermission,
                    null,
                    null,
                    null,
                    null,
                    null)
            ],
            BitConverter.GetBytes(1L));

    private static WorkflowActor Actor(long userId, params string[] permissions) =>
        new(
            1,
            userId,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("77bf0ea2-0ee3-48e8-bf0a-8ea7bb88d3bc"),
            new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));

    private static DecideWorkflowCommand Decision() =>
        new(
            WorkflowDecisionKind.Approve,
            1,
            PayloadHash,
            BitConverter.GetBytes(1L),
            null);

    private static EmergencyOverrideWorkflowCommand Override(string reason) =>
        new(
            1,
            PayloadHash,
            BitConverter.GetBytes(1L),
            reason);

    private sealed class RecordingWorkflowStore : IWorkflowStore
    {
        public WorkflowPolicyDefinition? EffectivePolicy { get; init; }

        public WorkflowSnapshot? Current { get; set; }

        public WorkflowDelegationSnapshot? Delegation { get; set; }

        public WorkflowStoreWriteStatus NextDecisionStatus { get; set; } =
            WorkflowStoreWriteStatus.Success;

        public int DecideCalls { get; private set; }

        public int OverrideCalls { get; private set; }

        public WorkflowSubmissionMutation? LastSubmission { get; private set; }

        public WorkflowDecisionMutation? LastDecision { get; private set; }

        public WorkflowOverrideMutation? LastOverride { get; private set; }

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(EffectivePolicy);
        }

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(
                Current is not null &&
                Current.CompanyId == companyId &&
                Current.Id == workflowId
                    ? Current
                    : null);
        }

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var workflow = Current;
            return Task.FromResult(
                workflow is not null &&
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
            var workflow = Current;
            IReadOnlyList<WorkflowSnapshot> result =
                workflow is not null &&
                workflow.CompanyId == companyId &&
                workflow.State == WorkflowState.Submitted
                    ? [workflow]
                    : [];
            return Task.FromResult(result);
        }

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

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
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastSubmission = mutation;

            Current = new WorkflowSnapshot(
                50,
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

            return Task.FromResult(
                new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.Success,
                    Current));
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
            DecideCalls++;
            LastDecision = mutation;

            if (NextDecisionStatus != WorkflowStoreWriteStatus.Success)
            {
                return Task.FromResult(
                    new WorkflowStoreWriteResult(
                        NextDecisionStatus,
                        null));
            }

            if (Current is null ||
                !Current.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(
                    new WorkflowStoreWriteResult(
                        WorkflowStoreWriteStatus.ConcurrencyConflict,
                        null));
            }

            var steps = Current.Steps
                .Select(step =>
                    step.Sequence == mutation.StepSequence
                        ? step with
                        {
                            Decision = mutation.Decision,
                            DecidedByUserId = mutation.DecidedByUserId,
                            DelegatedFromUserId = mutation.DelegatedFromUserId,
                            DecidedAtUtc = mutation.DecidedAtUtc,
                            Reason = mutation.Reason
                        }
                        : step)
                .ToArray();

            Current = Current with
            {
                State = mutation.ResultingState,
                CurrentStepSequence =
                    mutation.ResultingState == WorkflowState.Submitted
                        ? mutation.StepSequence + 1
                        : mutation.StepSequence,
                Steps = steps,
                RowVersion = BitConverter.GetBytes(2L)
            };

            return Task.FromResult(
                new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.Success,
                    Current));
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
            OverrideCalls++;
            LastOverride = mutation;

            if (Current is null ||
                !Current.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(
                    new WorkflowStoreWriteResult(
                        WorkflowStoreWriteStatus.ConcurrencyConflict,
                        null));
            }

            Current = Current with
            {
                State = mutation.ResultingState,
                RowVersion = BitConverter.GetBytes(2L)
            };

            return Task.FromResult(
                new WorkflowStoreWriteResult(
                    WorkflowStoreWriteStatus.Success,
                    Current));
        }
    }
}
