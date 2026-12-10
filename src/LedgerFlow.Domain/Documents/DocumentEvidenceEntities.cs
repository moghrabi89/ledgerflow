namespace LedgerFlow.Domain.Documents;

public sealed class DocumentEvidence
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long PrivacyGovernedRecordId { get; set; }
    public string DocumentType { get; set; } = string.Empty;
    public byte Classification { get; set; }
    public DateOnly RetentionUntil { get; set; }
    public int CurrentVersionNumber { get; set; } = 1;
    public long CreatedByUserId { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? DeletionRequestedAtUtc { get; set; }
    public long? DeletionRequestedByUserId { get; set; }
    public string? DeletionReason { get; set; }
    public DateTime? DeletedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class DocumentEvidenceVersion
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long DocumentEvidenceId { get; set; }
    public int VersionNumber { get; set; }
    public string FileName { get; set; } = string.Empty;
    public string ContentType { get; set; } = string.Empty;
    public long ContentLengthBytes { get; set; }
    public string ContentHashSha256 { get; set; } = string.Empty;
    public string StorageKey { get; set; } = string.Empty;
    public byte? MalwareScanStatus { get; set; }
    public string? MalwareScanEngine { get; set; }
    public string? MalwareScanSignatureVersion { get; set; }
    public DateTime? MalwareScannedAtUtc { get; set; }
    public long UploadedByUserId { get; set; }
    public DateTime UploadedAtUtc { get; set; }
}
