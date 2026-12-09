using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacySubjectRequestEndpointsTests
    : IClassFixture<PrivacySubjectRequestTestWebApplicationFactory>
{
    private readonly PrivacySubjectRequestTestWebApplicationFactory _factory;

    public PrivacySubjectRequestEndpointsTests(
        PrivacySubjectRequestTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PrivacyRequestsRequireAuthenticationAndDedicatedPermission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = _factory.CreateClient();

        using var anonymousResponse = await anonymous.GetAsync(
            "/api/v1/privacy/subject-requests",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var forbidden = await limited.GetAsync(
            "/api/v1/privacy/subject-requests",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PrivacyAdminCanCreateReviewApproveAndCompleteControlledRequest()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        using var createdResponse = await client.PostAsJsonAsync(
            "/api/v1/privacy/subject-requests",
            new CreatePrivacySubjectRequestRequest(
                "DSR-API-001",
                (byte)PrivacySubjectRequestKind.Access,
                "Party",
                42,
                "Controlled access request.",
                DateTime.UtcNow.AddDays(20),
                [10]),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createdResponse.StatusCode);

        var created = await createdResponse.Content.ReadFromJsonAsync<PrivacySubjectRequestResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(created);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Open, created.Status);

        using var reviewedResponse = await client.PostAsJsonAsync(
            $"/api/v1/privacy/subject-requests/{created.Id}/review",
            new ReviewPrivacySubjectRequestRequest(created.RowVersion),
            cancellationToken);
        reviewedResponse.EnsureSuccessStatusCode();
        var reviewed = await reviewedResponse.Content.ReadFromJsonAsync<PrivacySubjectRequestResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(reviewed);
        Assert.Equal((byte)PrivacySubjectRequestStatus.InReview, reviewed.Status);

        using var decisionResponse = await client.PostAsJsonAsync(
            $"/api/v1/privacy/subject-requests/{created.Id}/decision",
            new DecidePrivacySubjectRequestRequest(
                true,
                "Identity and scope verified.",
                reviewed.RowVersion),
            cancellationToken);
        decisionResponse.EnsureSuccessStatusCode();
        var approved = await decisionResponse.Content.ReadFromJsonAsync<PrivacySubjectRequestResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(approved);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Approved, approved.Status);

        using var completionResponse = await client.PostAsJsonAsync(
            $"/api/v1/privacy/subject-requests/{created.Id}/complete",
            new CompletePrivacySubjectRequestRequest(
                "CASE-EXECUTION-API-001",
                approved.RowVersion)
            {
                CompletionArtifactHashSha256 = new string('D', 64)
            },
            cancellationToken);
        completionResponse.EnsureSuccessStatusCode();
        var completed = await completionResponse.Content.ReadFromJsonAsync<PrivacySubjectRequestResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(completed);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Completed, completed.Status);
        Assert.Equal("CASE-EXECUTION-API-001", completed.CompletionReference);
    }

    [Fact]
    public async Task InvalidDueDateReturnsValidationProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/privacy/subject-requests",
            new CreatePrivacySubjectRequestRequest(
                "DSR-API-INVALID",
                (byte)PrivacySubjectRequestKind.Correction,
                "Party",
                42,
                "Invalid due date.",
                new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                [10]),
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(
            "VALIDATION_FAILED",
            await response.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();

        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "PRIVACY-REQUEST-TEST"),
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
