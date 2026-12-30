using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Operations;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ApplicationReleaseEndpointsTests
    : IClassFixture<ApplicationReleaseTestWebApplicationFactory>
{
    private readonly ApplicationReleaseTestWebApplicationFactory _factory;

    public ApplicationReleaseEndpointsTests(ApplicationReleaseTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task SettingsAdminRecordsReleaseIdempotentlyAndCanReadLatest()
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

        var request = ValidRequest();
        using var first = await client.PostAsJsonAsync(
            "/api/v1/system/releases",
            request,
            cancellationToken);
        using var second = await client.PostAsJsonAsync(
            "/api/v1/system/releases",
            request,
            cancellationToken);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, _factory.ReleaseStore.RecordCount);

        var firstRelease = await first.Content.ReadFromJsonAsync<ApplicationReleaseResponse>(
            cancellationToken: cancellationToken);
        var secondRelease = await second.Content.ReadFromJsonAsync<ApplicationReleaseResponse>(
            cancellationToken: cancellationToken);
        var latest = await client.GetFromJsonAsync<ApplicationReleaseResponse>(
            "/api/v1/system/releases/latest",
            cancellationToken);

        Assert.NotNull(firstRelease);
        Assert.NotNull(secondRelease);
        Assert.NotNull(latest);
        Assert.Equal(firstRelease.Id, secondRelease.Id);
        Assert.Equal(firstRelease.Id, latest.Id);
        Assert.Equal(request.GitCommitSha, latest.GitCommitSha);
        Assert.Equal(request.ArtifactSha256, latest.ArtifactSha256);
    }

    [Fact]
    public async Task LimitedUserCannotRecordReleaseEvidence()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(
            client,
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/system/releases",
            ValidRequest(),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

        using var latestResponse = await client.GetAsync(
            "/api/v1/system/releases/latest",
            cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, latestResponse.StatusCode);
    }

    [Fact]
    public async Task RuntimeIdentityMismatchIsRejected()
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

        using var response = await client.PostAsJsonAsync(
            "/api/v1/system/releases",
            ValidRequest() with { ApplicationVersion = "9.9.9" },
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApiContainsApplicationReleaseOperations()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/system/releases", out var releasePath));
        Assert.True(releasePath.TryGetProperty("post", out _));
        Assert.True(paths.TryGetProperty("/api/v1/system/releases/latest", out var latestPath));
        Assert.True(latestPath.TryGetProperty("get", out _));
    }

    private static RecordApplicationReleaseRequest ValidRequest() =>
        new(
            typeof(Program).Assembly.GetName().Version?.ToString(3) ?? "0.15.2",
            "1.0",
            TestSystemReadinessProbe.SchemaVersion,
            "0123456789abcdef0123456789abcdef01234567",
            new string('1', 64),
            "controlled deployment");

    private static async Task<LoginResponse> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "COMPANY-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<LoginResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Login response was empty.");
    }
}
