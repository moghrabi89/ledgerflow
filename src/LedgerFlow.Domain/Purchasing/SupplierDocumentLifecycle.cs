namespace LedgerFlow.Domain.Purchasing;

public enum SupplierDocumentStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3
}

public static class SupplierDocumentLifecycle
{
    public static decimal InvoicedQuantityDelta(SupplierDocumentKind kind, decimal quantity)
    {
        if (quantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(quantity), quantity, "A matched quantity must be positive.");
        }

        return kind switch
        {
            SupplierDocumentKind.Invoice => quantity,
            SupplierDocumentKind.SupplementaryInvoice => quantity,
            SupplierDocumentKind.CreditNote => -quantity,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Supplier document kind is not supported.")
        };
    }

    public static bool CanPost(SupplierDocumentStatus status) => status == SupplierDocumentStatus.Draft;

    public static bool CanReverse(SupplierDocumentStatus status) => status == SupplierDocumentStatus.Posted;
}
