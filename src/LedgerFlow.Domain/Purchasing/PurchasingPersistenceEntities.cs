namespace LedgerFlow.Domain.Purchasing;

public sealed class SupplierPurchasingProfileRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PartyId { get; set; }
    public byte Origin { get; set; }
    public string DefaultCurrencyCode { get; set; } = string.Empty;
    public int PaymentTermsNetDays { get; set; }
    public decimal? CreditLimit { get; set; }
    public byte DefaultMatchingMode { get; set; }
    public decimal OverReceiptPercent { get; set; }
    public decimal UnderReceiptPercent { get; set; }
    public decimal PriceVariancePercent { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PurchaseRequisitionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RequisitionNo { get; set; } = string.Empty;
    public DateOnly RequestDate { get; set; }
    public byte Status { get; set; }
    public string Description { get; set; } = string.Empty;
    public long RequestedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PurchaseRequisitionLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PurchaseRequisitionId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = string.Empty;
    public long AccountId { get; set; }
    public decimal Quantity { get; set; }
    public decimal? EstimatedUnitPrice { get; set; }
}

public sealed class PurchaseOrderRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public long SupplierPartyId { get; set; }
    public long? PurchaseRequisitionId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? ExpectedDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public byte Status { get; set; }
    public byte MatchingMode { get; set; }
    public decimal OverReceiptPercent { get; set; }
    public decimal UnderReceiptPercent { get; set; }
    public decimal PriceVariancePercent { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PurchaseOrderLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PurchaseOrderId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = string.Empty;
    public long AccountId { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal ReceivedQuantity { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class GoodsReceiptRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ReceiptNo { get; set; } = string.Empty;
    public long PurchaseOrderId { get; set; }
    public DateOnly ReceiptDate { get; set; }
    public string? Notes { get; set; }
    public long ReceivedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class GoodsReceiptLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long GoodsReceiptId { get; set; }
    public long PurchaseOrderId { get; set; }
    public long PurchaseOrderLineId { get; set; }
    public decimal Quantity { get; set; }
}

public sealed class SupplierDocumentRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SupplierPartyId { get; set; }
    public byte Kind { get; set; }
    public byte Settlement { get; set; }
    public string SupplierInvoiceNumber { get; set; } = string.Empty;
    public string NormalizedNumber { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public DateOnly InvoiceDate { get; set; }
    public DateOnly DueDate { get; set; }
    public long? OriginalSupplierDocumentId { get; set; }
    public long? PurchaseOrderId { get; set; }
    public long SettlementAccountId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public byte PricingBasis { get; set; }
    public decimal GrossAmount { get; set; }
    public byte Status { get; set; }
    public long? JournalEntryId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SupplierDocumentLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SupplierDocumentId { get; set; }
    public int LineNo { get; set; }
    public long? PurchaseOrderLineId { get; set; }
    public long AccountId { get; set; }
    public long TaxCodeId { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
}

public sealed class SupplierSettlementAllocationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SupplierPartyId { get; set; }
    public long SupplierDocumentId { get; set; }
    public byte SourceKind { get; set; }
    public long? PaymentVoucherId { get; set; }
    public long? CreditSupplierDocumentId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AllocationDate { get; set; }
    public byte Status { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? ReleasedByUserId { get; set; }
    public DateOnly? ReleasedOn { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
