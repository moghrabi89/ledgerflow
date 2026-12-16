namespace LedgerFlow.Contracts;

public sealed record AdministrationUserResponse(
    long Id,
    string Username,
    string DisplayName,
    bool IsActive,
    DateTime? LastLoginAtUtc,
    IReadOnlyList<long> RoleIds,
    string RowVersion);

public sealed record AdministrationRoleResponse(
    long Id,
    string Name,
    bool IsSystemRole,
    IReadOnlyList<string> Permissions,
    string RowVersion);

public sealed record CreateAdministrationUserRequest(
    string Username,
    string DisplayName,
    string Password);

public sealed record SetAdministrationUserStateRequest(
    bool IsActive,
    string Reason,
    string RowVersion);

public sealed record ResetAdministrationUserPasswordRequest(
    string Password,
    string Reason,
    string RowVersion);

public sealed record SetAdministrationUserRolesRequest(
    IReadOnlyList<long> RoleIds,
    string Reason,
    string RowVersion);

public sealed record CreateAdministrationRoleRequest(string Name);

public sealed record SetAdministrationRolePermissionsRequest(
    IReadOnlyList<string> PermissionKeys,
    string Reason,
    string RowVersion);

public sealed record AdministrationPermissionCatalogResponse(
    IReadOnlyList<string> PermissionKeys);
