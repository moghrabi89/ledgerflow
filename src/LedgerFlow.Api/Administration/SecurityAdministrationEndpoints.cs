using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Administration;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Administration;

public static class SecurityAdministrationEndpoints
{
    public static void MapSecurityAdministrationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/administration")
            .WithTags("Administration");

        group.MapGet("/users", ListUsersAsync)
            .RequireAuthorization(PermissionKeys.UsersManage)
            .WithName("AdministrationUsers")
            .Produces<AdministrationUserResponse[]>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/users", CreateUserAsync)
            .RequireAuthorization(PermissionKeys.UsersManage)
            .WithName("CreateAdministrationUser")
            .Produces<AdministrationUserResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/users/{userId:long}/state", SetUserStateAsync)
            .RequireAuthorization(PermissionKeys.UsersManage)
            .WithName("SetAdministrationUserState")
            .Produces<AdministrationUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/users/{userId:long}/password", ResetUserPasswordAsync)
            .RequireAuthorization(PermissionKeys.UsersManage)
            .WithName("ResetAdministrationUserPassword")
            .Produces<AdministrationUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/users/{userId:long}/roles", SetUserRolesAsync)
            .RequireAuthorization(PermissionPolicyNames.UserRoleAdministration)
            .WithName("SetAdministrationUserRoles")
            .Produces<AdministrationUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/roles", ListRolesAsync)
            .RequireAuthorization(PermissionKeys.RolesManage)
            .WithName("AdministrationRoles")
            .Produces<AdministrationRoleResponse[]>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapPost("/roles", CreateRoleAsync)
            .RequireAuthorization(PermissionKeys.RolesManage)
            .WithName("CreateAdministrationRole")
            .Produces<AdministrationRoleResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPut("/roles/{roleId:long}/permissions", SetRolePermissionsAsync)
            .RequireAuthorization(PermissionKeys.RolesManage)
            .WithName("SetAdministrationRolePermissions")
            .Produces<AdministrationRoleResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapGet("/permissions", ListPermissionKeys)
            .RequireAuthorization(PermissionKeys.RolesManage)
            .WithName("AdministrationPermissionCatalog")
            .Produces<AdministrationPermissionCatalogResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> ListUsersAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListUsersAsync(actor, cancellationToken);
        return result.Status == SecurityAdministrationOperationStatus.Succeeded
            ? Results.Ok(result.Users.Select(ToResponse).ToArray())
            : FromStatus(context, result.Status, []);
    }

    private static async Task<IResult> CreateUserAsync(
        CreateAdministrationUserRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateUserAsync(
            actor,
            new CreateAdministrationUserCommand(
                request.Username ?? string.Empty,
                request.DisplayName ?? string.Empty,
                request.Password ?? string.Empty),
            cancellationToken);

        return result.Status == SecurityAdministrationOperationStatus.Succeeded && result.User is not null
            ? Results.Json(
                ToResponse(result.User),
                statusCode: StatusCodes.Status201Created)
            : FromStatus(context, result.Status, result.ValidationErrors);
    }

    private static async Task<IResult> SetUserStateAsync(
        long userId,
        SetAdministrationUserStateRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        IOpaqueSessionStore sessions,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(context);
        }

        var result = await service.SetUserStateAsync(
            actor,
            userId,
            new SetAdministrationUserStateCommand(
                request.IsActive,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        if (result.Status == SecurityAdministrationOperationStatus.Succeeded && !request.IsActive)
        {
            sessions.RevokeAllForUser(userId);
        }

        return UserMutationResult(context, result);
    }

    private static async Task<IResult> ResetUserPasswordAsync(
        long userId,
        ResetAdministrationUserPasswordRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        IOpaqueSessionStore sessions,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(context);
        }

        var result = await service.ResetUserPasswordAsync(
            actor,
            userId,
            new ResetAdministrationUserPasswordCommand(
                request.Password ?? string.Empty,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        if (result.Status == SecurityAdministrationOperationStatus.Succeeded)
        {
            sessions.RevokeAllForUser(userId);
        }

        return UserMutationResult(context, result);
    }

    private static async Task<IResult> SetUserRolesAsync(
        long userId,
        SetAdministrationUserRolesRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(context);
        }

        var result = await service.SetUserRolesAsync(
            actor,
            userId,
            new SetAdministrationUserRolesCommand(
                request.RoleIds ?? [],
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        return UserMutationResult(context, result);
    }

    private static async Task<IResult> ListRolesAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.ListRolesAsync(actor, cancellationToken);
        return result.Status == SecurityAdministrationOperationStatus.Succeeded
            ? Results.Ok(result.Roles.Select(ToResponse).ToArray())
            : FromStatus(context, result.Status, []);
    }

    private static async Task<IResult> CreateRoleAsync(
        CreateAdministrationRoleRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateRoleAsync(
            actor,
            new CreateAdministrationRoleCommand(request.Name ?? string.Empty),
            cancellationToken);

        return result.Status == SecurityAdministrationOperationStatus.Succeeded && result.Role is not null
            ? Results.Json(
                ToResponse(result.Role),
                statusCode: StatusCodes.Status201Created)
            : FromStatus(context, result.Status, result.ValidationErrors);
    }

    private static async Task<IResult> SetRolePermissionsAsync(
        long roleId,
        SetAdministrationRolePermissionsRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(context);
        }

        var result = await service.SetRolePermissionsAsync(
            actor,
            roleId,
            new SetAdministrationRolePermissionsCommand(
                request.PermissionKeys ?? [],
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        return result.Status == SecurityAdministrationOperationStatus.Succeeded && result.Role is not null
            ? Results.Ok(ToResponse(result.Role))
            : FromStatus(context, result.Status, result.ValidationErrors);
    }

    private static IResult ListPermissionKeys(
        ClaimsPrincipal principal,
        HttpContext context,
        SecurityAdministrationService service,
        TimeProvider timeProvider)
    {
        if (!TryCreateActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        return Results.Ok(new AdministrationPermissionCatalogResponse(
            SecurityAdministrationService.ListPermissionKeys(actor)));
    }

    private static IResult UserMutationResult(
        HttpContext context,
        SecurityAdministrationUserResult result) =>
        result.Status == SecurityAdministrationOperationStatus.Succeeded && result.User is not null
            ? Results.Ok(ToResponse(result.User))
            : FromStatus(context, result.Status, result.ValidationErrors);

    private static AdministrationUserResponse ToResponse(AdministrationUserSnapshot user) =>
        new(
            user.Id,
            user.Username,
            user.DisplayName,
            user.IsActive,
            user.LastLoginAtUtc,
            user.RoleIds,
            Convert.ToBase64String(user.RowVersion));

    private static AdministrationRoleResponse ToResponse(AdministrationRoleSnapshot role) =>
        new(
            role.Id,
            role.Name,
            role.IsSystemRole,
            role.Permissions,
            Convert.ToBase64String(role.RowVersion));

    private static bool TryCreateActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out SecurityAdministrationActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId) ||
            !long.TryParse(
                userValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var userId))
        {
            return false;
        }

        actor = new SecurityAdministrationActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);

        return true;
    }

    private static bool TryDecodeRowVersion(string? value, out byte[] rowVersion)
    {
        try
        {
            rowVersion = Convert.FromBase64String(value ?? string.Empty);
            return rowVersion.Length == 8;
        }
        catch (FormatException)
        {
            rowVersion = [];
            return false;
        }
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult InvalidRowVersion(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            "RowVersion must be a valid Base64 SQL Server rowversion token.");

    private static IResult FromStatus(
        HttpContext context,
        SecurityAdministrationOperationStatus status,
        IReadOnlyList<string> errors) =>
        status switch
        {
            SecurityAdministrationOperationStatus.Forbidden => Problem(
                context,
                StatusCodes.Status403Forbidden,
                "PERMISSION_DENIED",
                "Permission denied",
                "The authenticated user is not permitted to perform this administration action."),
            SecurityAdministrationOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                "VALIDATION_FAILED",
                "Validation failed",
                string.Join(" ", errors),
                errors),
            SecurityAdministrationOperationStatus.NotFound => Problem(
                context,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Administration resource not found",
                "The requested user or role is not available in the authenticated company."),
            SecurityAdministrationOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The administration resource changed after it was loaded. Reload and retry."),
            SecurityAdministrationOperationStatus.Duplicate => Problem(
                context,
                StatusCodes.Status409Conflict,
                "DUPLICATE_RESOURCE",
                "Duplicate resource",
                "A user or role with the same company-scoped identity already exists."),
            SecurityAdministrationOperationStatus.InvalidReference => Problem(
                context,
                StatusCodes.Status400BadRequest,
                "INVALID_REFERENCE",
                "Invalid reference",
                "One or more requested roles or permissions are invalid for this company."),
            SecurityAdministrationOperationStatus.ProtectedSystemRole => Problem(
                context,
                StatusCodes.Status409Conflict,
                "SYSTEM_ROLE_PROTECTED",
                "System role protected",
                "System role permissions cannot be changed through the ordinary administration path."),
            SecurityAdministrationOperationStatus.SelfModificationBlocked => Problem(
                context,
                StatusCodes.Status409Conflict,
                "SELF_LOCKOUT_BLOCKED",
                "Self-lockout blocked",
                "The requested change could remove the current administrator's own access."),
            _ => throw new InvalidOperationException("Unknown security administration operation status.")
        };

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null) =>
        ApiProblemResults.Create(context, statusCode, code, title, detail, errors);
}
