namespace LedgerFlow.Domain.Operations;

public enum OperationalRehearsalKind : byte
{
    BackupRestore = 1,
    UpgradeRollback = 2,
    DeploymentCutover = 3,
    DisasterRecoveryDrill = 4
}

public enum OperationalRehearsalOutcome : byte
{
    Passed = 1,
    Failed = 2
}

public enum OperationalSlaPolicyStatus : byte
{
    Active = 1,
    Archived = 2
}

public enum OperationalSlaComplianceStatus : byte
{
    Healthy = 1,
    Warning = 2,
    Breached = 3,
    Unconfigured = 4
}

public sealed class OperationsDomainException : Exception
{
    public OperationsDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public OperationsDomainException(string errorCode, string message, Exception innerException)
        : base(ValidateMessage(message), innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public string ErrorCode { get; }

    private static string ValidateMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return message;
    }
}

public sealed record OperationalRehearsalEvaluationInput(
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
    bool PrivacyReconciliationPassed);

public sealed record OperationalRehearsalEvaluationResult(
    OperationalRehearsalOutcome Outcome,
    IReadOnlyList<string> FailureReasons);

public sealed record OperationalSlaPolicyDefinition(
    int TargetRpoSeconds,
    int TargetRtoSeconds,
    int MaxBackupAgeHours,
    int RehearsalCadenceDays,
    int MaxDatabaseSizeMb,
    int MaxOutboxBacklogCount);

public sealed record OperationalSlaTelemetryInput(
    int? LastRehearsalAgeDays,
    int? LastMeasuredRpoSeconds,
    int? LastMeasuredRtoSeconds,
    int CurrentDatabaseSizeMb,
    int CurrentOutboxBacklogCount,
    int IntegrityIssueCount,
    bool SchemaCompatible,
    double? HoursSinceLastBackup = null);

public sealed record OperationalSlaEvaluationResult(
    OperationalSlaComplianceStatus Status,
    IReadOnlyList<string> Findings);
