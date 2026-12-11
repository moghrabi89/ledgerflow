namespace LedgerFlow.Application.Integrations;

public enum IntegrationStateWriteStatus
{
    Recorded = 0,
    Duplicate = 1
}

public sealed record IntegrationStateWriteResult(
    IntegrationStateWriteStatus Status,
    long Id);

public sealed record IntegrationInboxWrite(
    long CompanyId,
    string SystemKey,
    string ExternalId,
    string IdentityKeySha256,
    Guid CorrelationId,
    IntegrationContractVersion ContractVersion,
    byte[] Payload,
    string PayloadHashSha256,
    DateTime ReceivedAtUtc);

public sealed record IntegrationOutboxWrite(
    long CompanyId,
    string SystemKey,
    string Operation,
    string IdempotencyKeySha256,
    Guid CorrelationId,
    IntegrationContractVersion ContractVersion,
    byte[] Payload,
    string PayloadHashSha256,
    int MaxAttempts,
    DateTime CreatedAtUtc);

public sealed record IntegrationDeliveryAttemptWrite(
    long CompanyId,
    long OutboxMessageId,
    int AttemptNumber,
    DateTime StartedAtUtc,
    DateTime? CompletedAtUtc,
    byte Outcome,
    byte? FailureKind,
    string? FailureCode,
    bool RemoteAcknowledged,
    string? ResponseHashSha256,
    string? RemoteExternalId);

public sealed record IntegrationAuditWrite(
    long CompanyId,
    Guid CorrelationId,
    string SystemKey,
    string EventType,
    string SubjectType,
    long? SubjectId,
    string? DetailHashSha256,
    long? ActorUserId,
    DateTime OccurredAtUtc);

public sealed record IntegrationOutboxSnapshot(
    long Id,
    long CompanyId,
    string SystemKey,
    string Operation,
    string IdempotencyKeySha256,
    Guid CorrelationId,
    IntegrationContractVersion ContractVersion,
    string PayloadHashSha256,
    byte Status,
    int AttemptCount,
    int MaxAttempts,
    DateTime? NextAttemptAtUtc,
    bool RemoteAcknowledged,
    string? RemoteExternalId,
    byte? LastFailureKind,
    string? LastFailureCode,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? DeadLetteredAtUtc);

public enum IntegrationOutboxStartStatus
{
    Started = 0,
    NotFound = 1,
    NotReady = 2,
    Terminal = 3
}

public sealed record IntegrationOutboxDispatch(
    long Id,
    long CompanyId,
    string SystemKey,
    string Operation,
    string IdempotencyKeySha256,
    Guid CorrelationId,
    IntegrationContractVersion ContractVersion,
    byte[] Payload,
    string PayloadHashSha256,
    int AttemptNumber,
    int MaxAttempts);

public sealed record IntegrationOutboxStartResult(
    IntegrationOutboxStartStatus Status,
    IntegrationOutboxDispatch? Dispatch);

public enum IntegrationOutboxCompletionKind
{
    Delivered = 0,
    RetryableFailure = 1,
    PermanentFailure = 2
}

public sealed record IntegrationOutboxCompletion(
    long CompanyId,
    long OutboxMessageId,
    int AttemptNumber,
    DateTime CompletedAtUtc,
    IntegrationOutboxCompletionKind Kind,
    IntegrationFailureKind? FailureKind,
    string? FailureCode,
    bool RemoteAcknowledged,
    string? RemoteExternalId,
    string? ResponseHashSha256,
    DateTime? NextAttemptAtUtc);

public enum IntegrationOutboxCompletionStatus
{
    Applied = 0,
    NotFound = 1,
    Conflict = 2
}

public interface IIntegrationStateStore
{
    Task<IntegrationStateWriteResult> TryAddInboxAsync(
        IntegrationInboxWrite message,
        CancellationToken cancellationToken);

    Task<IntegrationStateWriteResult> TryEnqueueOutboxAsync(
        IntegrationOutboxWrite message,
        CancellationToken cancellationToken);

    Task<IntegrationStateWriteResult> TryAppendAttemptAsync(
        IntegrationDeliveryAttemptWrite attempt,
        CancellationToken cancellationToken);

    Task<long> AppendAuditAsync(
        IntegrationAuditWrite record,
        CancellationToken cancellationToken);

    Task<IntegrationOutboxStartResult> TryStartOutboxAttemptAsync(
        long companyId,
        long outboxMessageId,
        DateTime startedAtUtc,
        CancellationToken cancellationToken);

    Task<IntegrationOutboxCompletionStatus> CompleteOutboxAttemptAsync(
        IntegrationOutboxCompletion completion,
        CancellationToken cancellationToken);

    Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
        long companyId,
        long outboxMessageId,
        CancellationToken cancellationToken);
}
