using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PurchaseDocumentLifecycleTests
{
    [Fact]
    public void RequisitionFollowsApprovalBeforeConversion()
    {
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.Draft, PurchaseRequisitionStatus.PendingApproval));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.PendingApproval, PurchaseRequisitionStatus.Approved));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.Approved, PurchaseRequisitionStatus.ConvertedToOrder));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.Rejected, PurchaseRequisitionStatus.Draft));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.Draft, PurchaseRequisitionStatus.ConvertedToOrder));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.PendingApproval, PurchaseRequisitionStatus.ConvertedToOrder));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseRequisitionStatus.ConvertedToOrder, PurchaseRequisitionStatus.Cancelled));
    }

    [Fact]
    public void OrderMustBeApprovedAndIssuedBeforeReceipts()
    {
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Draft, PurchaseOrderStatus.PendingApproval));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.PendingApproval, PurchaseOrderStatus.Approved));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Approved, PurchaseOrderStatus.Issued));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Draft, PurchaseOrderStatus.Issued));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Approved, PurchaseOrderStatus.Received));

        Assert.False(PurchaseDocumentLifecycle.AcceptsReceipts(PurchaseOrderStatus.Approved));
        Assert.True(PurchaseDocumentLifecycle.AcceptsReceipts(PurchaseOrderStatus.Issued));
        Assert.True(PurchaseDocumentLifecycle.AcceptsReceipts(PurchaseOrderStatus.PartiallyReceived));
        Assert.False(PurchaseDocumentLifecycle.AcceptsReceipts(PurchaseOrderStatus.Received));
    }

    [Fact]
    public void OrderWithReceiptsCannotBeCancelledOnlyClosed()
    {
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Issued, PurchaseOrderStatus.Cancelled));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Cancelled));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Closed));
        Assert.True(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Received, PurchaseOrderStatus.Closed));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Closed, PurchaseOrderStatus.Issued));
        Assert.False(PurchaseDocumentLifecycle.CanTransition(PurchaseOrderStatus.Cancelled, PurchaseOrderStatus.Draft));
    }

    [Fact]
    public void OrderStatusAfterReceiptFollowsAllLines()
    {
        Assert.Equal(
            PurchaseOrderStatus.Received,
            PurchaseDocumentLifecycle.StatusAfterReceipt([PurchaseLineFulfilmentStatus.Received, PurchaseLineFulfilmentStatus.Received]));
        Assert.Equal(
            PurchaseOrderStatus.PartiallyReceived,
            PurchaseDocumentLifecycle.StatusAfterReceipt([PurchaseLineFulfilmentStatus.Received, PurchaseLineFulfilmentStatus.Open]));
        Assert.Throws<ArgumentException>(() => PurchaseDocumentLifecycle.StatusAfterReceipt([PurchaseLineFulfilmentStatus.OverReceived]));
        Assert.Throws<ArgumentException>(() => PurchaseDocumentLifecycle.StatusAfterReceipt([]));
    }
}
