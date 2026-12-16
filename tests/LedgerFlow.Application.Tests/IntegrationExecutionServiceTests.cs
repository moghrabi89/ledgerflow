using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Application.Tests;

public sealed class IntegrationExecutionServiceTests
{
    [Fact]
    public async Task TimeoutSchedulesRetryAndReplayUsesStableIdempotencyBeforeDelivery()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var dispatch1 = Dispatch(attemptNumber: 1, maxAttempts: 3);
        var dispatch2 = Dispatch(attemptNumber: 2, maxAttempts: 3);
        var store = new ScriptedStateStore(
            Started(dispatch1),
            Started(dispatch2),
            new IntegrationOutboxStartResult(
                IntegrationOutboxStartStatus.Terminal,
                null));
        var connector = new ScriptedConnector(
            "BANK.API",
            new IntegrationContractVersion(1, 0),
            async (_, _, _, token) =>
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
                return IntegrationConnectorResponse.Success();
            },
            (_, _, _, _) => Task.FromResult(
                IntegrationConnectorResponse.Success(
                    new CanonicalExternalReference(
                        "BANK.API",
                        "remote-payment-42"))));
        var service = CreateService(
            store,
            connector,
            credentialProvider: new NullCredentialProvider(),
            timeout: TimeSpan.FromMilliseconds(20),
            retryPolicy: new IntegrationRetryPolicy(
                3,
                TimeSpan.Zero,
                TimeSpan.Zero,
                2));

        var first = await service.ExecuteAsync(
            dispatch1.CompanyId,
            dispatch1.Id,
            IntegrationEnvironment.Test,
            cancellationToken);

        Assert.Equal(IntegrationExecutionStatus.RetryScheduled, first.Status);
        Assert.Equal(IntegrationFailureKind.Timeout, first.FailureKind);
        Assert.Equal(
            IntegrationExecutionFailureCodes.ConnectorTimeout,
            first.FailureCode);
        Assert.NotNull(first.NextAttemptAtUtc);

        var second = await service.ExecuteAsync(
            dispatch2.CompanyId,
            dispatch2.Id,
            IntegrationEnvironment.Test,
            cancellationToken);

        Assert.Equal(IntegrationExecutionStatus.Delivered, second.Status);

        var replay = await service.ExecuteAsync(
            dispatch2.CompanyId,
            dispatch2.Id,
            IntegrationEnvironment.Test,
            cancellationToken);

        Assert.Equal(IntegrationExecutionStatus.AlreadyTerminal, replay.Status);
        Assert.Equal(2, connector.Requests.Count);
        Assert.Equal(
            dispatch1.IdempotencyKeySha256,
            connector.Requests[0].Metadata["IDEMPOTENCY_KEY_SHA256"]);
        Assert.Equal(
            connector.Requests[0].Metadata["IDEMPOTENCY_KEY_SHA256"],
            connector.Requests[1].Metadata["IDEMPOTENCY_KEY_SHA256"]);
        Assert.Equal(
            dispatch1.CorrelationId,
            connector.Requests[0].CorrelationId);
        Assert.Equal(
            dispatch1.CorrelationId,
            connector.Requests[1].CorrelationId);

        Assert.Equal(2, store.Completions.Count);
        Assert.Equal(
            IntegrationOutboxCompletionKind.RetryableFailure,
            store.Completions[0].Kind);
        Assert.Equal(
            IntegrationOutboxCompletionKind.Delivered,
            store.Completions[1].Kind);
    }

    [Fact]
    public async Task ContractMismatchDeadLettersBeforeConnectorInvocation()
    {
        var dispatch = Dispatch(attemptNumber: 1, maxAttempts: 3);
        var store = new ScriptedStateStore(Started(dispatch));
        var connector = new ScriptedConnector(
            "BANK.API",
            new IntegrationContractVersion(2, 0),
            (_, _, _, _) => Task.FromResult(
                IntegrationConnectorResponse.Success()));
        var service = CreateService(
            store,
            connector,
            credentialProvider: new NullCredentialProvider());

        var result = await service.ExecuteAsync(
            dispatch.CompanyId,
            dispatch.Id,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(IntegrationExecutionStatus.DeadLettered, result.Status);
        Assert.Equal(
            IntegrationFailureKind.ContractMismatch,
            result.FailureKind);
        Assert.Equal(
            IntegrationExecutionFailureCodes.ContractMismatch,
            result.FailureCode);
        Assert.Empty(connector.Requests);
        Assert.Single(store.Completions);
        Assert.Equal(
            IntegrationOutboxCompletionKind.PermanentFailure,
            store.Completions[0].Kind);
    }

    [Fact]
    public async Task MalformedAcknowledgementDeadLettersWithoutRetry()
    {
        var dispatch = Dispatch(attemptNumber: 1, maxAttempts: 5);
        var store = new ScriptedStateStore(Started(dispatch));
        var connector = new ScriptedConnector(
            "BANK.API",
            new IntegrationContractVersion(1, 0),
            (_, _, _, _) => Task.FromResult(
                IntegrationConnectorResponse.Success(
                    remoteAcknowledged: false)));
        var service = CreateService(
            store,
            connector,
            credentialProvider: new NullCredentialProvider(),
            retryPolicy: new IntegrationRetryPolicy(
                5,
                TimeSpan.Zero,
                TimeSpan.Zero,
                2));

        var result = await service.ExecuteAsync(
            dispatch.CompanyId,
            dispatch.Id,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(IntegrationExecutionStatus.DeadLettered, result.Status);
        Assert.Equal(
            IntegrationFailureKind.MalformedResponse,
            result.FailureKind);
        Assert.Equal(
            IntegrationExecutionFailureCodes.MalformedResponse,
            result.FailureCode);
        Assert.Null(result.NextAttemptAtUtc);
        Assert.NotNull(store.Completions[0].ResponseHashSha256);
        Assert.Equal(
            IntegrationOutboxCompletionKind.PermanentFailure,
            store.Completions[0].Kind);
    }

    [Fact]
    public async Task ConnectorExceptionNeverPersistsCredentialOrExceptionText()
    {
        const string secret = "batch3-super-secret";
        var dispatch = Dispatch(attemptNumber: 1, maxAttempts: 3);
        var store = new ScriptedStateStore(Started(dispatch));
        var credential = new IntegrationCredential(
            "Bearer",
            secret.AsSpan());
        var provider = new FixedCredentialProvider(credential);
        var connector = new ScriptedConnector(
            "BANK.API",
            new IntegrationContractVersion(1, 0),
            (_, _, suppliedCredential, _) =>
            {
                Assert.Same(credential, suppliedCredential);
                throw new InvalidOperationException(
                    $"remote exploded with {secret}");
            });
        var service = CreateService(
            store,
            connector,
            provider,
            credentialReference: "vault/bank-api");

        var result = await service.ExecuteAsync(
            dispatch.CompanyId,
            dispatch.Id,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(IntegrationExecutionStatus.DeadLettered, result.Status);
        Assert.Equal(
            IntegrationExecutionFailureCodes.ConnectorException,
            result.FailureCode);
        Assert.DoesNotContain(
            secret,
            result.ToString(),
            StringComparison.Ordinal);

        var completion = Assert.Single(store.Completions);
        Assert.DoesNotContain(
            secret,
            completion.ToString(),
            StringComparison.Ordinal);
        Assert.All(
            credential.Secret.ToArray(),
            character => Assert.Equal('\0', character));
    }

    [Fact]
    public async Task RetryableRemoteFailureUsesBoundedBackoffAndThenDeadLettersAtAttemptLimit()
    {
        var dispatch = Dispatch(attemptNumber: 3, maxAttempts: 3);
        var store = new ScriptedStateStore(Started(dispatch));
        var connector = new ScriptedConnector(
            "BANK.API",
            new IntegrationContractVersion(1, 0),
            (_, _, _, _) => Task.FromResult(
                IntegrationConnectorResponse.Failure(
                    IntegrationFailureKind.RateLimited,
                    "REMOTE_BUSY")));
        var service = CreateService(
            store,
            connector,
            credentialProvider: new NullCredentialProvider(),
            retryPolicy: new IntegrationRetryPolicy(
                5,
                TimeSpan.FromSeconds(1),
                TimeSpan.FromSeconds(8),
                2));

        var result = await service.ExecuteAsync(
            dispatch.CompanyId,
            dispatch.Id,
            IntegrationEnvironment.Test,
            TestContext.Current.CancellationToken);

        Assert.Equal(IntegrationExecutionStatus.DeadLettered, result.Status);
        Assert.Equal(IntegrationFailureKind.RateLimited, result.FailureKind);
        Assert.Null(result.NextAttemptAtUtc);
        Assert.Equal(
            IntegrationOutboxCompletionKind.PermanentFailure,
            store.Completions[0].Kind);
    }

    private static IntegrationExecutionService CreateService(
        ScriptedStateStore store,
        ScriptedConnector connector,
        IIntegrationCredentialProvider credentialProvider,
        string? credentialReference = null,
        TimeSpan? timeout = null,
        IntegrationRetryPolicy? retryPolicy = null)
    {
        var endpoint = new IntegrationEndpointDescriptor(
            connector.SystemKey,
            IntegrationEnvironment.Test,
            new Uri("http://127.0.0.1:5109/"),
            credentialReference,
            timeout ?? TimeSpan.FromSeconds(1));

        return new IntegrationExecutionService(
            store,
            new IntegrationConnectorRegistry([connector]),
            new FixedEndpointResolver(endpoint),
            credentialProvider,
            new ExactIntegrationContractCompatibilityPolicy(),
            retryPolicy ?? new IntegrationRetryPolicy(
                3,
                TimeSpan.Zero,
                TimeSpan.Zero,
                2),
            TimeProvider.System);
    }

    private static IntegrationOutboxDispatch Dispatch(
        int attemptNumber,
        int maxAttempts) =>
        new(
            42,
            7,
            "BANK.API",
            "PAYMENT.SUBMIT",
            new string('A', 64),
            Guid.Parse("7d12a28a-8998-4d4d-9a54-2ff0f0717e82"),
            new IntegrationContractVersion(1, 0),
            [1, 2, 3, 4],
            new string('B', 64),
            attemptNumber,
            maxAttempts);

    private static IntegrationOutboxStartResult Started(
        IntegrationOutboxDispatch dispatch) =>
        new(
            IntegrationOutboxStartStatus.Started,
            dispatch);

    private sealed class ScriptedStateStore(
        params IntegrationOutboxStartResult[] starts)
        : IIntegrationStateStore
    {
        private readonly Queue<IntegrationOutboxStartResult> starts =
            new(starts);

        public List<IntegrationOutboxCompletion> Completions { get; } = [];

        public Task<IntegrationOutboxStartResult> TryStartOutboxAttemptAsync(
            long companyId,
            long outboxMessageId,
            DateTime startedAtUtc,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(
                starts.Count > 0
                    ? starts.Dequeue()
                    : new IntegrationOutboxStartResult(
                        IntegrationOutboxStartStatus.Terminal,
                        null));
        }

        public Task<IntegrationOutboxCompletionStatus> CompleteOutboxAttemptAsync(
            IntegrationOutboxCompletion completion,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Completions.Add(completion);
            return Task.FromResult(
                IntegrationOutboxCompletionStatus.Applied);
        }

        public Task<IntegrationStateWriteResult> TryAddInboxAsync(
            IntegrationInboxWrite message,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationStateWriteResult> TryEnqueueOutboxAsync(
            IntegrationOutboxWrite message,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationStateWriteResult> TryAppendAttemptAsync(
            IntegrationDeliveryAttemptWrite attempt,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<long> AppendAuditAsync(
            IntegrationAuditWrite record,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
            long companyId,
            long outboxMessageId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ScriptedConnector(
        string systemKey,
        IntegrationContractVersion contractVersion,
        params Func<
            IntegrationConnectorRequest,
            IntegrationEndpointDescriptor,
            IntegrationCredential?,
            CancellationToken,
            Task<IntegrationConnectorResponse>>[] scripts)
        : IExternalSystemConnector
    {
        private readonly Queue<Func<
            IntegrationConnectorRequest,
            IntegrationEndpointDescriptor,
            IntegrationCredential?,
            CancellationToken,
            Task<IntegrationConnectorResponse>>> scripts =
            new(scripts);

        public string SystemKey { get; } = systemKey;

        public IntegrationContractVersion ContractVersion { get; } =
            contractVersion;

        public List<IntegrationConnectorRequest> Requests { get; } = [];

        public Task<IntegrationConnectorResponse> SendAsync(
            IntegrationConnectorRequest request,
            IntegrationEndpointDescriptor endpoint,
            IntegrationCredential? credential,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);
            if (scripts.Count == 0)
            {
                throw new InvalidOperationException(
                    "No connector script remains.");
            }

            return scripts.Dequeue()(
                request,
                endpoint,
                credential,
                cancellationToken);
        }
    }

    private sealed class FixedEndpointResolver(
        IntegrationEndpointDescriptor endpoint)
        : IIntegrationEndpointResolver
    {
        public IntegrationEndpointDescriptor Resolve(
            string systemKey,
            IntegrationEnvironment environment) =>
            endpoint;
    }

    private sealed class NullCredentialProvider
        : IIntegrationCredentialProvider
    {
        public ValueTask<IntegrationCredential?> GetAsync(
            IntegrationCredentialRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IntegrationCredential?>(null);
    }

    private sealed class FixedCredentialProvider(
        IntegrationCredential credential)
        : IIntegrationCredentialProvider
    {
        public ValueTask<IntegrationCredential?> GetAsync(
            IntegrationCredentialRequest request,
            CancellationToken cancellationToken) =>
            ValueTask.FromResult<IntegrationCredential?>(credential);
    }
}
