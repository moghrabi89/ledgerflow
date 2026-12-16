using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Printing;

public static class OutputDeliveryAuditEndpoints
{
    public static void MapOutputDeliveryAuditEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapPost(
                "/api/v1/output-audit/vouchers/{id:long}",
                RecordVoucherAsync)
            .WithTags("Output Audit")
            .RequireAuthorization(PermissionPolicyNames.VoucherOutput)
            .WithName("RecordVoucherOutputDelivery")
            .Produces<OutputDeliveryAuditResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapPost(
                "/api/v1/output-audit/journals/{id:long}",
                RecordJournalAsync)
            .WithTags("Output Audit")
            .RequireAuthorization(PermissionKeys.JournalView)
            .WithName("RecordJournalOutputDelivery")
            .Produces<OutputDeliveryAuditResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static async Task<IResult> RecordVoucherAsync(
        long id,
        OutputDeliveryAuditRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        OutputDeliveryAuditService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var actorResult = TryActor(principal, context, timeProvider, out var actor);
        if (actorResult is not null)
        {
            return actorResult;
        }

        if (!TryCommand(request, out var command))
        {
            return InvalidRequest(
                context,
                OutputDeliveryAuditIssueCodes.InvalidRequest,
                "OutputKind must be Print or PdfExport.");
        }

        var result = await service.RecordVoucherAsync(
            actor!,
            id,
            command!,
            cancellationToken);
        return WriteResult(context, result);
    }

    private static async Task<IResult> RecordJournalAsync(
        long id,
        OutputDeliveryAuditRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        OutputDeliveryAuditService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        var actorResult = TryActor(principal, context, timeProvider, out var actor);
        if (actorResult is not null)
        {
            return actorResult;
        }

        if (!TryCommand(request, out var command))
        {
            return InvalidRequest(
                context,
                OutputDeliveryAuditIssueCodes.InvalidRequest,
                "OutputKind must be Print or PdfExport.");
        }

        var result = await service.RecordJournalAsync(
            actor!,
            id,
            command!,
            cancellationToken);
        return WriteResult(context, result);
    }

    private static IResult? TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out OutputDeliveryAuditActor? actor)
    {
        actor = null;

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
            return Problem(
                context,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var correlationHeader = context.Request.Headers[CorrelationIdMiddleware.HeaderName];
        if (correlationHeader.Count != 1 ||
            !Guid.TryParse(correlationHeader[0], out var deliveryId) ||
            deliveryId == Guid.Empty)
        {
            return InvalidRequest(
                context,
                OutputDeliveryAuditIssueCodes.InvalidRequest,
                "A non-empty GUID X-Correlation-ID is required as the stable DeliveryId.");
        }

        actor = new OutputDeliveryAuditActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            deliveryId,
            timeProvider.GetUtcNow().UtcDateTime);
        return null;
    }

    private static bool TryCommand(
        OutputDeliveryAuditRequest request,
        out OutputDeliveryAuditCommand? command)
    {
        ArgumentNullException.ThrowIfNull(request);

        command = null;
        if (!Enum.TryParse<OutputDeliveryKind>(
                request.OutputKind,
                true,
                out var kind) ||
            !Enum.IsDefined(kind))
        {
            return false;
        }

        command = new OutputDeliveryAuditCommand(
            kind,
            request.TraceIdentity,
            request.ApplicationVersion,
            request.ArtifactSha256,
            request.ClientMachine);
        return true;
    }

    private static IResult WriteResult(
        HttpContext context,
        OutputDeliveryAuditResult result)
    {
        if (result.Status == OutputDeliveryAuditOperationStatus.Success &&
            result.Value is not null)
        {
            var value = result.Value;
            return Results.Ok(
                new OutputDeliveryAuditResponse(
                    value.AuditEventId,
                    value.EventType,
                    value.IsReprint,
                    value.DeliveryId,
                    value.EntityType,
                    value.EntityId,
                    value.DocumentNo,
                    value.OccurredAtUtc,
                    value.TraceIdentity));
        }

        var issue = result.Issues.Count > 0
            ? result.Issues[0]
            : new OutputDeliveryAuditIssue(
                OutputDeliveryAuditIssueCodes.SourceIntegrityFault,
                "The output-delivery audit could not be completed.");

        return result.Status switch
        {
            OutputDeliveryAuditOperationStatus.Forbidden => Problem(
                context,
                StatusCodes.Status403Forbidden,
                "PERMISSION_DENIED",
                "Permission denied",
                "The authenticated user is not permitted to record this output delivery."),
            OutputDeliveryAuditOperationStatus.NotFound => Problem(
                context,
                StatusCodes.Status404NotFound,
                issue.Code,
                "Accounting document not found",
                issue.Message),
            OutputDeliveryAuditOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                issue.Code,
                "Output delivery conflict",
                issue.Message),
            OutputDeliveryAuditOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                issue.Code,
                "Output delivery validation failed",
                issue.Message),
            OutputDeliveryAuditOperationStatus.IntegrityFault => Problem(
                context,
                StatusCodes.Status500InternalServerError,
                issue.Code,
                "Output delivery integrity fault",
                issue.Message),
            _ => throw new InvalidOperationException(
                "Unknown output-delivery audit result.")
        };
    }

    private static IResult InvalidRequest(
        HttpContext context,
        string code,
        string detail) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            code,
            "Invalid output delivery request",
            detail);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        };

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
