using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PurchaseDocumentActionsTests
{
    [Theory]
    [InlineData(PurchaseRequisitionAction.Submit, PurchaseRequisitionStatus.PendingApproval)]
    [InlineData(PurchaseRequisitionAction.Approve, PurchaseRequisitionStatus.Approved)]
    [InlineData(PurchaseRequisitionAction.Reject, PurchaseRequisitionStatus.Rejected)]
    [InlineData(PurchaseRequisitionAction.ReturnToDraft, PurchaseRequisitionStatus.Draft)]
    [InlineData(PurchaseRequisitionAction.Cancel, PurchaseRequisitionStatus.Cancelled)]
    public void RequisitionActionsMapToTargetStatus(PurchaseRequisitionAction action, PurchaseRequisitionStatus expected) =>
        Assert.Equal(expected, PurchaseDocumentActions.Target(action));

    [Theory]
    [InlineData(PurchaseOrderAction.Submit, PurchaseOrderStatus.PendingApproval)]
    [InlineData(PurchaseOrderAction.Approve, PurchaseOrderStatus.Approved)]
    [InlineData(PurchaseOrderAction.ReturnToDraft, PurchaseOrderStatus.Draft)]
    [InlineData(PurchaseOrderAction.Issue, PurchaseOrderStatus.Issued)]
    [InlineData(PurchaseOrderAction.Cancel, PurchaseOrderStatus.Cancelled)]
    [InlineData(PurchaseOrderAction.Close, PurchaseOrderStatus.Closed)]
    public void OrderActionsMapToTargetStatus(PurchaseOrderAction action, PurchaseOrderStatus expected) =>
        Assert.Equal(expected, PurchaseDocumentActions.Target(action));

    [Fact]
    public void UnknownActionsAreRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseDocumentActions.Target((PurchaseOrderAction)99));
        Assert.Throws<ArgumentOutOfRangeException>(() => PurchaseDocumentActions.Target((PurchaseRequisitionAction)99));
    }

    [Fact]
    public void ApprovalDecisionsRequireSegregationOfDuties()
    {
        Assert.True(PurchaseDocumentActions.RequiresSegregationOfDuties(PurchaseOrderAction.Approve));
        Assert.False(PurchaseDocumentActions.RequiresSegregationOfDuties(PurchaseOrderAction.Issue));
        Assert.True(PurchaseDocumentActions.RequiresSegregationOfDuties(PurchaseRequisitionAction.Approve));
        Assert.True(PurchaseDocumentActions.RequiresSegregationOfDuties(PurchaseRequisitionAction.Reject));
        Assert.False(PurchaseDocumentActions.RequiresSegregationOfDuties(PurchaseRequisitionAction.Submit));
    }

    [Fact]
    public void OrdersWithProgressCannotBeCancelled()
    {
        Assert.True(PurchaseDocumentActions.CanCancelOrder(0m, 0m));
        Assert.False(PurchaseDocumentActions.CanCancelOrder(0.0001m, 0m));
        Assert.False(PurchaseDocumentActions.CanCancelOrder(0m, 1m));
    }
}
