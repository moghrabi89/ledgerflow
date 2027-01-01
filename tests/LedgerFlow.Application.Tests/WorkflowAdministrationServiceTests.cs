using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class WorkflowAdministrationServiceTests
{
    [Fact]
    public async Task UnknownApprovalPermissionIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreatePolicyAsync(
            Actor(PermissionKeys.WorkflowManagePolicies),
            new CreateWorkflowPolicyCommand(
                new WorkflowPolicyDefinition(
                    "manual-journal",
                    "ManualJournal",
                    true,
                    [
                        new WorkflowThresholdRoute(
                            0m,
                            null,
                            [new WorkflowApprovalStepDefinition(1, "Reports.View")])
                    ]),
                new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc),
                null),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.ValidationFailed,
            result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("Unknown workflow approval permission", StringComparison.Ordinal));
        Assert.Equal(0, store.CreatePolicyCalls);
    }

    [Fact]
    public async Task ExpiredDelegationIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreateDelegationAsync(
            Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveSupervisor),
            new CreateWorkflowDelegationCommand(
                10,
                30,
                PermissionKeys.WorkflowApproveSupervisor,
                new DateTime(2026, 12, 7, 0, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 8, 11, 0, 0, DateTimeKind.Utc),
                "Coverage"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.ValidationFailed,
            result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("already be expired", StringComparison.Ordinal));
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task SelfDelegationIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreateDelegationAsync(
            Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveSupervisor),
            new CreateWorkflowDelegationCommand(
                10,
                10,
                PermissionKeys.WorkflowApproveSupervisor,
                new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc),
                "Self coverage"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.ValidationFailed,
            result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("self-delegation", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task ThirdPartyDelegationIsRejectedAsForbidden()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreateDelegationAsync(
            Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveManager),
            new CreateWorkflowDelegationCommand(
                20,
                30,
                PermissionKeys.WorkflowApproveManager,
                new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc),
                "Delegating manager authority"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.Forbidden,
            result.Status);
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task DelegatingToSelfFromAnotherUserIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreateDelegationAsync(
            Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveManager),
            new CreateWorkflowDelegationCommand(
                20,
                10,
                PermissionKeys.WorkflowApproveManager,
                new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc),
                "Hijack manager authority to self"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.ValidationFailed,
            result.Status);
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task DelegatingPermissionNotHeldByActorIsRejectedAsForbidden()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreateDelegationAsync(
            Actor(PermissionKeys.WorkflowDelegate, PermissionKeys.WorkflowApproveSupervisor),
            new CreateWorkflowDelegationCommand(
                10,
                30,
                PermissionKeys.WorkflowApproveManager,
                new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc),
                new DateTime(2026, 12, 9, 12, 0, 0, DateTimeKind.Utc),
                "Escalation attempt"),
            TestContext.Current.CancellationToken);

        Assert.Equal(
            WorkflowAdministrationOperationStatus.Forbidden,
            result.Status);
        Assert.Equal(0, store.CreateDelegationCalls);
    }

    [Fact]
    public async Task ValidPolicyNormalizesRouteAndPermissionOrdering()
    {
        var store = new RecordingStore();
        var service = new WorkflowAdministrationService(store);

        var result = await service.CreatePolicyAsync(
            Actor(PermissionKeys.WorkflowManagePolicies),
            new CreateWorkflowPolicyCommand(
                new WorkflowPolicyDefinition(
                    " journal-policy ",
                    " ManualJournal ",
                    true,
                    [
                        new WorkflowThresholdRoute(
                            1000m,
                            null,
                            [
                                new WorkflowApprovalStepDefinition(
                                    2,
                                    PermissionKeys.WorkflowApproveManager),
                                new WorkflowApprovalStepDefinition(
                                    1,
                                    PermissionKeys.WorkflowApproveSupervisor)
                            ])
                    ]),
                new DateTime(2026, 12, 8, 0, 0, 0, DateTimeKind.Utc),
                null),
            TestContext.Current.CancellationToken);

        Assert.Equal(WorkflowAdministrationOperationStatus.Success, result.Status);
        Assert.Equal(1, store.CreatePolicyCalls);
        Assert.Equal("journal-policy", store.LastDefinition?.PolicyKey);
        Assert.Equal("ManualJournal", store.LastDefinition?.SubjectType);
        Assert.Equal(
            PermissionKeys.WorkflowApproveSupervisor,
            store.LastDefinition?.Routes.Single().Steps[0].RequiredPermission);
    }

    private static WorkflowActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("80d57c2a-027f-4927-95f5-cd7e5e78ee3c"),
            new DateTime(2026, 12, 8, 12, 0, 0, DateTimeKind.Utc));

    private sealed class RecordingStore : IWorkflowAdministrationStore
    {
        public int CreatePolicyCalls { get; private set; }
        public int CreateDelegationCalls { get; private set; }
        public WorkflowPolicyDefinition? LastDefinition { get; private set; }

        public Task<IReadOnlyList<WorkflowPolicySnapshot>> ListPoliciesAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowPolicySnapshot>>([]);

        public Task<WorkflowPolicyStoreResult> CreatePolicyAsync(
            WorkflowActor actor,
            WorkflowPolicyDefinition definition,
            DateTime effectiveFromUtc,
            DateTime? effectiveToUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreatePolicyCalls++;
            LastDefinition = definition;
            return Task.FromResult(new WorkflowPolicyStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                new WorkflowPolicySnapshot(
                    1,
                    definition,
                    effectiveFromUtc,
                    effectiveToUtc,
                    true,
                    BitConverter.GetBytes(1L))));
        }

        public Task<WorkflowPolicyStoreResult> DeactivatePolicyAsync(
            WorkflowActor actor,
            long policyId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>> ListDelegationsAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowDelegationAdministrationSnapshot>>([]);

        public Task<WorkflowDelegationStoreResult> CreateDelegationAsync(
            WorkflowActor actor,
            CreateWorkflowDelegationCommand command,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CreateDelegationCalls++;
            return Task.FromResult(new WorkflowDelegationStoreResult(
                WorkflowAdministrationStoreStatus.Success,
                new WorkflowDelegationAdministrationSnapshot(
                    1,
                    command.DelegatorUserId,
                    command.DelegateUserId,
                    command.RequiredPermission,
                    command.ValidFromUtc,
                    command.ValidToUtc,
                    true,
                    command.Reason,
                    BitConverter.GetBytes(1L))));
        }

        public Task<WorkflowDelegationStoreResult> DeactivateDelegationAsync(
            WorkflowActor actor,
            long delegationId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
