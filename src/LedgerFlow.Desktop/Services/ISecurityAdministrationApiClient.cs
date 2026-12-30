using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ISecurityAdministrationApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<AdministrationUserResponse>> ListUsersAsync(
        CancellationToken cancellationToken = default);

    Task<AdministrationUserResponse> CreateUserAsync(
        CreateAdministrationUserRequest request,
        CancellationToken cancellationToken = default);

    Task<AdministrationUserResponse> SetUserStateAsync(
        long userId,
        SetAdministrationUserStateRequest request,
        CancellationToken cancellationToken = default);

    Task<AdministrationUserResponse> ResetUserPasswordAsync(
        long userId,
        ResetAdministrationUserPasswordRequest request,
        CancellationToken cancellationToken = default);

    Task<AdministrationUserResponse> SetUserRolesAsync(
        long userId,
        SetAdministrationUserRolesRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AdministrationRoleResponse>> ListRolesAsync(
        CancellationToken cancellationToken = default);

    Task<AdministrationRoleResponse> CreateRoleAsync(
        CreateAdministrationRoleRequest request,
        CancellationToken cancellationToken = default);

    Task<AdministrationRoleResponse> SetRolePermissionsAsync(
        long roleId,
        SetAdministrationRolePermissionsRequest request,
        CancellationToken cancellationToken = default);

    Task<AdministrationPermissionCatalogResponse> ListPermissionsAsync(
        CancellationToken cancellationToken = default);
}
