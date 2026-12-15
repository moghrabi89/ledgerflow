using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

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
