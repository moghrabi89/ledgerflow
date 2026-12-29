namespace LedgerFlow.Contracts;

public sealed record SealAuditChainRequest(
    Guid CommandId,
    string? Notes = null);

public sealed record AuditChainSealResponse(
    long Id,
    long CompanyId,
    long SequenceNo,
    long FromAuditEventId,
    long ToAuditEventId,
    int EventCount,
    string PreviousSealHashSha256Hex,
    string ChainRootSha256Hex,
    string SealHashSha256Hex,
    long SealedByUserId,
    DateTime SealedAtUtc,
    string? Notes,
    Guid CommandId);

public sealed record AuditChainVerificationResponse(
    long CompanyId,
    bool IsValid,
    int VerifiedSealCount,
    int TotalSealCount,
    long? LatestSealedAuditEventId,
    int UnsealedAuditEventCount,
    long? BrokenSequenceNo,
    string? FailureReason,
    DateTime VerifiedAtUtc);

public sealed record RunComplianceScanRequest(
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? Notes = null);

public sealed record ComplianceFindingResponse(
    long Id,
    long CompanyId,
    string FindingCode,
    string Category,
    string Severity,
    string Status,
    string SubjectType,
    long? SubjectId,
    string Title,
    string Details,
    string FingerprintSha256Hex,
    DateTime DetectedAtUtc,
    long DetectedByUserId,
    long? AcknowledgedByUserId,
    DateTime? AcknowledgedAtUtc,
    string? ResolutionNotes,
    long? ResolvedByUserId,
    DateTime? ResolvedAtUtc,
    string RowVersionBase64);

public sealed record ComplianceScanSummaryResponse(
    long CompanyId,
    DateTime ScannedAtUtc,
    int NewFindingsCreated,
    int ExistingOpenFindingsMatched,
    int TotalOpenFindings,
    int CriticalOpenCount,
    int HighOpenCount,
    int WarningOpenCount,
    int InfoOpenCount,
    IReadOnlyList<ComplianceFindingResponse> Findings);

public sealed record AcknowledgeComplianceFindingRequest(
    string? Notes,
    string RowVersionBase64);

public sealed record ResolveComplianceFindingRequest(
    string ResolutionNotes,
    string RowVersionBase64);

public sealed record ComplianceCheckpointStatusResponse(
    string CheckpointKey,
    string Title,
    string Readiness,
    bool IsActive,
    DateOnly? ValidUntil,
    string? AuthorityReference,
    string? AttestedBy,
    bool IsExternalProfessionalSignOff,
    string? Summary);

public sealed record ComplianceDashboardResponse(
    long CompanyId,
    DateTime GeneratedAtUtc,
    DateOnly EvaluationDate,
    int TotalAuditSeals,
    long? LatestSealSequenceNo,
    DateTime? LatestSealedAtUtc,
    int UnsealedAuditEventCount,
    int OpenFindingsCount,
    int AcknowledgedFindingsCount,
    int ResolvedFindingsCount,
    int CriticalOpenFindingsCount,
    int HighOpenFindingsCount,
    int ActiveAttestationsCount,
    int ExpiringAttestationsCount,
    int ExpiredAttestationsCount,
    int ActiveRetentionPoliciesCount,
    int ActiveLegalHoldsCount,
    int EvidencePacksCount,
    int DocumentEvidenceVersionsCount,
    IReadOnlyList<ComplianceCheckpointStatusResponse> Checkpoints);

public sealed record ComplianceAttestationResponse(
    long Id,
    long CompanyId,
    string AttestationCode,
    string CheckpointKey,
    string ScopeDescription,
    string AuthorityReference,
    string AttestedBy,
    DateOnly AttestedOn,
    DateOnly ValidUntil,
    string Status,
    bool IsExternalProfessionalSignOff,
    string? ResidualRisks,
    long RecordedByUserId,
    DateTime RecordedAtUtc,
    long? RevokedByUserId,
    DateTime? RevokedAtUtc,
    string? RevocationReason,
    string RowVersionBase64);

public sealed record RecordComplianceAttestationRequest(
    string CheckpointKey,
    string ScopeDescription,
    string AuthorityReference,
    string AttestedBy,
    DateOnly AttestedOn,
    DateOnly ValidUntil,
    bool IsExternalProfessionalSignOff,
    string? ResidualRisks = null);

public sealed record RevokeComplianceAttestationRequest(
    string RevocationReason,
    string RowVersionBase64);

public sealed record AuditEvidencePackSummaryResponse(
    long Id,
    long CompanyId,
    string PackCode,
    long? FiscalYearId,
    DateTime FromUtc,
    DateTime ToUtc,
    int AuditEventCount,
    int SealCount,
    int FindingCount,
    int DocumentEvidenceCount,
    string ManifestSha256Hex,
    long GeneratedByUserId,
    DateTime GeneratedAtUtc,
    string? Notes,
    Guid CommandId);

public sealed record AuditEvidencePackDetailResponse(
    AuditEvidencePackSummaryResponse Summary,
    string ManifestJson);

public sealed record GenerateAuditEvidencePackRequest(
    Guid CommandId,
    DateTime FromUtc,
    DateTime ToUtc,
    long? FiscalYearId = null,
    string? Notes = null);

public sealed record AuditEvidencePackVerificationResponse(
    long PackId,
    long CompanyId,
    string PackCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record CompliancePrintContextResponse(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string DocumentType,
    string TitleEn,
    string TitleAr,
    DateTime GeneratedAtUtc,
    long GeneratedByUserId,
    bool IsOfficial,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record ComplianceExecutivePrintModelResponse(
    CompliancePrintContextResponse Context,
    string Purpose,
    ComplianceDashboardResponse Dashboard,
    IReadOnlyList<ComplianceFindingResponse> OpenFindings,
    IReadOnlyList<ComplianceAttestationResponse> ActiveAttestations);

public sealed record ComplianceEvidencePackPrintModelResponse(
    CompliancePrintContextResponse Context,
    string Purpose,
    AuditEvidencePackSummaryResponse PackSummary,
    AuditEvidencePackVerificationResponse Verification);
