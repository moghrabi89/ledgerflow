using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Operations;

public static class ApplicationReleaseEndpoints
{
    private const string ApiVersion = "1.0";

    public static void MapApplicationReleaseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/system/releases/latest", GetLatestAsync)
            .WithTags("System")
            .WithName("LatestApplicationRelease")
            .Produces<ApplicationReleaseResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPost("/api/v1/system/releases", RecordAsync)
            .WithTags("System")
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("RecordApplicationRelease")
            .Produces<ApplicationReleaseResponse>(StatusCodes.Status201Created)
            .Produces<ApplicationReleaseResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);
    }

    private static async Task<IResult> GetLatestAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ApplicationReleaseService service,
        CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(principal, out var companyId, out _))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var release = await service.GetLatestAsync(companyId, cancellationToken);
        return release is null
            ? Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Application release not found",
                "No application release has been recorded for the authenticated company.")
            : Results.Ok(ToResponse(release));
    }

    private static async Task<IResult> RecordAsync(
        RecordApplicationReleaseRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        ApplicationReleaseService service,
        ISystemReadinessProbe readinessProbe,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetIdentity(principal, out var companyId, out var userId))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var readiness = await readinessProbe.CheckAsync(cancellationToken);
        if (!readiness.DatabaseReachable || !readiness.SchemaCompatible)
        {
            return Problem(
                httpContext,
                StatusCodes.Status503ServiceUnavailable,
                "DEPLOYMENT_NOT_READY",
                "Deployment not ready",
                "Application release evidence cannot be recorded until database readiness and schema compatibility pass.");
        }

        var actor = new ApplicationReleaseActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(httpContext),
            timeProvider.GetUtcNow().UtcDateTime);

        var result = await service.RecordAsync(
            actor,
            new RecordApplicationReleaseCommand(
                request.ApplicationVersion ?? string.Empty,
                request.ApiVersion ?? string.Empty,
                request.SchemaVersion ?? string.Empty,
                request.GitCommitSha ?? string.Empty,
                request.ArtifactSha256 ?? string.Empty,
                request.OperatorNotes),
            new ApplicationReleaseExpectedIdentity(
                GetApplicationVersion(),
                ApiVersion,
                readiness.ExpectedSchemaVersion),
            cancellationToken);

        return result.Status switch
        {
            ApplicationReleaseRecordStatus.Recorded when result.Release is not null =>
                Results.Json(ToResponse(result.Release), statusCode: StatusCodes.Status201Created),
            ApplicationReleaseRecordStatus.AlreadyRecorded when result.Release is not null =>
                Results.Ok(ToResponse(result.Release)),
            ApplicationReleaseRecordStatus.NotFound => Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Company not found",
                "The authenticated company is not available."),
            ApplicationReleaseRecordStatus.Forbidden => Problem(
                httpContext,
                StatusCodes.Status403Forbidden,
                "PERMISSION_DENIED",
                "Permission denied",
                "The authenticated user is not permitted to record application release evidence."),
            ApplicationReleaseRecordStatus.ValidationFailed => Problem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "VALIDATION_FAILED",
                "Validation failed",
                string.Join(" ", result.ValidationErrors),
                result.ValidationErrors),
            _ => throw new InvalidOperationException("Unknown application release result.")
        };
    }

    private static ApplicationReleaseResponse ToResponse(ApplicationReleaseSnapshot release) =>
        new(
            release.Id,
            release.ApplicationVersion,
            release.ApiVersion,
            release.SchemaVersion,
            release.GitCommitSha,
            Convert.ToHexString(release.ArtifactSha256).ToLowerInvariant(),
            release.InstalledAtUtc,
            release.InstalledByUserId,
            release.OperatorNotes);

    private static string GetApplicationVersion()
    {
        var version = typeof(Program).Assembly.GetName().Version;
        return version is null ? "0.1.0" : version.ToString(3);
    }

    private static bool TryGetIdentity(
        ClaimsPrincipal principal,
        out long companyId,
        out long userId)
    {
        companyId = 0;
        userId = 0;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out companyId) &&
               long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out userId);
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
