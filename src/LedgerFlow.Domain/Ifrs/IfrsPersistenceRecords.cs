namespace LedgerFlow.Domain.Ifrs;

public sealed class AccountingPolicyVersionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PolicyCode { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public byte Scope { get; set; }
    public byte EntityProfile { get; set; }
    public string StandardReference { get; set; } = string.Empty;
    public string StandardVersion { get; set; } = string.Empty;
    public int VersionNumber { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public string ApprovedTreatment { get; set; } = string.Empty;
    public string ReportMappingImpact { get; set; } = string.Empty;
    public string? ReviewerReference { get; set; }
    public byte Status { get; set; }
    public long? WorkflowApprovalRequestId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ActivatedByUserId { get; set; }
    public DateTimeOffset? ActivatedAtUtc { get; set; }
    public DateTimeOffset? SupersededAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ReportMappingVersionRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string MappingCode { get; set; } = string.Empty;
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public byte EntityProfile { get; set; }
    public int VersionNumber { get; set; }
    public DateOnly EffectiveFrom { get; set; }
    public DateOnly? EffectiveTo { get; set; }
    public byte Status { get; set; }
    public string? CompletenessSha256 { get; set; }
    public string? ReviewerReference { get; set; }
    public long? WorkflowApprovalRequestId { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public long? ActivatedByUserId { get; set; }
    public DateTimeOffset? ActivatedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ReportMappingLineRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ReportMappingVersionId { get; set; }
    public string LineCode { get; set; } = string.Empty;
    public byte StatementKind { get; set; }
    public string SectionCode { get; set; } = string.Empty;
    public int DisplayOrder { get; set; }
    public string NameEn { get; set; } = string.Empty;
    public string NameAr { get; set; } = string.Empty;
    public byte ExpectedAccountClass { get; set; }
    public bool IsContraAllowed { get; set; }
    public string LinkedPolicyCode { get; set; } = string.Empty;
}

public sealed class ReportAccountMappingRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long ReportMappingVersionId { get; set; }
    public long ReportMappingLineId { get; set; }
    public long AccountId { get; set; }
    public long MappedByUserId { get; set; }
    public DateTimeOffset MappedAtUtc { get; set; }
}

public sealed class IfrsAuthorityVerificationRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string AuthorityCode { get; set; } = string.Empty;
    public string SourceTitle { get; set; } = string.Empty;
    public string SourceReference { get; set; } = string.Empty;
    public DateTimeOffset VerifiedAtUtc { get; set; }
    public DateOnly NextReviewDueDate { get; set; }
    public bool HasConflict { get; set; }
    public string EvidenceReference { get; set; } = string.Empty;
    public bool PrIfrsApproved { get; set; }
    public string? PrIfrsReviewerReference { get; set; }
    public long RecordedByUserId { get; set; }
    public DateTimeOffset RecordedAtUtc { get; set; }
}

public sealed class Ifrs18ReadinessAssessmentRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long FiscalYearId { get; set; }
    public byte EntityProfile { get; set; }
    public byte Status { get; set; }
    public bool PresentationStructureReviewed { get; set; }
    public bool MpmInventoryReviewed { get; set; }
    public bool MappingDeltaReviewed { get; set; }
    public bool ComparativeImpactReviewed { get; set; }
    public bool TransitionPlanReviewed { get; set; }
    public string? ReviewerReference { get; set; }
    public string? Notes { get; set; }
    public long AssessedByUserId { get; set; }
    public DateTimeOffset AssessedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
