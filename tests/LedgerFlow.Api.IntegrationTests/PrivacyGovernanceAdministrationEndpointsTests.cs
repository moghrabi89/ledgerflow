using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacyGovernanceAdministrationEndpointsTests
    : IClassFixture<PrivacyGovernanceTestWebApplicationFactory>
{
    private readonly PrivacyGovernanceTestWebApplicationFactory _factory;

    public PrivacyGovernanceAdministrationEndpointsTests(
        PrivacyGovernanceTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GovernanceRequiresAuthenticationAndDedicatedPermission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = _factory.CreateClient();
        using var anonymousResponse = await anonymous.GetAsync(
            "/api/v1/privacy/governance/notices",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var limited = await AuthenticatedClientAsync(
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        using var forbidden = await limited.GetAsync(
            "/api/v1/privacy/governance/notices",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task PrivacyAdminCanRegisterPolicyNoticeActivityAndConsentThenWithdraw()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        using var policyResponse = await client.PostAsJsonAsync(
            "/api/v1/privacy/governance/retention-policies",
            new CreatePrivacyRetentionPolicyRequest(
                "CUSTOMER-FINANCE",
                (byte)DataClassification.SensitivePersonal,
                new DateOnly(2026, 1, 1),
                null,
                3650),
            cancellationToken);
        policyResponse.EnsureSuccessStatusCode();
        var policy = await policyResponse.Content.ReadFromJsonAsync<PrivacyRetentionPolicyResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(policy);

        using var noticeResponse = await client.PostAsJsonAsync(
            "/api/v1/privacy/governance/notices",
            new CreatePrivacyNoticeVersionRequest(
                "CUSTOMER-NOTICE",
                "1.0",
                new string('A', 64),
                new DateOnly(2026, 12, 9),
                null),
            cancellationToken);
        noticeResponse.EnsureSuccessStatusCode();
        var notice = await noticeResponse.Content.ReadFromJsonAsync<PrivacyNoticeVersionResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(notice);

        using var activityResponse = await client.PostAsJsonAsync(
            "/api/v1/privacy/governance/processing-activities",
            new CreatePrivacyProcessingActivityRequest(
                "CUSTOMER-BILLING",
                "Customer billing",
                "Generate and reconcile customer billing.",
                "DEPLOYMENT-CONFIGURED-BASIS",
                "Identity and financial billing data.",
                "Natural-person customers.",
                "Authorized billing recipients.",
                false,
                null,
                "Access control, encryption and audit.",
                (byte)DataClassification.SensitivePersonal,
                policy.Id,
                notice.Id,
                true,
                "LedgerFlow Controller",
                "controller-ref",
                "Approved Processor",
                "processor-ref",
                "Privacy DPO",
                "dpo-ref",
                (byte)PrivacyProcessingRiskLevel.High,
                (byte)PrivacyDpiaStatus.Completed,
                "DPIA-2026-001",
                new DateOnly(2026, 12, 9),
                null),
            cancellationToken);
        activityResponse.EnsureSuccessStatusCode();
        var activity = await activityResponse.Content.ReadFromJsonAsync<PrivacyProcessingActivityResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(activity);

        using var consentResponse = await client.PostAsJsonAsync(
            "/api/v1/privacy/governance/consents",
            new GrantPrivacyConsentRequest(
                activity.Id,
                notice.Id,
                "Party",
                42,
                "CONSENT-EVIDENCE-001"),
            cancellationToken);
        consentResponse.EnsureSuccessStatusCode();
        var consent = await consentResponse.Content.ReadFromJsonAsync<PrivacyConsentResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(consent);
        Assert.Null(consent.WithdrawnAtUtc);

        var listed = await client.GetFromJsonAsync<PrivacyConsentResponse[]>(
            "/api/v1/privacy/governance/consents?subjectType=Party&subjectId=42",
            cancellationToken);
        Assert.NotNull(listed);
        Assert.Contains(listed, item => item.Id == consent.Id);

        using var withdrawalResponse = await client.PostAsJsonAsync(
            $"/api/v1/privacy/governance/consents/{consent.Id}/withdraw",
            new WithdrawPrivacyConsentRequest(
                "Subject withdrew consent.",
                consent.RowVersion),
            cancellationToken);
        withdrawalResponse.EnsureSuccessStatusCode();
        var withdrawn = await withdrawalResponse.Content.ReadFromJsonAsync<PrivacyConsentResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(withdrawn);
        Assert.NotNull(withdrawn.WithdrawnAtUtc);
    }

    [Fact]
    public async Task HighRiskProcessingWithoutDpiaReturnsValidationProblem()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);

        using var response = await client.PostAsJsonAsync(
            "/api/v1/privacy/governance/processing-activities",
            new CreatePrivacyProcessingActivityRequest(
                "HIGH-RISK-INVALID",
                "High-risk invalid",
                "High-risk processing.",
                "DEPLOYMENT-CONFIGURED-BASIS",
                "Sensitive data.",
                "Natural persons.",
                null,
                false,
                null,
                "Security controls.",
                (byte)DataClassification.SensitivePersonal,
                1,
                2,
                false,
                "Controller",
                "controller-ref",
                null,
                null,
                null,
                null,
                (byte)PrivacyProcessingRiskLevel.High,
                (byte)PrivacyDpiaStatus.NotRequired,
                null,
                new DateOnly(2026, 12, 9),
                null),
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
            new LoginRequest(username, password, "PRIVACY-GOVERNANCE-TEST"),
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
