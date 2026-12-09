using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Api.Workflow;
using LedgerFlow.Application.Parties;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Api.Parties;

public static class PartyEndpoints
{
    public static void MapPartyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/parties", SearchAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesView)
            .WithName("SearchParties")
            .Produces<PagedPartyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        endpoints.MapPost("/api/v1/parties", CreateAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesCreate)
            .WithName("CreateParty")
            .Produces<PartyResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/parties/{id:long}/submit-approval", SubmitApprovalAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesCreate, PermissionKeys.WorkflowSubmit)
            .WithName("SubmitSupplierCreationApproval")
            .Produces<WorkflowResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPut("/api/v1/parties/{id:long}", UpdateAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesEdit)
            .WithName("UpdateParty")
            .Produces<PartyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/parties/{id:long}/deactivate", DeactivateAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesDeactivate)
            .WithName("DeactivateParty")
            .Produces<PartyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/parties/{id:long}/reactivate", ReactivateAsync)
            .WithTags("Parties")
            .RequireAuthorization(PermissionKeys.PartiesDeactivate)
            .WithName("ReactivateParty")
            .Produces<PartyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> SearchAsync(
        string? type,
        string? search,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        PartyType? partyType = null;
        if (!string.IsNullOrWhiteSpace(type))
        {
            if (!Enum.TryParse<PartyType>(type, true, out var parsedType) ||
                !Enum.IsDefined(parsedType))
            {
                return ValidationFailed(httpContext, ["PartyType is invalid."]);
            }

            partyType = parsedType;
        }

        var result = await service.SearchAsync(
            actor,
            new PartySearchCriteria(partyType, search, page ?? 1, pageSize ?? 100),
            cancellationToken);

        return result.Status switch
        {
            PartyOperationStatus.Success when result.Value is not null =>
                Results.Ok(new PagedPartyResponse(
                    result.Value.Items.Select(ToResponse).ToArray(),
                    result.Value.Page,
                    result.Value.PageSize,
                    result.Value.TotalCount)),
            PartyOperationStatus.Forbidden => PermissionDenied(httpContext),
            PartyOperationStatus.ValidationFailed => ValidationFailed(httpContext, result.Errors),
            _ => throw new InvalidOperationException("Unknown Party search result.")
        };
    }

    private static async Task<IResult> CreateAsync(
        CreatePartyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryPartyType(request.PartyType, out var partyType))
        {
            return ValidationFailed(httpContext, ["PartyType is invalid."]);
        }

        var command = new CreatePartyCommand(
            request.PartyCode ?? string.Empty,
            partyType,
            request.NameEn ?? string.Empty,
            request.NameAr,
            request.TaxRegistrationNo,
            request.NationalOrCompanyNo,
            request.Address,
            request.Phone,
            request.Email,
            request.DefaultReceivableAccountId,
            request.DefaultPayableAccountId,
            request.Notes);

        var result = await service.CreateAsync(actor, command, cancellationToken);
        if (result.Status == PartyOperationStatus.Success && result.Party is not null)
        {
            var response = ToResponse(result.Party);
            return Results.Created($"/api/v1/parties/{response.Id}", response);
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> SubmitApprovalAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.SubmitForApprovalAsync(
            actor,
            id,
            cancellationToken);

        return result.Status switch
        {
            PartyOperationStatus.Success when result.Value is not null =>
                Results.Json(
                    WorkflowHttp.ToResponse(result.Value),
                    statusCode: StatusCodes.Status201Created),
            PartyOperationStatus.Forbidden => PermissionDenied(httpContext),
            PartyOperationStatus.NotFound => Problem(
                httpContext,
                404,
                "RESOURCE_NOT_FOUND",
                "Party not found",
                "The Party is not available in the authenticated company."),
            PartyOperationStatus.ValidationFailed =>
                ValidationFailed(httpContext, result.Errors),
            PartyOperationStatus.Conflict => Problem(
                httpContext,
                409,
                "WORKFLOW_CONFLICT",
                "Workflow conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown Party workflow result.")
        };
    }

    private static async Task<IResult> UpdateAsync(
        long id,
        UpdatePartyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryPartyType(request.PartyType, out var partyType))
        {
            return ValidationFailed(httpContext, ["PartyType is invalid."]);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(
                httpContext,
                ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var command = new UpdatePartyCommand(
            request.PartyCode ?? string.Empty,
            partyType,
            request.NameEn ?? string.Empty,
            request.NameAr,
            request.TaxRegistrationNo,
            request.NationalOrCompanyNo,
            request.Address,
            request.Phone,
            request.Email,
            request.DefaultReceivableAccountId,
            request.DefaultPayableAccountId,
            request.Notes,
            rowVersion);

        var result = await service.UpdateAsync(actor, id, command, cancellationToken);
        return result.Status == PartyOperationStatus.Success && result.Party is not null
            ? Results.Ok(ToResponse(result.Party))
            : WriteFailure(httpContext, result);
    }

    private static Task<IResult> DeactivateAsync(
        long id,
        PartyStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangeActiveStateAsync(
            id,
            false,
            request,
            principal,
            httpContext,
            service,
            timeProvider,
            cancellationToken);

    private static Task<IResult> ReactivateAsync(
        long id,
        PartyStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangeActiveStateAsync(
            id,
            true,
            request,
            principal,
            httpContext,
            service,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> ChangeActiveStateAsync(
        long id,
        bool isActive,
        PartyStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PartyMasterService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return ValidationFailed(
                httpContext,
                ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = isActive
            ? await service.ReactivateAsync(actor, id, rowVersion, cancellationToken)
            : await service.DeactivateAsync(actor, id, rowVersion, cancellationToken);

        return result.Status == PartyOperationStatus.Success && result.Party is not null
            ? Results.Ok(ToResponse(result.Party))
            : WriteFailure(httpContext, result);
    }

    private static PartyResponse ToResponse(PartySnapshot party) =>
        new(
            party.Id,
            party.PartyCode,
            party.PartyType.ToString(),
            party.NameEn,
            party.NameAr,
            party.TaxRegistrationNo,
            party.NationalOrCompanyNo,
            party.Address,
            party.Phone,
            party.Email,
            party.DefaultReceivableAccountId,
            party.DefaultPayableAccountId,
            party.IsActive,
            party.Notes,
            Convert.ToBase64String(party.RowVersion),
            party.IsPendingApproval);

    private static IResult WriteFailure(HttpContext context, PartyWriteResult result) =>
        result.Status switch
        {
            PartyOperationStatus.Forbidden => PermissionDenied(context),
            PartyOperationStatus.NotFound => Problem(
                context,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Party not found",
                "The Party is not available in the authenticated company."),
            PartyOperationStatus.ValidationFailed => ValidationFailed(context, result.Errors),
            PartyOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The Party changed after it was loaded. Reload it and retry."),
            PartyOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "PARTY_CODE_CONFLICT",
                "Party code conflict",
                string.Join(" ", result.Errors)),
            _ => throw new InvalidOperationException("Unknown Party write result.")
        };

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out PartyActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new PartyActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static bool TryPartyType(string? value, out PartyType partyType) =>
        Enum.TryParse(value, true, out partyType) && Enum.IsDefined(partyType);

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

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to perform this operation.");

    private static IResult ValidationFailed(HttpContext context, IReadOnlyList<string> errors) =>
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
