namespace LedgerFlow.Contracts;

public sealed record IntegrationRuntimeStatusResponse(
    string SystemKey,
    string Environment,
    bool EndpointConfigured,
    string? BaseUri,
    int? TimeoutSeconds,
    bool CredentialConfigured,
    bool ConnectorRegistered,
    string? ConnectorContractVersion,
    bool WebhookConfigured,
    string? WebhookContractVersion,
    int? WebhookMaxPayloadBytes,
    int? WebhookAllowedClockSkewSeconds);

public sealed record IntegrationOutboxResponse(
    long Id,
    string SystemKey,
    string Operation,
    Guid CorrelationId,
    string ContractVersion,
    byte Status,
    int AttemptCount,
    int MaxAttempts,
    DateTime? NextAttemptAtUtc,
    bool RemoteAcknowledged,
    string? RemoteExternalId,
    string? LastFailureCode,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? DeadLetteredAtUtc);

public sealed record IntegrationExecutionResponse(
    string Status,
    long OutboxMessageId,
    int AttemptNumber,
    string? FailureKind,
    string? FailureCode,
    DateTime? NextAttemptAtUtc);

public sealed record IntegrationWebhookReceiptResponse(
    string Status,
    bool Duplicate,
    Guid CorrelationId);
