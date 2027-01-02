using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowControlFailurePathTests
{
    private const string PayloadHash =
        "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";

    [Fact]
    public async Task ReadRequiresViewPermissionBeforeStoreAccess()
    {
        var store = new ConfigurableStore { Current = Workflow() };
        var service = new WorkflowService(store);

        var result = await service.GetAsync(
            Actor(),
            50,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.GetCalls);
    }

    [Fact]
    public async Task ReadValidatesIdentityAndReturnsCompanyScopedWorkflow()
    {
        var store = new ConfigurableStore { Current = Workflow() };
        var service = new WorkflowService(store);

        var invalid = await service.GetAsync(
            Actor(PermissionKeys.WorkflowView),
            0,
            TestContext.Current.CancellationToken);
        var found = await service.GetAsync(
            Actor(PermissionKeys.WorkflowView),
            50,
            TestContext.Current.CancellationToken);
        var missing = await service.GetAsync(
            Actor(PermissionKeys.WorkflowView),
            999,
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(WorkflowOperationStatus.Success, found.Status);
        Assert.Equal(50, found.Workflow?.Id);
        Assert.Equal(WorkflowOperationStatus.NotFound, missing.Status);
    }

    [Fact]
    public async Task SubmitRejectsUnauthorizedAndMalformedCommandsBeforePolicyLookup()
    {
        var store = new ConfigurableStore { EffectivePolicy = Policy() };
        var service = new WorkflowService(store);

        var forbidden = await service.SubmitAsync(
            Actor(),
            Submit(),
            TestContext.Current.CancellationToken);
        var invalid = await service.SubmitAsync(
            Actor(PermissionKeys.WorkflowSubmit),
            Submit() with
            {
                PolicyKey = " ",
                SubjectId = 0,
                Amount = -1m,
                PayloadVersion = 0,
                PayloadHash = "bad"
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(0, store.PolicyCalls);
        Assert.Equal(0, store.SubmitCalls);
    }

    [Fact]
    public async Task SubmitRejectsMissingPolicySubjectMismatchAndCoverageGap()
    {
        var store = new ConfigurableStore();
        var service = new WorkflowService(store);
        var actor = Actor(PermissionKeys.WorkflowSubmit);

        var missing = await service.SubmitAsync(
            actor,
            Submit(),
            TestContext.Current.CancellationToken);

        store.EffectivePolicy = Policy() with { SubjectType = "SupplierParty" };
        var mismatch = await service.SubmitAsync(
            actor,
            Submit(),
            TestContext.Current.CancellationToken);

        store.EffectivePolicy = new WorkflowPolicyDefinition(
            "manual-journal",
            "ManualJournal",
            true,
            [
                new WorkflowThresholdRoute(
                    1000m,
                    null,
                    [new WorkflowApprovalStepDefinition(
                        1,
                        PermissionKeys.WorkflowApproveSupervisor)])
            ]);
        var uncovered = await service.SubmitAsync(
            actor,
            Submit() with { Amount = 100m },
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.ValidationFailed, missing.Status);
        Assert.Equal(WorkflowOperationStatus.ValidationFailed, mismatch.Status);
        Assert.Equal(WorkflowOperationStatus.ValidationFailed, uncovered.Status);
        Assert.Equal(0, store.SubmitCalls);
    }

    [Fact]
    public async Task DecideRejectsInvalidStateAndMissingStepPermissionWithoutPersistence()
    {
        var store = new ConfigurableStore
        {
            Current = Workflow() with { State = WorkflowState.Approved }
        };
        var service = new WorkflowService(store);
        var actor = Actor(PermissionKeys.WorkflowDecide);

        var invalidState = await service.DecideAsync(
            actor,
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        store.Current = Workflow();
        var missingPermission = await service.DecideAsync(
            actor,
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.InvalidState, invalidState.Status);
        Assert.Equal(WorkflowOperationStatus.Forbidden, missingPermission.Status);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task DecideValidatesRejectReasonAndInconsistentStepState()
    {
        var store = new ConfigurableStore { Current = Workflow() };
        var service = new WorkflowService(store);
        var actor = Actor(
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowApproveSupervisor);

        var invalid = await service.DecideAsync(
            actor,
            50,
            Decision() with
            {
                Decision = WorkflowDecisionKind.Reject,
                Reason = " "
            },
            TestContext.Current.CancellationToken);

        store.Current = Workflow() with { CurrentStepSequence = 2 };
        var inconsistent = await service.DecideAsync(
            actor,
            50,
            Decision(),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(WorkflowOperationStatus.Conflict, inconsistent.Status);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task EmergencyOverrideRejectsInvalidStateAndStalePayload()
    {
        var store = new ConfigurableStore
        {
            Current = Workflow() with { State = WorkflowState.Approved }
        };
        var service = new WorkflowService(store);
        var actor = Actor(PermissionKeys.WorkflowOverride);

        var invalidState = await service.EmergencyOverrideAsync(
            actor,
            50,
            Override(),
            TestContext.Current.CancellationToken);

        store.Current = Workflow();
        var stale = await service.EmergencyOverrideAsync(
            actor,
            50,
            Override() with { PayloadVersion = 2 },
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowOperationStatus.InvalidState, invalidState.Status);
        Assert.Equal(WorkflowOperationStatus.StalePayload, stale.Status);
        Assert.Equal(0, store.OverrideCalls);
    }

    [Fact]
    public async Task PolicyListingRequiresAdministrationPermission()
    {
        var store = new ConfigurableStore();
        var service = new WorkflowAdministrationService(store);

        var forbidden = await service.ListPoliciesAsync(
            Actor(),
            TestContext.Current.CancellationToken);
        var allowed = await service.ListPoliciesAsync(
            Actor(PermissionKeys.WorkflowManagePolicies),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowAdministrationOperationStatus.Success, allowed.Status);
        Assert.Equal(1, store.ListPoliciesCalls);
    }

    [Fact]
    public async Task PolicyCreationRejectsUnauthorizedInvalidDatesAndUnknownPermission()
    {
        var store = new ConfigurableStore();
        var service = new WorkflowAdministrationService(store);

        var forbidden = await service.CreatePolicyAsync(
            Actor(),
            PolicyCommand(),
            TestContext.Current.CancellationToken);

        var badDates = await service.CreatePolicyAsync(
            Actor(PermissionKeys.WorkflowManagePolicies),
            PolicyCommand() with
            {
                EffectiveFromUtc = default,
                EffectiveToUtc = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc)
            },
            TestContext.Current.CancellationToken);

        var badPermission = await service.CreatePolicyAsync(
            Actor(PermissionKeys.WorkflowManagePolicies),
            PolicyCommand() with
            {
                Definition = Policy() with
                {
                    Routes =
                    [
                        new WorkflowThresholdRoute(
                            0m,
                            null,
                            [new WorkflowApprovalStepDefinition(1, PermissionKeys.ReportsView)])
                    ]
                }
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowAdministrationOperationStatus.ValidationFailed, badDates.Status);
        Assert.Equal(WorkflowAdministrationOperationStatus.ValidationFailed, badPermission.Status);
        Assert.Equal(0, store.CreatePolicyCalls);
    }

    [Fact]
    public async Task PolicyDeactivationValidatesInputAndMapsConcurrency()
    {
        var store = new ConfigurableStore
        {
            PolicyWriteStatus = WorkflowAdministrationStoreStatus.ConcurrencyConflict
        };
        var service = new WorkflowAdministrationService(store);
        var actor = Actor(PermissionKeys.WorkflowManagePolicies);

        var invalid = await service.DeactivatePolicyAsync(
            actor,
            0,
            new DeactivateWorkflowPolicyCommand(" ", []),
            TestContext.Current.CancellationToken);

        var conflict = await service.DeactivatePolicyAsync(
            actor,
            10,
            new DeactivateWorkflowPolicyCommand(
                "Policy retired",
                BitConverter.GetBytes(1L)),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(
            WorkflowAdministrationOperationStatus.ConcurrencyConflict,
            conflict.Status);
        Assert.Equal(1, store.DeactivatePolicyCalls);
    }

    [Fact]
    public async Task DelegationListingRequiresDedicatedPermission()
    {
        var store = new ConfigurableStore();
        var service = new WorkflowAdministrationService(store);

        var forbidden = await service.ListDelegationsAsync(
            Actor(),
            TestContext.Current.CancellationToken);
        var allowed = await service.ListDelegationsAsync(
            Actor(PermissionKeys.WorkflowDelegate),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.Forbidden, forbidden.Status);
        Assert.Equal(WorkflowAdministrationOperationStatus.Success, allowed.Status);
        Assert.Equal(1, store.ListDelegationsCalls);
    }

    [Fact]
    public async Task DelegationCreationRejectsIdentityPermissionWindowAndReasonFailures()
    {
        var store = new ConfigurableStore();
        var service = new WorkflowAdministrationService(store);
        var actor = Actor(PermissionKeys.WorkflowDelegate);

        var invalid = await service.CreateDelegationAsync(
            actor,
            new CreateWorkflowDelegationCommand(
                20,
                20,
                PermissionKeys.ReportsView,
                actor.OccurredAtUtc.AddHours(2),
                actor.OccurredAtUtc.AddHours(1),
                " "),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.ValidationFailed, invalid.Status);
        Assert.True(invalid.Errors.Count >= 4);
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task ValidDelegationIsNormalizedAndStoreStatusIsMapped()
    {
        var store = new ConfigurableStore
        {
            DelegationWriteStatus = WorkflowAdministrationStoreStatus.InvalidReference
        };
        var service = new WorkflowAdministrationService(store);
        var actor = Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveSupervisor);

        var result = await service.CreateDelegationAsync(
            actor,
            new CreateWorkflowDelegationCommand(
                20,
                30,
                $" {PermissionKeys.WorkflowApproveSupervisor} ",
                actor.OccurredAtUtc,
                actor.OccurredAtUtc.AddHours(3),
                " Coverage "),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.ValidationFailed,
            result.Status);
        Assert.Equal(0, store.CreateDelegationCalls);

        store.DelegationWriteStatus = WorkflowAdministrationStoreStatus.InvalidReference;
        result = await service.CreateDelegationAsync(
            actor,
            new CreateWorkflowDelegationCommand(
                20,
                30,
                PermissionKeys.WorkflowApproveSupervisor,
                actor.OccurredAtUtc,
                actor.OccurredAtUtc.AddHours(3),
                " Coverage "),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.InvalidReference,
            result.Status);
        Assert.Equal(1, store.CreateDelegationCalls);
        Assert.Equal("Coverage", store.LastDelegation?.Reason);
    }

    [Fact]
    public async Task DelegationDeactivationValidatesAndMapsNotFound()
    {
        var store = new ConfigurableStore
        {
            DelegationWriteStatus = WorkflowAdministrationStoreStatus.NotFound
        };
        var service = new WorkflowAdministrationService(store);
        var actor = Actor(PermissionKeys.WorkflowDelegate);

        var invalid = await service.DeactivateDelegationAsync(
            actor,
            0,
            new DeactivateWorkflowDelegationCommand(" ", []),
            TestContext.Current.CancellationToken);

        var missing = await service.DeactivateDelegationAsync(
            actor,
            20,
            new DeactivateWorkflowDelegationCommand(
                "Expired",
                BitConverter.GetBytes(1L)),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.ValidationFailed, invalid.Status);
        Assert.Equal(WorkflowAdministrationOperationStatus.NotFound, missing.Status);
        Assert.Equal(1, store.DeactivateDelegationCalls);
    }

    private static WorkflowActor Actor(params string[] permissions) =>
        new(
            1,
            20,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("2edeeea7-b17d-403a-8294-49b85cf91bb4"),
            new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));

    private static WorkflowPolicyDefinition Policy() =>
        new(
            "manual-journal",
            "ManualJournal",
            true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(
                        1,
                        PermissionKeys.WorkflowApproveSupervisor)])
            ]);

    private static CreateWorkflowPolicyCommand PolicyCommand() =>
        new(
            Policy(),
            new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc),
            null);

    private static SubmitWorkflowCommand Submit() =>
        new(
            "manual-journal",
            "ManualJournal",
            50,
            100m,
            1,
            PayloadHash);

    private static DecideWorkflowCommand Decision() =>
        new(
            WorkflowDecisionKind.Approve,
            1,
            PayloadHash,
            BitConverter.GetBytes(1L),
            null);

    private static EmergencyOverrideWorkflowCommand Override() =>
        new(
            1,
            PayloadHash,
            BitConverter.GetBytes(1L),
            "Emergency");

    private static WorkflowSnapshot Workflow() =>
        new(
            50,
            1,
            "manual-journal",
            "ManualJournal",
            50,
            WorkflowState.Submitted,
            100m,
            10,
            1,
            PayloadHash,
            1,
            true,
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    null,
                    null,
                    null,
                    null,
                    null)
            ],
            BitConverter.GetBytes(1L));

    private sealed class ConfigurableStore : IWorkflowStore, IWorkflowAdministrationStore
    {
        public WorkflowPolicyDefinition? EffectivePolicy { get; set; }
        public WorkflowSnapshot? Current { get; set; }

        public WorkflowAdministrationStoreStatus PolicyWriteStatus { get; set; } =
            WorkflowAdministrationStoreStatus.Success;
        public WorkflowAdministrationStoreStatus DelegationWriteStatus { get; set; } =
            WorkflowAdministrationStoreStatus.Success;

        public int GetCalls { get; private set; }
        public int PolicyCalls { get; private set; }
        public int SubmitCalls { get; private set; }
        public int DecideCalls { get; private set; }
        public int OverrideCalls { get; private set; }
        public int ListPoliciesCalls { get; private set; }
        public int CreatePolicyCalls { get; private set; }
        public int DeactivatePolicyCalls { get; private set; }
        public int ListDelegationsCalls { get; private set; }
        public int CreateDelegationCalls { get; private set; }
        public int DeactivateDelegationCalls { get; private set; }

        public CreateWorkflowDelegationCommand? LastDelegation { get; private set; }

        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            PolicyCalls++;
            return Task.FromResult(EffectivePolicy);
        }

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            GetCalls++;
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
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            SubmitCalls++;
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                Workflow()));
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
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                Workflow() with { State = mutation.ResultingState }));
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
            return Task.FromResult(new WorkflowStoreWriteResult(
                WorkflowStoreWriteStatus.Success,
                Workflow() with { State = mutation.ResultingState }));
        }

        public Task<IReadOnlyList<WorkflowPolicySnapshot>> ListPoliciesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ListPoliciesCalls++;
            return Task.FromResult<IReadOnlyList<WorkflowPolicySnapshot>>([]);
        }

        public Task<WorkflowPolicyStoreResult> CreatePolicyAsync(
            WorkflowActor actor,
            WorkflowPolicyDefinition definition,
            DateTime effectiveFromUtc,
            DateTime? effectiveToUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreatePolicyCalls++;
            return Task.FromResult(new WorkflowPolicyStoreResult(
                PolicyWriteStatus,
                PolicyWriteStatus == WorkflowAdministrationStoreStatus.Success
                    ? new WorkflowPolicySnapshot(
                        1,
                        definition,
                        effectiveFromUtc,
                        effectiveToUtc,
                        true,
                        BitConverter.GetBytes(1L))
                    : null));
        }

        public Task<WorkflowPolicyStoreResult> DeactivatePolicyAsync(
            WorkflowActor actor,
            long policyId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeactivatePolicyCalls++;
            return Task.FromResult(new WorkflowPolicyStoreResult(
                PolicyWriteStatus,
                PolicyWriteStatus == WorkflowAdministrationStoreStatus.Success
                    ? new WorkflowPolicySnapshot(
                        policyId,
                        Policy(),
                        actor.OccurredAtUtc.AddDays(-1),
                        null,
                        false,
                        BitConverter.GetBytes(2L))
                    : null));
        }

        public Task<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>> ListDelegationsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ListDelegationsCalls++;
            return Task.FromResult<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>>([]);
        }

        public Task<WorkflowDelegationStoreResult> CreateDelegationAsync(
            WorkflowActor actor,
            CreateWorkflowDelegationCommand command,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateDelegationCalls++;
            LastDelegation = command;
            return Task.FromResult(new WorkflowDelegationStoreResult(
                DelegationWriteStatus,
                DelegationWriteStatus == WorkflowAdministrationStoreStatus.Success
                    ? DelegationSnapshot(command, 1)
                    : null));
        }

        public Task<WorkflowDelegationStoreResult> DeactivateDelegationAsync(
            WorkflowActor actor,
            long delegationId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeactivateDelegationCalls++;
            return Task.FromResult(new WorkflowDelegationStoreResult(
                DelegationWriteStatus,
                DelegationWriteStatus == WorkflowAdministrationStoreStatus.Success
                    ? new WorkflowDelegationAdministrationSnapshot(
                        delegationId,
                        20,
                        30,
                        PermissionKeys.WorkflowApproveSupervisor,
                        actor.OccurredAtUtc.AddHours(-1),
                        actor.OccurredAtUtc.AddHours(1),
                        false,
                        reason,
                        BitConverter.GetBytes(2L))
                    : null));
        }

        private static WorkflowDelegationAdministrationSnapshot DelegationSnapshot(
            CreateWorkflowDelegationCommand command,
            long id) =>
            new(
                id,
                command.DelegatorUserId,
                command.DelegateUserId,
                command.RequiredPermission,
                command.ValidFromUtc,
                command.ValidToUtc,
                true,
                command.Reason,
                BitConverter.GetBytes(1L));
    }
}
