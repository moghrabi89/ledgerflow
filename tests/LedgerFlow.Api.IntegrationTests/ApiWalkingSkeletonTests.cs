using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Integrations;
using LedgerFlow.Api.Operations;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Serilog.Events;
using Serilog.Parsing;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ApiWalkingSkeletonTests : IClassFixture<SystemOperationsTestWebApplicationFactory>
{
    private readonly SystemOperationsTestWebApplicationFactory _factory;

    public ApiWalkingSkeletonTests(SystemOperationsTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData("/health/live")]
    [InlineData("/health/ready")]
    public async Task HealthEndpointsReturnSuccess(string path)
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync(path, cancellationToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task ReadyHealthFailsClosedWithoutAConfiguredDatabase()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var applicationFactory = new WebApplicationFactory<Program>();
        await using var unconfiguredFactory = applicationFactory.WithWebHostBuilder(
            builder =>
                builder.UseSetting("ConnectionStrings:LedgerFlow", string.Empty));
        using var client = unconfiguredFactory.CreateClient();
        Assert.True(string.IsNullOrWhiteSpace(
            unconfiguredFactory.Services
                .GetRequiredService<IConfiguration>()
                .GetConnectionString("LedgerFlow")));

        using var response = await client.GetAsync("/health/ready", cancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var health = await response.Content.ReadFromJsonAsync<HealthResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(health);
        Assert.Equal("NotReady", health.Status);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("connection", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sql", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task VersionEndpointRejectsAnonymousAccess()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var response = await client.GetAsync("/api/v1/system/version", cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("AUTHENTICATION_REQUIRED", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CorrelationIdIsPropagated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Correlation-ID", "security-integration-test");

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.True(response.Headers.TryGetValues("X-Correlation-ID", out var values));
        Assert.Contains("security-integration-test", values);
    }

    [Fact]
    public async Task InvalidCorrelationIdIsReplacedWithFreshGuid()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.TryAddWithoutValidation("X-Correlation-ID", "bad correlation id with spaces!");

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.True(response.Headers.TryGetValues("X-Correlation-ID", out var values));
        var headerValue = Assert.Single(values);
        Assert.NotEqual("bad correlation id with spaces!", headerValue);
        Assert.True(Guid.TryParse(headerValue, out _));
    }

    [Fact]
    public async Task SecurityHeadersAreAppliedToResponses()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var healthResponse = await client.GetAsync("/health/live", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        Assert.True(healthResponse.Headers.TryGetValues("X-Content-Type-Options", out var healthNoSniff));
        Assert.Contains("nosniff", healthNoSniff);

        using var apiResponse = await client.GetAsync("/api/v1/system/version", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, apiResponse.StatusCode);
        Assert.True(apiResponse.Headers.TryGetValues("X-Content-Type-Options", out var apiNoSniff));
        Assert.Contains("nosniff", apiNoSniff);
        Assert.True(apiResponse.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task OpenApiIsGatedInProductionUnlessExplicitlyEnabled()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var baseFactory = new WebApplicationFactory<Program>();
        await using var prodFactory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("OpenApi:Enabled", "false");
        });

        using var prodClient = prodFactory.CreateClient();
        using var blockedResponse = await prodClient.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.NotEqual(HttpStatusCode.OK, blockedResponse.StatusCode);

        await using var enabledProdFactory = baseFactory.WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Production");
            builder.UseSetting("OpenApi:Enabled", "true");
        });

        using var enabledClient = enabledProdFactory.CreateClient();
        using var allowedResponse = await enabledClient.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, allowedResponse.StatusCode);
    }

    [Fact]
    public void RollingJsonFileLogEventSinkWritesStructuredJsonLines()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"ledgerflow-sink-test-{Guid.NewGuid():N}");
        try
        {
            using (var sink = new RollingJsonFileLogEventSink(tempDir))
            {
                var logEvent = new LogEvent(
                    new DateTimeOffset(2026, 12, 16, 13, 0, 0, TimeSpan.Zero),
                    LogEventLevel.Information,
                    null,
                    new MessageTemplateParser().Parse("Test event {Value}"),
                    [
                        new LogEventProperty("CorrelationId", new ScalarValue("corr-123")),
                        new LogEventProperty("Value", new ScalarValue(42))
                    ]);

                sink.Emit(logEvent);
            }

            var expectedFile = Path.Combine(tempDir, "ledgerflow-20261216.jsonl");
            Assert.True(File.Exists(expectedFile));
            var line = File.ReadAllText(expectedFile).Trim();
            using var json = JsonDocument.Parse(line);
            Assert.Equal("Information", json.RootElement.GetProperty("level").GetString());
            Assert.Equal("Test event 42", json.RootElement.GetProperty("message").GetString());
            Assert.Equal("corr-123", json.RootElement.GetProperty("correlationId").GetString());
            Assert.Equal("42", json.RootElement.GetProperty("properties").GetProperty("Value").GetString());
        }
        finally
        {
            if (Directory.Exists(tempDir))
            {
                Directory.Delete(tempDir, recursive: true);
            }
        }
    }

    [Fact]
    public async Task ConfiguredIntegrationCredentialProviderUnprotectsDpapiSecretOnWindows()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        const string plaintext = "Dpapi-Webhook-Secret-2026!";
        var protectedBytes = ProtectedData.Protect(
            Encoding.UTF8.GetBytes(plaintext),
            null,
            DataProtectionScope.CurrentUser);
        var configuredSecret = "dpapi:" + Convert.ToBase64String(protectedBytes);

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Integrations:Credentials:webhook-dpapi:SystemKey"] = "BANK.API",
                ["Integrations:Credentials:webhook-dpapi:Environment"] = "Test",
                ["Integrations:Credentials:webhook-dpapi:Scheme"] = "HmacSha256",
                ["Integrations:Credentials:webhook-dpapi:Secret"] = configuredSecret
            })
            .Build();

        var provider = new ConfiguredIntegrationCredentialProvider(configuration);
        var credential = await provider.GetAsync(
            new IntegrationCredentialRequest("BANK.API", "webhook-dpapi", IntegrationEnvironment.Test),
            TestContext.Current.CancellationToken);

        Assert.NotNull(credential);
        Assert.Equal("HmacSha256", credential.Scheme);
        Assert.Equal(plaintext, new string(credential.Secret.Span));
    }

    [Fact]
    public async Task AnonymousUnknownRouteIsRejectedByFallbackPolicy()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/unknown-route", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task OpenApiIsNative32AndContainsSecurityFoundationPaths()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        response.EnsureSuccessStatusCode();

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal("3.2.0", document.RootElement.GetProperty("openapi").GetString());

        var info = document.RootElement.GetProperty("info");
        Assert.Equal("LedgerFlow API", info.GetProperty("title").GetString());
        Assert.Equal("1.0", info.GetProperty("version").GetString());

        var securitySchemes = document.RootElement
            .GetProperty("components")
            .GetProperty("securitySchemes");
        Assert.True(securitySchemes.TryGetProperty("Bearer", out _));
        Assert.True(securitySchemes.TryGetProperty("IntegrationWebhook", out _));

        var paths = document.RootElement.GetProperty("paths");
        Assert.True(paths.TryGetProperty("/health/live", out _));
        Assert.True(paths.TryGetProperty("/health/ready", out _));
        Assert.True(paths.TryGetProperty("/api/v1/system/version", out _));
        Assert.True(paths.TryGetProperty("/api/v1/auth/login", out _));
        Assert.True(paths.TryGetProperty("/api/v1/auth/me", out _));
        Assert.True(paths.TryGetProperty("/api/v1/auth/logout", out _));
    }

    [Fact]
    public async Task DesktopServerHealthClientRepresentsIncompatibleServerVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = new HttpClient(new IncompatibleServerHandler())
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var desktopClient = new ServerHealthClient(client);

        var result = await desktopClient.ProbeAsync(cancellationToken);

        Assert.True(result.IsReachable);
        Assert.False(result.Compatibility.IsCompatible);
        Assert.Contains("mismatch", result.Compatibility.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DesktopServerHealthClientRejectsServerMinimumAboveDesktopAssemblyVersion()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = new HttpClient(new MinimumDesktopVersionHandler())
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var desktopClient = new ServerHealthClient(client);

        var result = await desktopClient.ProbeAsync(cancellationToken);

        Assert.True(result.IsReachable);
        Assert.False(result.Compatibility.IsCompatible);
        Assert.Contains("upgrade required", result.Compatibility.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class MinimumDesktopVersionHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath;

            if (path is "/health/live" or "/health/ready")
            {
                return Task.FromResult(Json(HttpStatusCode.OK, new HealthResponse("Healthy")));
            }

            if (path == "/api/v1/system/version")
            {
                return Task.FromResult(Json(
                    HttpStatusCode.OK,
                    new SystemVersionResponse(
                        "LedgerFlow",
                        "1.0",
                        "1.0.0",
                        "99.0.0",
                        TestSystemReadinessProbe.SchemaVersion,
                        TestSystemReadinessProbe.SchemaVersion,
                        true,
                        false)));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(HttpStatusCode statusCode, T value) =>
            new(statusCode)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(value),
                    Encoding.UTF8,
                    "application/json")
            };
    }

    private sealed class IncompatibleServerHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var path = request.RequestUri?.AbsolutePath;

            if (path is "/health/live" or "/health/ready")
            {
                return Task.FromResult(Json(HttpStatusCode.OK, new HealthResponse("Healthy")));
            }

            if (path == "/api/v1/system/version")
            {
                return Task.FromResult(Json(
                    HttpStatusCode.OK,
                    new SystemVersionResponse(
                    "LedgerFlow",
                    "2.0",
                    "2.0.0",
                    "2.0.0",
                    TestSystemReadinessProbe.SchemaVersion,
                    TestSystemReadinessProbe.SchemaVersion,
                    true,
                    false)));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json<T>(HttpStatusCode statusCode, T value) =>
            new(statusCode)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(value),
                    Encoding.UTF8,
                    "application/json")
            };
    }
}
