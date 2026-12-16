using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SecurityAdministrationEndpointTests
    : IClassFixture<SecurityTestWebApplicationFactory>
{
    private readonly SecurityTestWebApplicationFactory _factory;

    public SecurityAdministrationEndpointTests(SecurityTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task AdministrationEndpointsRequireAuthenticationAndPermission()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var anonymous = _factory.CreateClient();

        using var anonymousResponse = await anonymous.GetAsync(
            "/api/v1/administration/users",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);

        using var limited = _factory.CreateClient();
        await AuthenticateAsync(
            limited,
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var forbidden = await limited.GetAsync(
            "/api/v1/administration/users",
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
    }

    [Fact]
    public async Task SecurityAdministratorCanUseTheControlledAdministrationSurface()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        await AuthenticateAsync(
            client,
            "security-admin",
            "Admin-Security-2026!",
            cancellationToken);

        var catalog = await client.GetFromJsonAsync<AdministrationPermissionCatalogResponse>(
            "/api/v1/administration/permissions",
            cancellationToken);
        Assert.NotNull(catalog);
        Assert.Contains("Users.Manage", catalog.PermissionKeys);
        Assert.Contains("Roles.Manage", catalog.PermissionKeys);

        using var createRoleResponse = await client.PostAsJsonAsync(
            "/api/v1/administration/roles",
            new CreateAdministrationRoleRequest("Operations"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createRoleResponse.StatusCode);
        var role = await createRoleResponse.Content.ReadFromJsonAsync<AdministrationRoleResponse>(
            cancellationToken);
        Assert.NotNull(role);

        using var permissionsResponse = await client.PutAsJsonAsync(
            $"/api/v1/administration/roles/{role.Id}/permissions",
            new SetAdministrationRolePermissionsRequest(
                ["Reports.View", "Users.Manage"],
                "Approved role permissions",
                role.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, permissionsResponse.StatusCode);

        using var createUserResponse = await client.PostAsJsonAsync(
            "/api/v1/administration/users",
            new CreateAdministrationUserRequest(
                "ops.user",
                "Operations User",
                "Strong-Operations-2026!"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Created, createUserResponse.StatusCode);
        var createBody = await createUserResponse.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("password", createBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("hash", createBody, StringComparison.OrdinalIgnoreCase);

        var user = await createUserResponse.Content.ReadFromJsonAsync<AdministrationUserResponse>(
            cancellationToken);
        Assert.NotNull(user);

        using var assignResponse = await client.PutAsJsonAsync(
            $"/api/v1/administration/users/{user.Id}/roles",
            new SetAdministrationUserRolesRequest(
                [role.Id],
                "Approved operations access",
                user.RowVersion),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, assignResponse.StatusCode);

        using var selfDeactivate = await client.PutAsJsonAsync(
            "/api/v1/administration/users/11/state",
            new SetAdministrationUserStateRequest(
                false,
                "Unsafe self disable",
                Convert.ToBase64String(BitConverter.GetBytes(1L))),
            cancellationToken);
        Assert.Equal(HttpStatusCode.Conflict, selfDeactivate.StatusCode);
        Assert.Contains(
            "SELF_LOCKOUT_BLOCKED",
            await selfDeactivate.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task UserRoleAssignmentRequiresUsersAndRolesManagementPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        await AuthenticateAsync(
            client,
            "users-admin",
            "Users-Security-2026!",
            cancellationToken);

        using var response = await client.PutAsJsonAsync(
            "/api/v1/administration/users/20/roles",
            new SetAdministrationUserRolesRequest(
                [30],
                "Attempt without role administration",
                Convert.ToBase64String(BitConverter.GetBytes(1L))),
            cancellationToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ResettingPasswordImmediatelyInvalidatesUsersActiveBearerToken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var targetClient = _factory.CreateClient();
        await AuthenticateAsync(
            targetClient,
            "limited1",
            "Secondary-2026!",
            cancellationToken);

        using var beforeReset = await targetClient.GetAsync("/api/v1/auth/me", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, beforeReset.StatusCode);

        using var adminClient = _factory.CreateClient();
        await AuthenticateAsync(
            adminClient,
            "security-admin",
            "Admin-Security-2026!",
            cancellationToken);

        using var resetResponse = await adminClient.PutAsJsonAsync(
            "/api/v1/administration/users/5/password",
            new ResetAdministrationUserPasswordRequest(
                "Rotated-Strong-Password-2026!",
                "Security incident password rotation",
                Convert.ToBase64String(BitConverter.GetBytes(1L))),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, resetResponse.StatusCode);

        using var afterReset = await targetClient.GetAsync("/api/v1/auth/me", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterReset.StatusCode);
    }

    [Fact]
    public async Task DeactivatingUserImmediatelyInvalidatesUsersActiveBearerToken()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var targetClient = _factory.CreateClient();
        await AuthenticateAsync(
            targetClient,
            "receipt-drafter",
            "Secondary-2026!",
            cancellationToken);

        using var beforeDeactivate = await targetClient.GetAsync("/api/v1/auth/me", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, beforeDeactivate.StatusCode);

        using var adminClient = _factory.CreateClient();
        await AuthenticateAsync(
            adminClient,
            "security-admin",
            "Admin-Security-2026!",
            cancellationToken);

        using var deactivateResponse = await adminClient.PutAsJsonAsync(
            "/api/v1/administration/users/8/state",
            new SetAdministrationUserStateRequest(
                false,
                "Offboarding user deactivation",
                Convert.ToBase64String(BitConverter.GetBytes(1L))),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, deactivateResponse.StatusCode);

        using var afterDeactivate = await targetClient.GetAsync("/api/v1/auth/me", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, afterDeactivate.StatusCode);
    }

    private static async Task AuthenticateAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "SECURITY-ADMIN-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken);
        Assert.NotNull(login);

        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
    }
}
