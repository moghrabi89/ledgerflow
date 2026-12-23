using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Application.EInvoicing;

public sealed record EInvoicingActor(
    long CompanyId,
    long UserId,
    IReadOnlyCollection<string> Permissions)
{
    public bool HasPermission(string permission) =>
        Permissions.Contains(permission, StringComparer.Ordinal);
}

public sealed record UpsertEInvoiceCompanyConfigCommand(
    string EnvironmentKey,
    string EndpointUrl,
    string CredentialKey,
    bool IsEnabled,
    bool IsSandboxVerified,
    string? IstdGuideReference,
    DateTimeOffset? IstdGuideVerifiedOnUtc,
    string? ProfessionalReviewReference,
    DateTimeOffset? ProfessionalReviewValidUntilUtc);

public sealed record ActivateEInvoiceProductionCommand(
    string IstdGuideReference,
    DateTimeOffset? IstdGuideVerifiedOnUtc,
    string ProfessionalReviewReference,
    DateTimeOffset? ProfessionalReviewValidUntilUtc);

public sealed record SubmitCustomerDocumentEInvoiceCommand(
    long CustomerDocumentId,
    string? CreditNoteReason = null,
    Guid? InvoiceUuid = null);

public sealed record ReconcileEInvoiceReadbackCommand(
    long SubmissionId);

public sealed record ResubmitEInvoiceCommand(
    long SubmissionId);

public sealed record EInvoiceQueueQuery(
    EInvoiceSubmissionStatus? Status = null,
    long? CustomerDocumentId = null,
    int Page = 1,
    int PageSize = 50);

public sealed record EInvoiceCompanyConfigView(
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
    EInvoiceActivationState ActivationState,
    DateTimeOffset UpdatedAtUtc,
    long? UpdatedByUserId);

public sealed record EInvoiceSubmissionView(
    long Id,
    long CompanyId,
    long CustomerDocumentId,
    long? OutboxMessageId,
    Guid InvoiceUuid,
    JoFotaraDocumentTypeCode DocumentTypeCode,
    string SubtypeCode,
    EInvoiceSubmissionStatus Status,
    string PayloadSha256Hex,
    string? CreditNoteReason,
    Guid? OriginalInvoiceUuid,
    string? QrCode,
    string? SignedXmlSha256Hex,
    long? SignedXmlEvidenceId,
    int? LastHttpStatusCode,
    string? LastErrorCode,
    string? LastSafeMessage,
    int AttemptCount,
    DateTimeOffset? SubmittedAtUtc,
    DateTimeOffset? AcceptedAtUtc,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc);

public sealed record EInvoiceSubmissionPageView(
    IReadOnlyList<EInvoiceSubmissionView> Items,
    int TotalCount,
    int Page,
    int PageSize);

public sealed record EInvoiceDispatchResult(
    EInvoiceSubmissionView Submission,
    bool WasIdempotentHit,
    bool IsAccepted);

public sealed record JoFotaraGatewayRequest(
    long CompanyId,
    string EnvironmentKey,
    Uri EndpointUri,
    string CredentialKey,
    Guid InvoiceUuid,
    string InvoiceXmlBase64,
    string PayloadSha256Hex,
    Guid CorrelationId);

public sealed record JoFotaraGatewayResponse(
    int HttpStatusCode,
    string? ReportedStatus,
    string? ReturnedInvoiceUuid,
    string? QrCode,
    string? SignedInvoiceXmlBase64,
    string? ErrorCode,
    string? SafeMessage,
    bool IsMalformedPayload);

public sealed record EInvoiceDocumentLineData(
    int LineNo,
    string Description,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal Amount,
    long TaxCodeId,
    decimal TaxRatePercent,
    JoFotaraTaxCategoryCode TaxCategory,
    string? ExemptionReasonCode,
    string? ExemptionReasonText);

public sealed record EInvoiceDocumentContext(
    long CompanyId,
    long CustomerDocumentId,
    string DocumentNumber,
    DateOnly DocumentDate,
    string CurrencyCode,
    byte DocumentKind,
    byte Settlement,
    byte PricingBasis,
    byte Status,
    decimal GrossAmount,
    long? OriginalCustomerDocumentId,
    string? OriginalDocumentNumber,
    Guid? OriginalInvoiceUuid,
    JoFotaraSellerProfile Seller,
    JoFotaraBuyerProfile Buyer,
    IReadOnlyList<EInvoiceDocumentLineData> Lines);
