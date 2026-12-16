using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Audit;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Audit;

public static class AuditViewerEndpoints
{
    public static void MapAuditViewerEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/audit", QueryAuditAsync)
            .WithTags("Audit")
            .RequireAuthorization(PermissionKeys.AuditView)
            .WithName("QueryAudit")
            .Produces<AuditEventPageResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> QueryAuditAsync(
        ClaimsPrincipal principal,
        HttpContext context,
        AuditViewerService service,
        long? beforeId,
        DateTime? fromUtc,
        DateTime? toUtc,
        long? userId,
        string? eventType,
        string? entityType,
        long? entityId,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return Problem(
                context,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var result = await service.QueryAsync(
            actor,
            new AuditQueryCriteria(
                beforeId,
                fromUtc,
                toUtc,
                userId,
                eventType,
                entityType,
                entityId,
                pageSize ?? 100),
            cancellationToken);

        return result.Status switch
        {
            AuditViewerStatus.Success when result.Page is not null =>
                Results.Ok(new AuditEventPageResponse(
                    result.Page.Items.Select(ToResponse).ToArray(),
                    result.Page.NextBeforeId)),
            AuditViewerStatus.Forbidden =>
                Problem(
                    context,
                    StatusCodes.Status403Forbidden,
                    "PERMISSION_DENIED",
                    "Permission denied",
                    "The authenticated user is not permitted to view the audit trail."),
            AuditViewerStatus.ValidationFailed =>
                Problem(
                    context,
                    StatusCodes.Status400BadRequest,
                    "VALIDATION_FAILED",
                    "Validation failed",
                    string.Join(" ", result.Errors),
                    result.Errors),
            _ => throw new InvalidOperationException("Unknown audit viewer result.")
        };
    }

    private static AuditEventResponse ToResponse(AuditEventSnapshot entry) =>
        new(
            entry.Id,
            entry.UserId,
            entry.EventType,
            entry.EntityType,
            entry.EntityId,
            entry.DocumentNo,
            entry.OccurredAtUtc,
            entry.ClientMachine,
            entry.CorrelationId,
            entry.Reason,
            entry.BeforeJson,
            entry.AfterJson);

    private static bool TryActor(
        ClaimsPrincipal principal,
        out AuditViewerActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        if (!long.TryParse(
                companyValue,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var companyId))
        {
            return false;
        }

        actor = new AuditViewerActor(
            companyId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal));
        return true;
    }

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
