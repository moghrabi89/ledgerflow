namespace LedgerFlow.Domain.EInvoicing;

public sealed record JoFotaraSellerProfile(
    string TaxRegistrationNo,
    string ActivityNumber,
    string LegalName,
    string City,
    string PostalCode,
    string Governorate,
    string CountryCode,
    JoFotaraTaxpayerRegime TaxpayerRegime);

public sealed record JoFotaraBuyerProfile(
    string Name,
    JoFotaraBuyerIdentifierScheme? IdentifierScheme,
    string? IdentifierValue,
    string? City,
    string? PostalCode,
    string? Governorate,
    string CountryCode);

public sealed record JoFotaraInvoiceLineInput(
    int LineNumber,
    string Description,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal NetAmount,
    decimal TaxAmount,
    decimal GrossAmount,
    decimal TaxRatePercent,
    JoFotaraTaxCategoryCode TaxCategory,
    string? ExemptionReasonCode,
    string? ExemptionReasonText,
    bool IsTaxInclusivePricing);

public sealed record JoFotaraInvoiceInput(
    Guid InvoiceUuid,
    string DocumentNumber,
    DateOnly IssueDate,
    string CurrencyCode,
    JoFotaraDocumentTypeCode DocumentType,
    JoFotaraPaymentMeansCode PaymentMeans,
    JoFotaraSellerProfile Seller,
    JoFotaraBuyerProfile Buyer,
    Guid? OriginalInvoiceUuid,
    string? OriginalDocumentNumber,
    string? CreditNoteReason,
    decimal TotalNetAmount,
    decimal TotalTaxAmount,
    decimal TotalGrossAmount,
    IReadOnlyList<JoFotaraInvoiceLineInput> Lines,
    long InvoiceCounterValue = 1);

public sealed record JoFotaraBuiltPayload(
    Guid InvoiceUuid,
    string UblXml,
    string UblXmlBase64,
    string PayloadSha256Hex,
    string SubtypeCode);
