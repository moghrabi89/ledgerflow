using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.Privacy;

public static class PrivacyIncidentEndpoints
{
    public static void MapPrivacyIncidentEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/privacy/incidents")
            .WithTags("Privacy");

        group.MapGet("", SearchAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("SearchPrivacyIncidents");
        group.MapGet("/{id:long}", GetAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceView)
            .WithName("GetPrivacyIncident");
        group.MapPost("", CreateAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("CreatePrivacyIncident");
        group.MapPost("/{id:long}/assessment", AssessAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("AssessPrivacyIncident");
        group.MapPost("/{id:long}/notifications", RecordNotificationsAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("RecordPrivacyIncidentNotifications");
        group.MapPost("/{id:long}/close", CloseAsync)
            .RequireAuthorization(PermissionKeys.PrivacyGovernanceManage)
            .WithName("ClosePrivacyIncident");
    }

    private static async Task<IResult> SearchAsync(
        string? status,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        PrivacyIncidentStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<PrivacyIncidentStatus>(status, true, out var value) ||
                !Enum.IsDefined(value))
            {
                return ValidationFailed(context, ["Status is invalid."]);
            }

            parsedStatus = value;
        }

        var result = await service.SearchAsync(
            actor,
            parsedStatus,
            page ?? 1,
            pageSize ?? 100,
            cancellationToken);
        return ReadResult(
            context,
            result,
            value => Results.Ok(new PrivacyIncidentPageResponse(
                value.Items.Select(ToResponse).ToArray(),
                value.Page,
                value.PageSize,
                value.TotalCount)));
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        return ReadResult(
            context,
            await service.GetAsync(actor, id, cancellationToken),
            value => Results.Ok(ToResponse(value)));
    }

    private static async Task<IResult> CreateAsync(
        CreatePrivacyIncidentRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        return WriteResult(
            context,
            await service.CreateAsync(
                actor,
                new CreatePrivacyIncidentCommand(
                    request.IncidentKey,
                    request.Summary,
                    request.DiscoveredAtUtc),
                cancellationToken),
            value => Results.Created(
                $"/api/v1/privacy/incidents/{value.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(value)));
    }

    private static async Task<IResult> AssessAsync(
        long id,
        AssessPrivacyIncidentRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.AssessAsync(
                actor,
                id,
                new AssessPrivacyIncidentCommand(
                    (PrivacyIncidentSeverity)request.Severity,
                    request.SeriousHarmLikely,
                    request.AffectedSubjectCount,
                    request.AffectedDataSummary,
                    request.MitigationSummary),
                rowVersion,
                cancellationToken),
            value => Results.Ok(ToResponse(value)));
    }

    private static async Task<IResult> RecordNotificationsAsync(
        long id,
        RecordPrivacyIncidentNotificationsRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.RecordNotificationsAsync(
                actor,
                id,
                new RecordPrivacyIncidentNotificationsCommand(
                    request.SubjectsNotifiedAtUtc,
                    request.SubjectNotificationReference,
                    request.AuthorityNotifiedAtUtc,
                    request.AuthorityNotificationReference),
                rowVersion,
                cancellationToken),
            value => Results.Ok(ToResponse(value)));
    }

    private static async Task<IResult> CloseAsync(
        long id,
        ClosePrivacyIncidentRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacyIncidentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.CloseAsync(
                actor,
                id,
                request.ClosureReference,
                rowVersion,
                cancellationToken),
            value => Results.Ok(ToResponse(value)));
    }

    private static IResult ReadResult<T>(
        HttpContext context,
        PrivacyGovernanceResult<T> result,
        Func<T, IResult> success) =>
        result.Status switch
        {
            PrivacyGovernanceOperationStatus.Success when result.Value is not null => success(result.Value),
            PrivacyGovernanceOperationStatus.Forbidden => PermissionDenied(context),
            PrivacyGovernanceOperationStatus.NotFound => NotFound(context),
            PrivacyGovernanceOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            _ => throw new InvalidOperationException("Unknown privacy incident read result.")
        };

    private static IResult WriteResult<T>(
        HttpContext context,
        PrivacyGovernanceResult<T> result,
        Func<T, IResult> success) =>
        result.Status switch
        {
            PrivacyGovernanceOperationStatus.Success when result.Value is not null => success(result.Value),
            PrivacyGovernanceOperationStatus.Forbidden => PermissionDenied(context),
            PrivacyGovernanceOperationStatus.NotFound => NotFound(context),
            PrivacyGovernanceOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            PrivacyGovernanceOperationStatus.ConcurrencyConflict =>
                Problem(
                    context,
                    StatusCodes.Status409Conflict,
                    "CONCURRENCY_CONFLICT",
                    "Concurrency conflict",
                    "The privacy incident changed after it was loaded. Reload it and retry."),
            PrivacyGovernanceOperationStatus.Conflict =>
                Problem(
                    context,
                    StatusCodes.Status409Conflict,
                    "PRIVACY_INCIDENT_CONFLICT",
                    "Privacy incident conflict",
                    string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown privacy incident write result.")
        };

    private static PrivacyIncidentResponse ToResponse(PrivacyIncidentSnapshot value) =>
        new(
            value.Id,
            value.IncidentKey,
            value.Summary,
            value.DiscoveredAtUtc,
            (byte)value.Status,
            value.Severity is { } severity ? (byte)severity : null,
            value.SeriousHarmLikely,
            value.AffectedSubjectCount,
            value.AffectedDataSummary,
            value.MitigationSummary,
            value.SubjectNotificationDueAtUtc,
            value.AuthorityNotificationDueAtUtc,
            value.SubjectsNotifiedAtUtc,
            value.SubjectNotificationReference,
            value.AuthorityNotifiedAtUtc,
            value.AuthorityNotificationReference,
            value.AssessedAtUtc,
            value.ClosedAtUtc,
            value.ClosureReference,
            Convert.ToBase64String(value.RowVersion));

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out PrivacyGovernanceActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            Guid.TryParse(context.TraceIdentifier, out var correlationId)
                ? correlationId
                : Guid.NewGuid(),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static bool TryRowVersion(string? value, out byte[] rowVersion)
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

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to access privacy incidents.");

    private static IResult NotFound(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            "RESOURCE_NOT_FOUND",
            "Privacy incident not found",
            "The privacy incident is not available in the authenticated company.");

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<string> errors) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            string.Join(" ", errors),
            errors);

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
