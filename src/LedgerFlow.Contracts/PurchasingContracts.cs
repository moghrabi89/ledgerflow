namespace LedgerFlow.Contracts;

public sealed record SaveSupplierPurchasingProfileRequest(
    string Origin,
    string DefaultCurrencyCode,
    int PaymentTermsNetDays,
    decimal? CreditLimit,
    string DefaultMatchingMode,
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent,
    bool IsActive,
    string? RowVersion);

public sealed record SupplierPurchasingProfileResponse(
    long Id,
    long PartyId,
    string Origin,
    string DefaultCurrencyCode,
    int PaymentTermsNetDays,
    decimal? CreditLimit,
    string DefaultMatchingMode,
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent,
    bool IsActive,
    string RowVersion);

public sealed record PurchaseRequisitionLineContract(
    int LineNo,
    string Description,
    long AccountId,
    decimal Quantity,
    decimal? EstimatedUnitPrice);

public sealed record CreatePurchaseRequisitionRequest(
    string RequisitionNo,
    DateOnly RequestDate,
    string Description,
    IReadOnlyList<PurchaseRequisitionLineContract> Lines);

public sealed record PurchaseRequisitionResponse(
    long Id,
    string RequisitionNo,
    DateOnly RequestDate,
    string Status,
    string Description,
    long RequestedByUserId,
    IReadOnlyList<PurchaseRequisitionLineContract> Lines,
    string RowVersion);

public sealed record PurchasingDocumentActionRequest(string RowVersion);

public sealed record PurchaseOrderLineRequest(
    int LineNo,
    string Description,
    long AccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreatePurchaseOrderRequest(
    string OrderNo,
    long SupplierPartyId,
    long? PurchaseRequisitionId,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    IReadOnlyList<PurchaseOrderLineRequest> Lines);

public sealed record PurchaseOrderLineResponse(
    long Id,
    int LineNo,
    string Description,
    long AccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount,
    decimal ReceivedQuantity,
    decimal InvoicedQuantity);

public sealed record PurchaseMatchToleranceResponse(
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent);

public sealed record PurchaseOrderResponse(
    long Id,
    string OrderNo,
    long SupplierPartyId,
    long? PurchaseRequisitionId,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    string CurrencyCode,
    string Status,
    string MatchingMode,
    PurchaseMatchToleranceResponse Tolerance,
    long CreatedByUserId,
    decimal TotalAmount,
    IReadOnlyList<PurchaseOrderLineResponse> Lines,
    string RowVersion);

public sealed record GoodsReceiptLineContract(
    long PurchaseOrderLineId,
    decimal Quantity);

public sealed record RecordGoodsReceiptRequest(
    string ReceiptNo,
    DateOnly ReceiptDate,
    string? Notes,
    IReadOnlyList<GoodsReceiptLineContract> Lines,
    string OrderRowVersion);

public sealed record GoodsReceiptResponse(
    long Id,
    string ReceiptNo,
    long PurchaseOrderId,
    DateOnly ReceiptDate,
    string OrderStatusAfterReceipt,
    IReadOnlyList<GoodsReceiptLineContract> Lines);

public sealed record SupplierDocumentLineRequest(
    int LineNo,
    long? PurchaseOrderLineId,
    long AccountId,
    long TaxCodeId,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal Amount,
    string? Description);

public sealed record CreateSupplierDocumentRequest(
    long SupplierPartyId,
    string Kind,
    string Settlement,
    string SupplierInvoiceNumber,
    DateOnly InvoiceDate,
    long? OriginalSupplierDocumentId,
    long? PurchaseOrderId,
    long SettlementAccountId,
    string PricingBasis,
    IReadOnlyList<SupplierDocumentLineRequest> Lines);

public sealed record SupplierDocumentResponse(
    long Id,
    long SupplierPartyId,
    string Kind,
    string Settlement,
    string SupplierInvoiceNumber,
    string NormalizedNumber,
    string Fingerprint,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    long? OriginalSupplierDocumentId,
    long? PurchaseOrderId,
    long SettlementAccountId,
    string CurrencyCode,
    decimal GrossAmount,
    string Status,
    long? JournalEntryId,
    string RowVersion);

public sealed record PostSupplierDocumentRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string RowVersion);

public sealed record ReverseSupplierDocumentRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    string RowVersion);

public sealed record AllocateSupplierSettlementRequest(
    Guid CommandId,
    long SupplierDocumentId,
    string SourceKind,
    long SourceId,
    decimal Amount,
    DateOnly AllocationDate,
    string? RowVersion = null);

public sealed record ReleaseSupplierAllocationRequest(
    DateOnly ReleasedOn,
    string RowVersion);

public sealed record SupplierAllocationResponse(
    long Id,
    long SupplierPartyId,
    long SupplierDocumentId,
    string SourceKind,
    long? PaymentVoucherId,
    long? CreditSupplierDocumentId,
    decimal Amount,
    DateOnly AllocationDate,
    string Status,
    DateOnly? ReleasedOn,
    string RowVersion);

public sealed record PayablesAgingTotalsResponse(
    decimal NotDue,
    decimal Overdue1To30,
    decimal Overdue31To60,
    decimal Overdue61To90,
    decimal OverdueOver90,
    decimal Total);

public sealed record PayablesOpenDocumentResponse(
    long SupplierDocumentId,
    string SupplierInvoiceNumber,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    decimal GrossAmount,
    decimal OpenAmount,
    string Bucket);

public sealed record PayablesAgingRowResponse(
    long SupplierPartyId,
    string PartyCode,
    string PartyName,
    PayablesAgingTotalsResponse OpenDocuments,
    decimal UnappliedPayments,
    decimal UnappliedCreditNotes,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<PayablesOpenDocumentResponse> Documents);

public sealed record PayablesAgingResponse(
    DateOnly AsOfDate,
    PayablesAgingTotalsResponse OpenDocuments,
    decimal UnappliedPayments,
    decimal UnappliedCreditNotes,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    bool IsReconciled,
    IReadOnlyList<PayablesAgingRowResponse> Rows);
