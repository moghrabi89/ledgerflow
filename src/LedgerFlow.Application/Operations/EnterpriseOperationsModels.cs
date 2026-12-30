using LedgerFlow.Domain.Operations;

namespace LedgerFlow.Application.Operations;

public sealed record OperationsActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTimeOffset OccurredAtUtc,
    string? ClientMachine = null);

public enum OperationsOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5
}

public sealed record OperationsIssue(
    string Code,
    string Message);

public static class OperationsIssueCodes
{
    public const string ValidationFailed = "OPERATIONS_VALIDATION_FAILED";
    public const string ResourceNotFound = "OPERATIONS_RESOURCE_NOT_FOUND";
    public const string Conflict = "OPERATIONS_CONFLICT";
    public const string ConcurrencyConflict = "OPERATIONS_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "OPERATIONS_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgress = "OPERATIONS_COMMAND_IN_PROGRESS";
    public const string PolicyAlreadyArchived = "OPERATIONS_POLICY_ALREADY_ARCHIVED";
    public const string DomainRuleViolation = "OPERATIONS_DOMAIN_RULE_VIOLATION";
}

public sealed record OperationsResult<T>(
    OperationsOperationStatus Status,
    T? Value,
    IReadOnlyList<OperationsIssue> Issues);

public sealed record OperationalReleaseHistoryItem(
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

public sealed record OperationalRehearsalRunSnapshot(
    long Id,
    long CompanyId,
    string RunCode,
    OperationalRehearsalKind Kind,
    OperationalRehearsalOutcome Outcome,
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

public sealed record OperationalSlaPolicySnapshot(
    long Id,
    long CompanyId,
    string PolicyCode,
    OperationalSlaPolicyStatus Status,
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
    byte[] RowVersion);

public sealed record EnterpriseHealthCapacitySnapshot(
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
    OperationalReleaseHistoryItem? LatestRelease,
    OperationalSlaPolicySnapshot? ActiveSlaPolicy,
    int? LastPassedRehearsalAgeDays,
    int? LastMeasuredRpoSeconds,
    int? LastMeasuredRtoSeconds,
    OperationalSlaComplianceStatus ComplianceStatus,
    IReadOnlyList<string> ComplianceFindings,
    bool ProductionDeploymentClaim,
    string DisclaimerEn,
    string DisclaimerAr,
    DateTime GeneratedAtUtc);

public sealed record OperationalDiagnosticsBundleSummarySnapshot(
    long Id,
    long CompanyId,
    string BundleCode,
    string ApplicationVersion,
    string SchemaVersion,
    string GitCommitSha,
    OperationalSlaComplianceStatus ComplianceStatus,
    string ManifestSha256Hex,
    string? Notes,
    long GeneratedByUserId,
    DateTime GeneratedAtUtc,
    Guid CommandId);

public sealed record OperationalDiagnosticsBundleDetailSnapshot(
    OperationalDiagnosticsBundleSummarySnapshot Summary,
    string ManifestJson);

public sealed record OperationalDiagnosticsBundleVerificationSnapshot(
    long BundleId,
    long CompanyId,
    string BundleCode,
    bool IsManifestHashValid,
    string ExpectedManifestSha256Hex,
    string ComputedManifestSha256Hex,
    DateTime VerifiedAtUtc,
    string? FailureReason);

public sealed record OperationalRehearsalQuery(
    OperationalRehearsalKind? Kind = null,
    OperationalRehearsalOutcome? Outcome = null);

public sealed record RecordOperationalRehearsalCommand(
    Guid CommandId,
    OperationalRehearsalKind Kind,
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

public sealed record OperationalSlaPolicyQuery(
    OperationalSlaPolicyStatus? Status = null);

public sealed record UpsertOperationalSlaPolicyCommand(
    Guid CommandId,
    string PolicyCode,
    int TargetRpoSeconds,
    int TargetRtoSeconds,
    int MaxBackupAgeHours,
    int RehearsalCadenceDays,
    int MaxDatabaseSizeMb,
    int MaxOutboxBacklogCount,
    string? Notes = null,
    byte[]? ExpectedRowVersion = null);

public sealed record ArchiveOperationalSlaPolicyCommand(
    byte[] ExpectedRowVersion,
    string? Notes = null);

public sealed record GenerateOperationalDiagnosticsBundleCommand(
    Guid CommandId,
    string? Notes = null);

public interface IEnterpriseOperationsStore
{
    Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
        long companyId,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OperationalReleaseHistoryItem>> ListReleaseHistoryAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OperationalRehearsalRunSnapshot>> ListRehearsalsAsync(
        long companyId,
        OperationalRehearsalQuery query,
        CancellationToken cancellationToken);

    Task<OperationalRehearsalRunSnapshot?> GetRehearsalAsync(
        long companyId,
        long rehearsalId,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
        OperationsActor actor,
        RecordOperationalRehearsalCommand command,
        OperationalRehearsalEvaluationResult evaluation,
        string canonicalEvidenceJson,
        byte[] evidenceSha256,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OperationalSlaPolicySnapshot>> ListSlaPoliciesAsync(
        long companyId,
        OperationalSlaPolicyQuery query,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
        OperationsActor actor,
        UpsertOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
        OperationsActor actor,
        long policyId,
        ArchiveOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>> ListDiagnosticsBundlesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<OperationalDiagnosticsBundleDetailSnapshot?> GetDiagnosticsBundleAsync(
        long companyId,
        long bundleId,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
        OperationsActor actor,
        GenerateOperationalDiagnosticsBundleCommand command,
        CancellationToken cancellationToken);

    Task<OperationalDiagnosticsBundleVerificationSnapshot?> VerifyDiagnosticsBundleAsync(
        long companyId,
        long bundleId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken);
}

public interface IEnterpriseOperationsService
{
    Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
        OperationsActor actor,
        CancellationToken cancellationToken);

    Task<OperationsResult<IReadOnlyList<OperationalReleaseHistoryItem>>> ListReleaseHistoryAsync(
        OperationsActor actor,
        CancellationToken cancellationToken);

    Task<OperationsResult<IReadOnlyList<OperationalRehearsalRunSnapshot>>> ListRehearsalsAsync(
        OperationsActor actor,
        OperationalRehearsalQuery query,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalRehearsalRunSnapshot>> GetRehearsalAsync(
        OperationsActor actor,
        long rehearsalId,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
        OperationsActor actor,
        RecordOperationalRehearsalCommand command,
        CancellationToken cancellationToken);

    Task<OperationsResult<IReadOnlyList<OperationalSlaPolicySnapshot>>> ListSlaPoliciesAsync(
        OperationsActor actor,
        OperationalSlaPolicyQuery query,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
        OperationsActor actor,
        UpsertOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
        OperationsActor actor,
        long policyId,
        ArchiveOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken);

    Task<OperationsResult<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>>> ListDiagnosticsBundlesAsync(
        OperationsActor actor,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GetDiagnosticsBundleAsync(
        OperationsActor actor,
        long bundleId,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
        OperationsActor actor,
        GenerateOperationalDiagnosticsBundleCommand command,
        CancellationToken cancellationToken);

    Task<OperationsResult<OperationalDiagnosticsBundleVerificationSnapshot>> VerifyDiagnosticsBundleAsync(
        OperationsActor actor,
        long bundleId,
        CancellationToken cancellationToken);
}
