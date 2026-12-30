using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class IntegrationPlatformViewModelTests
{
    [Fact]
    public async Task LoadRuntimeStatusPopulatesConnectorSummaryAndCollection()
    {
        var client = new RecordingIntegrationPlatformApiClient();
        var viewModel = new IntegrationPlatformViewModel(client)
        {
            SystemKeyInput = "BANK.API"
        };

        await viewModel.LoadRuntimeStatusAsync(TestContext.Current.CancellationToken);

        Assert.Single(client.RequestedStatusSystemKeys);
        Assert.Equal("BANK.API", client.RequestedStatusSystemKeys[0]);
        Assert.NotNull(viewModel.RuntimeStatus);
        Assert.Equal("BANK.API", viewModel.SystemKeyDisplay);
        Assert.Equal("Production", viewModel.EnvironmentDisplay);
        Assert.Equal("Ready", viewModel.ReadinessStateDisplay);
        Assert.True(viewModel.EndpointConfigured);
        Assert.True(viewModel.CredentialConfigured);
        Assert.True(viewModel.ConnectorRegistered);
        Assert.True(viewModel.WebhookConfigured);
        Assert.Equal("30", viewModel.TimeoutSecondsDisplay);
        Assert.Single(viewModel.InspectedConnectors);
        Assert.Equal("IntPlatStatusLoaded", viewModel.LastStatusResourceKey);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task LoadOutboxAndExecuteOutboxUpdatesHistoryAndRefreshesOutboxSnapshot()
    {
        var client = new RecordingIntegrationPlatformApiClient();
        var viewModel = new IntegrationPlatformViewModel(client)
        {
            OutboxMessageIdInput = "42"
        };

        await viewModel.LoadOutboxMessageAsync(TestContext.Current.CancellationToken);

        Assert.NotNull(viewModel.CurrentOutboxMessage);
        Assert.Equal(42, viewModel.CurrentOutboxMessage.Id);
        Assert.Equal("Pending", viewModel.CurrentOutboxMessage.StatusDisplay);
        Assert.Equal("IntPlatOutboxLoaded", viewModel.LastStatusResourceKey);

        await viewModel.ExecuteOutboxMessageAsync(TestContext.Current.CancellationToken);

        Assert.Single(client.ExecutedOutboxIds);
        Assert.Equal(42, client.ExecutedOutboxIds[0]);
        Assert.NotNull(viewModel.LastExecution);
        Assert.Equal("Delivered", viewModel.LastExecution.Status);
        Assert.Single(viewModel.ExecutionHistory);
        Assert.Single(viewModel.InspectedOutboxMessages);
        Assert.Equal("Delivered", viewModel.CurrentOutboxMessage.StatusDisplay);
        Assert.True(viewModel.CurrentOutboxMessage.RemoteAcknowledged);
        Assert.Equal("IntPlatOutboxExecuted", viewModel.LastStatusResourceKey);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task InvalidInputsDoNotInvokeApiClient()
    {
        var client = new RecordingIntegrationPlatformApiClient();
        var viewModel = new IntegrationPlatformViewModel(client)
        {
            SystemKeyInput = "   ",
            OutboxMessageIdInput = "-5"
        };

        await viewModel.LoadRuntimeStatusAsync(TestContext.Current.CancellationToken);
        Assert.Empty(client.RequestedStatusSystemKeys);
        Assert.Equal("IntPlatSystemKeyRequired", viewModel.LastStatusResourceKey);

        await viewModel.LoadOutboxMessageAsync(TestContext.Current.CancellationToken);
        Assert.Empty(client.RequestedOutboxIds);
        Assert.Equal("IntPlatOutboxIdInvalid", viewModel.LastStatusResourceKey);

        await viewModel.ExecuteOutboxMessageAsync(TestContext.Current.CancellationToken);
        Assert.Empty(client.ExecutedOutboxIds);
        Assert.Equal("IntPlatOutboxIdInvalid", viewModel.LastStatusResourceKey);
    }

    [Fact]
    public async Task ServerErrorIsCapturedWithoutThrowingAndResetsBusyState()
    {
        var client = new RecordingIntegrationPlatformApiClient
        {
            FailWithStatus = HttpStatusCode.Forbidden,
            FailProblemCode = "INTEGRATION_PERMISSION_DENIED"
        };
        var viewModel = new IntegrationPlatformViewModel(client)
        {
            SystemKeyInput = "BANK.API"
        };

        await viewModel.LoadRuntimeStatusAsync(TestContext.Current.CancellationToken);

        Assert.Null(viewModel.RuntimeStatus);
        Assert.Empty(viewModel.InspectedConnectors);
        Assert.Equal("IntPlatServerRejected", viewModel.LastStatusResourceKey);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task RefreshWorkspaceAndClearHistoryWorkEndToEnd()
    {
        var client = new RecordingIntegrationPlatformApiClient();
        var viewModel = new IntegrationPlatformViewModel(client)
        {
            SystemKeyInput = "BANK.API",
            OutboxMessageIdInput = "42"
        };

        await viewModel.RefreshWorkspaceAsync(TestContext.Current.CancellationToken);

        Assert.Single(viewModel.InspectedConnectors);
        Assert.Single(viewModel.InspectedOutboxMessages);
        Assert.Equal("IntPlatWorkspaceRefreshed", viewModel.LastStatusResourceKey);

        viewModel.ClearHistory();

        Assert.Empty(viewModel.InspectedConnectors);
        Assert.Empty(viewModel.InspectedOutboxMessages);
        Assert.Empty(viewModel.ExecutionHistory);
        Assert.Null(viewModel.RuntimeStatus);
        Assert.Null(viewModel.CurrentOutboxMessage);
        Assert.Equal("Unconfigured", viewModel.ReadinessStateDisplay);
        Assert.Equal("IntPlatHistoryCleared", viewModel.LastStatusResourceKey);
    }

    private sealed class RecordingIntegrationPlatformApiClient : IIntegrationPlatformApiClient
    {
        private bool _executed;

        public List<string> RequestedStatusSystemKeys { get; } = [];

        public List<long> RequestedOutboxIds { get; } = [];

        public List<long> ExecutedOutboxIds { get; } = [];

        public HttpStatusCode? FailWithStatus { get; init; }

        public string? FailProblemCode { get; init; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<IntegrationRuntimeStatusResponse> GetRuntimeStatusAsync(
            string systemKey,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestedStatusSystemKeys.Add(systemKey);
            ThrowIfConfigured();

            return Task.FromResult(new IntegrationRuntimeStatusResponse(
                SystemKey: systemKey.ToUpperInvariant(),
                Environment: "Production",
                EndpointConfigured: true,
                BaseUri: "https://bank.example.jo/api",
                TimeoutSeconds: 30,
                CredentialConfigured: true,
                ConnectorRegistered: true,
                ConnectorContractVersion: "1.0",
                WebhookConfigured: true,
                WebhookContractVersion: "1.0",
                WebhookMaxPayloadBytes: 1048576,
                WebhookAllowedClockSkewSeconds: 300));
        }

        public Task<IntegrationOutboxResponse> GetOutboxMessageAsync(
            long outboxMessageId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            RequestedOutboxIds.Add(outboxMessageId);
            ThrowIfConfigured();

            return Task.FromResult(new IntegrationOutboxResponse(
                Id: outboxMessageId,
                SystemKey: "BANK.API",
                Operation: "PAYMENT_DISPATCH",
                CorrelationId: Guid.Parse("11111111-2222-3333-4444-555555555555"),
                ContractVersion: "1.0",
                Status: _executed ? (byte)2 : (byte)0,
                AttemptCount: _executed ? 1 : 0,
                MaxAttempts: 5,
                NextAttemptAtUtc: _executed ? null : new DateTime(2026, 12, 30, 15, 0, 0, DateTimeKind.Utc),
                RemoteAcknowledged: _executed,
                RemoteExternalId: _executed ? "EXT-4200" : null,
                LastFailureCode: null,
                CreatedAtUtc: new DateTime(2026, 12, 30, 14, 0, 0, DateTimeKind.Utc),
                LastAttemptAtUtc: _executed ? new DateTime(2026, 12, 30, 14, 30, 0, DateTimeKind.Utc) : null,
                CompletedAtUtc: _executed ? new DateTime(2026, 12, 30, 14, 30, 0, DateTimeKind.Utc) : null,
                DeadLetteredAtUtc: null));
        }

        public Task<IntegrationExecutionResponse> ExecuteOutboxMessageAsync(
            long outboxMessageId,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ExecutedOutboxIds.Add(outboxMessageId);
            ThrowIfConfigured();

            _executed = true;
            return Task.FromResult(new IntegrationExecutionResponse(
                Status: "Delivered",
                OutboxMessageId: outboxMessageId,
                AttemptNumber: 1,
                FailureKind: null,
                FailureCode: null,
                NextAttemptAtUtc: null));
        }

        private void ThrowIfConfigured()
        {
            if (FailWithStatus.HasValue)
            {
                throw new IntegrationPlatformApiException(
                    FailWithStatus.Value,
                    FailProblemCode ?? "INTEGRATION_ERROR",
                    "corr-test-1",
                    "{}");
            }
        }
    }
}
