using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Application.Tests;

public sealed class PurchasingOperationsServiceTests
{
    private static readonly PurchasingActor Creator = new(10, 20, Guid.Parse("3c1d2e3f-4a5b-4c6d-8e7f-9a0b1c2d0001"), new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc));
    private static readonly PurchasingActor Approver = Creator with { UserId = 21 };
    private static readonly byte[] RowVersion = [0, 0, 0, 0, 0, 0, 0, 9];
    private static readonly byte[] ShortRowVersion = [9];

    [Fact]
    public async Task ValidCommandsReachTheStore()
    {
        var store = new RecordingStore();
        var service = new PurchasingOperationsService(store, new FixedGate(true));

        Assert.Equal(PurchasingOperationStatus.Success, (await service.SaveProfileAsync(Creator, Profile(), CancellationToken.None)).Status);
        Assert.Equal(PurchasingOperationStatus.Success, (await service.CreateRequisitionAsync(Creator, Requisition(), CancellationToken.None)).Status);
        Assert.Equal(PurchasingOperationStatus.Success, (await service.CreateOrderAsync(Creator, Order(), CancellationToken.None)).Status);
        Assert.Equal(PurchasingOperationStatus.Success, (await service.RecordReceiptAsync(Creator, Receipt(), CancellationToken.None)).Status);
        Assert.Equal(PurchasingOperationStatus.Success, (await service.ChangeRequisitionAsync(Creator, 1, PurchaseRequisitionAction.Submit, RowVersion, CancellationToken.None)).Status);
        Assert.Equal(PurchasingOperationStatus.Success, (await service.ChangeOrderAsync(Approver, 1, PurchaseOrderAction.Approve, RowVersion, CancellationToken.None)).Status);
        Assert.Equal(6, store.Calls);
    }

    [Fact]
    public async Task InvalidCommandsAreRejectedBeforeTheStore()
    {
        var store = new RecordingStore();
        var service = new PurchasingOperationsService(store, new FixedGate(true));

        var profile = await service.SaveProfileAsync(Creator, Profile() with { PartyId = 0, Origin = (SupplierOrigin)9, ExpectedRowVersion = ShortRowVersion }, CancellationToken.None);
        Assert.Equal(3, profile.Issues.Count);

        var requisition = await service.CreateRequisitionAsync(
            Creator,
            new CreatePurchaseRequisitionCommand(
                new string('R', 31),
                default,
                " ",
                [
                    new PurchaseRequisitionLineCommand(1, " ", 0, 0m, -1m),
                    new PurchaseRequisitionLineCommand(1, "Toner", 5, 1.00001m, 1.0000001m)
                ]),
            CancellationToken.None);
        Assert.Equal(PurchasingOperationStatus.ValidationFailed, requisition.Status);
        Assert.Contains(requisition.Issues, issue => issue.Message.Contains("Requisition number", StringComparison.Ordinal));
        Assert.Contains(requisition.Issues, issue => issue.Message.Contains("unique", StringComparison.Ordinal));
        Assert.Contains(requisition.Issues, issue => issue.Message.Contains("Estimated unit price", StringComparison.Ordinal) && issue.LineNo == 1);

        var order = await service.CreateOrderAsync(
            Creator,
            Order() with { OrderNo = " ", PurchaseRequisitionId = 0, Lines = [new PurchaseOrderLineCommand(1, "Toner", 5, 0, 0m, -1m)] },
            CancellationToken.None);
        Assert.Equal(5, order.Issues.Count);

        var receipt = await service.RecordReceiptAsync(
            Creator,
            Receipt() with { Lines = [new GoodsReceiptLineCommand(3, 1m), new GoodsReceiptLineCommand(3, 0m)], ExpectedOrderRowVersion = ShortRowVersion },
            CancellationToken.None);
        Assert.Contains(receipt.Issues, issue => issue.Message.Contains("only once", StringComparison.Ordinal));
        Assert.Contains(receipt.Issues, issue => issue.Code == PurchasingIssueCodes.ConcurrencyConflict);

        var change = await service.ChangeOrderAsync(Creator, 0, (PurchaseOrderAction)42, ShortRowVersion, CancellationToken.None);
        Assert.Equal(3, change.Issues.Count);

        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task CreatorCannotApproveTheirOwnOrder()
    {
        var store = new RecordingStore();
        var result = await new PurchasingOperationsService(store, new FixedGate(true))
            .ChangeOrderAsync(Creator, 1, PurchaseOrderAction.Approve, RowVersion, CancellationToken.None);

        Assert.Equal(PurchasingIssueCodes.SegregationOfDuties, Assert.Single(result.Issues).Code);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task ApprovalRequiresTheWorkflowWhenAPolicyApplies()
    {
        var store = new RecordingStore();
        var result = await new PurchasingOperationsService(store, new FixedGate(false))
            .ChangeOrderAsync(Approver, 1, PurchaseOrderAction.Approve, RowVersion, CancellationToken.None);

        Assert.Equal(PurchasingIssueCodes.ApprovalRequired, Assert.Single(result.Issues).Code);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public async Task ApprovalOfAMissingOrderIsNotFound()
    {
        var result = await new PurchasingOperationsService(new RecordingStore(), new FixedGate(true))
            .ChangeOrderAsync(Approver, 404, PurchaseOrderAction.Approve, RowVersion, CancellationToken.None);

        Assert.Equal(PurchasingOperationStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task WorkflowGateAllowsApprovalWithoutPolicyAndBindsThePayload()
    {
        var gate = new WorkflowPurchaseOrderApprovalGate(new WorkflowApprovalGate(new NoWorkflowPolicyStore()));
        Assert.True((await gate.CheckApprovalAsync(10, OrderSnapshot(), Creator.OccurredAtUtc, CancellationToken.None)).IsAllowed);

        var baseline = WorkflowPurchaseOrderApprovalGate.Binding(OrderSnapshot());
        Assert.Equal(baseline, WorkflowPurchaseOrderApprovalGate.Binding(OrderSnapshot()));
        Assert.NotEqual(baseline.PayloadHash, WorkflowPurchaseOrderApprovalGate.Binding(OrderSnapshot() with { TotalAmount = 1m }).PayloadHash);
    }

    private static SaveSupplierPurchasingProfileCommand Profile() =>
        new(7, SupplierOrigin.Local, "JOD", 30, null, PurchaseMatchingMode.ThreeWay, 5m, 10m, 2m, true, null);

    private static CreatePurchaseRequisitionCommand Requisition() =>
        new("PR-1", new DateOnly(2026, 12, 1), "Office toner", [new PurchaseRequisitionLineCommand(1, "Toner", 5, 10m, 12.5m)]);

    private static CreatePurchaseOrderCommand Order() =>
        new("PO-1", 7, null, new DateOnly(2026, 12, 1), null, [new PurchaseOrderLineCommand(1, "Toner", 5, null, 10m, 12.5m)]);

    private static RecordGoodsReceiptCommand Receipt() =>
        new("GRN-1", 1, new DateOnly(2026, 12, 2), null, [new GoodsReceiptLineCommand(3, 6m)], RowVersion);

    private static PurchaseOrderSnapshot OrderSnapshot() =>
        new(
            1,
            "PO-1",
            7,
            null,
            new DateOnly(2026, 12, 1),
            null,
            "JOD",
            PurchaseOrderStatus.PendingApproval,
            PurchaseMatchingMode.ThreeWay,
            new PurchaseMatchTolerance(5m, 10m, 2m),
            20,
            125m,
            [],
            RowVersion);

    private sealed class FixedGate(bool allowed) : IPurchaseOrderApprovalGate
    {
        public Task<PurchaseOrderApprovalResult> CheckApprovalAsync(long companyId, PurchaseOrderSnapshot order, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new PurchaseOrderApprovalResult(allowed, allowed ? null : "Workflow approval pending."));
    }

    private sealed class RecordingStore : IPurchasingOperationsStore
    {
        public int Calls { get; private set; }

        public Task<PurchasingResult<SupplierPurchasingProfileSnapshot>> SaveProfileAsync(PurchasingActor actor, SaveSupplierPurchasingProfileCommand command, CancellationToken cancellationToken) =>
            Done<SupplierPurchasingProfileSnapshot>(null);

        public Task<SupplierPurchasingProfileSnapshot?> GetProfileAsync(long companyId, long partyId, CancellationToken cancellationToken) =>
            Task.FromResult<SupplierPurchasingProfileSnapshot?>(null);

        public Task<PurchasingResult<PurchaseRequisitionSnapshot>> CreateRequisitionAsync(PurchasingActor actor, CreatePurchaseRequisitionCommand command, CancellationToken cancellationToken) =>
            Done<PurchaseRequisitionSnapshot>(null);

        public Task<PurchaseRequisitionSnapshot?> GetRequisitionAsync(long companyId, long requisitionId, CancellationToken cancellationToken) =>
            Task.FromResult<PurchaseRequisitionSnapshot?>(null);

        public Task<IReadOnlyList<PurchaseRequisitionSnapshot>> ListRequisitionsAsync(long companyId, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PurchaseRequisitionSnapshot>>([]);

        public Task<PurchasingResult<PurchaseRequisitionSnapshot>> ChangeRequisitionAsync(PurchasingActor actor, long requisitionId, PurchaseRequisitionAction action, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            Done<PurchaseRequisitionSnapshot>(null);

        public Task<PurchasingResult<PurchaseOrderSnapshot>> CreateOrderAsync(PurchasingActor actor, CreatePurchaseOrderCommand command, CancellationToken cancellationToken) =>
            Done<PurchaseOrderSnapshot>(null);

        public Task<PurchaseOrderSnapshot?> GetOrderAsync(long companyId, long orderId, CancellationToken cancellationToken) =>
            Task.FromResult(orderId == 404 ? null : OrderSnapshot());

        public Task<IReadOnlyList<PurchaseOrderSnapshot>> ListOrdersAsync(long companyId, long? supplierPartyId, int take, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PurchaseOrderSnapshot>>([]);

        public Task<PurchasingResult<PurchaseOrderSnapshot>> ChangeOrderAsync(PurchasingActor actor, long orderId, PurchaseOrderAction action, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            Done<PurchaseOrderSnapshot>(null);

        public Task<PurchasingResult<GoodsReceiptSnapshot>> RecordReceiptAsync(PurchasingActor actor, RecordGoodsReceiptCommand command, CancellationToken cancellationToken) =>
            Done<GoodsReceiptSnapshot>(null);

        private Task<PurchasingResult<T>> Done<T>(T? value)
        {
            Calls++;
            return Task.FromResult(new PurchasingResult<T>(PurchasingOperationStatus.Success, value, []));
        }
    }
}
