using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Administration;

public sealed record SecurityAdministrationActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record AdministrationUserSnapshot(
    long Id,
    long CompanyId,
    string Username,
    string DisplayName,
    bool IsActive,
    DateTime? LastLoginAtUtc,
    IReadOnlyList<long> RoleIds,
    byte[] RowVersion);

public sealed record AdministrationRoleSnapshot(
    long Id,
    long CompanyId,
    string Name,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions,
    byte[] RowVersion);

public sealed record CreateAdministrationUserCommand(
    string Username,
    string DisplayName,
    string Password);

public sealed record SetAdministrationUserStateCommand(
    bool IsActive,
    string Reason,
    byte[] RowVersion);

public sealed record ResetAdministrationUserPasswordCommand(
    string Password,
    string Reason,
    byte[] RowVersion);

public sealed record SetAdministrationUserRolesCommand(
    IReadOnlyList<long> RoleIds,
    string Reason,
    byte[] RowVersion);

public sealed record CreateAdministrationRoleCommand(string Name);

public sealed record SetAdministrationRolePermissionsCommand(
    IReadOnlyList<string> PermissionKeys,
    string Reason,
    byte[] RowVersion);

public enum SecurityAdministrationStoreStatus
{
    Succeeded = 0,
    NotFound = 1,
    ConcurrencyConflict = 2,
    Duplicate = 3,
    InvalidReference = 4,
    ProtectedSystemRole = 5,
    SelfModificationBlocked = 6,
    Forbidden = 7
}

public sealed record SecurityAdministrationUserStoreResult(
    SecurityAdministrationStoreStatus Status,
    AdministrationUserSnapshot? User);

public sealed record SecurityAdministrationRoleStoreResult(
    SecurityAdministrationStoreStatus Status,
    AdministrationRoleSnapshot? Role);

public interface ISecurityAdministrationStore
{
    Task<IReadOnlyList<AdministrationUserSnapshot>> ListUsersAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AdministrationRoleSnapshot>> ListRolesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationUserStoreResult> CreateUserAsync(
        SecurityAdministrationActor actor,
        string username,
        string displayName,
        string passwordHash,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationUserStoreResult> SetUserStateAsync(
        SecurityAdministrationActor actor,
        long userId,
        bool isActive,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationUserStoreResult> ResetUserPasswordAsync(
        SecurityAdministrationActor actor,
        long userId,
        string passwordHash,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationUserStoreResult> ReplaceUserRolesAsync(
        SecurityAdministrationActor actor,
        long userId,
        IReadOnlyList<long> roleIds,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationRoleStoreResult> CreateRoleAsync(
        SecurityAdministrationActor actor,
        string name,
        CancellationToken cancellationToken);

    Task<SecurityAdministrationRoleStoreResult> ReplaceRolePermissionsAsync(
        SecurityAdministrationActor actor,
        long roleId,
        IReadOnlyList<string> permissionKeys,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public enum SecurityAdministrationOperationStatus
{
    Succeeded = 0,
    Forbidden = 1,
    ValidationFailed = 2,
    NotFound = 3,
    ConcurrencyConflict = 4,
    Duplicate = 5,
    InvalidReference = 6,
    ProtectedSystemRole = 7,
    SelfModificationBlocked = 8
}

public sealed record SecurityAdministrationUsersResult(
    SecurityAdministrationOperationStatus Status,
    IReadOnlyList<AdministrationUserSnapshot> Users);

public sealed record SecurityAdministrationRolesResult(
    SecurityAdministrationOperationStatus Status,
    IReadOnlyList<AdministrationRoleSnapshot> Roles);

public sealed record SecurityAdministrationUserResult(
    SecurityAdministrationOperationStatus Status,
    AdministrationUserSnapshot? User,
    IReadOnlyList<string> ValidationErrors);

public sealed record SecurityAdministrationRoleResult(
    SecurityAdministrationOperationStatus Status,
    AdministrationRoleSnapshot? Role,
    IReadOnlyList<string> ValidationErrors);

public sealed class SecurityAdministrationService(
    ISecurityAdministrationStore store,
    IPasswordHashService passwordHashService)
{
    private static readonly HashSet<string> KnownPermissions =
        new(PermissionKeys.All, StringComparer.Ordinal);

    public async Task<SecurityAdministrationUsersResult> ListUsersAsync(
        SecurityAdministrationActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.UsersManage))
        {
            return new(SecurityAdministrationOperationStatus.Forbidden, []);
        }

        return new(
            SecurityAdministrationOperationStatus.Succeeded,
            await store.ListUsersAsync(actor.CompanyId, cancellationToken));
    }

    public async Task<SecurityAdministrationRolesResult> ListRolesAsync(
        SecurityAdministrationActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.RolesManage))
        {
            return new(SecurityAdministrationOperationStatus.Forbidden, []);
        }

        return new(
            SecurityAdministrationOperationStatus.Succeeded,
            await store.ListRolesAsync(actor.CompanyId, cancellationToken));
    }

    public async Task<SecurityAdministrationUserResult> CreateUserAsync(
        SecurityAdministrationActor actor,
        CreateAdministrationUserCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.UsersManage))
        {
            return ForbiddenUser();
        }

        var errors = ValidateUserIdentity(command.Username, command.DisplayName);
        errors.AddRange(ValidatePassword(command.Password));
        if (errors.Count > 0)
        {
            return InvalidUser(errors);
        }

        var result = await store.CreateUserAsync(
            actor,
            command.Username.Trim(),
            command.DisplayName.Trim(),
            passwordHashService.HashPassword(command.Password),
            cancellationToken);

        return MapUserResult(result);
    }

    public async Task<SecurityAdministrationUserResult> SetUserStateAsync(
        SecurityAdministrationActor actor,
        long userId,
        SetAdministrationUserStateCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.UsersManage))
        {
            return ForbiddenUser();
        }

        var errors = ValidateMutation(command.Reason, command.RowVersion);
        if (userId <= 0)
        {
            errors.Add("UserId must be positive.");
        }

        if (errors.Count > 0)
        {
            return InvalidUser(errors);
        }

        if (userId == actor.UserId && !command.IsActive)
        {
            return new(
                SecurityAdministrationOperationStatus.SelfModificationBlocked,
                null,
                []);
        }

        return MapUserResult(await store.SetUserStateAsync(
            actor,
            userId,
            command.IsActive,
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<SecurityAdministrationUserResult> ResetUserPasswordAsync(
        SecurityAdministrationActor actor,
        long userId,
        ResetAdministrationUserPasswordCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.UsersManage))
        {
            return ForbiddenUser();
        }

        var errors = ValidateMutation(command.Reason, command.RowVersion);
        errors.AddRange(ValidatePassword(command.Password));
        if (userId <= 0)
        {
            errors.Add("UserId must be positive.");
        }

        if (errors.Count > 0)
        {
            return InvalidUser(errors);
        }

        return MapUserResult(await store.ResetUserPasswordAsync(
            actor,
            userId,
            passwordHashService.HashPassword(command.Password),
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<SecurityAdministrationUserResult> SetUserRolesAsync(
        SecurityAdministrationActor actor,
        long userId,
        SetAdministrationUserRolesCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.UsersManage) ||
            !HasPermission(actor, PermissionKeys.RolesManage))
        {
            return ForbiddenUser();
        }

        var errors = ValidateMutation(command.Reason, command.RowVersion);
        var roleIds = NormalizeRoleIds(command.RoleIds);
        if (userId <= 0)
        {
            errors.Add("UserId must be positive.");
        }

        if (roleIds.Any(roleId => roleId <= 0))
        {
            errors.Add("RoleIds must contain only positive identifiers.");
        }

        if (errors.Count > 0)
        {
            return InvalidUser(errors);
        }

        if (userId == actor.UserId)
        {
            return new(
                SecurityAdministrationOperationStatus.SelfModificationBlocked,
                null,
                []);
        }

        return MapUserResult(await store.ReplaceUserRolesAsync(
            actor,
            userId,
            roleIds,
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    public async Task<SecurityAdministrationRoleResult> CreateRoleAsync(
        SecurityAdministrationActor actor,
        CreateAdministrationRoleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.RolesManage))
        {
            return ForbiddenRole();
        }

        var errors = ValidateRoleName(command.Name);
        if (errors.Count > 0)
        {
            return InvalidRole(errors);
        }

        return MapRoleResult(await store.CreateRoleAsync(
            actor,
            command.Name.Trim(),
            cancellationToken));
    }

    public async Task<SecurityAdministrationRoleResult> SetRolePermissionsAsync(
        SecurityAdministrationActor actor,
        long roleId,
        SetAdministrationRolePermissionsCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.RolesManage))
        {
            return ForbiddenRole();
        }

        var errors = ValidateMutation(command.Reason, command.RowVersion);
        if (roleId <= 0)
        {
            errors.Add("RoleId must be positive.");
        }

        var permissionKeys = NormalizePermissionKeys(command.PermissionKeys);
        foreach (var permissionKey in permissionKeys.Where(key => !KnownPermissions.Contains(key)))
        {
            errors.Add($"Unknown permission key: {permissionKey}.");
        }

        if (errors.Count > 0)
        {
            return InvalidRole(errors);
        }

        return MapRoleResult(await store.ReplaceRolePermissionsAsync(
            actor,
            roleId,
            permissionKeys,
            command.Reason.Trim(),
            command.RowVersion,
            cancellationToken));
    }

    public static IReadOnlyList<string> ListPermissionKeys(SecurityAdministrationActor actor)
    {
        ArgumentNullException.ThrowIfNull(actor);

        return HasPermission(actor, PermissionKeys.RolesManage)
            ? PermissionKeys.All
                .OrderBy(permission => permission, StringComparer.Ordinal)
                .ToArray()
            : [];
    }

    private static SecurityAdministrationUserResult MapUserResult(
        SecurityAdministrationUserStoreResult storeResult) =>
        new(MapStatus(storeResult.Status), storeResult.User, []);

    private static SecurityAdministrationRoleResult MapRoleResult(
        SecurityAdministrationRoleStoreResult storeResult) =>
        new(MapStatus(storeResult.Status), storeResult.Role, []);

    private static SecurityAdministrationOperationStatus MapStatus(
        SecurityAdministrationStoreStatus status) =>
        status switch
        {
            SecurityAdministrationStoreStatus.Succeeded =>
                SecurityAdministrationOperationStatus.Succeeded,
            SecurityAdministrationStoreStatus.NotFound =>
                SecurityAdministrationOperationStatus.NotFound,
            SecurityAdministrationStoreStatus.ConcurrencyConflict =>
                SecurityAdministrationOperationStatus.ConcurrencyConflict,
            SecurityAdministrationStoreStatus.Duplicate =>
                SecurityAdministrationOperationStatus.Duplicate,
            SecurityAdministrationStoreStatus.InvalidReference =>
                SecurityAdministrationOperationStatus.InvalidReference,
            SecurityAdministrationStoreStatus.ProtectedSystemRole =>
                SecurityAdministrationOperationStatus.ProtectedSystemRole,
            SecurityAdministrationStoreStatus.SelfModificationBlocked =>
                SecurityAdministrationOperationStatus.SelfModificationBlocked,
            SecurityAdministrationStoreStatus.Forbidden =>
                SecurityAdministrationOperationStatus.Forbidden,
            _ => throw new InvalidOperationException("Unknown security administration store status.")
        };

    private static bool HasPermission(
        SecurityAdministrationActor actor,
        string permission) =>
        actor.Permissions.Contains(permission);

    private static List<string> ValidateUserIdentity(string username, string displayName)
    {
        var errors = new List<string>();
        var normalizedUsername = username?.Trim() ?? string.Empty;
        var normalizedDisplayName = displayName?.Trim() ?? string.Empty;

        if (normalizedUsername.Length is < 1 or > 100)
        {
            errors.Add("Username must contain between 1 and 100 characters.");
        }

        if (normalizedDisplayName.Length is < 1 or > 200)
        {
            errors.Add("DisplayName must contain between 1 and 200 characters.");
        }

        return errors;
    }

    private static List<string> ValidatePassword(string password)
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(password) || password.Length is < 12 or > 256)
        {
            errors.Add("Password must contain between 12 and 256 non-blank characters.");
        }

        return errors;
    }

    private static List<string> ValidateRoleName(string name)
    {
        var errors = new List<string>();
        var normalizedName = name?.Trim() ?? string.Empty;
        if (normalizedName.Length is < 1 or > 100)
        {
            errors.Add("Role name must contain between 1 and 100 characters.");
        }

        return errors;
    }

    private static List<string> ValidateMutation(string reason, byte[] rowVersion)
    {
        var errors = new List<string>();
        var normalizedReason = reason?.Trim() ?? string.Empty;

        if (normalizedReason.Length is < 1 or > 500)
        {
            errors.Add("Reason must contain between 1 and 500 characters.");
        }

        if (rowVersion is not { Length: 8 })
        {
            errors.Add("RowVersion must be an 8-byte SQL Server rowversion token.");
        }

        return errors;
    }

    private static long[] NormalizeRoleIds(IReadOnlyList<long>? roleIds) =>
        (roleIds ?? [])
            .Distinct()
            .OrderBy(roleId => roleId)
            .ToArray();

    private static string[] NormalizePermissionKeys(
        IReadOnlyList<string>? permissionKeys) =>
        (permissionKeys ?? [])
            .Select(permission => permission?.Trim() ?? string.Empty)
            .Where(permission => permission.Length > 0)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();

    private static SecurityAdministrationUserResult ForbiddenUser() =>
        new(SecurityAdministrationOperationStatus.Forbidden, null, []);

    private static SecurityAdministrationRoleResult ForbiddenRole() =>
        new(SecurityAdministrationOperationStatus.Forbidden, null, []);

    private static SecurityAdministrationUserResult InvalidUser(IReadOnlyList<string> errors) =>
        new(SecurityAdministrationOperationStatus.ValidationFailed, null, errors);

    private static SecurityAdministrationRoleResult InvalidRole(IReadOnlyList<string> errors) =>
        new(SecurityAdministrationOperationStatus.ValidationFailed, null, errors);
}
