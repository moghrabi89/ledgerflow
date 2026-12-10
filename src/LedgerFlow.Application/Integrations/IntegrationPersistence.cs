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

    Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
        long companyId,
        long outboxMessageId,
        CancellationToken cancellationToken);
}
