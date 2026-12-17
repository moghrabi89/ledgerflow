namespace LedgerFlow.Contracts;

public sealed record SaveCustomerSalesProfileRequest(
    string Origin,
    string DefaultCurrencyCode,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    string CreditPolicy,
    bool IsActive,
    string? RowVersion);

public sealed record CustomerSalesProfileResponse(
    long Id,
    long PartyId,
    string Origin,
    string DefaultCurrencyCode,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    string CreditPolicy,
    bool IsActive,
    string RowVersion);

public sealed record SalesQuotationLineRequest(
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreateSalesQuotationRequest(
    string QuotationNo,
    long CustomerPartyId,
    DateOnly QuotationDate,
    DateOnly ValidUntilDate,
    string? Description,
    IReadOnlyList<SalesQuotationLineRequest> Lines);

public sealed record SalesQuotationLineResponse(
    long Id,
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount);

public sealed record SalesQuotationResponse(
    long Id,
    string QuotationNo,
    long CustomerPartyId,
    DateOnly QuotationDate,
    DateOnly ValidUntilDate,
    string CurrencyCode,
    string Status,
    string? Description,
    long CreatedByUserId,
    long? ConvertedSalesOrderId,
    decimal GrossTotal,
    IReadOnlyList<SalesQuotationLineResponse> Lines,
    string RowVersion);

public sealed record SalesDocumentActionRequest(string RowVersion);

public sealed record SalesOrderLineRequest(
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreateSalesOrderRequest(
    string OrderNo,
    long CustomerPartyId,
    long? SalesQuotationId,
    DateOnly OrderDate,
    DateOnly? RequestedDeliveryDate,
    string? Description,
    IReadOnlyList<SalesOrderLineRequest> Lines);

public sealed record SalesOrderLineResponse(
    long Id,
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount,
    decimal InvoicedQuantity);

public sealed record SalesOrderResponse(
    long Id,
    string OrderNo,
    long CustomerPartyId,
    long? SalesQuotationId,
    DateOnly OrderDate,
    DateOnly? RequestedDeliveryDate,
    string CurrencyCode,
    string Status,
    string? Description,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    string CreditPolicy,
    long CreatedByUserId,
    decimal GrossTotal,
    IReadOnlyList<SalesOrderLineResponse> Lines,
    string RowVersion);

public sealed record CustomerDocumentLineRequest(
    int LineNo,
    long? SalesOrderLineId,
    long RevenueAccountId,
    long TaxCodeId,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal Amount,
    string? Description);

public sealed record CreateCustomerDocumentRequest(
    long CustomerPartyId,
    string Kind,
    string Settlement,
    string DocumentNumber,
    DateOnly DocumentDate,
    long? OriginalCustomerDocumentId,
    long? SalesOrderId,
    long SettlementAccountId,
    string PricingBasis,
    IReadOnlyList<CustomerDocumentLineRequest> Lines);

public sealed record CustomerDocumentResponse(
    long Id,
    long CustomerPartyId,
    string Kind,
    string Settlement,
    string DocumentNumber,
    string NormalizedNumber,
    string Fingerprint,
    DateOnly DocumentDate,
    DateOnly DueDate,
    long? OriginalCustomerDocumentId,
    long? SalesOrderId,
    long SettlementAccountId,
    string CurrencyCode,
    decimal GrossAmount,
    string Status,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    string RowVersion);

public sealed record PostCustomerDocumentRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string RowVersion);

public sealed record ReverseCustomerDocumentRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    string RowVersion);

public sealed record AllocateCustomerSettlementRequest(
    Guid CommandId,
    long TargetCustomerDocumentId,
    string SourceKind,
    long SourceId,
    decimal Amount,
    DateOnly AllocationDate,
    string? RowVersion = null);

public sealed record ReleaseCustomerSettlementRequest(
    string Reason,
    string RowVersion);

public sealed record CustomerAllocationResponse(
    long Id,
    long CustomerPartyId,
    long TargetCustomerDocumentId,
    string SourceKind,
    long? ReceiptVoucherId,
    long? SourceCustomerDocumentId,
    decimal Amount,
    DateOnly AllocationDate,
    string Status,
    DateTime? ReleasedAtUtc,
    string RowVersion);

public sealed record ReceivablesAgingTotalsResponse(
    decimal NotDue,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90,
    decimal Total);

public sealed record ReceivablesOpenDocumentResponse(
    long CustomerDocumentId,
    string DocumentNumber,
    string Kind,
    DateOnly DocumentDate,
    DateOnly DueDate,
    decimal GrossAmount,
    decimal OpenAmount,
    string Bucket);

public sealed record ReceivablesAgingRowResponse(
    long CustomerPartyId,
    string PartyCode,
    string PartyName,
    ReceivablesAgingTotalsResponse OpenDocuments,
    decimal UnappliedReceipts,
    decimal UnappliedCredits,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<ReceivablesOpenDocumentResponse> Documents);

public sealed record ReceivablesAgingResponse(
    DateOnly AsOfDate,
    long? CustomerPartyId,
    ReceivablesAgingTotalsResponse Totals,
    decimal UnappliedReceipts,
    decimal UnappliedCredits,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    bool IsReconciled,
    IReadOnlyList<ReceivablesAgingRowResponse> Rows);
