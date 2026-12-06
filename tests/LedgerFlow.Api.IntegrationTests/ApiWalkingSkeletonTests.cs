using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using Microsoft.AspNetCore.Mvc.Testing;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ApiWalkingSkeletonTests : IClassFixture<WebApplicationFactory<Program>>
{
    private readonly WebApplicationFactory<Program> _factory;

    public ApiWalkingSkeletonTests(WebApplicationFactory<Program> factory)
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
    public async Task VersionEndpointReturnsCompatibleContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        var version = await client.GetFromJsonAsync<SystemVersionResponse>(
            "/api/v1/system/version",
            cancellationToken);

        Assert.NotNull(version);
        Assert.Equal("LedgerFlow", version.Product);
        Assert.Equal("1.0", version.ApiVersion);
    }

    [Fact]
    public async Task CorrelationIdIsPropagated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        request.Headers.Add("X-Correlation-ID", "p01-integration-test");

        using var response = await client.SendAsync(request, cancellationToken);

        Assert.True(response.Headers.TryGetValues("X-Correlation-ID", out var values));
        Assert.Contains("p01-integration-test", values);
    }

    [Fact]
    public async Task UnknownRouteReturnsProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/unknown-route", cancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType;

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", mediaType);

        using var document = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(404, document.RootElement.GetProperty("status").GetInt32());
        Assert.True(document.RootElement.TryGetProperty("traceId", out _));
        Assert.True(document.RootElement.TryGetProperty("code", out _));
    }

    [Fact]
    public async Task OpenApiIsNative32AndContainsWalkingSkeletonPaths()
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
    }

    [Fact]
    public async Task DesktopServerHealthClientReachesApiAndReportsCompatible()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var desktopClient = new ServerHealthClient(client);

        var result = await desktopClient.ProbeAsync(cancellationToken);

        Assert.True(result.IsReachable);
        Assert.True(result.Compatibility.IsCompatible);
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
                    new SystemVersionResponse("LedgerFlow", "2.0", "2.0.0", "2.0.0")));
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
