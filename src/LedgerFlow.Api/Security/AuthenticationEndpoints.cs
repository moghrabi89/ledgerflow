using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Security;

public static class AuthenticationEndpoints
{
    public static void MapAuthenticationEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/auth").WithTags("Authentication");

        group.MapPost("/login", LoginAsync)
            .AllowAnonymous()
            .RequireRateLimiting(SecurityRateLimitPolicies.Login)
            .WithName("Login")
            .Produces<LoginResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/me", Me)
            .WithName("CurrentUser")
            .Produces<AuthenticatedUserResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        group.MapPost("/logout", LogoutAsync)
            .WithName("Logout")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status401Unauthorized);
    }

    private static async Task<IResult> LoginAsync(
        LoginRequest request,
        IUserIdentityStore identityStore,
        IPasswordHashService passwordHashService,
        OpaqueSessionStore sessions,
        SecurityRuntimeOptions options,
        TimeProvider timeProvider,
        ILoggerFactory loggerFactory,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var logger = loggerFactory.CreateLogger("LedgerFlow.Security.Authentication");
        var username = request.Username?.Trim() ?? string.Empty;
        var providedSecret = request.Password ?? string.Empty;
        var clientMachine = NormalizeClientMachine(request.ClientMachine);

        if (username.Length is < 1 or > 100 || providedSecret.Length is < 1 or > 1024)
        {
            return SecurityProblem(
                StatusCodes.Status400BadRequest,
                "AUTH_REQUEST_INVALID",
                "Invalid authentication request",
                "The authentication request is malformed.");
        }

        if (request.ClientMachine is { Length: > 128 })
        {
            return SecurityProblem(
                StatusCodes.Status400BadRequest,
                "AUTH_REQUEST_INVALID",
                "Invalid authentication request",
                "The authentication request is malformed.");
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var user = await identityStore.FindByUsernameAsync(username, cancellationToken);

        if (user is null)
        {
            passwordHashService.VerifyHashedPassword(passwordHashService.DummyHash, providedSecret);
            AuthenticationLog.UnknownOrAmbiguousIdentity(logger);
            return InvalidCredentials();
        }

        var verification = passwordHashService.VerifyHashedPassword(user.PasswordHash, providedSecret);
        if (verification == PasswordVerificationOutcome.Failed)
        {
            if (user.LockoutEndUtc is null || user.LockoutEndUtc <= nowUtc)
            {
                var failureState = await identityStore.RecordFailedLoginAsync(
                    user.Id,
                    options.MaxFailedAccessAttempts,
                    options.LockoutDuration,
                    nowUtc,
                    cancellationToken);

                if (failureState.BecameLocked)
                {
                    await identityStore.WriteSecurityAuditAsync(
                        NewAudit(
                            user,
                            "LOGIN_LOCKOUT",
                            nowUtc,
                            clientMachine,
                            "Failed-access threshold reached."),
                        cancellationToken);
                }
            }

            AuthenticationLog.Failed(logger, user.Id);
            return InvalidCredentials();
        }

        if (!user.IsActive)
        {
            await identityStore.WriteSecurityAuditAsync(
                NewAudit(user, "LOGIN_BLOCKED_DISABLED", nowUtc, clientMachine, "Account disabled."),
                cancellationToken);
            AuthenticationLog.Disabled(logger, user.Id);

            return SecurityProblem(
                StatusCodes.Status403Forbidden,
                "AUTH_ACCOUNT_DISABLED",
                "Authentication blocked",
                "The account is not available for sign-in.");
        }

        if (user.LockoutEndUtc is { } lockoutEndUtc && lockoutEndUtc > nowUtc)
        {
            await identityStore.WriteSecurityAuditAsync(
                NewAudit(user, "LOGIN_BLOCKED_LOCKED", nowUtc, clientMachine, "Account locked."),
                cancellationToken);

            var retrySeconds = Math.Max(1, (int)Math.Ceiling((lockoutEndUtc - nowUtc).TotalSeconds));
            return SecurityProblem(
                StatusCodes.Status429TooManyRequests,
                "AUTH_ACCOUNT_LOCKED",
                "Authentication temporarily blocked",
                "The account is temporarily locked.",
                retrySeconds);
        }

        if (verification == PasswordVerificationOutcome.SuccessRehashNeeded)
        {
            await identityStore.UpdatePasswordHashAsync(
                user.Id,
                passwordHashService.HashPassword(providedSecret),
                cancellationToken);
        }

        await identityStore.RecordSuccessfulLoginAsync(user.Id, nowUtc, cancellationToken);
        await identityStore.WriteSecurityAuditAsync(
            NewAudit(user, "LOGIN_SUCCESS", nowUtc, clientMachine, null),
            cancellationToken);

        var issuedSession = sessions.Create(user.Id, user.CompanyId, nowUtc);
        AuthenticationLog.Succeeded(logger, user.Id);

        return Results.Ok(new LoginResponse(
            issuedSession.AccessToken,
            issuedSession.ExpiresAtUtc,
            ToResponse(user)));
    }

    private static IResult Me(ClaimsPrincipal principal)
    {
        if (!TryGetUserId(principal, out var userId))
        {
            return SecurityProblem(
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var username = principal.Identity?.Name ?? string.Empty;
        var displayName = principal.FindFirst(LedgerFlowClaimTypes.DisplayName)?.Value ?? username;
        var permissions = principal.FindAll(LedgerFlowClaimTypes.Permission)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .OrderBy(permission => permission, StringComparer.Ordinal)
            .ToArray();

        return Results.Ok(new AuthenticatedUserResponse(userId, username, displayName, permissions));
    }

    private static async Task<IResult> LogoutAsync(
        HttpRequest request,
        ClaimsPrincipal principal,
        IUserIdentityStore identityStore,
        OpaqueSessionStore sessions,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!OpaqueBearerAuthenticationHandler.TryReadBearerToken(request, out var accessToken) ||
            !TryGetUserId(principal, out var userId) ||
            !TryGetCompanyId(principal, out var companyId))
        {
            return SecurityProblem(
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        sessions.Revoke(accessToken);

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        await identityStore.WriteSecurityAuditAsync(
            new SecurityAuditEntry(
                companyId,
                userId,
                "LOGOUT",
                "User",
                userId,
                nowUtc,
                null,
                Guid.NewGuid(),
                null),
            cancellationToken);

        return Results.NoContent();
    }

    private static SecurityAuditEntry NewAudit(
        SecurityUser user,
        string eventType,
        DateTime occurredAtUtc,
        string? clientMachine,
        string? reason) =>
        new(
            user.CompanyId,
            user.Id,
            eventType,
            "User",
            user.Id,
            occurredAtUtc,
            clientMachine,
            Guid.NewGuid(),
            reason);

    private static AuthenticatedUserResponse ToResponse(SecurityUser user) =>
        new(
            user.Id,
            user.Username,
            user.DisplayName,
            user.Permissions
                .Distinct(StringComparer.Ordinal)
                .OrderBy(permission => permission, StringComparer.Ordinal)
                .ToArray());

    private static IResult InvalidCredentials() =>
        SecurityProblem(
            StatusCodes.Status401Unauthorized,
            "AUTH_INVALID_CREDENTIALS",
            "Authentication failed",
            "The username or password is invalid.");

    private static IResult SecurityProblem(
        int statusCode,
        string code,
        string title,
        string detail,
        int? retryAfterSeconds = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code
        };

        if (retryAfterSeconds is not null)
        {
            extensions["retryAfterSeconds"] = retryAfterSeconds.Value;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }

    private static bool TryGetUserId(ClaimsPrincipal principal, out long userId) =>
        long.TryParse(
            principal.FindFirst(ClaimTypes.NameIdentifier)?.Value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out userId);

    private static bool TryGetCompanyId(ClaimsPrincipal principal, out long companyId) =>
        long.TryParse(
            principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value,
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out companyId);

    private static string? NormalizeClientMachine(string? clientMachine)
    {
        var normalized = clientMachine?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
