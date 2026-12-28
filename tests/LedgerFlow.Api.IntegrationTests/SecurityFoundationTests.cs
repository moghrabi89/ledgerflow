using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SecurityFoundationTests : IClassFixture<SecurityTestWebApplicationFactory>
{
    private static readonly string[] ExpectedAnonymousRoutes =
    [
        "api/v1/auth/login",
        "health/live",
        "health/ready",
        "openapi/{documentName}.json"
    ];

    private readonly SecurityTestWebApplicationFactory _factory;

    public SecurityFoundationTests(SecurityTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task ValidLoginMeProtectedEndpointAndLogoutFormARevocableFlow()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);

        Assert.DoesNotContain('.', login.AccessToken);
        Assert.True(login.ExpiresAtUtc > DateTime.UtcNow);
        Assert.Contains("Reports.View", login.User.Permissions);
        Assert.Contains("Journal.View", login.User.Permissions);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var me = await client.GetFromJsonAsync<AuthenticatedUserResponse>("/api/v1/auth/me", cancellationToken);
        Assert.NotNull(me);
        Assert.Equal("accountant1", me.Username);
        Assert.DoesNotContain(me.Permissions, permission => string.IsNullOrWhiteSpace(permission));

        using var versionResponse = await client.GetAsync("/api/v1/system/version", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, versionResponse.StatusCode);
        var version = await versionResponse.Content.ReadFromJsonAsync<SystemVersionResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(version);
        Assert.True(version.SchemaCompatible);
        Assert.Equal(
            TestSystemReadinessProbe.SchemaVersion,
            version.AppliedSchemaVersion);

        var desktopClient = new ServerHealthClient(client);
        var probe = await desktopClient.ProbeAsync(cancellationToken);
        Assert.True(probe.IsReachable);
        Assert.True(probe.Compatibility.IsCompatible);

        using var logoutResponse = await client.PostAsync("/api/v1/auth/logout", null, cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);

        using var revokedResponse = await client.GetAsync("/api/v1/auth/me", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedResponse.StatusCode);

        Assert.Contains(_factory.Store.AuditEntries, entry => entry.EventType == "LOGIN_SUCCESS" && entry.UserId == 1);
        Assert.Contains(_factory.Store.AuditEntries, entry => entry.EventType == "LOGOUT" && entry.UserId == 1);
    }

    [Fact]
    public async Task InvalidUnknownAndAmbiguousCredentialsUseGenericFailure()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        foreach (var username in new[] { "does-not-exist", "shared" })
        {
            using var response = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest(username, "Wrong-Password", "TEST-PC"),
                cancellationToken);

            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.Contains("AUTH_INVALID_CREDENTIALS", body, StringComparison.Ordinal);
            Assert.DoesNotContain(username, body, StringComparison.Ordinal);
            Assert.DoesNotContain("PasswordHash", body, StringComparison.OrdinalIgnoreCase);
        }
    }

    [Fact]
    public async Task DisabledAndLockedUsersAreBlockedAfterCredentialVerification()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var disabled = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("disabled1", "Secondary-2026!", "TEST-PC"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, disabled.StatusCode);
        Assert.Contains(
            "AUTH_ACCOUNT_DISABLED",
            await disabled.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);

        using var locked = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("locked1", "Secondary-2026!", "TEST-PC"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Contains(
            "AUTH_ACCOUNT_LOCKED",
            await locked.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LockedAccountWithWrongPasswordReturnsGenericUnauthorizedWithoutEnumeration()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var wrongCredentialResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("locked1", "Wrong-Password-2026!", "TEST-PC"),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, wrongCredentialResponse.StatusCode);
        var body = await wrongCredentialResponse.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("AUTH_INVALID_CREDENTIALS", body, StringComparison.Ordinal);
        Assert.DoesNotContain("AUTH_ACCOUNT_LOCKED", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CompanyCodeDisambiguatesSharedUsernameAcrossTenants()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var ambiguous = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("shared", "Secondary-2026!", "TEST-PC"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, ambiguous.StatusCode);

        using var tenantOne = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("shared", "Secondary-2026!", "TEST-PC", "COMP1"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, tenantOne.StatusCode);
        var loginOne = await tenantOne.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
        Assert.NotNull(loginOne);
        Assert.Equal(6, loginOne.User.Id);
        Assert.Equal("Shared One", loginOne.User.DisplayName);

        using var tenantTwo = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("shared", "Secondary-2026!", "TEST-PC", "COMP2"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, tenantTwo.StatusCode);
        var loginTwo = await tenantTwo.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
        Assert.NotNull(loginTwo);
        Assert.Equal(7, loginTwo.User.Id);
        Assert.Equal("Shared Two", loginTwo.User.DisplayName);
    }

    [Fact]
    public async Task ChangePasswordValidatesCurrentPasswordPolicyRevokesSessionsAndAudits()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var isolatedFactory = new SecurityTestWebApplicationFactory();
        using var clientOne = isolatedFactory.CreateClient();
        using var clientTwo = isolatedFactory.CreateClient();

        var sessionOne = await LoginAsync(clientOne, "limited1", "Secondary-2026!", cancellationToken);
        var sessionTwo = await LoginAsync(clientTwo, "limited1", "Secondary-2026!", cancellationToken);

        clientOne.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", sessionOne.AccessToken);
        clientTwo.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", sessionTwo.AccessToken);

        using (var wrongCurrent = await clientOne.PostAsJsonAsync(
                   "/api/v1/auth/change-password",
                   new ChangePasswordRequest("Wrong-Current-2026!", "New-Strong-Password-2026!"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongCurrent.StatusCode);
            Assert.Contains(
                "AUTH_INVALID_CURRENT_PASSWORD",
                await wrongCurrent.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        using (var weakNew = await clientOne.PostAsJsonAsync(
                   "/api/v1/auth/change-password",
                   new ChangePasswordRequest("Secondary-2026!", "short"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, weakNew.StatusCode);
            Assert.Contains(
                "AUTH_PASSWORD_POLICY_VIOLATION",
                await weakNew.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        using (var changed = await clientOne.PostAsJsonAsync(
                   "/api/v1/auth/change-password",
                   new ChangePasswordRequest("Secondary-2026!", "Rotated-Strong-Pass-2026!"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NoContent, changed.StatusCode);
        }

        using (var revokedOne = await clientOne.GetAsync("/api/v1/auth/me", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revokedOne.StatusCode);
        }

        using (var revokedTwo = await clientTwo.GetAsync("/api/v1/auth/me", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, revokedTwo.StatusCode);
        }

        Assert.Contains(
            isolatedFactory.Store.AuditEntries,
            entry => entry.EventType == "AUTH_PASSWORD_CHANGED" && entry.UserId == 5);

        using var freshClient = isolatedFactory.CreateClient();
        using (var oldPasswordLogin = await freshClient.PostAsJsonAsync(
                   "/api/v1/auth/login",
                   new LoginRequest("limited1", "Secondary-2026!", "TEST-PC"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, oldPasswordLogin.StatusCode);
        }

        var newLogin = await LoginAsync(
            freshClient,
            "limited1",
            "Rotated-Strong-Pass-2026!",
            cancellationToken);
        Assert.Equal("limited1", newLogin.User.Username);
    }

    [Fact]
    public async Task FailedAttemptsLockTheAccountWithoutLeakingThePassword()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var failure = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest("lockme", "Never-The-Password", "TEST-PC"),
                cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, failure.StatusCode);
            Assert.DoesNotContain(
                "Never-The-Password",
                await failure.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        var user = _factory.Store.GetUser(4);
        Assert.Equal(5, user.FailedAccessCount);
        Assert.NotNull(user.LockoutEndUtc);
        Assert.True(user.LockoutEndUtc.Value > DateTime.UtcNow);
        Assert.Contains(_factory.Store.AuditEntries, entry => entry.EventType == "LOGIN_LOCKOUT" && entry.UserId == 4);

        using var correctButLocked = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("lockme", "Secondary-2026!", "TEST-PC"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.TooManyRequests, correctButLocked.StatusCode);
    }

    [Fact]
    public async Task ServerPermissionRequirementIsIndependentOfDesktopVisibility()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var authorization = _factory.Services.GetRequiredService<IAuthorizationService>();

        var permittedPrincipal = PrincipalWithPermissions("Reports.View");
        var deniedPrincipal = PrincipalWithPermissions("Journal.View");
        var requirement = new PermissionRequirement("Reports.View");

        var allowed = await authorization.AuthorizeAsync(permittedPrincipal, null, requirement);
        var denied = await authorization.AuthorizeAsync(deniedPrincipal, null, requirement);

        Assert.True(allowed.Succeeded);
        Assert.False(denied.Succeeded);
        cancellationToken.ThrowIfCancellationRequested();
    }

    [Fact]
    public void PasswordHashServiceNeverStoresThePlainPasswordRepresentation()
    {
        var passwordHasher = _factory.Services.GetRequiredService<IPasswordHashService>();
        const string secret = "A-Unique-Test-Password-2026!";

        var hash = passwordHasher.HashPassword(secret);

        Assert.NotEqual(secret, hash);
        Assert.Equal(
            PasswordVerificationOutcome.Success,
            passwordHasher.VerifyHashedPassword(hash, secret));
        Assert.Equal(
            PasswordVerificationOutcome.Failed,
            passwordHasher.VerifyHashedPassword(hash, "wrong-password"));
    }

    [Fact]
    public async Task AuthResponsesAndOpenApiNeverExposePasswordHash()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var loginResponse = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("accountant1", "Correct-Horse-2026!", "TEST-PC"),
            cancellationToken);
        var loginBody = await loginResponse.Content.ReadAsStringAsync(cancellationToken);
        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        Assert.DoesNotContain("passwordHash", loginBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Correct-Horse-2026!", loginBody, StringComparison.Ordinal);

        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();
        var openApiBody = await openApi.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("passwordHash", openApiBody, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task LoginBurstIsRateLimitedWithoutDisclosingSubmittedCredentials()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var factory = new SecurityTestWebApplicationFactory
        {
            LoginRateLimitPermitLimit = 5,
            LoginRateLimitWindowSeconds = 60
        };
        using var client = factory.CreateClient();
        const string submittedCredential = "Rate-Limit-Secret-2026!";

        for (var attempt = 0; attempt < 5; attempt++)
        {
            using var response = await client.PostAsJsonAsync(
                "/api/v1/auth/login",
                new LoginRequest($"unknown-{attempt}", submittedCredential, "RATE-LIMIT-TEST"),
                cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("unknown-over-limit", submittedCredential, "RATE-LIMIT-TEST"),
            cancellationToken);

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var body = await limited.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("AUTH_RATE_LIMITED", body, StringComparison.Ordinal);
        Assert.DoesNotContain(submittedCredential, body, StringComparison.Ordinal);
        Assert.DoesNotContain("unknown-over-limit", body, StringComparison.Ordinal);
        Assert.True(limited.Headers.RetryAfter is not null);
    }

    [Fact]
    public async Task InvalidBearerCredentialReturnsGenericProblemWithoutEchoingTheCredential()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        const string sensitiveCredential = "Very-Sensitive-Bearer-Credential";

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", sensitiveCredential);

        using var response = await client.GetAsync("/api/v1/system/version", cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain(sensitiveCredential, body, StringComparison.Ordinal);
        Assert.DoesNotContain("SHA256", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AUTHENTICATION_REQUIRED", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AnonymousSurfaceIsExplicitAndLimited()
    {
        var actual = _factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null)
            .Select(endpoint => NormalizeRoute(endpoint.RoutePattern.RawText))
            .Where(route => route.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(ExpectedAnonymousRoutes, actual);
    }

    [Fact]
    public void MutatingApiEndpointsRequireAnExplicitAuthorizationPolicy()
    {
        var endpoints = _factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .Where(endpoint => NormalizeRoute(endpoint.RoutePattern.RawText)
                .StartsWith("api/v1/", StringComparison.Ordinal))
            .ToArray();

        foreach (var endpoint in endpoints)
        {
            var route = NormalizeRoute(endpoint.RoutePattern.RawText);
            var methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];

            if (!methods.Any(IsMutationMethod) ||
                route is "api/v1/auth/login" or "api/v1/auth/logout")
            {
                continue;
            }

            var hasExplicitPolicy = endpoint.Metadata
                .OfType<IAuthorizeData>()
                .Any(authorize => !string.IsNullOrWhiteSpace(authorize.Policy));

            Assert.True(
                hasExplicitPolicy,
                $"Mutating endpoint '{string.Join(",", methods)} {route}' must declare an explicit authorization policy.");
        }
    }

    [Fact]
    public async Task AuthenticatedUnknownRouteStillReturnsProblemDetails404()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(client, "accountant1", "Correct-Horse-2026!", cancellationToken);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await client.GetAsync("/unknown-route", cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(cancellationToken));
        Assert.Equal(404, document.RootElement.GetProperty("status").GetInt32());
        Assert.True(document.RootElement.TryGetProperty("traceId", out _));
        Assert.True(document.RootElement.TryGetProperty("code", out _));
    }

    private static async Task<LoginResponse> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "TEST-PC"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
        return Assert.IsType<LoginResponse>(login);
    }

    private static ClaimsPrincipal PrincipalWithPermissions(params string[] permissions)
    {
        var claims = permissions.Select(permission => new Claim(LedgerFlowClaimTypes.Permission, permission));
        return new ClaimsPrincipal(new ClaimsIdentity(claims, "integration-test"));
    }

    private static string NormalizeRoute(string? rawText) =>
        (rawText ?? string.Empty).TrimStart('/');

    private static bool IsMutationMethod(string method) =>
        method is "POST" or "PUT" or "PATCH" or "DELETE";
}
