using System.Collections.ObjectModel;
using System.Net;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class SelectableRoleItem(long roleId, string name, bool isSystemRole, bool isAssigned) : ObservableObject
{
    private bool _isAssigned = isAssigned;

    public long RoleId { get; } = roleId;

    public string Name { get; } = name;

    public bool IsSystemRole { get; } = isSystemRole;

    public bool IsAssigned
    {
        get => _isAssigned;
        set => SetProperty(ref _isAssigned, value);
    }
}

public sealed class SelectablePermissionItem(string permissionKey, bool isAssigned) : ObservableObject
{
    private bool _isAssigned = isAssigned;

    public string PermissionKey { get; } = permissionKey;

    public bool IsAssigned
    {
        get => _isAssigned;
        set => SetProperty(ref _isAssigned, value);
    }
}

public sealed class SecurityAdministrationViewModel : LocalizedViewModelBase
{
    private readonly ISecurityAdministrationApiClient _client;

    private AdministrationUserResponse? _selectedUser;
    private AdministrationRoleResponse? _selectedRole;

    private string _newUsernameInput = string.Empty;
    private string _newDisplayNameInput = string.Empty;
    private string _newUserPasswordInput = string.Empty;

    private string _userStateReasonInput = string.Empty;
    private string _resetPasswordInput = string.Empty;
    private string _resetPasswordReasonInput = string.Empty;
    private string _userRolesReasonInput = string.Empty;

    private string _newRoleNameInput = string.Empty;
    private string _rolePermissionsReasonInput = string.Empty;

    private bool _isBusy;

    public SecurityAdministrationViewModel(
        ISecurityAdministrationApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadUsersCommand = new AsyncRelayCommand(LoadUsersAsync, () => !IsBusy);
        LoadRolesCommand = new AsyncRelayCommand(LoadRolesAsync, () => !IsBusy);

        CreateUserCommand = new AsyncRelayCommand(CreateUserAsync, () => !IsBusy);
        ActivateUserCommand = new AsyncRelayCommand(
            ct => SetSelectedUserStateAsync(true, ct),
            () => !IsBusy && SelectedUser is not null && !SelectedUser.IsActive);
        DeactivateUserCommand = new AsyncRelayCommand(
            ct => SetSelectedUserStateAsync(false, ct),
            () => !IsBusy && SelectedUser is not null && SelectedUser.IsActive);
        ResetUserPasswordCommand = new AsyncRelayCommand(
            ResetSelectedUserPasswordAsync,
            () => !IsBusy && SelectedUser is not null);
        SaveUserRolesCommand = new AsyncRelayCommand(
            SaveSelectedUserRolesAsync,
            () => !IsBusy && SelectedUser is not null);

        CreateRoleCommand = new AsyncRelayCommand(CreateRoleAsync, () => !IsBusy);
        SaveRolePermissionsCommand = new AsyncRelayCommand(
            SaveSelectedRolePermissionsAsync,
            () => !IsBusy && SelectedRole is not null && !SelectedRole.IsSystemRole);
    }

    public ObservableCollection<AdministrationUserResponse> Users { get; } = [];

    public ObservableCollection<AdministrationRoleResponse> Roles { get; } = [];

    public ObservableCollection<string> PermissionCatalog { get; } = [];

    public ObservableCollection<SelectableRoleItem> UserRoleAssignments { get; } = [];

    public ObservableCollection<SelectablePermissionItem> RolePermissionAssignments { get; } = [];

    public int TotalUsersCount => Users.Count;

    public int ActiveUsersCount => Users.Count(u => u.IsActive);

    public int TotalRolesCount => Roles.Count;

    public int AvailablePermissionsCount => PermissionCatalog.Count;

    public AdministrationUserResponse? SelectedUser
    {
        get => _selectedUser;
        set
        {
            if (SetProperty(ref _selectedUser, value))
            {
                SyncUserRoleAssignments();
                OnPropertyChanged(nameof(HasSelectedUser));
                NotifyCommandCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedUser => SelectedUser is not null;

    public AdministrationRoleResponse? SelectedRole
    {
        get => _selectedRole;
        set
        {
            if (SetProperty(ref _selectedRole, value))
            {
                SyncRolePermissionAssignments();
                OnPropertyChanged(nameof(HasSelectedRole));
                OnPropertyChanged(nameof(IsSelectedRoleSystemRole));
                OnPropertyChanged(nameof(CanEditSelectedRolePermissions));
                NotifyCommandCanExecuteChanged();
            }
        }
    }

    public bool HasSelectedRole => SelectedRole is not null;

    public bool IsSelectedRoleSystemRole => SelectedRole?.IsSystemRole == true;

    public bool CanEditSelectedRolePermissions => SelectedRole is not null && !SelectedRole.IsSystemRole;

    public string NewUsernameInput
    {
        get => _newUsernameInput;
        set => SetProperty(ref _newUsernameInput, value);
    }

    public string NewDisplayNameInput
    {
        get => _newDisplayNameInput;
        set => SetProperty(ref _newDisplayNameInput, value);
    }

    public string NewUserPasswordInput
    {
        get => _newUserPasswordInput;
        set => SetProperty(ref _newUserPasswordInput, value);
    }

    public string UserStateReasonInput
    {
        get => _userStateReasonInput;
        set => SetProperty(ref _userStateReasonInput, value);
    }

    public string ResetPasswordInput
    {
        get => _resetPasswordInput;
        set => SetProperty(ref _resetPasswordInput, value);
    }

    public string ResetPasswordReasonInput
    {
        get => _resetPasswordReasonInput;
        set => SetProperty(ref _resetPasswordReasonInput, value);
    }

    public string UserRolesReasonInput
    {
        get => _userRolesReasonInput;
        set => SetProperty(ref _userRolesReasonInput, value);
    }

    public string NewRoleNameInput
    {
        get => _newRoleNameInput;
        set => SetProperty(ref _newRoleNameInput, value);
    }

    public string RolePermissionsReasonInput
    {
        get => _rolePermissionsReasonInput;
        set => SetProperty(ref _rolePermissionsReasonInput, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyCommandCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadUsersCommand { get; }

    public IAsyncRelayCommand LoadRolesCommand { get; }

    public IAsyncRelayCommand CreateUserCommand { get; }

    public IAsyncRelayCommand ActivateUserCommand { get; }

    public IAsyncRelayCommand DeactivateUserCommand { get; }

    public IAsyncRelayCommand ResetUserPasswordCommand { get; }

    public IAsyncRelayCommand SaveUserRolesCommand { get; }

    public IAsyncRelayCommand CreateRoleCommand { get; }

    public IAsyncRelayCommand SaveRolePermissionsCommand { get; }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var users = await _client.ListUsersAsync(cancellationToken);
            var roles = await _client.ListRolesAsync(cancellationToken);
            var permissionCatalog = await _client.ListPermissionsAsync(cancellationToken);

            var previousUserId = SelectedUser?.Id;
            var previousRoleId = SelectedRole?.Id;

            ReplaceCollection(Users, users);
            ReplaceCollection(Roles, roles);
            ReplaceCollection(PermissionCatalog, permissionCatalog.PermissionKeys);

            SelectedUser = previousUserId.HasValue
                ? Users.FirstOrDefault(u => u.Id == previousUserId.Value) ?? Users.FirstOrDefault()
                : Users.FirstOrDefault();

            SelectedRole = previousRoleId.HasValue
                ? Roles.FirstOrDefault(r => r.Id == previousRoleId.Value) ?? Roles.FirstOrDefault()
                : Roles.FirstOrDefault();

            SyncUserRoleAssignments();
            SyncRolePermissionAssignments();
            RaiseSummaryProperties();

            SetStatus(
                "SecAdminWorkspaceLoaded",
                Users.Count,
                Roles.Count,
                PermissionCatalog.Count);
        });
    }

    public async Task LoadUsersAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var users = await _client.ListUsersAsync(cancellationToken);
            var previousUserId = SelectedUser?.Id;

            ReplaceCollection(Users, users);
            SelectedUser = previousUserId.HasValue
                ? Users.FirstOrDefault(u => u.Id == previousUserId.Value) ?? Users.FirstOrDefault()
                : Users.FirstOrDefault();

            SyncUserRoleAssignments();
            RaiseSummaryProperties();

            SetStatus("SecAdminUsersLoaded", Users.Count);
        });
    }

    public async Task LoadRolesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var roles = await _client.ListRolesAsync(cancellationToken);
            var permissionCatalog = await _client.ListPermissionsAsync(cancellationToken);
            var previousRoleId = SelectedRole?.Id;

            ReplaceCollection(Roles, roles);
            ReplaceCollection(PermissionCatalog, permissionCatalog.PermissionKeys);

            SelectedRole = previousRoleId.HasValue
                ? Roles.FirstOrDefault(r => r.Id == previousRoleId.Value) ?? Roles.FirstOrDefault()
                : Roles.FirstOrDefault();

            SyncUserRoleAssignments();
            SyncRolePermissionAssignments();
            RaiseSummaryProperties();

            SetStatus("SecAdminRolesLoaded", Roles.Count, PermissionCatalog.Count);
        });
    }

    public async Task CreateUserAsync(CancellationToken cancellationToken = default)
    {
        var username = NewUsernameInput.Trim();
        var displayName = NewDisplayNameInput.Trim();

        if (username.Length is < 1 or > 100 || displayName.Length is < 1 or > 200)
        {
            SetStatus("SecAdminUserIdentityRequired");
            return;
        }

        if (!IsValidPassword(NewUserPasswordInput))
        {
            SetStatus("SecAdminPasswordPolicyInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateUserAsync(
                new CreateAdministrationUserRequest(username, displayName, NewUserPasswordInput),
                cancellationToken);

            UpsertUser(created);
            SelectedUser = created;
            NewUsernameInput = string.Empty;
            NewDisplayNameInput = string.Empty;
            NewUserPasswordInput = string.Empty;
            RaiseSummaryProperties();

            SetStatus("SecAdminUserCreated", created.Username);
        });
    }

    public Task ActivateSelectedUserAsync(CancellationToken cancellationToken = default) =>
        SetSelectedUserStateAsync(true, cancellationToken);

    public Task DeactivateSelectedUserAsync(CancellationToken cancellationToken = default) =>
        SetSelectedUserStateAsync(false, cancellationToken);

    public async Task SetSelectedUserStateAsync(bool isActive, CancellationToken cancellationToken = default)
    {
        var selected = SelectedUser;
        if (selected is null)
        {
            SetStatus("SecAdminSelectUserFirst");
            return;
        }

        var reason = UserStateReasonInput.Trim();
        if (reason.Length is < 1 or > 500)
        {
            SetStatus("SecAdminReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.SetUserStateAsync(
                selected.Id,
                new SetAdministrationUserStateRequest(isActive, reason, selected.RowVersion),
                cancellationToken);

            UpsertUser(updated);
            SelectedUser = updated;
            UserStateReasonInput = string.Empty;
            RaiseSummaryProperties();

            SetStatus(
                isActive ? "SecAdminUserActivated" : "SecAdminUserDeactivated",
                updated.Username);
        });
    }

    public async Task ResetSelectedUserPasswordAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedUser;
        if (selected is null)
        {
            SetStatus("SecAdminSelectUserFirst");
            return;
        }

        if (!IsValidPassword(ResetPasswordInput))
        {
            SetStatus("SecAdminPasswordPolicyInvalid");
            return;
        }

        var reason = ResetPasswordReasonInput.Trim();
        if (reason.Length is < 1 or > 500)
        {
            SetStatus("SecAdminReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.ResetUserPasswordAsync(
                selected.Id,
                new ResetAdministrationUserPasswordRequest(ResetPasswordInput, reason, selected.RowVersion),
                cancellationToken);

            UpsertUser(updated);
            SelectedUser = updated;
            ResetPasswordInput = string.Empty;
            ResetPasswordReasonInput = string.Empty;

            SetStatus("SecAdminPasswordReset", updated.Username);
        });
    }

    public async Task SaveSelectedUserRolesAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedUser;
        if (selected is null)
        {
            SetStatus("SecAdminSelectUserFirst");
            return;
        }

        var reason = UserRolesReasonInput.Trim();
        if (reason.Length is < 1 or > 500)
        {
            SetStatus("SecAdminReasonRequired");
            return;
        }

        var roleIds = UserRoleAssignments
            .Where(item => item.IsAssigned)
            .Select(item => item.RoleId)
            .Distinct()
            .OrderBy(id => id)
            .ToArray();

        await ExecuteAsync(async () =>
        {
            var updated = await _client.SetUserRolesAsync(
                selected.Id,
                new SetAdministrationUserRolesRequest(roleIds, reason, selected.RowVersion),
                cancellationToken);

            UpsertUser(updated);
            SelectedUser = updated;
            UserRolesReasonInput = string.Empty;

            SetStatus("SecAdminUserRolesUpdated", updated.Username, updated.RoleIds.Count);
        });
    }

    public async Task CreateRoleAsync(CancellationToken cancellationToken = default)
    {
        var name = NewRoleNameInput.Trim();
        if (name.Length is < 1 or > 100)
        {
            SetStatus("SecAdminRoleNameRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateRoleAsync(
                new CreateAdministrationRoleRequest(name),
                cancellationToken);

            UpsertRole(created);
            SelectedRole = created;
            NewRoleNameInput = string.Empty;
            SyncUserRoleAssignments();
            RaiseSummaryProperties();

            SetStatus("SecAdminRoleCreated", created.Name);
        });
    }

    public async Task SaveSelectedRolePermissionsAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRole;
        if (selected is null)
        {
            SetStatus("SecAdminSelectRoleFirst");
            return;
        }

        if (selected.IsSystemRole)
        {
            SetStatus("SecAdminSystemRoleProtected");
            return;
        }

        var reason = RolePermissionsReasonInput.Trim();
        if (reason.Length is < 1 or > 500)
        {
            SetStatus("SecAdminReasonRequired");
            return;
        }

        var permissionKeys = RolePermissionAssignments
            .Where(item => item.IsAssigned)
            .Select(item => item.PermissionKey)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(key => key, StringComparer.Ordinal)
            .ToArray();

        await ExecuteAsync(async () =>
        {
            var updated = await _client.SetRolePermissionsAsync(
                selected.Id,
                new SetAdministrationRolePermissionsRequest(permissionKeys, reason, selected.RowVersion),
                cancellationToken);

            UpsertRole(updated);
            SelectedRole = updated;
            RolePermissionsReasonInput = string.Empty;

            SetStatus("SecAdminRolePermissionsUpdated", updated.Name, updated.Permissions.Count);
        });
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (OperationCanceledException)
        {
            SetStatus("SecAdminOperationCancelled");
        }
        catch (SecurityAdministrationApiException ex)
        {
            HandleApiException(ex);
        }
        catch (HttpRequestException)
        {
            SetStatus("SecAdminApiConnectionFailed");
        }
        catch (Exception)
        {
            SetStatus("SecAdminUnexpectedError");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void HandleApiException(SecurityAdministrationApiException ex)
    {
        if (string.Equals(ex.ProblemCode, "PERMISSION_DENIED", StringComparison.Ordinal) ||
            ex.StatusCode == HttpStatusCode.Forbidden)
        {
            SetStatus("SecAdminPermissionDenied");
            return;
        }

        if (string.Equals(ex.ProblemCode, "CONCURRENCY_CONFLICT", StringComparison.Ordinal))
        {
            SetStatus("SecAdminConcurrencyConflict");
            return;
        }

        if (string.Equals(ex.ProblemCode, "DUPLICATE_RESOURCE", StringComparison.Ordinal))
        {
            SetStatus("SecAdminDuplicateResource");
            return;
        }

        if (string.Equals(ex.ProblemCode, "SYSTEM_ROLE_PROTECTED", StringComparison.Ordinal))
        {
            SetStatus("SecAdminSystemRoleProtected");
            return;
        }

        if (string.Equals(ex.ProblemCode, "SELF_LOCKOUT_BLOCKED", StringComparison.Ordinal))
        {
            SetStatus("SecAdminSelfLockoutBlocked");
            return;
        }

        if (string.Equals(ex.ProblemCode, "RESOURCE_NOT_FOUND", StringComparison.Ordinal) ||
            ex.StatusCode == HttpStatusCode.NotFound)
        {
            SetStatus("SecAdminResourceNotFound");
            return;
        }

        SetStatus(
            "SecAdminApiRequestFailed",
            (int)ex.StatusCode,
            ex.ProblemCode ?? ex.StatusCode.ToString());
    }

    private void SyncUserRoleAssignments()
    {
        var assignedRoleIds = SelectedUser is not null
            ? new HashSet<long>(SelectedUser.RoleIds)
            : [];

        UserRoleAssignments.Clear();
        foreach (var role in Roles.OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase))
        {
            UserRoleAssignments.Add(new SelectableRoleItem(
                role.Id,
                role.Name,
                role.IsSystemRole,
                assignedRoleIds.Contains(role.Id)));
        }
    }

    private void SyncRolePermissionAssignments()
    {
        var grantedPermissions = SelectedRole is not null
            ? new HashSet<string>(SelectedRole.Permissions, StringComparer.Ordinal)
            : new HashSet<string>(StringComparer.Ordinal);

        RolePermissionAssignments.Clear();
        foreach (var permissionKey in PermissionCatalog.OrderBy(k => k, StringComparer.Ordinal))
        {
            RolePermissionAssignments.Add(new SelectablePermissionItem(
                permissionKey,
                grantedPermissions.Contains(permissionKey)));
        }
    }

    private void UpsertUser(AdministrationUserResponse user)
    {
        for (var i = 0; i < Users.Count; i++)
        {
            if (Users[i].Id == user.Id)
            {
                Users[i] = user;
                return;
            }
        }

        Users.Add(user);
    }

    private void UpsertRole(AdministrationRoleResponse role)
    {
        for (var i = 0; i < Roles.Count; i++)
        {
            if (Roles[i].Id == role.Id)
            {
                Roles[i] = role;
                return;
            }
        }

        Roles.Add(role);
    }

    private void RaiseSummaryProperties()
    {
        OnPropertyChanged(nameof(TotalUsersCount));
        OnPropertyChanged(nameof(ActiveUsersCount));
        OnPropertyChanged(nameof(TotalRolesCount));
        OnPropertyChanged(nameof(AvailablePermissionsCount));
    }

    private void NotifyCommandCanExecuteChanged()
    {
        LoadWorkspaceCommand.NotifyCanExecuteChanged();
        LoadUsersCommand.NotifyCanExecuteChanged();
        LoadRolesCommand.NotifyCanExecuteChanged();
        CreateUserCommand.NotifyCanExecuteChanged();
        ActivateUserCommand.NotifyCanExecuteChanged();
        DeactivateUserCommand.NotifyCanExecuteChanged();
        ResetUserPasswordCommand.NotifyCanExecuteChanged();
        SaveUserRolesCommand.NotifyCanExecuteChanged();
        CreateRoleCommand.NotifyCanExecuteChanged();
        SaveRolePermissionsCommand.NotifyCanExecuteChanged();
    }

    private static bool IsValidPassword(string? password) =>
        !string.IsNullOrWhiteSpace(password) && password.Length is >= 12 and <= 256;

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
