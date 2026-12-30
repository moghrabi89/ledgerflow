using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class SecurityAdministrationViewModelTests
{
    [Fact]
    public async Task LoadWorkspacePopulatesUsersRolesPermissionsAndAssignments()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client);

        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, viewModel.Users.Count);
        Assert.Equal(2, viewModel.TotalUsersCount);
        Assert.Equal(1, viewModel.ActiveUsersCount);
        Assert.Equal(2, viewModel.Roles.Count);
        Assert.Equal(2, viewModel.TotalRolesCount);
        Assert.Equal(4, viewModel.PermissionCatalog.Count);
        Assert.Equal(4, viewModel.AvailablePermissionsCount);
        Assert.NotNull(viewModel.SelectedUser);
        Assert.Equal("admin", viewModel.SelectedUser.Username);
        Assert.Equal(2, viewModel.UserRoleAssignments.Count);
        Assert.True(viewModel.UserRoleAssignments.Single(r => r.RoleId == 10).IsAssigned);
        Assert.False(viewModel.UserRoleAssignments.Single(r => r.RoleId == 20).IsAssigned);
        Assert.NotNull(viewModel.SelectedRole);
        Assert.Equal(4, viewModel.RolePermissionAssignments.Count);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task CreateUserValidatesIdentityAndPasswordBeforeApiCallAndAddsCreatedUser()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client)
        {
            NewUsernameInput = "   ",
            NewDisplayNameInput = "Operations User",
            NewUserPasswordInput = "Strong-Password-2026!"
        };

        await viewModel.CreateUserAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.CreateUserCalls);

        viewModel.NewUsernameInput = " ops.user ";
        viewModel.NewUserPasswordInput = "short";
        await viewModel.CreateUserAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.CreateUserCalls);

        viewModel.NewUserPasswordInput = "Strong-Password-2026!";
        await viewModel.CreateUserAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.CreateUserCalls);
        Assert.NotNull(client.LastCreateUser);
        Assert.Equal("ops.user", client.LastCreateUser.Username);
        Assert.Equal("Operations User", client.LastCreateUser.DisplayName);
        Assert.Equal("Strong-Password-2026!", client.LastCreateUser.Password);
        Assert.Contains(viewModel.Users, u => u.Username == "ops.user");
        Assert.Equal(string.Empty, viewModel.NewUsernameInput);
        Assert.Equal(string.Empty, viewModel.NewDisplayNameInput);
        Assert.Equal(string.Empty, viewModel.NewUserPasswordInput);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task ToggleUserStateRequiresReasonAndUpdatesUserCollection()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client);
        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedUser = viewModel.Users.Single(u => u.Username == "admin");
        viewModel.UserStateReasonInput = "   ";
        await viewModel.DeactivateSelectedUserAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.SetUserStateCalls);

        viewModel.UserStateReasonInput = "Offboarding user";
        await viewModel.DeactivateSelectedUserAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.SetUserStateCalls);
        Assert.NotNull(client.LastSetUserState);
        Assert.False(client.LastSetUserState.IsActive);
        Assert.Equal("Offboarding user", client.LastSetUserState.Reason);
        Assert.NotNull(viewModel.SelectedUser);
        Assert.False(viewModel.SelectedUser.IsActive);
        Assert.Equal(0, viewModel.ActiveUsersCount);
        Assert.Equal(string.Empty, viewModel.UserStateReasonInput);
    }

    [Fact]
    public async Task ResetUserPasswordValidatesPolicyAndReasonAndClearsSensitiveInputs()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client);
        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        viewModel.ResetPasswordInput = "too-short";
        viewModel.ResetPasswordReasonInput = "Incident rotation";
        await viewModel.ResetSelectedUserPasswordAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.ResetPasswordCalls);

        viewModel.ResetPasswordInput = "Rotated-Strong-Password-2026!";
        viewModel.ResetPasswordReasonInput = "";
        await viewModel.ResetSelectedUserPasswordAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.ResetPasswordCalls);

        viewModel.ResetPasswordReasonInput = "Quarterly security rotation";
        await viewModel.ResetSelectedUserPasswordAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.ResetPasswordCalls);
        Assert.NotNull(client.LastResetPasswordRequest);
        Assert.Equal("Rotated-Strong-Password-2026!", client.LastResetPasswordRequest.Password);
        Assert.Equal("Quarterly security rotation", client.LastResetPasswordRequest.Reason);
        Assert.Equal(string.Empty, viewModel.ResetPasswordInput);
        Assert.Equal(string.Empty, viewModel.ResetPasswordReasonInput);
    }

    [Fact]
    public async Task SaveUserRolesSendsSelectedRoleIdsAndUpdatesAssignedRoles()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client);
        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        viewModel.SelectedUser = viewModel.Users.Single(u => u.Username == "clerk");
        var customRole = viewModel.UserRoleAssignments.Single(r => r.RoleId == 20);
        customRole.IsAssigned = true;

        viewModel.UserRolesReasonInput = "";
        await viewModel.SaveSelectedUserRolesAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.SetUserRolesCalls);

        viewModel.UserRolesReasonInput = "Approved accounting clerk role";
        await viewModel.SaveSelectedUserRolesAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.SetUserRolesCalls);
        Assert.NotNull(client.LastSetUserRoles);
        Assert.Equal([20L], client.LastSetUserRoles.RoleIds);
        Assert.Equal("Approved accounting clerk role", client.LastSetUserRoles.Reason);
        Assert.NotNull(viewModel.SelectedUser);
        Assert.Contains(20L, viewModel.SelectedUser.RoleIds);
        Assert.Equal(string.Empty, viewModel.UserRolesReasonInput);
    }

    [Fact]
    public async Task CreateRoleAndAssignPermissionsUpdatesCustomRoleAndBlocksSystemRole()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new SecurityAdministrationViewModel(client);
        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        // System role permissions cannot be edited
        viewModel.SelectedRole = viewModel.Roles.Single(r => r.IsSystemRole);
        Assert.True(viewModel.IsSelectedRoleSystemRole);
        Assert.False(viewModel.CanEditSelectedRolePermissions);
        Assert.False(viewModel.SaveRolePermissionsCommand.CanExecute(null));

        viewModel.RolePermissionsReasonInput = "Attempt system role edit";
        await viewModel.SaveSelectedRolePermissionsAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.SetRolePermissionsCalls);

        // Create a custom role
        viewModel.NewRoleNameInput = "   ";
        await viewModel.CreateRoleAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.CreateRoleCalls);

        viewModel.NewRoleNameInput = " Auditor ";
        await viewModel.CreateRoleAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.CreateRoleCalls);
        Assert.NotNull(client.LastCreateRole);
        Assert.Equal("Auditor", client.LastCreateRole.Name);
        Assert.NotNull(viewModel.SelectedRole);
        Assert.Equal("Auditor", viewModel.SelectedRole.Name);
        Assert.True(viewModel.CanEditSelectedRolePermissions);

        // Assign permissions to the new custom role
        viewModel.RolePermissionAssignments.Single(p => p.PermissionKey == "Reports.View").IsAssigned = true;
        viewModel.RolePermissionAssignments.Single(p => p.PermissionKey == "Audit.View").IsAssigned = true;
        viewModel.RolePermissionsReasonInput = "Grant read-only audit access";

        await viewModel.SaveSelectedRolePermissionsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.SetRolePermissionsCalls);
        Assert.NotNull(client.LastSetRolePermissions);
        Assert.Equal(["Audit.View", "Reports.View"], client.LastSetRolePermissions.PermissionKeys);
        Assert.Equal("Grant read-only audit access", client.LastSetRolePermissions.Reason);
        Assert.Equal(2, viewModel.SelectedRole.Permissions.Count);
        Assert.Equal(string.Empty, viewModel.RolePermissionsReasonInput);
    }

    [Fact]
    public async Task ApiErrorsAreHandledGracefullyWithoutEscapingViewModel()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient
        {
            FailureStatusCode = HttpStatusCode.Forbidden,
            FailureProblemCode = "PERMISSION_DENIED"
        };
        var viewModel = new SecurityAdministrationViewModel(client);

        await viewModel.LoadWorkspaceAsync(TestContext.Current.CancellationToken);

        Assert.Empty(viewModel.Users);
        Assert.Empty(viewModel.Roles);
        Assert.False(viewModel.IsBusy);

        client.FailureStatusCode = HttpStatusCode.Conflict;
        client.FailureProblemCode = "SELF_LOCKOUT_BLOCKED";
        viewModel.Users.Add(new AdministrationUserResponse(
            1,
            "admin",
            "Administrator",
            true,
            null,
            [10],
            RowVersion(1)));
        viewModel.SelectedUser = viewModel.Users[0];
        viewModel.UserStateReasonInput = "Self deactivate";

        await viewModel.DeactivateSelectedUserAsync(TestContext.Current.CancellationToken);

        Assert.True(viewModel.SelectedUser.IsActive);
        Assert.False(viewModel.IsBusy);
    }

    private static string RowVersion(long value) =>
        Convert.ToBase64String(BitConverter.GetBytes(value));

    private sealed class RecordingClient : ISecurityAdministrationApiClient
    {
        private long _nextUserId = 100;
        private long _nextRoleId = 200;

        public HttpStatusCode? FailureStatusCode { get; set; }
        public string? FailureProblemCode { get; set; }

        public int CreateUserCalls { get; private set; }
        public int SetUserStateCalls { get; private set; }
        public int ResetPasswordCalls { get; private set; }
        public int SetUserRolesCalls { get; private set; }
        public int CreateRoleCalls { get; private set; }
        public int SetRolePermissionsCalls { get; private set; }

        public CreateAdministrationUserRequest? LastCreateUser { get; private set; }
        public SetAdministrationUserStateRequest? LastSetUserState { get; private set; }
        public ResetAdministrationUserPasswordRequest? LastResetPasswordRequest { get; private set; }
        public SetAdministrationUserRolesRequest? LastSetUserRoles { get; private set; }
        public CreateAdministrationRoleRequest? LastCreateRole { get; private set; }
        public SetAdministrationRolePermissionsRequest? LastSetRolePermissions { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<IReadOnlyList<AdministrationUserResponse>> ListUsersAsync(
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult<IReadOnlyList<AdministrationUserResponse>>(
                [
                    new(1, "admin", "System Administrator", true, DateTime.UtcNow, [10], RowVersion(1)),
                    new(2, "clerk", "Accounting Clerk", false, null, [], RowVersion(2))
                ]);
        }

        public Task<AdministrationUserResponse> CreateUserAsync(
            CreateAdministrationUserRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateUserCalls++;
            LastCreateUser = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationUserResponse(
                _nextUserId++,
                request.Username,
                request.DisplayName,
                true,
                null,
                [],
                RowVersion(10)));
        }

        public Task<AdministrationUserResponse> SetUserStateAsync(
            long userId,
            SetAdministrationUserStateRequest request,
            CancellationToken cancellationToken = default)
        {
            SetUserStateCalls++;
            LastSetUserState = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationUserResponse(
                userId,
                userId == 1 ? "admin" : "clerk",
                userId == 1 ? "System Administrator" : "Accounting Clerk",
                request.IsActive,
                DateTime.UtcNow,
                userId == 1 ? [10] : [],
                RowVersion(11)));
        }

        public Task<AdministrationUserResponse> ResetUserPasswordAsync(
            long userId,
            ResetAdministrationUserPasswordRequest request,
            CancellationToken cancellationToken = default)
        {
            ResetPasswordCalls++;
            LastResetPasswordRequest = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationUserResponse(
                userId,
                userId == 1 ? "admin" : "clerk",
                userId == 1 ? "System Administrator" : "Accounting Clerk",
                true,
                DateTime.UtcNow,
                userId == 1 ? [10] : [],
                RowVersion(12)));
        }

        public Task<AdministrationUserResponse> SetUserRolesAsync(
            long userId,
            SetAdministrationUserRolesRequest request,
            CancellationToken cancellationToken = default)
        {
            SetUserRolesCalls++;
            LastSetUserRoles = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationUserResponse(
                userId,
                userId == 1 ? "admin" : "clerk",
                userId == 1 ? "System Administrator" : "Accounting Clerk",
                true,
                null,
                request.RoleIds,
                RowVersion(13)));
        }

        public Task<IReadOnlyList<AdministrationRoleResponse>> ListRolesAsync(
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult<IReadOnlyList<AdministrationRoleResponse>>(
                [
                    new(10, "Administrator", true, ["Users.Manage", "Roles.Manage", "Reports.View", "Audit.View"], RowVersion(1)),
                    new(20, "Operations", false, ["Reports.View"], RowVersion(2))
                ]);
        }

        public Task<AdministrationRoleResponse> CreateRoleAsync(
            CreateAdministrationRoleRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateRoleCalls++;
            LastCreateRole = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationRoleResponse(
                _nextRoleId++,
                request.Name,
                false,
                [],
                RowVersion(20)));
        }

        public Task<AdministrationRoleResponse> SetRolePermissionsAsync(
            long roleId,
            SetAdministrationRolePermissionsRequest request,
            CancellationToken cancellationToken = default)
        {
            SetRolePermissionsCalls++;
            LastSetRolePermissions = request;
            ThrowIfConfigured();

            return Task.FromResult(new AdministrationRoleResponse(
                roleId,
                roleId == 20 ? "Operations" : "Auditor",
                false,
                request.PermissionKeys,
                RowVersion(21)));
        }

        public Task<AdministrationPermissionCatalogResponse> ListPermissionsAsync(
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(new AdministrationPermissionCatalogResponse(
                ["Audit.View", "Reports.View", "Roles.Manage", "Users.Manage"]));
        }

        private void ThrowIfConfigured()
        {
            if (FailureStatusCode.HasValue)
            {
                throw new SecurityAdministrationApiException(
                    FailureStatusCode.Value,
                    FailureProblemCode,
                    "Simulated error",
                    null,
                    "{}");
            }
        }
    }
}
