using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Infrastructure.Purchasing;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.EntityFrameworkCore;
using Seeds = LedgerFlow.Infrastructure.IntegrationTests.SupplierDocumentStoreTests;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PurchasingOperationsStoreTests
{
    private static readonly DateOnly OrderDate = new(2026, 12, 2);
    private static readonly byte[] StaleRowVersion = [0, 0, 0, 0, 0, 0, 0, 1];

    [Fact]
    public async Task RequisitionToOrderToReceiptFollowsTheGovernedLifecycle()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var masterConnectionString = Seeds.RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPurchasingOperations_{Guid.NewGuid():N}";
        var connectionString = Seeds.WithDatabase(masterConnectionString, databaseName);

        try
        {
            var seed = await Seeds.SeedAsync(connectionString, cancellationToken);
            var approverId = await AddUserAsync(connectionString, seed.CompanyId, cancellationToken);
            var store = new EfPurchasingOperationsStore(connectionString);
            var service = new PurchasingOperationsService(
                store,
                new WorkflowPurchaseOrderApprovalGate(new WorkflowApprovalGate(new EfWorkflowStore(connectionString))));
            var creator = Seeds.Actor(seed);
            var approver = creator with { UserId = approverId };

            var profile = (await store.GetProfileAsync(seed.CompanyId, seed.SupplierPartyId, cancellationToken))!;
            var profileCommand = new SaveSupplierPurchasingProfileCommand(
                seed.SupplierPartyId, SupplierOrigin.Local, "jod", 45, 5000m, PurchaseMatchingMode.ThreeWay, 5m, 10m, 2m, true, profile.RowVersion);
            var savedProfile = await service.SaveProfileAsync(creator, profileCommand, cancellationToken);
            Assert.Equal(PurchasingOperationStatus.Success, savedProfile.Status);
            var saved = savedProfile.Value!;
            Assert.Equal(45, saved.PaymentTermsNetDays);
            Assert.Equal("JOD", saved.DefaultCurrencyCode);
            Assert.Equal(PurchasingOperationStatus.ConcurrencyConflict, (await service.SaveProfileAsync(creator, profileCommand, cancellationToken)).Status);

            var requisitionCommand = new CreatePurchaseRequisitionCommand(
                "PR-0001",
                OrderDate,
                "Printer toner for finance",
                [new PurchaseRequisitionLineCommand(1, "Printer toner", seed.ExpenseAccountId, 10m, 12.5m)]);
            var requisition = (await service.CreateRequisitionAsync(creator, requisitionCommand, cancellationToken)).Value!;
            Assert.Equal(PurchaseRequisitionStatus.Draft, requisition.Status);
            Assert.Equal(PurchasingOperationStatus.Duplicate, (await service.CreateRequisitionAsync(creator, requisitionCommand, cancellationToken)).Status);

            requisition = (await service.ChangeRequisitionAsync(creator, requisition.Id, PurchaseRequisitionAction.Submit, requisition.RowVersion, cancellationToken)).Value!;
            var selfApproval = await service.ChangeRequisitionAsync(creator, requisition.Id, PurchaseRequisitionAction.Approve, requisition.RowVersion, cancellationToken);
            Assert.Equal(PurchasingIssueCodes.SegregationOfDuties, Assert.Single(selfApproval.Issues).Code);
            requisition = (await service.ChangeRequisitionAsync(approver, requisition.Id, PurchaseRequisitionAction.Approve, requisition.RowVersion, cancellationToken)).Value!;
            Assert.Equal(PurchaseRequisitionStatus.Approved, requisition.Status);

            var orderCommand = new CreatePurchaseOrderCommand(
                "PO-0101",
                seed.SupplierPartyId,
                requisition.Id,
                OrderDate,
                new DateOnly(2026, 12, 15),
                [new PurchaseOrderLineCommand(1, "Printer toner", seed.ExpenseAccountId, seed.InputTaxCodeId, 10m, 12.5m)]);
            var created = await service.CreateOrderAsync(creator, orderCommand, cancellationToken);
            Assert.Equal(PurchasingOperationStatus.Success, created.Status);
            var order = created.Value!;
            Assert.Equal(PurchaseOrderStatus.Draft, order.Status);
            Assert.Equal(PurchaseMatchingMode.ThreeWay, order.MatchingMode);
            Assert.Equal(125.000m, order.TotalAmount);
            Assert.Equal(PurchaseRequisitionStatus.ConvertedToOrder, (await store.GetRequisitionAsync(seed.CompanyId, requisition.Id, cancellationToken))!.Status);

            var secondConversion = await service.CreateOrderAsync(creator, orderCommand with { OrderNo = "PO-0102" }, cancellationToken);
            Assert.Equal(PurchasingOperationStatus.LifecycleConflict, secondConversion.Status);
            Assert.Equal(PurchasingOperationStatus.Duplicate, (await service.CreateOrderAsync(creator, orderCommand with { PurchaseRequisitionId = null }, cancellationToken)).Status);

            order = (await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Submit, order.RowVersion, cancellationToken)).Value!;
            var selfOrderApproval = await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Approve, order.RowVersion, cancellationToken);
            Assert.Equal(PurchasingIssueCodes.SegregationOfDuties, Assert.Single(selfOrderApproval.Issues).Code);
            var prematureIssue = await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Issue, order.RowVersion, cancellationToken);
            Assert.Equal(PurchasingOperationStatus.LifecycleConflict, prematureIssue.Status);
            order = (await service.ChangeOrderAsync(approver, order.Id, PurchaseOrderAction.Approve, order.RowVersion, cancellationToken)).Value!;
            order = (await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Issue, order.RowVersion, cancellationToken)).Value!;
            Assert.Equal(PurchaseOrderStatus.Issued, order.Status);

            var lineId = Assert.Single(order.Lines).Id;
            var firstReceipt = await service.RecordReceiptAsync(
                creator,
                new RecordGoodsReceiptCommand("GRN-0001", order.Id, new DateOnly(2026, 12, 5), "First delivery", [new GoodsReceiptLineCommand(lineId, 6m)], order.RowVersion),
                cancellationToken);
            Assert.Equal(PurchasingOperationStatus.Success, firstReceipt.Status);
            Assert.Equal(PurchaseOrderStatus.PartiallyReceived, firstReceipt.Value!.OrderStatusAfterReceipt);

            order = (await store.GetOrderAsync(seed.CompanyId, order.Id, cancellationToken))!;
            Assert.Equal(6m, Assert.Single(order.Lines).ReceivedQuantity);

            var stale = await service.RecordReceiptAsync(
                creator,
                new RecordGoodsReceiptCommand("GRN-0002", order.Id, new DateOnly(2026, 12, 6), null, [new GoodsReceiptLineCommand(lineId, 4m)], StaleRowVersion),
                cancellationToken);
            Assert.Equal(PurchasingOperationStatus.ConcurrencyConflict, stale.Status);

            var overReceipt = await service.RecordReceiptAsync(
                creator,
                new RecordGoodsReceiptCommand("GRN-0002", order.Id, new DateOnly(2026, 12, 6), null, [new GoodsReceiptLineCommand(lineId, 5m)], order.RowVersion),
                cancellationToken);
            Assert.Equal(PurchasingOperationStatus.ValidationFailed, overReceipt.Status);
            Assert.Contains(overReceipt.Issues, issue => issue.Code == PurchasingIssueCodes.ReceiptRejected && issue.LineNo == 1);

            var duplicateReceipt = await service.RecordReceiptAsync(
                creator,
                new RecordGoodsReceiptCommand("GRN-0001", order.Id, new DateOnly(2026, 12, 6), null, [new GoodsReceiptLineCommand(lineId, 1m)], order.RowVersion),
                cancellationToken);
            Assert.Equal(PurchasingOperationStatus.Duplicate, duplicateReceipt.Status);

            var secondReceipt = await service.RecordReceiptAsync(
                creator,
                new RecordGoodsReceiptCommand("GRN-0002", order.Id, new DateOnly(2026, 12, 6), null, [new GoodsReceiptLineCommand(lineId, 4m)], order.RowVersion),
                cancellationToken);
            Assert.Equal(PurchaseOrderStatus.Received, secondReceipt.Value!.OrderStatusAfterReceipt);

            order = (await store.GetOrderAsync(seed.CompanyId, order.Id, cancellationToken))!;
            Assert.Equal(PurchasingOperationStatus.LifecycleConflict, (await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Cancel, order.RowVersion, cancellationToken)).Status);
            order = (await service.ChangeOrderAsync(creator, order.Id, PurchaseOrderAction.Close, order.RowVersion, cancellationToken)).Value!;
            Assert.Equal(PurchaseOrderStatus.Closed, order.Status);

            var draftToCancel = (await service.CreateOrderAsync(creator, orderCommand with { OrderNo = "PO-0103", PurchaseRequisitionId = null }, cancellationToken)).Value!;
            var cancelled = await service.ChangeOrderAsync(creator, draftToCancel.Id, PurchaseOrderAction.Cancel, draftToCancel.RowVersion, cancellationToken);
            Assert.Equal(PurchaseOrderStatus.Cancelled, cancelled.Value!.Status);

            await using var context = Seeds.CreateContext(connectionString);
            Assert.Equal(2, await context.GoodsReceipts.CountAsync(item => item.CompanyId == seed.CompanyId, cancellationToken));
            Assert.Equal(2, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfPurchasingOperationsStore.ReceiptRecordedEventType, cancellationToken));
            Assert.Equal(1, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfPurchasingOperationsStore.ProfileSavedEventType, cancellationToken));
            Assert.Equal(2, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfPurchasingOperationsStore.OrderCreatedEventType, cancellationToken));
            Assert.Equal(3, await context.AuditEvents.CountAsync(item => item.CompanyId == seed.CompanyId && item.EventType == EfPurchasingOperationsStore.RequisitionChangedEventType, cancellationToken));
        }
        finally
        {
            Seeds.DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static async Task<long> AddUserAsync(string connectionString, long companyId, CancellationToken cancellationToken)
    {
        await using var context = Seeds.CreateContext(connectionString);
        var user = new ApplicationUser
        {
            CompanyId = companyId,
            Username = "purchasing-approver",
            DisplayName = "Purchasing Approver",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };
        context.Users.Add(user);
        await context.SaveChangesAsync(cancellationToken);
        return user.Id;
    }
}
