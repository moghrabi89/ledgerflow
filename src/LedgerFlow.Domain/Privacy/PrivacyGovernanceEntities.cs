namespace LedgerFlow.Domain.Privacy;

public sealed class PrivacyRetentionPolicy
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PolicyKey { get; set; } = string.Empty;
    public byte MinimumClassification { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public int RetentionDays { get; set; }
    public bool IsActive { get; set; } = true;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyGovernedRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RecordType { get; set; } = string.Empty;
    public long RecordId { get; set; }
    public byte Classification { get; set; }
    public long RetentionPolicyId { get; set; }
    public DateOnly RecordDate { get; set; }
    public DateOnly RetentionUntil { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyLegalHold
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PrivacyGovernedRecordId { get; set; }
    public string HoldKey { get; set; } = string.Empty;
    public string Reason { get; set; } = string.Empty;
    public DateTime PlacedAtUtc { get; set; }
    public long PlacedByUserId { get; set; }
    public DateTime? ReleasedAtUtc { get; set; }
    public long? ReleasedByUserId { get; set; }
    public string? ReleaseReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacySubjectRequest
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RequestKey { get; set; } = string.Empty;
    public byte RequestKind { get; set; }
    public string SubjectType { get; set; } = string.Empty;
    public long SubjectId { get; set; }
    public string RequestScope { get; set; } = string.Empty;
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime DueAtUtc { get; set; }
    public byte Status { get; set; }
    public string? DecisionReason { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? ReviewedByUserId { get; set; }
    public DateTime? ReviewedAtUtc { get; set; }
    public long? CompletedByUserId { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public string? CompletionReference { get; set; }
    public string? CompletionArtifactHashSha256 { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacySubjectRequestTarget
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PrivacySubjectRequestId { get; set; }
    public long PrivacyGovernedRecordId { get; set; }
}

public sealed class PrivacyNoticeVersion
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string NoticeKey { get; set; } = string.Empty;
    public string Version { get; set; } = string.Empty;
    public string ContentHashSha256 { get; set; } = string.Empty;
    public DateTime PublishedAtUtc { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyProcessingActivity
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string ActivityKey { get; set; } = string.Empty;
    public string ActivityName { get; set; } = string.Empty;
    public string Purpose { get; set; } = string.Empty;
    public string LegalBasisKey { get; set; } = string.Empty;
    public string DataCategorySummary { get; set; } = string.Empty;
    public string DataSubjectCategorySummary { get; set; } = string.Empty;
    public string? RecipientSummary { get; set; }
    public bool CrossBorderTransfer { get; set; }
    public string? TransferDestinationSummary { get; set; }
    public string SecurityMeasureSummary { get; set; } = string.Empty;
    public byte Classification { get; set; }
    public long RetentionPolicyId { get; set; }
    public long PrivacyNoticeVersionId { get; set; }
    public bool ConsentRequired { get; set; }
    public string ControllerName { get; set; } = string.Empty;
    public string ControllerContactReference { get; set; } = string.Empty;
    public string? ProcessorName { get; set; }
    public string? ProcessorContactReference { get; set; }
    public string? DpoName { get; set; }
    public string? DpoContactReference { get; set; }
    public byte RiskLevel { get; set; }
    public byte DpiaStatus { get; set; }
    public string? DpiaReference { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyConsentRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ProcessingActivityId { get; set; }
    public long PrivacyNoticeVersionId { get; set; }
    public string SubjectType { get; set; } = string.Empty;
    public long SubjectId { get; set; }
    public string EvidenceReference { get; set; } = string.Empty;
    public DateTime GrantedAtUtc { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime? WithdrawnAtUtc { get; set; }
    public long? WithdrawnByUserId { get; set; }
    public string? WithdrawalReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class PrivacyIncident
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string IncidentKey { get; set; } = string.Empty;
    public string Summary { get; set; } = string.Empty;
    public DateTime DiscoveredAtUtc { get; set; }
    public byte Status { get; set; }
    public byte? Severity { get; set; }
    public bool? SeriousHarmLikely { get; set; }
    public int? AffectedSubjectCount { get; set; }
    public string? AffectedDataSummary { get; set; }
    public string? MitigationSummary { get; set; }
    public DateTime? SubjectNotificationDueAtUtc { get; set; }
    public DateTime? AuthorityNotificationDueAtUtc { get; set; }
    public DateTime? SubjectsNotifiedAtUtc { get; set; }
    public string? SubjectNotificationReference { get; set; }
    public DateTime? AuthorityNotifiedAtUtc { get; set; }
    public string? AuthorityNotificationReference { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? AssessedByUserId { get; set; }
    public DateTime? AssessedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public long? ClosedByUserId { get; set; }
    public DateTime? ClosedAtUtc { get; set; }
    public string? ClosureReference { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
