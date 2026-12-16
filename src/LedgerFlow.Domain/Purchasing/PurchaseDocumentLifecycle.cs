namespace LedgerFlow.Domain.Purchasing;

public enum PurchaseRequisitionStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Rejected = 4,
    ConvertedToOrder = 5,
    Cancelled = 6
}

public enum PurchaseOrderStatus : byte
{
    Draft = 1,
    PendingApproval = 2,
    Approved = 3,
    Issued = 4,
    PartiallyReceived = 5,
    Received = 6,
    Closed = 7,
    Cancelled = 8
}

public static class PurchaseDocumentLifecycle
{
    private static readonly Dictionary<PurchaseRequisitionStatus, PurchaseRequisitionStatus[]> RequisitionTransitions = new()
    {
        [PurchaseRequisitionStatus.Draft] = [PurchaseRequisitionStatus.PendingApproval, PurchaseRequisitionStatus.Cancelled],
        [PurchaseRequisitionStatus.PendingApproval] = [PurchaseRequisitionStatus.Approved, PurchaseRequisitionStatus.Rejected],
        [PurchaseRequisitionStatus.Approved] = [PurchaseRequisitionStatus.ConvertedToOrder, PurchaseRequisitionStatus.Cancelled],
        [PurchaseRequisitionStatus.Rejected] = [PurchaseRequisitionStatus.Draft],
        [PurchaseRequisitionStatus.ConvertedToOrder] = [],
        [PurchaseRequisitionStatus.Cancelled] = []
    };

    private static readonly Dictionary<PurchaseOrderStatus, PurchaseOrderStatus[]> OrderTransitions = new()
    {
        [PurchaseOrderStatus.Draft] = [PurchaseOrderStatus.PendingApproval, PurchaseOrderStatus.Cancelled],
        [PurchaseOrderStatus.PendingApproval] = [PurchaseOrderStatus.Approved, PurchaseOrderStatus.Draft],
        [PurchaseOrderStatus.Approved] = [PurchaseOrderStatus.Issued, PurchaseOrderStatus.Cancelled],
        [PurchaseOrderStatus.Issued] = [PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Received, PurchaseOrderStatus.Cancelled],
        [PurchaseOrderStatus.PartiallyReceived] = [PurchaseOrderStatus.PartiallyReceived, PurchaseOrderStatus.Received, PurchaseOrderStatus.Closed],
        [PurchaseOrderStatus.Received] = [PurchaseOrderStatus.Closed],
        [PurchaseOrderStatus.Closed] = [],
        [PurchaseOrderStatus.Cancelled] = []
    };

    public static bool CanTransition(PurchaseRequisitionStatus from, PurchaseRequisitionStatus to) =>
        RequisitionTransitions.TryGetValue(from, out var allowed) && Array.Exists(allowed, status => status == to);

    public static bool CanTransition(PurchaseOrderStatus from, PurchaseOrderStatus to) =>
        OrderTransitions.TryGetValue(from, out var allowed) && Array.Exists(allowed, status => status == to);

    public static bool AcceptsReceipts(PurchaseOrderStatus status) =>
        status is PurchaseOrderStatus.Issued or PurchaseOrderStatus.PartiallyReceived;

    public static PurchaseOrderStatus StatusAfterReceipt(IReadOnlyCollection<PurchaseLineFulfilmentStatus> lineStatuses)
    {
        ArgumentNullException.ThrowIfNull(lineStatuses);

        if (lineStatuses.Count == 0)
        {
            throw new ArgumentException("A purchase order has at least one line.", nameof(lineStatuses));
        }

        if (lineStatuses.Contains(PurchaseLineFulfilmentStatus.OverReceived))
        {
            throw new ArgumentException("An over-received line must be rejected before the order status is derived.", nameof(lineStatuses));
        }

        return lineStatuses.All(status => status == PurchaseLineFulfilmentStatus.Received)
            ? PurchaseOrderStatus.Received
            : PurchaseOrderStatus.PartiallyReceived;
    }
}

public enum PurchaseRequisitionAction : byte
{
    Submit = 1,
    Approve = 2,
    Reject = 3,
    ReturnToDraft = 4,
    Cancel = 5
}

public enum PurchaseOrderAction : byte
{
    Submit = 1,
    Approve = 2,
    ReturnToDraft = 3,
    Issue = 4,
    Cancel = 5,
    Close = 6
}

public static class PurchaseDocumentActions
{
    public static PurchaseRequisitionStatus Target(PurchaseRequisitionAction action) =>
        action switch
        {
            PurchaseRequisitionAction.Submit => PurchaseRequisitionStatus.PendingApproval,
            PurchaseRequisitionAction.Approve => PurchaseRequisitionStatus.Approved,
            PurchaseRequisitionAction.Reject => PurchaseRequisitionStatus.Rejected,
            PurchaseRequisitionAction.ReturnToDraft => PurchaseRequisitionStatus.Draft,
            PurchaseRequisitionAction.Cancel => PurchaseRequisitionStatus.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown requisition action.")
        };

    public static PurchaseOrderStatus Target(PurchaseOrderAction action) =>
        action switch
        {
            PurchaseOrderAction.Submit => PurchaseOrderStatus.PendingApproval,
            PurchaseOrderAction.Approve => PurchaseOrderStatus.Approved,
            PurchaseOrderAction.ReturnToDraft => PurchaseOrderStatus.Draft,
            PurchaseOrderAction.Issue => PurchaseOrderStatus.Issued,
            PurchaseOrderAction.Cancel => PurchaseOrderStatus.Cancelled,
            PurchaseOrderAction.Close => PurchaseOrderStatus.Closed,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown purchase order action.")
        };

    public static bool RequiresSegregationOfDuties(PurchaseRequisitionAction action) =>
        action is PurchaseRequisitionAction.Approve or PurchaseRequisitionAction.Reject;

    public static bool RequiresSegregationOfDuties(PurchaseOrderAction action) =>
        action == PurchaseOrderAction.Approve;

    public static bool CanCancelOrder(decimal totalReceivedQuantity, decimal totalInvoicedQuantity) =>
        totalReceivedQuantity == 0m && totalInvoicedQuantity == 0m;
}
