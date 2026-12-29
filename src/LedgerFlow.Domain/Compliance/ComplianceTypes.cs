namespace LedgerFlow.Domain.Compliance;

public enum ComplianceFindingCategory : byte
{
    AuditGap = 1,
    SegregationOfDuties = 2,
    WorkflowOverride = 3,
    PeriodReopenAnomaly = 4,
    AuthorityFreshness = 5,
    SubledgerReconciliation = 6
}

public enum ComplianceFindingSeverity : byte
{
    Info = 1,
    Warning = 2,
    High = 3,
    Critical = 4
}

public enum ComplianceFindingStatus : byte
{
    Open = 1,
    Acknowledged = 2,
    Resolved = 3
}

public enum ComplianceAttestationStatus : byte
{
    Active = 1,
    Revoked = 2
}

public enum ComplianceCheckpointReadiness : byte
{
    NotConfigured = 0,
    PendingProfessionalReview = 1,
    ExpiringSoon = 2,
    Expired = 3,
    ReadyWithAttestation = 4
}

public sealed class ComplianceDomainException : Exception
{
    public ComplianceDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public ComplianceDomainException(string errorCode, string message, Exception innerException)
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

public sealed record AuditEventCanonicalPayload(
    long AuditEventId,
    long CompanyId,
    long? UserId,
    string EventType,
    string EntityType,
    long? EntityId,
    string? DocumentNo,
    DateTime OccurredAtUtc,
    Guid CorrelationId,
    string? Reason,
    string? BeforeJson,
    string? AfterJson);

public sealed record AuditChainSealComputation(
    byte[] ChainRootSha256,
    byte[] SealHashSha256);

public sealed record AuditChainVerificationEntry(
    long SequenceNo,
    long FromAuditEventId,
    long ToAuditEventId,
    int EventCount,
    byte[] PreviousSealHashSha256,
    byte[] ChainRootSha256,
    byte[] SealHashSha256);

public sealed record AuditChainVerificationResult(
    bool IsValid,
    int VerifiedSealCount,
    long? BrokenSequenceNo,
    string? FailureReason);

public sealed record ComplianceAttestationInput(
    string CheckpointKey,
    string ScopeDescription,
    string AuthorityReference,
    string AttestedBy,
    DateOnly AttestedOn,
    DateOnly ValidUntil,
    bool IsExternalProfessionalSignOff);

public sealed record ToxicPermissionPair(
    string PermissionA,
    string PermissionB,
    string RuleCode,
    string Rationale);
