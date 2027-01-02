using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests;

public sealed class SalesOperationsServiceTests
{
    private static readonly SalesActor Creator = new(10, 20, Guid.Parse("7d1e2f3a-4b5c-4d6e-8f7a-9b0c1d2e0001"), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));
    private static readonly SalesActor Approver = Creator with { UserId = 21 };
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 9];
    private static readonly byte[] ShortRowVersion = [9];

    [Fact]
    public async Task ValidCommandsReachTheStore()
    {
        var store = new RecordingStore();
        var service = new SalesOperationsService(store, new FixedGate(true));

        Assert.Equal(SalesOperationStatus.Success, (await service.SaveCustomerProfileAsync(Creator, Profile(), CancellationToken.None)).Status);
        Assert.Equal(SalesOperationStatus.Success, (await service.CreateQuotationAsync(Creator, Quotation(), CancellationToken.None)).Status);
        Assert.Equal(SalesOperationStatus.Success, (await service.TransitionQuotationAsync(Creator, 1, SalesQuotationAction.Submit, RowVersion, CancellationToken.None)).Status);
        Assert.Equal(SalesOperationStatus.Success, (await service.TransitionQuotationAsync(Approver, 1, SalesQuotationAction.Approve, RowVersion, CancellationToken.None)).Status);
        Assert.Equal(SalesOperationStatus.Success, (await service.CreateOrderAsync(Creator, Order(), CancellationToken.None)).Status);
        Assert.Equal(SalesOperationStatus.Success, (await service.TransitionOrderAsync(Approver, 1, SalesOrderAction.Approve, RowVersion, CancellationToken.None)).Status);
        Assert.Equal(6, store.Calls);
    }

    [Fact]
    public async Task InvalidCommandsAreRejectedBeforeTheStore()
    {
        var store = new RecordingStore();
        var service = new SalesOperationsService(store, new FixedGate(true));

        var profile = await service.SaveCustomerProfileAsync(
            Creator,
            Profile() with
            {
                PartyId = 0,
                Origin = (CustomerOrigin)9,
                DefaultCurrencyCode = "J",
                NetPaymentTermsDays = 366,
                CreditLimit = -1m,
                ExpectedRowVersion = ShortRowVersion
            },
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, profile.Status);
        Assert.Equal(6, profile.Issues.Count);
        Assert.Contains(profile.Issues, issue => issue.Code == SalesIssueCodes.ConcurrencyConflict);

        var quotation = await service.CreateQuotationAsync(
            Creator,
            new CreateSalesQuotationCommand(
                new string('Q', 31),
                0,
                new DateOnly(2026, 12, 10),
                new DateOnly(2026, 12, 5),
                new string('D', 1001),
                [
                    new SalesQuotationLineCommand(1, " ", 0, 0, 0m, -1m),
                    new SalesQuotationLineCommand(1, "License", 5, null, 1.00001m, 1.0000001m)
                ]),
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, quotation.Status);
        Assert.Contains(quotation.Issues, issue => issue.Message.Contains("Quotation number", StringComparison.Ordinal));
        Assert.Contains(quotation.Issues, issue => issue.Message.Contains("Valid until date", StringComparison.Ordinal));
        Assert.Contains(quotation.Issues, issue => issue.Message.Contains("unique", StringComparison.Ordinal));
        Assert.Contains(quotation.Issues, issue => issue.Message.Contains("Unit price", StringComparison.Ordinal) && issue.LineNo == 1);

        var order = await service.CreateOrderAsync(
            Creator,
            Order() with
            {
                OrderNo = " ",
                CustomerPartyId = 0,
                SalesQuotationId = 0,
                RequestedDeliveryDate = new DateOnly(2026, 11, 30),
                Lines = [new SalesOrderLineCommand(1, "License", 5, 0, 0m, -1m)]
            },
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, order.Status);
        Assert.Equal(7, order.Issues.Count);

        var badQuotationTransition = await service.TransitionQuotationAsync(Creator, 0, (SalesQuotationAction)42, ShortRowVersion, CancellationToken.None);
        Assert.Equal(3, badQuotationTransition.Issues.Count);

        var badOrderTransition = await service.TransitionOrderAsync(Creator, 0, (SalesOrderAction)42, ShortRowVersion, CancellationToken.None);
        Assert.Equal(3, badOrderTransition.Issues.Count);

        var directConvert = await service.TransitionQuotationAsync(Creator, 1, SalesQuotationAction.ConvertToOrder, RowVersion, CancellationToken.None);
        Assert.Equal(SalesOperationStatus.LifecycleConflict, directConvert.Status);

        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task CreatorCannotApproveOrRejectTheirOwnQuotationOrOrder()
    {
        var store = new RecordingStore();
        var service = new SalesOperationsService(store, new FixedGate(true));

        var selfApproveQuotation = await service.TransitionQuotationAsync(Creator, 1, SalesQuotationAction.Approve, RowVersion, CancellationToken.None);
        Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfApproveQuotation.Issues).Code);

        var selfRejectQuotation = await service.TransitionQuotationAsync(Creator, 1, SalesQuotationAction.Reject, RowVersion, CancellationToken.None);
        Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfRejectQuotation.Issues).Code);

        var selfApproveOrder = await service.TransitionOrderAsync(Creator, 1, SalesOrderAction.Approve, RowVersion, CancellationToken.None);
        Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfApproveOrder.Issues).Code);

        var selfRejectOrder = await service.TransitionOrderAsync(Creator, 1, SalesOrderAction.Reject, RowVersion, CancellationToken.None);
        Assert.Equal(SalesIssueCodes.SegregationOfDuties, Assert.Single(selfRejectOrder.Issues).Code);

        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task OrderApprovalRequiresWorkflowWhenPolicyApplies()
    {
        var store = new RecordingStore();
        var result = await new SalesOperationsService(store, new FixedGate(false))
            .TransitionOrderAsync(Approver, 1, SalesOrderAction.Approve, RowVersion, CancellationToken.None);

        Assert.Equal(SalesOperationStatus.LifecycleConflict, result.Status);
        Assert.Equal(SalesIssueCodes.ApprovalRequired, Assert.Single(result.Issues).Code);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task ApprovalOfMissingQuotationOrOrderIsNotFound()
    {
        var service = new SalesOperationsService(new RecordingStore(), new FixedGate(true));

        var missingQuotation = await service.TransitionQuotationAsync(Approver, 404, SalesQuotationAction.Approve, RowVersion, CancellationToken.None);
        Assert.Equal(SalesOperationStatus.NotFound, missingQuotation.Status);

        var missingOrder = await service.TransitionOrderAsync(Approver, 404, SalesOrderAction.Approve, RowVersion, CancellationToken.None);
        Assert.Equal(SalesOperationStatus.NotFound, missingOrder.Status);
    }

    [Fact]
    public async Task WorkflowGateAllowsApprovalWithoutPolicyAndBindsOrderPayload()
    {
        var gate = new WorkflowSalesOrderApprovalGate(new WorkflowApprovalGate(new NoWorkflowPolicyStore()));
        Assert.True((await gate.CheckApprovalAsync(10, OrderSnapshot(), Creator.OccurredAtUtc, CancellationToken.None)).IsAllowed);

        var baseline = WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot());
        Assert.Equal(baseline, WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot()));
        Assert.NotEqual(baseline.PayloadHash, WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot() with { OrderNo = "SO-2" }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot() with { CustomerPartyId = 8 }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot() with { CurrencyCode = "USD" }).PayloadHash);
        Assert.NotEqual(baseline.PayloadHash, WorkflowSalesOrderApprovalGate.Binding(OrderSnapshot() with { GrossTotal = 1m }).PayloadHash);
        Assert.NotEqual(
            baseline.PayloadHash,
            WorkflowSalesOrderApprovalGate.Binding(
                OrderSnapshot() with
                {
                    Lines = [new SalesOrderLineSnapshot(1, 1, "License", 5, null, 1m, 10m, 10m, 0m)]
                }).PayloadHash);
    }

    [Theory]
    [InlineData(WorkflowState.Approved, true)]
    [InlineData(WorkflowState.Submitted, false)]
    [InlineData(WorkflowState.Rejected, false)]
    [InlineData(WorkflowState.Returned, false)]
    public async Task WorkflowSalesOrderGateEnforcesConfiguredPolicyState(WorkflowState state, bool expectedAllowed)
    {
        var order = OrderSnapshot();
        var binding = WorkflowSalesOrderApprovalGate.Binding(order);
        var store = new ConfiguredWorkflowStore(
            WorkflowSalesOrderApprovalGate.ApprovalPolicyKey,
            WorkflowSalesOrderApprovalGate.SubjectType,
            order.Id,
            binding,
            state);
        var gate = new WorkflowSalesOrderApprovalGate(new WorkflowApprovalGate(store));

        var result = await gate.CheckApprovalAsync(10, order, Creator.OccurredAtUtc, CancellationToken.None);

        Assert.Equal(expectedAllowed, result.IsAllowed);
        if (expectedAllowed)
        {
            Assert.Null(result.Message);
        }
        else
        {
            Assert.False(string.IsNullOrWhiteSpace(result.Message));
        }
    }

    [Fact]
    public async Task WorkflowSalesOrderGateBlocksWhenWorkflowIsMissingOrPayloadHashIsStale()
    {
        var order = OrderSnapshot();
        var missingStore = new ConfiguredWorkflowStore(
            WorkflowSalesOrderApprovalGate.ApprovalPolicyKey,
            WorkflowSalesOrderApprovalGate.SubjectType,
            order.Id,
            null,
            null);
        var missingGate = new WorkflowSalesOrderApprovalGate(new WorkflowApprovalGate(missingStore));
        var missingResult = await missingGate.CheckApprovalAsync(10, order, Creator.OccurredAtUtc, CancellationToken.None);
        Assert.False(missingResult.IsAllowed);
        Assert.Contains("No approval workflow", missingResult.Message, StringComparison.Ordinal);

        var staleBinding = WorkflowSalesOrderApprovalGate.Binding(order with { GrossTotal = 999m });
        var staleStore = new ConfiguredWorkflowStore(
            WorkflowSalesOrderApprovalGate.ApprovalPolicyKey,
            WorkflowSalesOrderApprovalGate.SubjectType,
            order.Id,
            staleBinding,
            WorkflowState.Approved);
        var staleGate = new WorkflowSalesOrderApprovalGate(new WorkflowApprovalGate(staleStore));
        var staleResult = await staleGate.CheckApprovalAsync(10, order, Creator.OccurredAtUtc, CancellationToken.None);
        Assert.False(staleResult.IsAllowed);
        Assert.Contains("older payload", staleResult.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task AdditionalValidationAndReadBranchesAreEnforced()
    {
        var store = new RecordingStore();
        var service = new SalesOperationsService(store, new FixedGate(false, null));

        var badProfile = await service.SaveCustomerProfileAsync(
            Creator,
            Profile() with
            {
                CreditPolicy = (CustomerCreditPolicy)99,
                DefaultCurrencyCode = null!,
                NetPaymentTermsDays = -1
            },
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, badProfile.Status);
        Assert.Equal(3, badProfile.Issues.Count);

        var badQuotation = await service.CreateQuotationAsync(
            Creator,
            new CreateSalesQuotationCommand(
                " ",
                7,
                default,
                default,
                null,
                []),
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, badQuotation.Status);
        Assert.Equal(4, badQuotation.Issues.Count);

        var badQuotationLine = await service.CreateQuotationAsync(
            Creator,
            Quotation() with
            {
                Lines = [new SalesQuotationLineCommand(0, new string('X', 501), 5, null, 1m, 1m)]
            },
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, badQuotationLine.Status);
        Assert.Equal(2, badQuotationLine.Issues.Count);

        var badOrder = await service.CreateOrderAsync(
            Creator,
            new CreateSalesOrderCommand(
                new string('O', 31),
                7,
                null,
                default,
                null,
                new string('D', 1001),
                []),
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, badOrder.Status);
        Assert.Equal(4, badOrder.Issues.Count);

        var badOrderLines = await service.CreateOrderAsync(
            Creator,
            Order() with
            {
                Lines =
                [
                    new SalesOrderLineCommand(0, " ", 0, null, 1.00001m, 1.0000001m),
                    new SalesOrderLineCommand(2, new string('L', 501), 5, null, 1m, 1m),
                    new SalesOrderLineCommand(2, "Duplicate", 5, null, 1m, 1m)
                ]
            },
            CancellationToken.None);
        Assert.Equal(SalesOperationStatus.ValidationFailed, badOrderLines.Status);
        Assert.Contains(badOrderLines.Issues, issue => issue.Message.Contains("Line description", StringComparison.Ordinal) && issue.LineNo == 2);
        Assert.Contains(badOrderLines.Issues, issue => issue.Message.Contains("unique", StringComparison.Ordinal) && issue.LineNo == 2);
        Assert.Contains(badOrderLines.Issues, issue => issue.Message.Contains("revenue account", StringComparison.Ordinal) && issue.LineNo == 0);

        var blockedWithDefaultMessage = await service.TransitionOrderAsync(Approver, 1, SalesOrderAction.Approve, RowVersion, CancellationToken.None);
        Assert.Equal(SalesOperationStatus.LifecycleConflict, blockedWithDefaultMessage.Status);
        Assert.Contains("approved workflow", Assert.Single(blockedWithDefaultMessage.Issues).Message, StringComparison.Ordinal);

        var rejectedByApprover = await service.TransitionOrderAsync(Approver, 1, SalesOrderAction.Reject, RowVersion, CancellationToken.None);
        Assert.Equal(SalesOperationStatus.Success, rejectedByApprover.Status);

        Assert.Null(await service.GetCustomerProfileAsync(10, 7, CancellationToken.None));
        Assert.NotNull(await service.GetQuotationAsync(10, 1, CancellationToken.None));
        Assert.NotNull(await service.GetOrderAsync(10, 1, CancellationToken.None));
    }

    private static SaveCustomerSalesProfileCommand Profile() =>
        new(7, CustomerOrigin.Local, "JOD", 30, 5000m, CustomerCreditPolicy.EnforceBlock, true, null);

    private static CreateSalesQuotationCommand Quotation() =>
        new("SQ-1", 7, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), "Annual license quote", [new SalesQuotationLineCommand(1, "License", 5, null, 10m, 12.5m)]);

    private static CreateSalesOrderCommand Order() =>
        new("SO-1", 7, null, new DateOnly(2026, 12, 1), null, "Annual license order", [new SalesOrderLineCommand(1, "License", 5, null, 10m, 12.5m)]);

    private static SalesQuotationSnapshot QuotationSnapshot() =>
        new(
            1,
            "SQ-1",
            7,
            new DateOnly(2026, 12, 1),
            new DateOnly(2026, 12, 31),
            "JOD",
            SalesQuotationStatus.Submitted,
            "Annual license quote",
            20,
            null,
            125m,
            [],
            RowVersion);

    private static SalesOrderSnapshot OrderSnapshot() =>
        new(
            1,
            "SO-1",
            7,
            null,
            new DateOnly(2026, 12, 1),
            null,
            "JOD",
            SalesOrderStatus.Submitted,
            "Annual license order",
            30,
            5000m,
            CustomerCreditPolicy.EnforceBlock,
            20,
            125m,
            [],
            RowVersion);

    private sealed class FixedGate(bool allowed, string? message = "Workflow approval pending.") : ISalesOrderApprovalGate
    {
        public Task<SalesOrderApprovalResult> CheckApprovalAsync(long companyId, SalesOrderSnapshot order, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new SalesOrderApprovalResult(allowed, allowed ? null : message));
    }

    private sealed class ConfiguredWorkflowStore(
        string policyKey,
        string subjectType,
        long subjectId,
        WorkflowPayloadBinding? binding,
        WorkflowState? state) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string requestedPolicyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(
                requestedPolicyKey == policyKey
                    ? new WorkflowPolicyDefinition(
                        policyKey,
                        subjectType,
                        true,
                        [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, "Sales.Orders.Approve")])])
                    : null);

        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string requestedPolicyKey, string requestedSubjectType, long requestedSubjectId, CancellationToken cancellationToken) =>
            Task.FromResult(
                binding is not null && state is not null && requestedPolicyKey == policyKey && requestedSubjectType == subjectType && requestedSubjectId == subjectId
                    ? new WorkflowSnapshot(
                        50,
                        companyId,
                        policyKey,
                        subjectType,
                        subjectId,
                        state.Value,
                        125m,
                        20,
                        binding.PayloadVersion,
                        binding.PayloadHash,
                        1,
                        true,
                        [new WorkflowStepSnapshot(1, "Sales.Orders.Approve", null, null, null, null, null)],
                        RowVersion)
                    : null);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(long companyId, Guid correlationId, DateTime occurredAtUtc, WorkflowSubmissionMutation mutation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class RecordingStore : ISalesOperationsStore
    {
        public int Calls { get; private set; }

        public Task<SalesResult<CustomerSalesProfileSnapshot>> SaveCustomerProfileAsync(SalesActor actor, SaveCustomerSalesProfileCommand command, CancellationToken cancellationToken) =>
            Done<CustomerSalesProfileSnapshot>(null);

        public Task<CustomerSalesProfileSnapshot?> GetCustomerProfileAsync(long companyId, long partyId, CancellationToken cancellationToken) =>
            Task.FromResult<CustomerSalesProfileSnapshot?>(null);

        public Task<SalesResult<SalesQuotationSnapshot>> CreateQuotationAsync(SalesActor actor, CreateSalesQuotationCommand command, CancellationToken cancellationToken) =>
            Done<SalesQuotationSnapshot>(null);

        public Task<SalesQuotationSnapshot?> GetQuotationAsync(long companyId, long quotationId, CancellationToken cancellationToken) =>
            Task.FromResult(quotationId == 404 ? null : QuotationSnapshot());

        public Task<IReadOnlyList<SalesQuotationSnapshot>> ListQuotationsAsync(long companyId, long? customerPartyId, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SalesQuotationSnapshot>>([]);

        public Task<SalesResult<SalesQuotationSnapshot>> TransitionQuotationAsync(SalesActor actor, long quotationId, SalesQuotationAction action, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            Done<SalesQuotationSnapshot>(null);

        public Task<SalesResult<SalesOrderSnapshot>> CreateOrderAsync(SalesActor actor, CreateSalesOrderCommand command, CancellationToken cancellationToken) =>
            Done<SalesOrderSnapshot>(null);

        public Task<SalesOrderSnapshot?> GetOrderAsync(long companyId, long orderId, CancellationToken cancellationToken) =>
            Task.FromResult(orderId == 404 ? null : OrderSnapshot());

        public Task<IReadOnlyList<SalesOrderSnapshot>> ListOrdersAsync(long companyId, long? customerPartyId, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<SalesOrderSnapshot>>([]);

        public Task<SalesResult<SalesOrderSnapshot>> TransitionOrderAsync(SalesActor actor, long orderId, SalesOrderAction action, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            Done<SalesOrderSnapshot>(null);

        private Task<SalesResult<T>> Done<T>(T? value)
        {
            Calls++;
            return Task.FromResult(new SalesResult<T>(SalesOperationStatus.Success, value, []));
        }
    }
}
