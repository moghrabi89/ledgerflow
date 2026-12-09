namespace LedgerFlow.Contracts.Privacy;

public sealed record CreatePrivacyRetentionPolicyRequest(
    string PolicyKey,
    byte MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays);

public sealed record PrivacyRetentionPolicyResponse(
    long Id,
    string PolicyKey,
    byte MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays,
    bool IsActive,
    string RowVersion);

public sealed record PlacePrivacyLegalHoldRequest(
    long PrivacyGovernedRecordId,
    string HoldKey,
    string Reason);

public sealed record ReleasePrivacyLegalHoldRequest(
    string Reason,
    string RowVersion);

public sealed record PrivacyLegalHoldResponse(
    long Id,
    long PrivacyGovernedRecordId,
    string HoldKey,
    string Reason,
    DateTime PlacedAtUtc,
    DateTime? ReleasedAtUtc,
    string? ReleaseReason,
    string RowVersion);

public sealed record CreatePrivacyNoticeVersionRequest(
    string NoticeKey,
    string Version,
    string ContentHashSha256,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record PrivacyNoticeVersionResponse(
    long Id,
    string NoticeKey,
    string Version,
    string ContentHashSha256,
    DateTime PublishedAtUtc,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string RowVersion);

public sealed record CreatePrivacyProcessingActivityRequest(
    string ActivityKey,
    string ActivityName,
    string Purpose,
    string LegalBasisKey,
    string DataCategorySummary,
    string DataSubjectCategorySummary,
    string? RecipientSummary,
    bool CrossBorderTransfer,
    string? TransferDestinationSummary,
    string SecurityMeasureSummary,
    byte Classification,
    long RetentionPolicyId,
    long PrivacyNoticeVersionId,
    bool ConsentRequired,
    string ControllerName,
    string ControllerContactReference,
    string? ProcessorName,
    string? ProcessorContactReference,
    string? DpoName,
    string? DpoContactReference,
    byte RiskLevel,
    byte DpiaStatus,
    string? DpiaReference,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo);

public sealed record PrivacyProcessingActivityResponse(
    long Id,
    string ActivityKey,
    string ActivityName,
    string Purpose,
    string LegalBasisKey,
    string DataCategorySummary,
    string DataSubjectCategorySummary,
    string? RecipientSummary,
    bool CrossBorderTransfer,
    string? TransferDestinationSummary,
    string SecurityMeasureSummary,
    byte Classification,
    long RetentionPolicyId,
    long PrivacyNoticeVersionId,
    bool ConsentRequired,
    string ControllerName,
    string ControllerContactReference,
    string? ProcessorName,
    string? ProcessorContactReference,
    string? DpoName,
    string? DpoContactReference,
    byte RiskLevel,
    byte DpiaStatus,
    string? DpiaReference,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string RowVersion);

public sealed record GrantPrivacyConsentRequest(
    long ProcessingActivityId,
    long PrivacyNoticeVersionId,
    string SubjectType,
    long SubjectId,
    string EvidenceReference);

public sealed record WithdrawPrivacyConsentRequest(
    string Reason,
    string RowVersion);

public sealed record PrivacyConsentResponse(
    long Id,
    long ProcessingActivityId,
    long PrivacyNoticeVersionId,
    string SubjectType,
    long SubjectId,
    string EvidenceReference,
    DateTime GrantedAtUtc,
    DateTime? WithdrawnAtUtc,
    string? WithdrawalReason,
    string RowVersion);
