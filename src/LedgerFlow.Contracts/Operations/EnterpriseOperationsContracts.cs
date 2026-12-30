namespace LedgerFlow.Contracts;

public sealed record OperationalReleaseHistoryItemResponse(
    long Id,
    long CompanyId,
    string ApplicationVersion,
    string ApiVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256Hex,
    DateTime InstalledAtUtc,
    long? InstalledByUserId,
    string? OperatorNotes);

public sealed record OperationalRehearsalRunResponse(
    long Id,
    long CompanyId,
    string RunCode,
    string Kind,
    string Outcome,
    string ApplicationVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256,
    int MeasuredRpoSeconds,
    int MeasuredRtoSeconds,
    int IntegrityIssueCount,
    decimal TrialBalanceDiff,
    decimal ArReconciliationDiff,
    decimal ApReconciliationDiff,
    bool DocumentRecoveryPassed,
    bool PrivacyReconciliationPassed,
    string EvidenceJson,
    string EvidenceSha256Hex,
    string? Notes,
    long RecordedByUserId,
    DateTime RecordedAtUtc,
    Guid CommandId);

public sealed record RecordOperationalRehearsalRequest(
    Guid CommandId,
    string Kind,
    string ApplicationVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ArtifactSha256,
    int MeasuredRpoSeconds,
    int MeasuredRtoSeconds,
    int IntegrityIssueCount,
    decimal TrialBalanceDiff,
    decimal ArReconciliationDiff,
    decimal ApReconciliationDiff,
    bool DocumentRecoveryPassed,
    bool PrivacyReconciliationPassed,
    string? Notes = null);

public sealed record OperationalSlaPolicyResponse(
    long Id,
    long CompanyId,
    string PolicyCode,
    string Status,
    int TargetRpoSeconds,
    int TargetRtoSeconds,
    int MaxBackupAgeHours,
    int RehearsalCadenceDays,
    int MaxDatabaseSizeMb,
    int MaxOutboxBacklogCount,
    string? Notes,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? UpdatedByUserId,
    DateTime? UpdatedAtUtc,
    Guid CommandId,
    string RowVersionBase64);

public sealed record UpsertOperationalSlaPolicyRequest(
    Guid CommandId,
    string PolicyCode,
    int TargetRpoSeconds,
    int TargetRtoSeconds,
    int MaxBackupAgeHours,
    int RehearsalCadenceDays,
    int MaxDatabaseSizeMb,
    int MaxOutboxBacklogCount,
    string? Notes = null,
    string? ExpectedRowVersionBase64 = null);

public sealed record ArchiveOperationalSlaPolicyRequest(
    string RowVersionBase64,
    string? Notes = null);

public sealed record EnterpriseHealthCapacityResponse(
    long CompanyId,
    bool DatabaseReachable,
    bool SchemaCompatible,
    string ExpectedSchemaVersion,
    string AppliedSchemaVersion,
    bool MaintenanceModeEnabled,
    int DatabaseSizeMb,
    int IntegrityIssueCount,
    int PendingOutboxCount,
    int FailedOutboxCount,
    long? LatestAuditSealSequenceNo,
    DateTime? LatestAuditSealUtc,
    OperationalReleaseHistoryItemResponse? LatestRelease,
    OperationalSlaPolicyResponse? ActiveSlaPolicy,
    int? LastPassedRehearsalAgeDays,
    int? LastMeasuredRpoSeconds,
    int? LastMeasuredRtoSeconds,
    string ComplianceStatus,
    IReadOnlyList<string> ComplianceFindings,
    bool ProductionDeploymentClaim,
    string DisclaimerEn,
    string DisclaimerAr,
    DateTime GeneratedAtUtc);

public sealed record GenerateOperationalDiagnosticsBundleRequest(
    Guid CommandId,
    string? Notes = null);

public sealed record OperationalDiagnosticsBundleSummaryResponse(
    long Id,
    long CompanyId,
    string BundleCode,
    string ApplicationVersion,
    string SchemaVersion,
    string GitCommitSha,
    string ComplianceStatus,
    string ManifestSha256Hex,
    string? Notes,
    long GeneratedByUserId,
    DateTime GeneratedAtUtc,
    Guid CommandId);

public sealed record OperationalDiagnosticsBundleDetailResponse(
    OperationalDiagnosticsBundleSummaryResponse Summary,
    string ManifestJson);

public sealed record OperationalDiagnosticsBundleVerificationResponse(
    long BundleId,
    long CompanyId,
    string BundleCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record OperationsPrintContextResponse(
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
    bool ProductionDeploymentClaim,
    string DisclaimerEn,
    string DisclaimerAr,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record OperationsRehearsalCertificatePrintModelResponse(
    OperationsPrintContextResponse Context,
    string Purpose,
    OperationalRehearsalRunResponse Rehearsal);

public sealed record OperationsReadinessSummaryPrintModelResponse(
    OperationsPrintContextResponse Context,
    string Purpose,
    EnterpriseHealthCapacityResponse HealthCapacity,
    IReadOnlyList<OperationalReleaseHistoryItemResponse> RecentReleases);
