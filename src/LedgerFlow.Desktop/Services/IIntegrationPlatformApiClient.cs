using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IIntegrationPlatformApiClient
{
    void SetAccessToken(string? token);

    Task<IntegrationRuntimeStatusResponse> GetRuntimeStatusAsync(
        string systemKey,
        CancellationToken cancellationToken = default);

    Task<IntegrationOutboxResponse> GetOutboxMessageAsync(
        long outboxMessageId,
        CancellationToken cancellationToken = default);

    Task<IntegrationExecutionResponse> ExecuteOutboxMessageAsync(
        long outboxMessageId,
        CancellationToken cancellationToken = default);
}
