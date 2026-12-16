namespace LedgerFlow.Domain.Integrations;

public enum IntegrationInboxStatus : byte
{
    Pending = 0,
    Processing = 1,
    Completed = 2,
    Rejected = 3,
    DeadLettered = 4
}

public enum IntegrationOutboxStatus : byte
{
    Pending = 0,
    InProgress = 1,
    Delivered = 2,
    DeadLettered = 3
}

public enum IntegrationAttemptOutcome : byte
{
    InProgress = 0,
    Delivered = 1,
    RetryableFailure = 2,
    PermanentFailure = 3
}

public sealed class IntegrationInboxMessage
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string SystemKey { get; set; } = string.Empty;
    public string ExternalId { get; set; } = string.Empty;
    public string IdentityKeySha256 { get; set; } = string.Empty;
    public Guid CorrelationId { get; set; }
    public int ContractMajor { get; set; }
    public int ContractMinor { get; set; }
    public byte[] Payload { get; set; } = [];
    public string PayloadHashSha256 { get; set; } = string.Empty;
    public byte Status { get; set; }
    public string? FailureCode { get; set; }
    public DateTime ReceivedAtUtc { get; set; }
    public DateTime? ProcessedAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class IntegrationOutboxMessage
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public string SystemKey { get; set; } = string.Empty;
    public string Operation { get; set; } = string.Empty;
    public string IdempotencyKeySha256 { get; set; } = string.Empty;
    public Guid CorrelationId { get; set; }
    public int ContractMajor { get; set; }
    public int ContractMinor { get; set; }
    public byte[] Payload { get; set; } = [];
    public string PayloadHashSha256 { get; set; } = string.Empty;
    public byte Status { get; set; }
    public int AttemptCount { get; set; }
    public int MaxAttempts { get; set; }
    public DateTime? NextAttemptAtUtc { get; set; }
    public bool RemoteAcknowledged { get; set; }
    public string? RemoteExternalId { get; set; }
    public byte? LastFailureKind { get; set; }
    public string? LastFailureCode { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime? LastAttemptAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public DateTime? DeadLetteredAtUtc { get; set; }
    public byte[] RowVersion { get; set; } = [];
}

public sealed class IntegrationDeliveryAttempt
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public long OutboxMessageId { get; set; }
    public int AttemptNumber { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime? CompletedAtUtc { get; set; }
    public byte Outcome { get; set; }
    public byte? FailureKind { get; set; }
    public string? FailureCode { get; set; }
    public bool RemoteAcknowledged { get; set; }
    public string? ResponseHashSha256 { get; set; }
    public string? RemoteExternalId { get; set; }
}

public sealed class IntegrationAuditRecord
{
    public long Id { get; set; }
    public long CompanyId { get; set; }
    public Guid CorrelationId { get; set; }
    public string SystemKey { get; set; } = string.Empty;
    public string EventType { get; set; } = string.Empty;
    public string SubjectType { get; set; } = string.Empty;
    public long? SubjectId { get; set; }
    public string? DetailHashSha256 { get; set; }
    public long? ActorUserId { get; set; }
    public DateTime OccurredAtUtc { get; set; }
}
