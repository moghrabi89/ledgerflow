using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.Privacy;

public static class PrivacySubjectRequestEndpoints
{
    public static void MapPrivacySubjectRequestEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup("/api/v1/privacy/subject-requests")
            .WithTags("Privacy");

        group.MapGet("", SearchAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsView)
            .WithName("SearchPrivacySubjectRequests")
            .Produces<PrivacySubjectRequestPageResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{id:long}", GetAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsView)
            .WithName("GetPrivacySubjectRequest")
            .Produces<PrivacySubjectRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("", CreateAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsManage)
            .WithName("CreatePrivacySubjectRequest")
            .Produces<PrivacySubjectRequestResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:long}/review", StartReviewAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsManage)
            .WithName("ReviewPrivacySubjectRequest")
            .Produces<PrivacySubjectRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:long}/decision", DecideAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsManage)
            .WithName("DecidePrivacySubjectRequest")
            .Produces<PrivacySubjectRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:long}/complete", CompleteAsync)
            .RequireAuthorization(PermissionKeys.PrivacyRequestsManage)
            .WithName("CompletePrivacySubjectRequest")
            .Produces<PrivacySubjectRequestResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> SearchAsync(
        string? status,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        PrivacySubjectRequestStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<PrivacySubjectRequestStatus>(status, true, out var value) ||
                !Enum.IsDefined(value))
            {
                return ValidationFailed(context, ["Status is invalid."]);
            }

            parsedStatus = value;
        }

        var result = await service.SearchAsync(
            actor,
            new PrivacySubjectRequestSearchCriteria(parsedStatus, page ?? 1, pageSize ?? 100),
            cancellationToken);

        return result.Status switch
        {
            PrivacySubjectRequestOperationStatus.Success when result.Value is not null =>
                Results.Ok(new PrivacySubjectRequestPageResponse(
                    result.Value.Items.Select(ToResponse).ToArray(),
                    result.Value.Page,
                    result.Value.PageSize,
                    result.Value.TotalCount)),
            PrivacySubjectRequestOperationStatus.Forbidden => PermissionDenied(context),
            PrivacySubjectRequestOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            _ => throw new InvalidOperationException("Unknown privacy subject request search result.")
        };
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.GetAsync(actor, id, cancellationToken);
        return result.Status switch
        {
            PrivacySubjectRequestOperationStatus.Success when result.Value is not null =>
                Results.Ok(ToResponse(result.Value)),
            PrivacySubjectRequestOperationStatus.Forbidden => PermissionDenied(context),
            PrivacySubjectRequestOperationStatus.NotFound => NotFound(context),
            PrivacySubjectRequestOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            _ => throw new InvalidOperationException("Unknown privacy subject request read result.")
        };
    }

    private static async Task<IResult> CreateAsync(
        CreatePrivacySubjectRequestRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        var result = await service.CreateAsync(
            actor,
            new CreatePrivacySubjectRequestCommand(
                request.RequestKey,
                (PrivacySubjectRequestKind)request.RequestKind,
                request.SubjectType,
                request.SubjectId,
                request.RequestScope,
                request.DueAtUtc,
                request.TargetGovernedRecordIds),
            cancellationToken);

        return WriteResult(
            context,
            result,
            success => Results.Created(
                $"/api/v1/privacy/subject-requests/{success.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(success)));
    }

    private static async Task<IResult> StartReviewAsync(
        long id,
        ReviewPrivacySubjectRequestRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.StartReviewAsync(actor, id, rowVersion, cancellationToken),
            success => Results.Ok(ToResponse(success)));
    }

    private static async Task<IResult> DecideAsync(
        long id,
        DecidePrivacySubjectRequestRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.DecideAsync(
                actor, id, request.Approve, request.Reason, rowVersion, cancellationToken),
            success => Results.Ok(ToResponse(success)));
    }

    private static async Task<IResult> CompleteAsync(
        long id,
        CompletePrivacySubjectRequestRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        PrivacySubjectRequestService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor))
        {
            return AuthenticationRequired(context);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(context, ["RowVersion must be a valid 8-byte Base64 token."]);
        }

        return WriteResult(
            context,
            await service.CompleteAsync(
                actor,
                id,
                request.CompletionReference,
                request.CompletionArtifactHashSha256,
                rowVersion,
                cancellationToken),
            success => Results.Ok(ToResponse(success)));
    }

    private static IResult WriteResult(
        HttpContext context,
        PrivacySubjectRequestWriteResult result,
        Func<PrivacySubjectRequestSnapshot, IResult> success) =>
        result.Status switch
        {
            PrivacySubjectRequestOperationStatus.Success when result.Request is not null =>
                success(result.Request),
            PrivacySubjectRequestOperationStatus.Forbidden => PermissionDenied(context),
            PrivacySubjectRequestOperationStatus.NotFound => NotFound(context),
            PrivacySubjectRequestOperationStatus.ValidationFailed =>
                ValidationFailed(context, result.Errors),
            PrivacySubjectRequestOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The subject request changed after it was loaded. Reload it and retry."),
            PrivacySubjectRequestOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "PRIVACY_REQUEST_CONFLICT",
                "Privacy request conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown privacy subject request write result.")
        };

    private static PrivacySubjectRequestResponse ToResponse(PrivacySubjectRequestSnapshot request) =>
        new(
            request.Id,
            request.RequestKey,
            (byte)request.RequestKind,
            request.SubjectType,
            request.SubjectId,
            request.RequestScope,
            request.ReceivedAtUtc,
            request.DueAtUtc,
            (byte)request.Status,
            request.DecisionReason,
            request.CompletionReference,
            request.ReviewedAtUtc,
            request.CompletedAtUtc,
            request.TargetGovernedRecordIds,
            Convert.ToBase64String(request.RowVersion))
        {
            CompletionArtifactHashSha256 = request.CompletionArtifactHashSha256
        };

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out PrivacySubjectRequestActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new PrivacySubjectRequestActor(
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

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(context, StatusCodes.Status401Unauthorized, "AUTHENTICATION_REQUIRED",
            "Authentication required", "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(context, StatusCodes.Status403Forbidden, "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to access privacy subject requests.");

    private static IResult NotFound(HttpContext context) =>
        Problem(context, StatusCodes.Status404NotFound, "RESOURCE_NOT_FOUND",
            "Privacy subject request not found",
            "The privacy subject request is not available in the authenticated company.");

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<string> errors) =>
        Problem(context, StatusCodes.Status400BadRequest, "VALIDATION_FAILED",
            "Validation failed", string.Join(" ", errors), errors);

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
