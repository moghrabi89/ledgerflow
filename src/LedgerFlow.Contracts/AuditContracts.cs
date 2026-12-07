namespace LedgerFlow.Contracts;

public sealed record AuditEventResponse(
    long Id,
    long? UserId,
    string EventType,
    string EntityType,
    long? EntityId,
    string? DocumentNo,
    DateTime OccurredAtUtc,
    string? ClientMachine,
    Guid CorrelationId,
    string? Reason,
    string? BeforeJson,
    string? AfterJson);

public sealed record AuditEventPageResponse(
    IReadOnlyList<AuditEventResponse> Items,
    long? NextBeforeId);
