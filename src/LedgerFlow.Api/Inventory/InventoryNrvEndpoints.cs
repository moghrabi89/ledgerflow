using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts.Inventory;
using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Api.Inventory;

public static class InventoryNrvEndpoints
{
    private const string BasePath = "/api/v1/inventory";

    public static void MapInventoryNrvEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("Inventory");

        group.MapGet("/nrv-adjustments", ListAdjustmentsAsync)
            .RequireAuthorization(PermissionKeys.InventoryView)
            .WithName("ListInventoryNrvAdjustments")
            .Produces<IReadOnlyList<InventoryNrvAdjustmentResponse>>(StatusCodes.Status200OK)
            .ProducesInventoryNrvProblems();

        group.MapPost("/nrv-adjustments", PostAdjustmentAsync)
            .RequireAuthorization(PermissionKeys.InventoryAdjust)
            .WithName("PostInventoryNrvAdjustment")
            .Produces<PostInventoryNrvAdjustmentResponse>(StatusCodes.Status200OK)
            .ProducesInventoryNrvProblems();

        group.MapPost("/nrv-adjustments/{adjustmentId:long}/reverse", ReverseAdjustmentAsync)
            .RequireAuthorization(PermissionKeys.InventoryAdjust)
            .WithName("ReverseInventoryNrvAdjustment")
            .Produces<InventoryNrvAdjustmentResponse>(StatusCodes.Status200OK)
            .ProducesInventoryNrvProblems();
    }

    private static RouteHandlerBuilder ProducesInventoryNrvProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListAdjustmentsAsync(
        long? itemId,
        long? warehouseId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryNrvService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var adjustments = await service.ListAdjustmentsAsync(
                    actor,
                    itemId,
                    warehouseId,
                    cancellationToken);
                return Results.Ok(adjustments.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> PostAdjustmentAsync(
        PostInventoryNrvAdjustmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryNrvService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var posted = await service.PostAdjustmentAsync(
                    actor,
                    new PostInventoryNrvAdjustmentCommand(
                        request.CommandId,
                        request.InventoryItemId,
                        request.WarehouseId,
                        request.AdjustmentDate,
                        request.EstimatedSellingPricePerUnit,
                        request.EstimatedCompletionCostPerUnit,
                        request.EstimatedSellingCostPerUnit,
                        request.ContraInventoryAccountId,
                        request.ExpenseOrRecoveryAccountId,
                        request.Notes),
                    cancellationToken);

                return Results.Ok(new PostInventoryNrvAdjustmentResponse(
                    posted is not null,
                    posted is null ? null : ToResponse(posted)));
            });
    }

    private static async Task<IResult> ReverseAdjustmentAsync(
        long adjustmentId,
        ReverseInventoryNrvAdjustmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryNrvService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var reversed = await service.ReverseAdjustmentAsync(
                    actor,
                    new ReverseInventoryNrvAdjustmentCommand(
                        adjustmentId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty),
                    cancellationToken);

                return Results.Ok(ToResponse(reversed));
            });
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext httpContext,
        Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (InventoryDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, InventoryService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            if (IsNotFoundErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    ex.ErrorCode,
                    "Inventory NRV resource not found",
                    ex.Message);
            }

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "Inventory NRV state conflict" : "Inventory NRV validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                "INV_RESOURCE_NOT_FOUND",
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                InventoryService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsNotFoundErrorCode(string errorCode) =>
        string.Equals(errorCode, InventoryNrvService.AdjustmentNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, InventoryNrvService.StockBalanceNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, InventoryService.ItemNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, InventoryService.WarehouseNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, InventoryService.GlAccountNotFoundErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, InventoryService.CompanyNotFoundErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("ALREADY_", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("PERIOD_LOCKED", StringComparison.OrdinalIgnoreCase);

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out InventoryActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = new HashSet<string>(
            principal.FindAll(LedgerFlowClaimTypes.Permission).Select(claim => claim.Value),
            StringComparer.Ordinal);
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new InventoryActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static InventoryNrvAdjustmentResponse ToResponse(InventoryNrvAdjustmentSummary summary) =>
        new(
            summary.Id,
            summary.CompanyId,
            summary.InventoryItemId,
            summary.WarehouseId,
            summary.AdjustmentNo,
            summary.AdjustmentDate,
            summary.Kind.ToString(),
            summary.QuantityOnHand,
            summary.HistoricalUnitCost,
            summary.NetRealizableValuePerUnit,
            summary.AdjustmentAmount,
            summary.CumulativeWriteDownAfter,
            summary.ContraInventoryAccountId,
            summary.ExpenseOrRecoveryAccountId,
            summary.JournalEntryId,
            summary.Status.ToString(),
            summary.ReversalJournalEntryId,
            summary.CommandId,
            summary.Notes,
            summary.CreatedByUserId,
            summary.CreatedAtUtc,
            summary.ReversedByUserId,
            summary.ReversedAtUtc,
            summary.RowVersion);
}
