using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AuditViewerEndpointsTests
    : IClassFixture<AuditViewerTestWebApplicationFactory>
{
    private readonly AuditViewerTestWebApplicationFactory _factory;

    public AuditViewerEndpointsTests(AuditViewerTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AuditViewerRequiresAuthenticationAndAuditViewPermission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = _factory.CreateClient();

        using var anonymousResponse = await anonymous.GetAsync(
            "/api/v1/audit",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var forbidden = await limited.GetAsync(
            "/api/v1/audit",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task AuditorReceivesCompanyScopedFilteredCursorPage()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "auditor1",
            "Audit-Security-2026!",
            cancellationToken);

        var first = await client.GetFromJsonAsync<AuditEventPageResponse>(
            "/api/v1/audit?pageSize=2",
            cancellationToken);

        Assert.NotNull(first);
        Assert.Equal(2, first.Items.Count);
        Assert.DoesNotContain(first.Items, item => item.EntityId == 99);
        Assert.NotNull(first.NextBeforeId);

        var second = await client.GetFromJsonAsync<AuditEventPageResponse>(
            $"/api/v1/audit?pageSize=2&beforeId={first.NextBeforeId}",
            cancellationToken);

        Assert.NotNull(second);
        var remaining = Assert.Single(second.Items);
        Assert.Equal("USER_CREATED", remaining.EventType);
        Assert.Null(second.NextBeforeId);

        var filtered = await client.GetFromJsonAsync<AuditEventPageResponse>(
            "/api/v1/audit?pageSize=10&entityType=AccountingPeriod",
            cancellationToken);

        Assert.NotNull(filtered);
        Assert.Equal(2, filtered.Items.Count);
        Assert.All(filtered.Items, item => Assert.Equal("AccountingPeriod", item.EntityType));
        Assert.DoesNotContain(filtered.Items, item => item.EntityId == 99);
    }

    [Fact]
    public async Task InvalidAuditQueryReturnsValidationProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "auditor1",
            "Audit-Security-2026!",
            cancellationToken);

        using var response = await client.GetAsync(
            "/api/v1/audit?pageSize=201",
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApiExposesAuditAsReadOnlyGetSurface()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);

        var path = document.RootElement
            .GetProperty("paths")
            .GetProperty("/api/v1/audit");

        Assert.True(path.TryGetProperty("get", out _));
        Assert.False(path.TryGetProperty("post", out _));
        Assert.False(path.TryGetProperty("put", out _));
        Assert.False(path.TryGetProperty("patch", out _));
        Assert.False(path.TryGetProperty("delete", out _));
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "AUDIT-VIEWER-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        return client;
    }
}
