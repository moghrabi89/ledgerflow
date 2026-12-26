namespace LedgerFlow.Contracts;

public sealed record UpsertEInvoiceCompanyConfigRequest(
    string EnvironmentKey,
    string EndpointUrl,
    string CredentialKey,
    bool IsEnabled,
    bool IsSandboxVerified);

public sealed record ActivateEInvoiceProductionRequest(
    string EnvironmentKey,
    string IstdGuideReference,
    string ProfessionalReviewReference);

public sealed record SubmitEInvoiceRequest(
    long CustomerDocumentId,
    string? CreditNoteReason,
    string? EnvironmentKey);

public sealed record ReconcileEInvoiceReadbackRequest(
    string? EnvironmentKey);

public sealed record ResubmitEInvoiceRequest(
    string? CreditNoteReason,
    string? EnvironmentKey);

public sealed record EInvoiceCompanyConfigResponse(
    long Id,
    long CompanyId,
    string EnvironmentKey,
    string EndpointUrl,
    string CredentialKey,
    bool IsEnabled,
    bool IsSandboxVerified,
    string? IstdGuideReference,
    DateTimeOffset? IstdGuideVerifiedOnUtc,
    string? ProfessionalReviewReference,
    DateTimeOffset? ProfessionalReviewValidUntilUtc,
    string ActivationState,
    DateTimeOffset UpdatedAtUtc,
    string RowVersion);

public sealed record EInvoiceSubmissionResponse(
    long Id,
    long CompanyId,
    long CustomerDocumentId,
    long? OutboxMessageId,
    Guid InvoiceUuid,
    int DocumentTypeCode,
    string SubtypeCode,
    string Status,
    string PayloadSha256Hex,
    string? CreditNoteReason,
    Guid? OriginalInvoiceUuid,
    string? QrCode,
    string? SignedXmlSha256Hex,
    int? LastHttpStatusCode,
    string? LastErrorCode,
    string? LastSafeMessage,
    int AttemptCount,
    DateTimeOffset? SubmittedAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string RowVersion);

public sealed record EInvoiceSubmissionPageResponse(
    IReadOnlyList<EInvoiceSubmissionResponse> Items,
    int TotalCount,
    int Page,
    int PageSize);
