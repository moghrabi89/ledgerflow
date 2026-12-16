using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Integrations;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class IntegrationEndpointsTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private const string WebhookSecret =
        "Webhook-Super-Secret-Do-Not-Leak";

    [Fact]
    public async Task SettingsAdministratorReadsSafeStatusAndLimitedUserIsDenied()
    {
        await using var factory =
            new IntegrationTestWebApplicationFactory();
        using var administrator = factory.CreateClient();
        await AuthenticateAsync(
            administrator,
            "accountant1",
            "Correct-Horse-2026!",
            TestContext.Current.CancellationToken);

        var response =
            await administrator.GetAsync(
                "/api/v1/integrations/status/BANK.API",
                TestContext.Current.CancellationToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);
        var body =
            await response.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);
        Assert.DoesNotContain(
            WebhookSecret,
            body,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "webhook-test",
            body,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "outbound-test",
            body,
            StringComparison.Ordinal);

        var status =
            JsonSerializer.Deserialize<IntegrationRuntimeStatusResponse>(
                body,
                WebJsonOptions);
        Assert.NotNull(status);
        Assert.Equal("BANK.API", status.SystemKey);
        Assert.Equal("Test", status.Environment);
        Assert.True(status.EndpointConfigured);
        Assert.True(status.CredentialConfigured);
        Assert.True(status.ConnectorRegistered);
        Assert.True(status.WebhookConfigured);

        using var limited = factory.CreateClient();
        await AuthenticateAsync(
            limited,
            "limited1",
            "Secondary-2026!",
            TestContext.Current.CancellationToken);
        using var denied =
            await limited.GetAsync(
                "/api/v1/integrations/status/BANK.API",
                TestContext.Current.CancellationToken);
        Assert.Equal(
            HttpStatusCode.Forbidden,
            denied.StatusCode);
    }

    [Fact]
    public async Task ExecuteOutboxUsesServerSelectedEnvironmentAndConfiguredCredential()
    {
        await using var factory =
            new IntegrationTestWebApplicationFactory();
        using var client = factory.CreateClient();
        await AuthenticateAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            TestContext.Current.CancellationToken);

        using var response =
            await client.PostAsync(
                "/api/v1/integrations/outbox/42/execute",
                content: null,
                TestContext.Current.CancellationToken);
        Assert.Equal(
            HttpStatusCode.OK,
            response.StatusCode);

        var result =
            await response.Content
                .ReadFromJsonAsync<IntegrationExecutionResponse>(
                    cancellationToken:
                        TestContext.Current.CancellationToken);
        Assert.NotNull(result);
        Assert.Equal("Delivered", result.Status);
        Assert.Equal(
            IntegrationEnvironment.Test,
            factory.Connector.LastEnvironment);
        Assert.True(factory.Connector.ReceivedCredential);
    }

    [Fact]
    public async Task SignedWebhookStagesOnceReplayIsIdempotentAndInvalidProofIsGeneric()
    {
        await using var factory =
            new IntegrationTestWebApplicationFactory();
        using var client = factory.CreateClient();
        var cancellationToken =
            TestContext.Current.CancellationToken;
        const string eventId = "evt-secure-100";
        var payload = Encoding.UTF8.GetBytes(
            "{\"amount\":12.5,\"currency\":\"JOD\"}");
        var timestamp = DateTimeOffset.UtcNow
            .ToUnixTimeSeconds();
        var signature = Sign(
            timestamp,
            eventId,
            "1.0",
            payload,
            WebhookSecret);

        using var firstRequest = WebhookRequest(
            eventId,
            timestamp,
            signature,
            payload);
        using var first =
            await client.SendAsync(
                firstRequest,
                cancellationToken);
        Assert.Equal(
            HttpStatusCode.Accepted,
            first.StatusCode);

        using var replayRequest = WebhookRequest(
            eventId,
            timestamp,
            signature,
            payload);
        using var replay =
            await client.SendAsync(
                replayRequest,
                cancellationToken);
        Assert.Equal(
            HttpStatusCode.OK,
            replay.StatusCode);
        var replayReceipt =
            await replay.Content
                .ReadFromJsonAsync<IntegrationWebhookReceiptResponse>(
                    cancellationToken: cancellationToken);
        Assert.NotNull(replayReceipt);
        Assert.True(replayReceipt.Duplicate);
        Assert.Equal(1, factory.StateStore.InboxCount);

        using var invalidRequest = WebhookRequest(
            "evt-secure-101",
            timestamp,
            "v1=" + new string('0', 64),
            payload);
        using var invalid =
            await client.SendAsync(
                invalidRequest,
                cancellationToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            invalid.StatusCode);
        var invalidBody =
            await invalid.Content.ReadAsStringAsync(
                cancellationToken);
        Assert.Contains(
            "INTEGRATION_WEBHOOK_AUTHENTICATION_FAILED",
            invalidBody,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            WebhookSecret,
            invalidBody,
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            signature,
            invalidBody,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleWebhookAndOversizedWebhookFailClosed()
    {
        await using var factory =
            new IntegrationTestWebApplicationFactory();
        using var client = factory.CreateClient();
        var cancellationToken =
            TestContext.Current.CancellationToken;
        var payload = Encoding.UTF8.GetBytes("{}");
        var staleTimestamp = DateTimeOffset.UtcNow
            .AddHours(-1)
            .ToUnixTimeSeconds();
        var staleSignature = Sign(
            staleTimestamp,
            "evt-stale",
            "1.0",
            payload,
            WebhookSecret);

        using var staleRequest = WebhookRequest(
            "evt-stale",
            staleTimestamp,
            staleSignature,
            payload);
        using var stale =
            await client.SendAsync(
                staleRequest,
                cancellationToken);
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            stale.StatusCode);

        var oversizedPayload = new byte[2049];
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var oversizedSignature = Sign(
            now,
            "evt-large",
            "1.0",
            oversizedPayload,
            WebhookSecret);
        using var oversizedRequest = WebhookRequest(
            "evt-large",
            now,
            oversizedSignature,
            oversizedPayload);
        using var oversized =
            await client.SendAsync(
                oversizedRequest,
                cancellationToken);
        Assert.Equal(
            HttpStatusCode.RequestEntityTooLarge,
            oversized.StatusCode);
    }

    [Fact]
    public async Task OpenApiPublishesGovernedIntegrationSurfaceWithoutSecretContracts()
    {
        await using var factory =
            new IntegrationTestWebApplicationFactory();
        using var client = factory.CreateClient();

        using var response =
            await client.GetAsync(
                "/openapi/v1.json",
                TestContext.Current.CancellationToken);
        response.EnsureSuccessStatusCode();
        var body =
            await response.Content.ReadAsStringAsync(
                TestContext.Current.CancellationToken);

        using var document = JsonDocument.Parse(body);
        var paths = document.RootElement.GetProperty("paths");
        Assert.True(
            paths.TryGetProperty(
                "/api/v1/integrations/status/{systemKey}",
                out var statusPath));
        Assert.True(
            statusPath.TryGetProperty(
                "get",
                out _));
        Assert.True(
            paths.TryGetProperty(
                "/api/v1/integrations/outbox/{outboxMessageId}/execute",
                out var executePath));
        Assert.True(
            executePath.TryGetProperty(
                "post",
                out _));
        Assert.True(
            paths.TryGetProperty(
                "/api/v1/integrations/webhooks/{systemKey}",
                out var webhookPath));
        Assert.True(
            webhookPath.TryGetProperty(
                "post",
                out _));

        Assert.DoesNotContain(
            "CredentialReference",
            body,
            StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            WebhookSecret,
            body,
            StringComparison.Ordinal);
    }

    private static HttpRequestMessage WebhookRequest(
        string eventId,
        long timestamp,
        string signature,
        byte[] payload)
    {
        var request = new HttpRequestMessage(
            HttpMethod.Post,
            "/api/v1/integrations/webhooks/BANK.API")
        {
            Content = new ByteArrayContent(payload)
        };
        request.Content.Headers.ContentType =
            new MediaTypeHeaderValue(
                "application/json");
        request.Headers.Add(
            IntegrationWebhookAuthenticationDefaults.EventIdHeader,
            eventId);
        request.Headers.Add(
            IntegrationWebhookAuthenticationDefaults.ContractVersionHeader,
            "1.0");
        request.Headers.Add(
            IntegrationWebhookAuthenticationDefaults.TimestampHeader,
            timestamp.ToString(
                CultureInfo.InvariantCulture));
        request.Headers.Add(
            IntegrationWebhookAuthenticationDefaults.SignatureHeader,
            signature);
        return request;
    }

    private static string Sign(
        long timestamp,
        string eventId,
        string contractVersion,
        byte[] payload,
        string secret)
    {
        var prefix = Encoding.UTF8.GetBytes(
            string.Concat(
                timestamp.ToString(
                    CultureInfo.InvariantCulture),
                "\n",
                eventId,
                "\n",
                contractVersion,
                "\n"));
        var signed = new byte[
            prefix.Length + payload.Length];
        Buffer.BlockCopy(
            prefix,
            0,
            signed,
            0,
            prefix.Length);
        Buffer.BlockCopy(
            payload,
            0,
            signed,
            prefix.Length,
            payload.Length);
        var signature = HMACSHA256.HashData(
            Encoding.UTF8.GetBytes(secret),
            signed);
        return string.Concat(
            "v1=",
            Convert.ToHexString(signature));
    }

    private static async Task AuthenticateAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response =
            await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest(
                    username,
                    password,
                    "INTEGRATION-TEST"),
                cancellationToken);
        response.EnsureSuccessStatusCode();
        var login =
            await response.Content
                .ReadFromJsonAsync<LoginResponse>(
                    cancellationToken:
                        cancellationToken)
            ?? throw new InvalidOperationException(
                "Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue(
                "Bearer",
                login.AccessToken);
    }
}

public sealed class IntegrationTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    public IntegrationTestWebApplicationFactory()
    {
        StateStore = new TestIntegrationStateStore();
        Connector = new TestIntegrationConnector();
    }

    public TestIntegrationStateStore StateStore { get; }

    public TestIntegrationConnector Connector { get; }

    protected override void ConfigureWebHost(
        IWebHostBuilder builder)
    {
        builder.UseSetting(
            "Integrations:Environment",
            "Test");
        builder.UseSetting(
            "Integrations:Endpoints:BANK.API:Test:BaseUri",
            "http://127.0.0.1:5115/");
        builder.UseSetting(
            "Integrations:Endpoints:BANK.API:Test:CredentialReference",
            "outbound-test");
        builder.UseSetting(
            "Integrations:Endpoints:BANK.API:Test:TimeoutSeconds",
            "5");
        builder.UseSetting(
            "Integrations:Credentials:outbound-test:SystemKey",
            "BANK.API");
        builder.UseSetting(
            "Integrations:Credentials:outbound-test:Environment",
            "Test");
        builder.UseSetting(
            "Integrations:Credentials:outbound-test:Scheme",
            "Bearer");
        builder.UseSetting(
            "Integrations:Credentials:outbound-test:Secret",
            "Outbound-Test-Secret");
        builder.UseSetting(
            "Integrations:Credentials:webhook-test:SystemKey",
            "BANK.API");
        builder.UseSetting(
            "Integrations:Credentials:webhook-test:Environment",
            "Test");
        builder.UseSetting(
            "Integrations:Credentials:webhook-test:Scheme",
            "HMAC-SHA256");
        builder.UseSetting(
            "Integrations:Credentials:webhook-test:Secret",
            WebhookSecretForFactory);
        builder.UseSetting(
            "Integrations:Webhooks:BANK.API:Test:CompanyId",
            "1");
        builder.UseSetting(
            "Integrations:Webhooks:BANK.API:Test:ContractVersion",
            "1.0");
        builder.UseSetting(
            "Integrations:Webhooks:BANK.API:Test:CredentialReference",
            "webhook-test");
        builder.UseSetting(
            "Integrations:Webhooks:BANK.API:Test:MaxPayloadBytes",
            "2048");
        builder.UseSetting(
            "Integrations:Webhooks:BANK.API:Test:AllowedClockSkewSeconds",
            "300");

        base.ConfigureWebHost(builder);

        builder.ConfigureServices(
            services =>
            {
                services.RemoveAll<IIntegrationStateStore>();
                services.AddSingleton<IIntegrationStateStore>(
                    StateStore);
                services.AddSingleton<IExternalSystemConnector>(
                    Connector);
            });
    }

    private const string WebhookSecretForFactory =
        "Webhook-Super-Secret-Do-Not-Leak";
}

public sealed class TestIntegrationConnector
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
        ReceivedCredential =
            credential is not null &&
            string.Equals(
                credential.Scheme,
                "Bearer",
                StringComparison.Ordinal);

        return Task.FromResult(
            IntegrationConnectorResponse.Success(
                new CanonicalExternalReference(
                    SystemKey,
                    "remote-execution-42")));
    }
}

public sealed class TestIntegrationStateStore
    : IIntegrationStateStore
{
    private readonly object gate = new();
    private readonly HashSet<string> inboxIdentities =
        new(StringComparer.Ordinal);
    private bool delivered;

    public int InboxCount
    {
        get
        {
            lock (gate)
            {
                return inboxIdentities.Count;
            }
        }
    }

    public Task<IntegrationOutboxSnapshot?> GetOutboxAsync(
        long companyId,
        long outboxMessageId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            return Task.FromResult<IntegrationOutboxSnapshot?>(
                companyId == 1 &&
                outboxMessageId == 42
                    ? Snapshot()
                    : null);
        }
    }

    public Task<IntegrationOutboxStartResult>
        TryStartOutboxAttemptAsync(
            long companyId,
            long outboxMessageId,
            DateTime startedAtUtc,
            CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            if (delivered)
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
                        1,
                        "BANK.API",
                        "PAYMENT.SUBMIT",
                        new string('A', 64),
                        Guid.Parse(
                            "603e5ebc-742e-4b1f-9198-7ac52b31283c"),
                        new IntegrationContractVersion(1, 0),
                        [7, 8, 9],
                        new string('B', 64),
                        1,
                        3)));
        }
    }

    public Task<IntegrationOutboxCompletionStatus>
        CompleteOutboxAttemptAsync(
            IntegrationOutboxCompletion completion,
            CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            delivered =
                completion.Kind ==
                IntegrationOutboxCompletionKind.Delivered;
        }

        return Task.FromResult(
            IntegrationOutboxCompletionStatus.Applied);
    }

    public Task<IntegrationStateWriteResult> TryAddInboxAsync(
        IntegrationInboxWrite message,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (gate)
        {
            var recorded = inboxIdentities.Add(
                message.IdentityKeySha256);
            return Task.FromResult(
                new IntegrationStateWriteResult(
                    recorded
                        ? IntegrationStateWriteStatus.Recorded
                        : IntegrationStateWriteStatus.Duplicate,
                    700));
        }
    }

    public Task<long> AppendAuditAsync(
        IntegrationAuditWrite record,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(1L);
    }

    public Task<IntegrationStateWriteResult> TryEnqueueOutboxAsync(
        IntegrationOutboxWrite message,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    public Task<IntegrationStateWriteResult> TryAppendAttemptAsync(
        IntegrationDeliveryAttemptWrite attempt,
        CancellationToken cancellationToken) =>
        throw new NotSupportedException();

    private IntegrationOutboxSnapshot Snapshot() =>
        new(
            42,
            1,
            "BANK.API",
            "PAYMENT.SUBMIT",
            new string('A', 64),
            Guid.Parse(
                "603e5ebc-742e-4b1f-9198-7ac52b31283c"),
            new IntegrationContractVersion(1, 0),
            new string('B', 64),
            delivered ? (byte)2 : (byte)0,
            delivered ? 1 : 0,
            3,
            null,
            delivered,
            delivered
                ? "remote-execution-42"
                : null,
            null,
            null,
            DateTime.UtcNow,
            delivered
                ? DateTime.UtcNow
                : null,
            delivered
                ? DateTime.UtcNow
                : null,
            null);
}
