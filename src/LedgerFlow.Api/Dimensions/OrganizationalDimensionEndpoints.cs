using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Api.Dimensions;

public static class OrganizationalDimensionEndpoints
{
    public static void MapOrganizationalDimensionEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var dimensions = endpoints.MapGroup("/api/v1/dimensions").WithTags("Dimensions");
        dimensions.MapGet("", SearchAsync).RequireAuthorization(PermissionKeys.DimensionsView).WithName("SearchOrganizationalDimensions");
        dimensions.MapGet("/{type}/{id:long}", GetAsync).RequireAuthorization(PermissionKeys.DimensionsView).WithName("GetOrganizationalDimension");
        dimensions.MapPost("", CreateAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("CreateOrganizationalDimension");
        dimensions.MapPut("/{type}/{id:long}", UpdateAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("UpdateOrganizationalDimension");
        dimensions.MapPost("/{type}/{id:long}/deactivate", DeactivateAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("DeactivateOrganizationalDimension");
        dimensions.MapPost("/{type}/{id:long}/reactivate", ReactivateAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("ReactivateOrganizationalDimension");
        dimensions.MapPost("/validate-assignment", ValidateAssignmentAsync).RequireAuthorization(PermissionKeys.DimensionsView).WithName("ValidateDimensionAssignment");

        var policies = endpoints.MapGroup("/api/v1/dimension-policies").WithTags("Dimension Policies");
        policies.MapGet("", SearchPoliciesAsync).RequireAuthorization(PermissionKeys.DimensionsView).WithName("SearchDimensionPolicies");
        policies.MapPost("", CreatePolicyAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("CreateDimensionPolicy");
        policies.MapPut("/{id:long}", UpdatePolicyAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("UpdateDimensionPolicy");
        policies.MapPost("/{id:long}/deactivate", DeactivatePolicyAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("DeactivateDimensionPolicy");
        policies.MapPost("/{id:long}/reactivate", ReactivatePolicyAsync).RequireAuthorization(PermissionKeys.DimensionsManage).WithName("ReactivateDimensionPolicy");
    }

    private static async Task<IResult> SearchAsync(
        string type,
        string? search,
        bool? activeOnly,
        DateOnly? effectiveOn,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext context,
        OrganizationalDimensionService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryDimensionType(type, out var dimensionType)) return BadRequest(context, "DimensionType is invalid.");

        var result = await service.SearchAsync(
            actor,
            new(dimensionType, search, activeOnly.GetValueOrDefault(), effectiveOn, page.GetValueOrDefault(1), pageSize.GetValueOrDefault(100)),
            cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PagedOrganizationalDimensionResponse(
                result.Value.Items.Select(ToResponse).ToArray(),
                result.Value.Page, result.Value.PageSize, result.Value.TotalCount))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> GetAsync(
        string type,
        long id,
        ClaimsPrincipal principal,
        HttpContext context,
        OrganizationalDimensionService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryDimensionType(type, out var dimensionType)) return BadRequest(context, "DimensionType is invalid.");
        var result = await service.GetAsync(actor, dimensionType, id, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> CreateAsync(
        CreateOrganizationalDimensionRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        OrganizationalDimensionService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryDimensionType(request.DimensionType, out var type)) return BadRequest(context, "DimensionType is invalid.");
        var result = await service.CreateAsync(actor, type, Mutation(request), cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Created($"/api/v1/dimensions/{type}/{result.Value.Id}", ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> UpdateAsync(
        string type,
        long id,
        UpdateOrganizationalDimensionRequest request,
        ClaimsPrincipal principal,
        HttpContext context,
        OrganizationalDimensionService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryDimensionType(type, out var routeType) ||
            !TryDimensionType(request.DimensionType, out var bodyType) ||
            routeType != bodyType)
        {
            return BadRequest(context, "DimensionType is invalid or does not match the route.");
        }

        if (!TryRowVersion(request.RowVersion, out var rowVersion)) return BadRequest(context, "RowVersion is invalid.");
        var result = await service.UpdateAsync(actor, routeType, id, Mutation(request), rowVersion, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static Task<IResult> DeactivateAsync(
        string type, long id, OrganizationalDimensionStateChangeRequest request, ClaimsPrincipal principal,
        HttpContext context, OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        SetDimensionStateAsync(type, id, request, false, principal, context, service, timeProvider, cancellationToken);

    private static Task<IResult> ReactivateAsync(
        string type, long id, OrganizationalDimensionStateChangeRequest request, ClaimsPrincipal principal,
        HttpContext context, OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        SetDimensionStateAsync(type, id, request, true, principal, context, service, timeProvider, cancellationToken);

    private static async Task<IResult> SetDimensionStateAsync(
        string type, long id, OrganizationalDimensionStateChangeRequest request, bool active, ClaimsPrincipal principal,
        HttpContext context, OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryDimensionType(type, out var dimensionType)) return BadRequest(context, "DimensionType is invalid.");
        if (!TryRowVersion(request.RowVersion, out var rowVersion)) return BadRequest(context, "RowVersion is invalid.");
        var result = active
            ? await service.ReactivateAsync(actor, dimensionType, id, rowVersion, cancellationToken)
            : await service.DeactivateAsync(actor, dimensionType, id, rowVersion, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> SearchPoliciesAsync(
        string? dimensionType, bool? activeOnly, DateOnly? effectiveOn, int? page, int? pageSize,
        ClaimsPrincipal principal, HttpContext context, OrganizationalDimensionService service,
        TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        OrganizationalDimensionType? parsed = null;
        if (!string.IsNullOrWhiteSpace(dimensionType))
        {
            if (!TryDimensionType(dimensionType, out var value)) return BadRequest(context, "DimensionType is invalid.");
            parsed = value;
        }

        var result = await service.SearchPoliciesAsync(
            actor, new(parsed, activeOnly.GetValueOrDefault(), effectiveOn, page.GetValueOrDefault(1), pageSize.GetValueOrDefault(100)), cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(new PagedDimensionPolicyResponse(
                result.Value.Items.Select(ToResponse).ToArray(),
                result.Value.Page, result.Value.PageSize, result.Value.TotalCount))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> CreatePolicyAsync(
        CreateDimensionPolicyRequest request, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryPolicyMutation(request.TargetType, request.AccountId, request.DocumentType, request.DimensionType, request.Requirement, request.EffectiveFrom, request.EffectiveTo, out var mutation))
            return BadRequest(context, "Dimension policy contains an invalid enum value.");

        var result = await service.CreatePolicyAsync(actor, mutation, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Created($"/api/v1/dimension-policies/{result.Value.Id}", ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> UpdatePolicyAsync(
        long id, UpdateDimensionPolicyRequest request, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryRowVersion(request.RowVersion, out var rowVersion)) return BadRequest(context, "RowVersion is invalid.");
        if (!TryPolicyMutation(request.TargetType, request.AccountId, request.DocumentType, request.DimensionType, request.Requirement, request.EffectiveFrom, request.EffectiveTo, out var mutation))
            return BadRequest(context, "Dimension policy contains an invalid enum value.");

        var result = await service.UpdatePolicyAsync(actor, id, mutation, rowVersion, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static Task<IResult> DeactivatePolicyAsync(
        long id, DimensionPolicyStateChangeRequest request, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        SetPolicyStateAsync(id, request, false, principal, context, service, timeProvider, cancellationToken);

    private static Task<IResult> ReactivatePolicyAsync(
        long id, DimensionPolicyStateChangeRequest request, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken) =>
        SetPolicyStateAsync(id, request, true, principal, context, service, timeProvider, cancellationToken);

    private static async Task<IResult> SetPolicyStateAsync(
        long id, DimensionPolicyStateChangeRequest request, bool active, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!TryRowVersion(request.RowVersion, out var rowVersion)) return BadRequest(context, "RowVersion is invalid.");
        var result = active
            ? await service.ReactivatePolicyAsync(actor, id, rowVersion, cancellationToken)
            : await service.DeactivatePolicyAsync(actor, id, rowVersion, cancellationToken);
        return result.Status == DimensionOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(context, result.Status, result.Errors);
    }

    private static async Task<IResult> ValidateAssignmentAsync(
        DimensionAssignmentValidationRequest request, ClaimsPrincipal principal, HttpContext context,
        OrganizationalDimensionService service, TimeProvider timeProvider, CancellationToken cancellationToken)
    {
        if (!TryActor(principal, context, timeProvider, out var actor)) return AuthenticationRequired(context);
        if (!Enum.TryParse<FinancialDocumentType>(request.DocumentType, true, out var documentType) || !Enum.IsDefined(documentType))
            return BadRequest(context, "DocumentType is invalid.");

        var assignment = request.Assignment;
        var errors = await service.ValidateAssignmentAsync(
            actor.CompanyId,
            request.AccountId,
            documentType,
            request.EffectiveDate,
            new DimensionAssignment(assignment.CostCenterId, assignment.DepartmentId, assignment.BranchId, assignment.ProjectId, assignment.ProfitCenterId),
            cancellationToken);
        return Results.Ok(new DimensionAssignmentValidationResponse(errors.Count == 0, errors));
    }

    private static OrganizationalDimensionMutation Mutation(CreateOrganizationalDimensionRequest request) =>
        new(request.Code, request.NameEn, request.NameAr, request.EffectiveFrom, request.EffectiveTo);

    private static OrganizationalDimensionMutation Mutation(UpdateOrganizationalDimensionRequest request) =>
        new(request.Code, request.NameEn, request.NameAr, request.EffectiveFrom, request.EffectiveTo);

    private static OrganizationalDimensionResponse ToResponse(OrganizationalDimensionSnapshot item) =>
        new(item.Id, item.DimensionType.ToString(), item.Code, item.NameEn, item.NameAr, item.EffectiveFrom, item.EffectiveTo, item.IsActive, Convert.ToBase64String(item.RowVersion));

    private static DimensionPolicyResponse ToResponse(DimensionPolicySnapshot item) =>
        new(
            item.Id, item.TargetType.ToString(), item.AccountId, item.DocumentType?.ToString(),
            item.DimensionType.ToString(), item.Requirement.ToString(), item.EffectiveFrom, item.EffectiveTo,
            item.IsActive, Convert.ToBase64String(item.RowVersion));

    private static bool TryDimensionType(string? value, out OrganizationalDimensionType type) =>
        Enum.TryParse(value, true, out type) && Enum.IsDefined(type);

    private static bool TryPolicyMutation(
        string targetType, long? accountId, string? documentType, string dimensionType, string requirement,
        DateOnly effectiveFrom, DateOnly? effectiveTo, out DimensionPolicyMutation mutation)
    {
        mutation = default!;
        if (!Enum.TryParse<DimensionPolicyTargetType>(targetType, true, out var target) || !Enum.IsDefined(target) ||
            !Enum.TryParse<OrganizationalDimensionType>(dimensionType, true, out var dimension) || !Enum.IsDefined(dimension) ||
            !Enum.TryParse<DimensionRequirement>(requirement, true, out var required) || !Enum.IsDefined(required))
            return false;

        FinancialDocumentType? document = null;
        if (!string.IsNullOrWhiteSpace(documentType))
        {
            if (!Enum.TryParse<FinancialDocumentType>(documentType, true, out var parsedDocument) || !Enum.IsDefined(parsedDocument))
                return false;
            document = parsedDocument;
        }

        mutation = new(target, accountId, document, dimension, required, effectiveFrom, effectiveTo);
        return true;
    }

    private static bool TryActor(ClaimsPrincipal principal, HttpContext context, TimeProvider timeProvider, out DimensionActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
            return false;

        actor = new(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(x => x.Value).ToHashSet(StringComparer.Ordinal),
            Guid.TryParse(context.TraceIdentifier, out var correlationId) ? correlationId : Guid.NewGuid(),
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

    private static IResult WriteFailure(HttpContext context, DimensionOperationStatus status, IReadOnlyList<string> errors) =>
        status switch
        {
            DimensionOperationStatus.Forbidden => Problem(context, 403, "PERMISSION_DENIED", "Permission denied"),
            DimensionOperationStatus.NotFound => Problem(context, 404, "RESOURCE_NOT_FOUND", "Dimension resource not found"),
            DimensionOperationStatus.ValidationFailed => Problem(context, 400, "VALIDATION_FAILED", string.Join(" ", errors)),
            DimensionOperationStatus.Conflict => Problem(context, 409, "DIMENSION_CONFLICT", string.Join(" ", errors)),
            DimensionOperationStatus.ConcurrencyConflict => Problem(context, 409, "CONCURRENCY_CONFLICT", "The dimension resource changed in another session."),
            _ => throw new InvalidOperationException("Unknown dimension operation result.")
        };

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(context, 401, "AUTHENTICATION_REQUIRED", "Authentication required");

    private static IResult BadRequest(HttpContext context, string detail) =>
        Problem(context, 400, "VALIDATION_FAILED", detail);

    private static IResult Problem(HttpContext context, int status, string code, string detail) =>
        Results.Problem(
            statusCode: status,
            title: code,
            detail: detail,
            extensions: new Dictionary<string, object?>
            {
                ["code"] = code,
                ["correlationId"] = context.TraceIdentifier,
                ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
            });
}
