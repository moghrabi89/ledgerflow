namespace LedgerFlow.Domain.EInvoicing;

public sealed class EInvoiceCompanyConfigurationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string EnvironmentKey { get; set; } = string.Empty;
    public string EndpointUrl { get; set; } = string.Empty;
    public string CredentialKey { get; set; } = string.Empty;
    public bool IsEnabled { get; set; }
    public bool IsSandboxVerified { get; set; }
    public string? IstdGuideReference { get; set; }
    public DateTimeOffset? IstdGuideVerifiedOnUtc { get; set; }
    public string? ProfessionalReviewReference { get; set; }
    public DateTimeOffset? ProfessionalReviewValidUntilUtc { get; set; }
    public int ActivationState { get; set; }
    public string? ActivityNumber { get; set; }
    public string? SellerCity { get; set; }
    public string? SellerPostalCode { get; set; }
    public string? SellerGovernorate { get; set; }
    public string? SellerCountryCode { get; set; }
    public int? JoFotaraTaxpayerRegime { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EInvoicePartyFiscalProfileRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PartyId { get; set; }
    public int? BuyerIdentifierScheme { get; set; }
    public string? BuyerIdentifierValue { get; set; }
    public string? BuyerCity { get; set; }
    public string? BuyerPostalCode { get; set; }
    public string? BuyerGovernorate { get; set; }
    public string? BuyerCountryCode { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EInvoiceTaxCodeMappingRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long TaxCodeId { get; set; }
    public int? JoFotaraTaxCategory { get; set; }
    public string? JoFotaraExemptionReasonCode { get; set; }
    public string? JoFotaraExemptionReasonText { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class EInvoiceSubmissionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long CustomerDocumentId { get; set; }
    public long? OutboxMessageId { get; set; }
    public Guid InvoiceUuid { get; set; }
    public int DocumentTypeCode { get; set; }
    public string SubtypeCode { get; set; } = string.Empty;
    public int Status { get; set; }
    public string PayloadSha256Hex { get; set; } = string.Empty;
    public string? CreditNoteReason { get; set; }
    public Guid? OriginalInvoiceUuid { get; set; }
    public string? QrCode { get; set; }
    public string? SignedXmlSha256Hex { get; set; }
    public long? SignedXmlEvidenceId { get; set; }
    public int? LastHttpStatusCode { get; set; }
    public string? LastErrorCode { get; set; }
    public string? LastSafeMessage { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset? SubmittedAtUtc { get; set; }
    public DateTimeOffset? AcceptedAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
