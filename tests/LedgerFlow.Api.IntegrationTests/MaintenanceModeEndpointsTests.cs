using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using LedgerFlow.Api.Operations;
using LedgerFlow.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class MaintenanceModeEndpointsTests
    : IClassFixture<MaintenanceModeTestWebApplicationFactory>
{
    private readonly MaintenanceModeTestWebApplicationFactory _factory;

    public MaintenanceModeEndpointsTests(
        MaintenanceModeTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MaintenanceModeBlocksAuthenticatedFinancialWritesBeforeEndpointExecution()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await PostInvalidJournalAsync(
            client,
            cancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("MAINTENANCE_MODE", body, StringComparison.Ordinal);
        Assert.DoesNotContain("connection", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sql", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MaintenanceModeKeepsAuthenticationAndVersionAvailableButReadyFailsClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var live = await client.GetAsync("/health/live", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        using var ready = await client.GetAsync("/health/ready", cancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var health = await ready.Content.ReadFromJsonAsync<HealthResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(health);
        Assert.Equal("NotReady", health.Status);

        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var version = await client.GetFromJsonAsync<SystemVersionResponse>(
            "/api/v1/system/version",
            cancellationToken);
        Assert.NotNull(version);
        Assert.True(version.SchemaCompatible);
        Assert.True(version.MaintenanceMode);
    }

    [Fact]
    public async Task NormalModeDoesNotInterceptFinancialEndpointValidation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var normalFactory = new SecurityTestWebApplicationFactory();
        using var client = normalFactory.CreateClient();
        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await PostInvalidJournalAsync(
            client,
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("MAINTENANCE_MODE", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AllCurrentFinancialMutationRoutesCarryMaintenanceMetadata()
    {
        using var client = _factory.CreateClient();

        var endpoints = _factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        var expected = new HashSet<string>(StringComparer.Ordinal)
        {
            "POST /api/v1/journals",
            "PUT /api/v1/journals/{id:long}",
            "POST /api/v1/journals/{id:long}/discard",
            "POST /api/v1/journals/{id:long}/post",
            "POST /api/v1/journals/{id:long}/reverse",
            "POST /api/v1/receipts",
            "POST /api/v1/payments",
            "PUT /api/v1/vouchers/{id:long}",
            "POST /api/v1/vouchers/{id:long}/discard",
            "POST /api/v1/vouchers/{id:long}/post",
            "POST /api/v1/vouchers/{id:long}/reverse"
        };

        var actual = endpoints
            .SelectMany(endpoint =>
            {
                var route = endpoint.RoutePattern.RawText;
                var methods = endpoint.Metadata
                    .GetMetadata<HttpMethodMetadata>()?
                    .HttpMethods ?? [];

                return methods.Select(method => new
                {
                    Endpoint = endpoint,
                    Key = $"{method} {route}"
                });
            })
            .Where(candidate => expected.Contains(candidate.Key))
            .ToArray();

        Assert.Equal(expected.Count, actual.Length);
        Assert.True(
            expected.SetEquals(
                actual.Select(candidate => candidate.Key)));

        Assert.All(
            actual,
            candidate => Assert.NotNull(
                candidate.Endpoint.Metadata.GetMetadata<FinancialWriteMetadata>()));
    }

    private static async Task<LoginResponse> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "MAINTENANCE-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<LoginResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Login response was empty.");
    }

    private static Task<HttpResponseMessage> PostInvalidJournalAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        const string json =
            """
            {
              "journalType": "invalid",
              "documentDate": "2026-12-07",
              "postingDate": "2026-12-07",
              "lines": []
            }
            """;

        return client.PostAsync(
            "/api/v1/journals",
            new StringContent(json, Encoding.UTF8, "application/json"),
            cancellationToken);
    }
}
