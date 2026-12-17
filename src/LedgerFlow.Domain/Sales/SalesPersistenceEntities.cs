namespace LedgerFlow.Domain.Sales;

public sealed class CustomerSalesProfileRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PartyId { get; set; }
    public byte Origin { get; set; }
    public string DefaultCurrencyCode { get; set; } = string.Empty;
    public int PaymentTermsNetDays { get; set; }
    public decimal? CreditLimit { get; set; }
    public byte CreditPolicy { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SalesQuotation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string QuotationNo { get; set; } = string.Empty;
    public long CustomerPartyId { get; set; }
    public DateOnly QuotationDate { get; set; }
    public DateOnly ValidUntilDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public byte Status { get; set; }
    public string? Description { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SalesQuotationLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SalesQuotationId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = string.Empty;
    public long RevenueAccountId { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
}

public sealed class SalesOrder
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string OrderNo { get; set; } = string.Empty;
    public long CustomerPartyId { get; set; }
    public long? SalesQuotationId { get; set; }
    public DateOnly OrderDate { get; set; }
    public DateOnly? RequestedDeliveryDate { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public byte Status { get; set; }
    public string? Description { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class SalesOrderLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SalesOrderId { get; set; }
    public int LineNo { get; set; }
    public string Description { get; set; } = string.Empty;
    public long RevenueAccountId { get; set; }
    public long? TaxCodeId { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal InvoicedQuantity { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class CustomerDocument
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CustomerPartyId { get; set; }
    public byte Kind { get; set; }
    public byte Settlement { get; set; }
    public string DocumentNumber { get; set; } = string.Empty;
    public string NormalizedNumber { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public DateOnly DocumentDate { get; set; }
    public DateOnly DueDate { get; set; }
    public long? OriginalCustomerDocumentId { get; set; }
    public long? SalesOrderId { get; set; }
    public long SettlementAccountId { get; set; }
    public string CurrencyCode { get; set; } = string.Empty;
    public byte PricingBasis { get; set; }
    public decimal GrossAmount { get; set; }
    public byte Status { get; set; }
    public long? JournalEntryId { get; set; }
    public long? ReversalJournalEntryId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class CustomerDocumentLine
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CustomerDocumentId { get; set; }
    public int LineNo { get; set; }
    public long? SalesOrderLineId { get; set; }
    public long RevenueAccountId { get; set; }
    public long TaxCodeId { get; set; }
    public decimal? Quantity { get; set; }
    public decimal? UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }
}

public sealed class CustomerSettlementAllocation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CustomerPartyId { get; set; }
    public long TargetCustomerDocumentId { get; set; }
    public byte SourceKind { get; set; }
    public long? ReceiptVoucherId { get; set; }
    public long? SourceCustomerDocumentId { get; set; }
    public decimal Amount { get; set; }
    public DateOnly AllocationDate { get; set; }
    public byte Status { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? ReleasedByUserId { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
