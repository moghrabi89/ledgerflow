using LedgerFlow.Domain.Compliance;

namespace LedgerFlow.Application.Compliance;

public sealed record ComplianceActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine = null);

public enum ComplianceOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record ComplianceIssue(
    string Code,
    string Message);

public static class ComplianceIssueCodes
{
    public const string ValidationFailed = "COMPLIANCE_VALIDATION_FAILED";
    public const string ResourceNotFound = "COMPLIANCE_RESOURCE_NOT_FOUND";
    public const string Conflict = "COMPLIANCE_CONFLICT";
    public const string ConcurrencyConflict = "COMPLIANCE_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "COMPLIANCE_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "COMPLIANCE_COMMAND_IN_PROGRESS";
    public const string NoUnsealedAuditEvents = "COMPLIANCE_NO_UNSEALED_AUDIT_EVENTS";
    public const string InvalidWindow = "COMPLIANCE_INVALID_WINDOW";
    public const string InvalidStatusTransition = "COMPLIANCE_INVALID_STATUS_TRANSITION";
    public const string FindingAlreadyResolved = "COMPLIANCE_FINDING_ALREADY_RESOLVED";
    public const string AttestationAlreadyRevoked = "COMPLIANCE_ATTESTATION_ALREADY_REVOKED";
    public const string InvalidFiscalYear = "COMPLIANCE_INVALID_FISCAL_YEAR";
    public const string DomainRuleViolation = "COMPLIANCE_DOMAIN_RULE_VIOLATION";
}

public sealed record ComplianceResult<T>(
    ComplianceOperationStatus Status,
    T? Value,
    IReadOnlyList<ComplianceIssue> Issues);

public sealed record AuditChainSealSnapshot(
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

public sealed record AuditChainVerificationSnapshot(
    long CompanyId,
    bool IsValid,
    int VerifiedSealCount,
    int TotalSealCount,
    long? LatestSealedAuditEventId,
    int UnsealedAuditEventCount,
    long? BrokenSequenceNo,
    string? FailureReason,
    DateTime VerifiedAtUtc);

public sealed record ComplianceFindingSnapshot(
    long Id,
    long CompanyId,
    string FindingCode,
    ComplianceFindingCategory Category,
    ComplianceFindingSeverity Severity,
    ComplianceFindingStatus Status,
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
    byte[] RowVersion);

public sealed record ComplianceScanSummarySnapshot(
    long CompanyId,
    DateTime ScannedAtUtc,
    int NewFindingsCreated,
    int ExistingOpenFindingsMatched,
    int TotalOpenFindings,
    int CriticalOpenCount,
    int HighOpenCount,
    int WarningOpenCount,
    int InfoOpenCount,
    IReadOnlyList<ComplianceFindingSnapshot> Findings);

public sealed record ComplianceCheckpointStatusSnapshot(
    string CheckpointKey,
    string Title,
    ComplianceCheckpointReadiness Readiness,
    bool IsActive,
    DateOnly? ValidUntil,
    string? AuthorityReference,
    string? AttestedBy,
    bool IsExternalProfessionalSignOff,
    string? Summary);

public sealed record ComplianceDashboardSnapshot(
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
    IReadOnlyList<ComplianceCheckpointStatusSnapshot> Checkpoints);

public sealed record ComplianceAttestationSnapshot(
    long Id,
    long CompanyId,
    string AttestationCode,
    string CheckpointKey,
    string ScopeDescription,
    string AuthorityReference,
    string AttestedBy,
    DateOnly AttestedOn,
    DateOnly ValidUntil,
    ComplianceAttestationStatus Status,
    bool IsExternalProfessionalSignOff,
    string? ResidualRisks,
    long RecordedByUserId,
    DateTime RecordedAtUtc,
    long? RevokedByUserId,
    DateTime? RevokedAtUtc,
    string? RevocationReason,
    byte[] RowVersion);

public sealed record AuditEvidencePackSummarySnapshot(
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

public sealed record AuditEvidencePackDetailSnapshot(
    AuditEvidencePackSummarySnapshot Summary,
    string ManifestJson);

public sealed record AuditEvidencePackVerificationSnapshot(
    long PackId,
    long CompanyId,
    string PackCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record SealAuditChainCommand(
    Guid CommandId,
    string? Notes = null);

public sealed record ComplianceFindingQuery(
    ComplianceFindingCategory? Category = null,
    ComplianceFindingSeverity? Severity = null,
    ComplianceFindingStatus? Status = null);

public sealed record RunComplianceScanCommand(
    DateTime? FromUtc = null,
    DateTime? ToUtc = null,
    string? Notes = null);

public sealed record AcknowledgeComplianceFindingCommand(
    string? Notes,
    byte[] ExpectedRowVersion);

public sealed record ResolveComplianceFindingCommand(
    string ResolutionNotes,
    byte[] ExpectedRowVersion);

public sealed record ComplianceAttestationQuery(
    string? CheckpointKey = null,
    ComplianceAttestationStatus? Status = null);

public sealed record RecordComplianceAttestationCommand(
    string CheckpointKey,
    string ScopeDescription,
    string AuthorityReference,
    string AttestedBy,
    DateOnly AttestedOn,
    DateOnly ValidUntil,
    bool IsExternalProfessionalSignOff,
    string? ResidualRisks = null);

public sealed record RevokeComplianceAttestationCommand(
    string RevocationReason,
    byte[] ExpectedRowVersion);

public sealed record GenerateAuditEvidencePackCommand(
    Guid CommandId,
    DateTime FromUtc,
    DateTime ToUtc,
    long? FiscalYearId = null,
    string? Notes = null);

public interface IAuditComplianceStore
{
    Task<IReadOnlyList<AuditChainSealSnapshot>> ListSealsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditChainSealSnapshot>> SealAuditChainAsync(
        ComplianceActor actor,
        SealAuditChainCommand command,
        CancellationToken cancellationToken);

    Task<AuditChainVerificationSnapshot> VerifyAuditChainAsync(
        long companyId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceScanSummarySnapshot>> RunComplianceScanAsync(
        ComplianceActor actor,
        RunComplianceScanCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ComplianceFindingSnapshot>> ListFindingsAsync(
        long companyId,
        ComplianceFindingQuery query,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceFindingSnapshot>> AcknowledgeFindingAsync(
        ComplianceActor actor,
        long findingId,
        AcknowledgeComplianceFindingCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceFindingSnapshot>> ResolveFindingAsync(
        ComplianceActor actor,
        long findingId,
        ResolveComplianceFindingCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceDashboardSnapshot> GetDashboardAsync(
        long companyId,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ComplianceAttestationSnapshot>> ListAttestationsAsync(
        long companyId,
        ComplianceAttestationQuery query,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceAttestationSnapshot>> RecordAttestationAsync(
        ComplianceActor actor,
        RecordComplianceAttestationCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceAttestationSnapshot>> RevokeAttestationAsync(
        ComplianceActor actor,
        long attestationId,
        RevokeComplianceAttestationCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AuditEvidencePackSummarySnapshot>> ListEvidencePacksAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<AuditEvidencePackDetailSnapshot?> GetEvidencePackAsync(
        long companyId,
        long packId,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GenerateEvidencePackAsync(
        ComplianceActor actor,
        GenerateAuditEvidencePackCommand command,
        CancellationToken cancellationToken);

    Task<AuditEvidencePackVerificationSnapshot?> VerifyEvidencePackAsync(
        long companyId,
        long packId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken);
}

public interface IAuditComplianceService
{
    Task<ComplianceResult<IReadOnlyList<AuditChainSealSnapshot>>> ListSealsAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditChainSealSnapshot>> SealAuditChainAsync(
        ComplianceActor actor,
        SealAuditChainCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditChainVerificationSnapshot>> VerifyAuditChainAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceScanSummarySnapshot>> RunComplianceScanAsync(
        ComplianceActor actor,
        RunComplianceScanCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<IReadOnlyList<ComplianceFindingSnapshot>>> ListFindingsAsync(
        ComplianceActor actor,
        ComplianceFindingQuery query,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceFindingSnapshot>> AcknowledgeFindingAsync(
        ComplianceActor actor,
        long findingId,
        AcknowledgeComplianceFindingCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceFindingSnapshot>> ResolveFindingAsync(
        ComplianceActor actor,
        long findingId,
        ResolveComplianceFindingCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceDashboardSnapshot>> GetDashboardAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken);

    Task<ComplianceResult<IReadOnlyList<ComplianceAttestationSnapshot>>> ListAttestationsAsync(
        ComplianceActor actor,
        ComplianceAttestationQuery query,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceAttestationSnapshot>> RecordAttestationAsync(
        ComplianceActor actor,
        RecordComplianceAttestationCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<ComplianceAttestationSnapshot>> RevokeAttestationAsync(
        ComplianceActor actor,
        long attestationId,
        RevokeComplianceAttestationCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<IReadOnlyList<AuditEvidencePackSummarySnapshot>>> ListEvidencePacksAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GetEvidencePackAsync(
        ComplianceActor actor,
        long packId,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GenerateEvidencePackAsync(
        ComplianceActor actor,
        GenerateAuditEvidencePackCommand command,
        CancellationToken cancellationToken);

    Task<ComplianceResult<AuditEvidencePackVerificationSnapshot>> VerifyEvidencePackAsync(
        ComplianceActor actor,
        long packId,
        CancellationToken cancellationToken);
}
