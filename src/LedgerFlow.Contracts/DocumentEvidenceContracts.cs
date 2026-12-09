namespace LedgerFlow.Contracts.Documents;

public sealed record DocumentEvidenceVersionResponse(
    long Id,
    int VersionNumber,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    string ContentHashSha256,
    string? MalwareScanEngine,
    string? MalwareScanSignatureVersion,
    DateTime? MalwareScannedAtUtc,
    DateTime UploadedAtUtc);

public sealed record DocumentEvidenceResponse(
    long Id,
    string RecordType,
    long RecordId,
    string DocumentType,
    byte Classification,
    DateOnly RetentionUntil,
    int CurrentVersionNumber,
    DocumentEvidenceVersionResponse LatestVersion,
    string RowVersion);

public sealed record DocumentEvidencePolicyResponse(
    string RecordType,
    long RecordId,
    byte Classification,
    DateOnly RetentionUntil);


public sealed record DeleteDocumentEvidenceRequest(
    string Reason,
    string RowVersion);
