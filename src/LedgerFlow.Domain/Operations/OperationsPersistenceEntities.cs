namespace LedgerFlow.Domain.Operations;

public sealed class OperationalRehearsalRun
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string RunCode { get; set; } = string.Empty;
    public byte Kind { get; set; }
    public byte Outcome { get; set; }
    public string ApplicationVersion { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public string GitCommitSha { get; set; } = string.Empty;
    public string ArtifactSha256 { get; set; } = string.Empty;
    public int MeasuredRpoSeconds { get; set; }
    public int MeasuredRtoSeconds { get; set; }
    public int IntegrityIssueCount { get; set; }
    public decimal TrialBalanceDiff { get; set; }
    public decimal ArReconciliationDiff { get; set; }
    public decimal ApReconciliationDiff { get; set; }
    public bool DocumentRecoveryPassed { get; set; }
    public bool PrivacyReconciliationPassed { get; set; }
    public string EvidenceJson { get; set; } = string.Empty;
    public byte[] EvidenceSha256 { get; set; } = [];
    public string? Notes { get; set; }
    public long RecordedByUserId { get; set; }
    public DateTime RecordedAtUtc { get; set; }
    public Guid CommandId { get; set; }
}

public sealed class OperationalSlaPolicy
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string PolicyCode { get; set; } = string.Empty;
    public byte Status { get; set; }
    public int TargetRpoSeconds { get; set; }
    public int TargetRtoSeconds { get; set; }
    public int MaxBackupAgeHours { get; set; }
    public int RehearsalCadenceDays { get; set; }
    public int MaxDatabaseSizeMb { get; set; }
    public int MaxOutboxBacklogCount { get; set; }
    public string? Notes { get; set; }
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? UpdatedByUserId { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public Guid CommandId { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class OperationalDiagnosticsBundle
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string BundleCode { get; set; } = string.Empty;
    public string ApplicationVersion { get; set; } = string.Empty;
    public string SchemaVersion { get; set; } = string.Empty;
    public string GitCommitSha { get; set; } = string.Empty;
    public byte ComplianceStatus { get; set; }
    public string ManifestJson { get; set; } = string.Empty;
    public byte[] ManifestSha256 { get; set; } = [];
    public string? Notes { get; set; }
    public long GeneratedByUserId { get; set; }
    public DateTime GeneratedAtUtc { get; set; }
    public Guid CommandId { get; set; }
}
