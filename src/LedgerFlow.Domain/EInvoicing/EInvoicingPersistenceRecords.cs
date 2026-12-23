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
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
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
