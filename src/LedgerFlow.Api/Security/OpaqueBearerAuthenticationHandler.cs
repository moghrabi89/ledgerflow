using System.Security.Claims;
using System.Text.Encodings.Web;
using LedgerFlow.Application.Security;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LedgerFlow.Api.Security;

public static class OpaqueBearerAuthenticationDefaults
{
    public const string Scheme = "LedgerFlowBearer";
}

public sealed class OpaqueBearerAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder,
    OpaqueSessionStore sessions,
    IUserIdentityStore identityStore,
    TimeProvider timeProvider)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    protected override async Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!TryReadBearerToken(Request, out var accessToken))
        {
            return AuthenticateResult.NoResult();
        }

        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        if (!sessions.TryGet(accessToken, nowUtc, out var session) || session is null)
        {
            return AuthenticateResult.Fail("The bearer credential is invalid or expired.");
        }

        var user = await identityStore.FindByIdAsync(session.UserId, Context.RequestAborted);
        if (user is null ||
            user.CompanyId != session.CompanyId ||
            !user.IsActive ||
            user.LockoutEndUtc is { } lockoutEndUtc && lockoutEndUtc > nowUtc)
        {
            sessions.Revoke(accessToken);
            return AuthenticateResult.Fail("The bearer credential is no longer valid.");
        }

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(ClaimTypes.Name, user.Username),
            new(LedgerFlowClaimTypes.CompanyId, user.CompanyId.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            new(LedgerFlowClaimTypes.DisplayName, user.DisplayName)
        };

        claims.AddRange(user.Permissions.Select(permission =>
            new Claim(LedgerFlowClaimTypes.Permission, permission)));

        var identity = new ClaimsIdentity(claims, Scheme.Name);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, Scheme.Name);
        return AuthenticateResult.Success(ticket);
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status401Unauthorized;
        return WriteProblemAsync(
            StatusCodes.Status401Unauthorized,
            "Authentication required",
            "A valid bearer credential is required.",
            "AUTHENTICATION_REQUIRED");
    }

    protected override Task HandleForbiddenAsync(AuthenticationProperties properties)
    {
        Response.StatusCode = StatusCodes.Status403Forbidden;
        return WriteProblemAsync(
            StatusCodes.Status403Forbidden,
            "Permission denied",
            "The authenticated user is not permitted to perform this operation.",
            "PERMISSION_DENIED");
    }

    public static bool TryReadBearerToken(HttpRequest request, out string accessToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var authorization = request.Headers.Authorization.ToString();
        const string bearerPrefix = "Bearer ";

        if (!authorization.StartsWith(bearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            accessToken = string.Empty;
            return false;
        }

        accessToken = authorization[bearerPrefix.Length..].Trim();
        return accessToken.Length > 0;
    }

    private Task WriteProblemAsync(int statusCode, string title, string detail, string code) =>
        Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["traceId"] = Context.TraceIdentifier
            })
        .ExecuteAsync(Context);
}
