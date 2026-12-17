namespace LedgerFlow.Domain.Sales;

public enum CustomerDocumentKind : byte
{
    Invoice = 1,
    SupplementaryInvoice = 2,
    CreditNote = 3,
    SalesReturn = 4,
    DebitNote = 5
}

public enum CustomerDocumentSettlement : byte
{
    Credit = 1,
    Cash = 2
}

public enum CustomerDocumentStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3
}

public static class CustomerDocumentLifecycle
{
    public static decimal InvoicedQuantityDelta(CustomerDocumentKind kind, decimal quantity)
    {
        if (quantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "An invoiced quantity must be positive.");
        }

        return kind switch
        {
            CustomerDocumentKind.Invoice => quantity,
            CustomerDocumentKind.SupplementaryInvoice => quantity,
            CustomerDocumentKind.DebitNote => quantity,
            CustomerDocumentKind.CreditNote => -quantity,
            CustomerDocumentKind.SalesReturn => -quantity,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Customer document kind is not supported.")
        };
    }

    public static bool CanPost(CustomerDocumentStatus status) => status == CustomerDocumentStatus.Draft;

    public static bool CanReverse(CustomerDocumentStatus status) => status == CustomerDocumentStatus.Posted;

    public static bool IsAdjustment(CustomerDocumentKind kind) =>
        kind is CustomerDocumentKind.SupplementaryInvoice
            or CustomerDocumentKind.CreditNote
            or CustomerDocumentKind.SalesReturn
            or CustomerDocumentKind.DebitNote;

    public static bool RequiresOriginalInvoice(CustomerDocumentKind kind) => IsAdjustment(kind);
}
