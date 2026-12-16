using System.Security.Cryptography;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class IntegrationOperationsServiceTests
{
    [Fact]
    public async Task AdministrationRequiresSettingsPermissionBeforeStateAccess()
    {
        var store = new TestStateStore();
        var service = CreateService(
            store,
            connector: new TestConnector(),
            endpointConfigured: true,
            webhookConfigured: true);

        var result = await service.GetOutboxAsync(
            Actor(PermissionKeys.ReportsView),
            42,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationOperationStatus.Forbidden,
            result.Status);
        Assert.Equal(0, store.ReadCount);
    }

    [Fact]
    public async Task StatusAndExecutionRemainServerEnvironmentBoundAndSafe()
    {
        var store = new TestStateStore();
        var connector = new TestConnector();
        var service = CreateService(
            store,
            connector,
            endpointConfigured: true,
            webhookConfigured: true);

        var status = service.GetStatus(
            Actor(PermissionKeys.SettingsManage),
            "bank.api",
            IntegrationEnvironment.Test);

        Assert.Equal(
            IntegrationOperationStatus.Succeeded,
            status.Status);
        var snapshot = Assert.IsType<IntegrationRuntimeStatusSnapshot>(
            status.Value);
        Assert.Equal("BANK.API", snapshot.SystemKey);
        Assert.Equal(
            IntegrationEnvironment.Test,
            snapshot.Environment);
        Assert.True(snapshot.EndpointConfigured);
        Assert.True(snapshot.CredentialConfigured);
        Assert.True(snapshot.ConnectorRegistered);
        Assert.True(snapshot.WebhookConfigured);

        var execution = await service.ExecuteOutboxAsync(
            Actor(PermissionKeys.SettingsManage),
            42,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationOperationStatus.Succeeded,
            execution.Status);
        Assert.Equal(
            IntegrationExecutionStatus.Delivered,
            execution.Value?.Status);
        Assert.Equal(
            IntegrationEnvironment.Test,
            connector.LastEnvironment);
        Assert.True(connector.ReceivedCredential);
    }

    [Fact]
    public async Task ExecutionFailsClosedBeforeAttemptWhenConnectorIsMissing()
    {
        var store = new TestStateStore();
        var service = CreateService(
            store,
            connector: null,
            endpointConfigured: true,
            webhookConfigured: false);

        var result = await service.ExecuteOutboxAsync(
            Actor(PermissionKeys.SettingsManage),
            42,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationOperationStatus.NotConfigured,
            result.Status);
        Assert.Equal(0, store.StartCount);
    }

    [Fact]
    public async Task WebhookReceiverStagesOnceAndTreatsReplayAsDuplicate()
    {
        var store = new TestStateStore();
        var receiver = new IntegrationWebhookReceiverService(
            store,
            new ExactIntegrationContractCompatibilityPolicy());
        var definition = new IntegrationWebhookDefinition(
            7,
            "BANK.API",
            IntegrationEnvironment.Test,
            new IntegrationContractVersion(1, 0),
            "bank-hook",
            1024,
            TimeSpan.FromMinutes(5));
        var payload = new byte[] { 1, 2, 3, 4 };
        var webhook = new IntegrationValidatedWebhook(
            definition,
            new CanonicalExternalReference(
                "BANK.API",
                "evt-100"),
            new IntegrationContractVersion(1, 0),
            payload,
            Convert.ToHexString(
                SHA256.HashData(payload)),
            DateTime.UtcNow);
        var correlationId = Guid.NewGuid();

        var first = await receiver.ReceiveAsync(
            webhook,
            correlationId,
            TestContext.Current.CancellationToken);
        var second = await receiver.ReceiveAsync(
            webhook,
            correlationId,
            TestContext.Current.CancellationToken);

        Assert.Equal(
            IntegrationWebhookReceiveStatus.Accepted,
            first.Status);
        Assert.Equal(
            IntegrationWebhookReceiveStatus.Duplicate,
            second.Status);
        Assert.Equal(1, store.InboxCount);
        Assert.Collection(
            store.Audits,
            audit => Assert.Equal(
                "WEBHOOK_STAGED",
                audit.EventType),
            audit => Assert.Equal(
                "WEBHOOK_DUPLICATE",
                audit.EventType));
        Assert.DoesNotContain(
            definition.CredentialReference,
            webhook.ToString(),
            StringComparison.Ordinal);
    }

    private static IntegrationOperationsService CreateService(
        TestStateStore store,
        TestConnector? connector,
        bool endpointConfigured,
        bool webhookConfigured)
    {
        var endpointResolver = new TestEndpointResolver(
            endpointConfigured);
        var connectorResolver =
            new IntegrationConnectorRegistry(
                connector is null
                    ? []
                    : [connector]);
        var credentialProvider =
            new TestCredentialProvider();
        var compatibility =
            new ExactIntegrationContractCompatibilityPolicy();
        var execution = new IntegrationExecutionService(
            store,
            connectorResolver,
            endpointResolver,
            credentialProvider,
            compatibility,
            new IntegrationRetryPolicy(
                3,
                TimeSpan.Zero,
                TimeSpan.Zero,
                2),
            TimeProvider.System);

        return new IntegrationOperationsService(
            store,
            endpointResolver,
            connectorResolver,
            new TestWebhookDefinitionResolver(
                webhookConfigured),
            execution);
    }

    private static IntegrationOperationsActor Actor(
        params string[] permissions) =>
        new(7, 99, permissions);

    private sealed class TestEndpointResolver(
        bool configured)
        : IIntegrationEndpointResolver
    {
        public IntegrationEndpointDescriptor Resolve(
            string systemKey,
            IntegrationEnvironment environment)
        {
            if (!configured)
            {
                throw new KeyNotFoundException();
            }

            return new IntegrationEndpointDescriptor(
                systemKey,
                environment,
                new Uri("http://127.0.0.1:5112/"),
                "outbound-credential",
                TimeSpan.FromSeconds(5));
        }
    }

    private sealed class TestWebhookDefinitionResolver(
        bool configured)
        : IIntegrationWebhookDefinitionResolver
    {
        public IntegrationWebhookDefinition? Resolve(
            string systemKey,
            IntegrationEnvironment environment) =>
            configured
                ? new IntegrationWebhookDefinition(
                    7,
                    systemKey,
                    environment,
                    new IntegrationContractVersion(1, 0),
                    "webhook-credential",
                    1024,
                    TimeSpan.FromMinutes(5))
                : null;
    }

    private sealed class TestCredentialProvider
        : IIntegrationCredentialProvider
    {
        public ValueTask<IntegrationCredential?> GetAsync(
            IntegrationCredentialRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult<IntegrationCredential?>(
                new IntegrationCredential(
                    "Bearer",
                    "test-secret".AsSpan()));
        }
    }

    private sealed class TestConnector
        : IExternalSystemConnector
    {
        public string SystemKey => "BANK.API";

        public IntegrationContractVersion ContractVersion =>
            new(1, 0);

        public IntegrationEnvironment? LastEnvironment { get; private set; }

        public bool ReceivedCredential { get; private set; }

        public Task<IntegrationConnectorResponse> SendAsync(
            IntegrationConnectorRequest request,
            IntegrationEndpointDescriptor endpoint,
            IntegrationCredential? credential,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LastEnvironment = endpoint.Environment;
            ReceivedCredential = credential is not null;
            return Task.FromResult(
                IntegrationConnectorResponse.Success(
                    new CanonicalExternalReference(
                        SystemKey,
                        "remote-42")));
        }
    }

    private sealed class TestStateStore
        : IIntegrationStateStore
    {
        private readonly HashSet<string> inboxIdentities =
            new(StringComparer.Ordinal);
        private bool terminal;

        public int ReadCount { get; private set; }

        public int StartCount { get; private set; }

        public int InboxCount => inboxIdentities.Count;

        public List<IntegrationAuditWrite> Audits { get; } = [];

        public Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
            long companyId,
            long outboxMessageId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadCount++;
            return Task.FromResult<IntegrationOutboxSnapshot?>(
                outboxMessageId == 42 && companyId == 7
                    ? Snapshot()
                    : null);
        }

        public Task<IntegrationOutboxStartResult> TryStartOutboxAttemptAsync(
            long companyId,
            long outboxMessageId,
            DateTime startedAtUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            StartCount++;

            if (terminal)
            {
                return Task.FromResult(
                    new IntegrationOutboxStartResult(
                        IntegrationOutboxStartStatus.Terminal,
                        null));
            }

            return Task.FromResult(
                new IntegrationOutboxStartResult(
                    IntegrationOutboxStartStatus.Started,
                    new IntegrationOutboxDispatch(
                        42,
                        7,
                        "BANK.API",
                        "PAYMENT.SUBMIT",
                        new string('A', 64),
                        Guid.Parse(
                            "b47d53e5-0c1f-4bd3-bc48-141452ecdfc0"),
                        new IntegrationContractVersion(1, 0),
                        [1, 2, 3],
                        new string('B', 64),
                        1,
                        3)));
        }

        public Task<IntegrationOutboxCompletionStatus>
            CompleteOutboxAttemptAsync(
                IntegrationOutboxCompletion completion,
                CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            terminal = completion.Kind ==
                IntegrationOutboxCompletionKind.Delivered;
            return Task.FromResult(
                IntegrationOutboxCompletionStatus.Applied);
        }

        public Task<IntegrationStateWriteResult> TryAddInboxAsync(
            IntegrationInboxWrite message,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var recorded =
                inboxIdentities.Add(
                    message.IdentityKeySha256);
            return Task.FromResult(
                new IntegrationStateWriteResult(
                    recorded
                        ? IntegrationStateWriteStatus.Recorded
                        : IntegrationStateWriteStatus.Duplicate,
                    500));
        }

        public Task<long> AppendAuditAsync(
            IntegrationAuditWrite record,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Audits.Add(record);
            return Task.FromResult(
                (long)Audits.Count);
        }

        public Task<IntegrationStateWriteResult>
            TryEnqueueOutboxAsync(
                IntegrationOutboxWrite message,
                CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationStateWriteResult>
            TryAppendAttemptAsync(
                IntegrationDeliveryAttemptWrite attempt,
                CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private IntegrationOutboxSnapshot Snapshot() =>
            new(
                42,
                7,
                "BANK.API",
                "PAYMENT.SUBMIT",
                new string('A', 64),
                Guid.Parse(
                    "b47d53e5-0c1f-4bd3-bc48-141452ecdfc0"),
                new IntegrationContractVersion(1, 0),
                new string('B', 64),
                terminal ? (byte)2 : (byte)0,
                terminal ? 1 : 0,
                3,
                null,
                terminal,
                terminal ? "remote-42" : null,
                null,
                null,
                DateTime.UtcNow,
                terminal ? DateTime.UtcNow : null,
                terminal ? DateTime.UtcNow : null,
                null);
    }
}
