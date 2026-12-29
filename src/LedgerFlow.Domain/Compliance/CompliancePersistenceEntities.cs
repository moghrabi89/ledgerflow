namespace LedgerFlow.Domain.Compliance;

public sealed class AuditChainSeal
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long SequenceNo { get; set; }
    public long FromAuditEventId { get; set; }
    public long ToAuditEventId { get; set; }
    public int EventCount { get; set; }
    public byte[] PreviousSealHashSha256 { get; set; } = [];
    public byte[] ChainRootSha256 { get; set; } = [];
    public byte[] SealHashSha256 { get; set; } = [];
    public long SealedByUserId { get; set; }
    public DateTime SealedAtUtc { get; set; }
    public string? Notes { get; set; }
    public Guid CommandId { get; set; }
}

public sealed class AuditEvidencePack
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PackCode { get; set; } = string.Empty;
    public long? FiscalYearId { get; set; }
    public DateTime FromUtc { get; set; }
    public DateTime ToUtc { get; set; }
    public int AuditEventCount { get; set; }
    public int SealCount { get; set; }
    public int FindingCount { get; set; }
    public int DocumentEvidenceCount { get; set; }
    public string ManifestJson { get; set; } = string.Empty;
    public byte[] ManifestSha256 { get; set; } = [];
    public long GeneratedByUserId { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
    public string? Notes { get; set; }
    public Guid CommandId { get; set; }
}

public sealed class ComplianceFinding
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string FindingCode { get; set; } = string.Empty;
    public byte Category { get; set; }
    public byte Severity { get; set; }
    public byte Status { get; set; }
    public string SubjectType { get; set; } = string.Empty;
    public long? SubjectId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string Details { get; set; } = string.Empty;
    public byte[] FingerprintSha256 { get; set; } = [];
    public DateTime DetectedAtUtc { get; set; }
    public long DetectedByUserId { get; set; }
    public long? AcknowledgedByUserId { get; set; }
    public DateTime? AcknowledgedAtUtc { get; set; }
    public string? ResolutionNotes { get; set; }
    public long? ResolvedByUserId { get; set; }
    public DateTime? ResolvedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class ComplianceAttestation
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string AttestationCode { get; set; } = string.Empty;
    public string CheckpointKey { get; set; } = string.Empty;
    public string ScopeDescription { get; set; } = string.Empty;
    public string AuthorityReference { get; set; } = string.Empty;
    public string AttestedBy { get; set; } = string.Empty;
    public DateOnly AttestedOn { get; set; }
    public DateOnly ValidUntil { get; set; }
    public byte Status { get; set; }
    public bool IsExternalProfessionalSignOff { get; set; }
    public string? ResidualRisks { get; set; }
    public long RecordedByUserId { get; set; }
    public DateTime RecordedAtUtc { get; set; }
    public long? RevokedByUserId { get; set; }
    public DateTime? RevokedAtUtc { get; set; }
    public string? RevocationReason { get; set; }
    public byte[] RowVersion { get; set; } = [];
}
