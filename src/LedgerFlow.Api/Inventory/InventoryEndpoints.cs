using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Api.Inventory;

public static class InventoryEndpoints
{
    private const string BasePath = "/api/v1/inventory";

    public static void MapInventoryEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("Inventory");

        group.MapGet("/items", ListItemsAsync)
            .RequireAuthorization(PermissionKeys.InventoryView)
            .WithName("ListInventoryItems")
            .Produces<IReadOnlyList<InventoryItemResponse>>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/items", CreateItemAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryManage)
            .WithName("CreateInventoryItem")
            .Produces<InventoryItemResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/items/{itemId:long}/uom-conversions", AddUomConversionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryManage)
            .WithName("AddInventoryUomConversion")
            .Produces<UomConversionResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapGet("/warehouses", ListWarehousesAsync)
            .RequireAuthorization(PermissionKeys.InventoryView)
            .WithName("ListWarehouses")
            .Produces<IReadOnlyList<WarehouseResponse>>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/warehouses", CreateWarehouseAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryManage)
            .WithName("CreateWarehouse")
            .Produces<WarehouseResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapGet("/valuation-policy", GetActiveValuationPolicyAsync)
            .RequireAuthorization(PermissionKeys.InventoryView)
            .WithName("GetActiveValuationPolicy")
            .Produces<ValuationPolicyResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/valuation-policy", SetValuationPolicyAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryManage)
            .WithName("SetInventoryValuationPolicy")
            .Produces<ValuationPolicyResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/receipts", PostReceiptAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryTransact)
            .WithName("PostStockReceipt")
            .Produces<StockLedgerEntryResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/issues", PostIssueAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryTransact)
            .WithName("PostStockIssue")
            .Produces<StockLedgerEntryResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/transfers", PostTransferAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryTransact)
            .WithName("PostStockTransfer")
            .Produces<StockTransferResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/adjustments", PostAdjustmentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryAdjust)
            .WithName("PostStockAdjustment")
            .Produces<StockLedgerEntryResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/returns", PostPartialReturnAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryTransact)
            .WithName("PostPartialStockReturn")
            .Produces<StockLedgerEntryResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/movements/{entryId:long}/reverse", ReverseMovementAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryAdjust)
            .WithName("ReverseStockMovement")
            .Produces<StockLedgerEntryResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapPost("/physical-counts", RecordPhysicalCountAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.InventoryAdjust)
            .WithName("RecordPhysicalCount")
            .Produces<PhysicalCountResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();

        group.MapGet("/valuation-report", GetValuationReportAsync)
            .RequireAuthorization(PermissionKeys.InventoryView)
            .WithName("GetInventoryValuationReport")
            .Produces<InventoryValuationReportResponse>(StatusCodes.Status200OK)
            .ProducesInventoryProblems();
    }

    private static RouteHandlerBuilder ProducesInventoryProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListItemsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var items = await service.ListItemsAsync(actor, cancellationToken);
                return Results.Ok(items.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateItemAsync(
        CreateInventoryItemRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<InventoryItemTrackingMode>(request.TrackingMode, out var trackingMode))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "INV_INVALID_TRACKING_MODE",
                "Invalid item tracking mode",
                "The trackingMode field must be a supported tracking mode (None, BatchLot, or Serial).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateItemAsync(
                    actor,
                    new CreateInventoryItemCommand(
                        request.Sku ?? string.Empty,
                        request.Name ?? string.Empty,
                        request.CategoryCode,
                        request.BaseUomCode ?? string.Empty,
                        request.IsStockable,
                        trackingMode,
                        request.InventoryAssetAccountId,
                        request.CogsAccountId,
                        request.VarianceAccountId,
                        request.GrniAccountId,
                        request.ReorderPoint,
                        request.ReorderQuantity,
                        request.SlowMovingDays,
                        request.NonMovingDays),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> AddUomConversionAsync(
        long itemId,
        AddUomConversionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var created = await service.AddUomConversionAsync(
                    actor,
                    new AddUomConversionCommand(
                        itemId,
                        request.UomCode ?? string.Empty,
                        request.ConversionFactor),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ListWarehousesAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var warehouses = await service.ListWarehousesAsync(actor, cancellationToken);
                return Results.Ok(warehouses.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> CreateWarehouseAsync(
        CreateWarehouseRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var created = await service.CreateWarehouseAsync(
                    actor,
                    new CreateWarehouseCommand(
                        request.Code ?? string.Empty,
                        request.Name ?? string.Empty,
                        request.BranchId,
                        request.CostCenterId),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> GetActiveValuationPolicyAsync(
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var effectiveDate = asOfDate ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var policy = await service.GetActiveValuationPolicyAsync(
                    actor,
                    effectiveDate,
                    cancellationToken);
                return policy is null
                    ? ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        "INV_VALUATION_POLICY_NOT_FOUND",
                        "Valuation policy not found",
                        $"No active valuation policy was found for {effectiveDate:yyyy-MM-dd}.")
                    : Results.Ok(ToResponse(policy));
            });
    }

    private static async Task<IResult> SetValuationPolicyAsync(
        SetValuationPolicyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<InventoryValuationMethod>(request.ValuationMethod, out var valuationMethod))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                "INV_INVALID_VALUATION_METHOD",
                "Invalid inventory valuation method",
                "The valuationMethod field must be a supported valuation method (WeightedAverage or Fifo).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.SetValuationPolicyAsync(
                    actor,
                    new SetValuationPolicyCommand(
                        request.EffectiveFromDate,
                        valuationMethod,
                        request.AllowNegativeStock,
                        request.Notes),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> PostReceiptAsync(
        PostStockReceiptRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var entry = await service.PostReceiptAsync(
                    actor,
                    new PostStockReceiptCommand(
                        request.CommandId,
                        request.WarehouseId,
                        request.ItemId,
                        request.MovementDate,
                        request.Quantity,
                        request.UomCode ?? string.Empty,
                        request.UnitCost,
                        request.CurrencyCode ?? string.Empty,
                        request.ExchangeRate,
                        request.LandedCostBase,
                        request.OffsetAccountId,
                        request.BatchOrSerialNumber,
                        request.ExpiryDate,
                        request.GoodsReceiptLineId,
                        request.SupplierDocumentLineId,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(entry));
            });
    }

    private static async Task<IResult> PostIssueAsync(
        PostStockIssueRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var entry = await service.PostIssueAsync(
                    actor,
                    new PostStockIssueCommand(
                        request.CommandId,
                        request.WarehouseId,
                        request.ItemId,
                        request.MovementDate,
                        request.Quantity,
                        request.UomCode ?? string.Empty,
                        request.CustomerDocumentLineId,
                        request.BatchOrSerialNumber,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(entry));
            });
    }

    private static async Task<IResult> PostTransferAsync(
        PostStockTransferRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var transfer = await service.PostTransferAsync(
                    actor,
                    new PostStockTransferCommand(
                        request.CommandId,
                        request.SourceWarehouseId,
                        request.DestinationWarehouseId,
                        request.ItemId,
                        request.TransferDate,
                        request.Quantity,
                        request.UomCode ?? string.Empty,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(transfer));
            });
    }

    private static async Task<IResult> PostAdjustmentAsync(
        PostStockAdjustmentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var entry = await service.PostAdjustmentAsync(
                    actor,
                    new PostStockAdjustmentCommand(
                        request.CommandId,
                        request.WarehouseId,
                        request.ItemId,
                        request.AdjustmentDate,
                        request.QuantityDelta,
                        request.UomCode ?? string.Empty,
                        request.UnitCostBaseIfIncrease,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(entry));
            });
    }

    private static async Task<IResult> PostPartialReturnAsync(
        PostPartialReturnRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum<StockMovementType>(request.ReturnKind, out var returnKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                InventoryService.InvalidReturnKindErrorCode,
                "Invalid stock return kind",
                "The returnKind field must be a supported return kind (SalesReturn or PurchaseReturn).");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var entry = await service.PostPartialReturnAsync(
                    actor,
                    new PostPartialReturnCommand(
                        request.CommandId,
                        returnKind,
                        request.WarehouseId,
                        request.ItemId,
                        request.ReturnDate,
                        request.Quantity,
                        request.UomCode ?? string.Empty,
                        request.OriginalUnitCostBase,
                        request.OffsetAccountId,
                        request.ReferenceDocumentLineId,
                        request.Description ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(entry));
            });
    }

    private static async Task<IResult> ReverseMovementAsync(
        long entryId,
        ReverseStockMovementRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var entry = await service.ReverseMovementAsync(
                    actor,
                    new ReverseStockMovementCommand(
                        entryId,
                        request.CommandId,
                        request.ReversalDate,
                        request.Reason ?? string.Empty,
                        request.RowVersion ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(entry));
            });
    }

    private static async Task<IResult> RecordPhysicalCountAsync(
        RecordPhysicalCountRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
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
                var count = await service.RecordPhysicalCountAsync(
                    actor,
                    new RecordPhysicalCountCommand(
                        request.CommandId,
                        request.WarehouseId,
                        request.ItemId,
                        request.CountDate,
                        request.CountedQuantity,
                        request.Notes),
                    cancellationToken);
                return Results.Ok(ToResponse(count));
            });
    }

    private static async Task<IResult> GetValuationReportAsync(
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IInventoryService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var effectiveDate = asOfDate ?? DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var report = await service.GetValuationReportAsync(
                    actor,
                    effectiveDate,
                    cancellationToken);
                return Results.Ok(ToResponse(report));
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

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "Inventory state conflict" : "Inventory validation failed",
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

    private static bool IsConflictErrorCode(string errorCode) =>
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("ALREADY_", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IMMUTABLE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("STATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("NEGATIVE_STOCK", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("RETROACTIVE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("NOT_POSTED", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("INSUFFICIENT_ON_HAND", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("EXCEEDS_ON_HAND", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("PERIOD_LOCKED", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return trimmed.All(char.IsAsciiLetter) &&
               Enum.TryParse(trimmed, ignoreCase: true, out parsed) &&
               Enum.IsDefined(parsed);
    }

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

    private static InventoryItemResponse ToResponse(InventoryItemView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.Sku,
            view.Name,
            view.CategoryCode,
            view.BaseUomCode,
            view.IsStockable,
            view.TrackingMode,
            view.InventoryAssetAccountId,
            view.CogsAccountId,
            view.VarianceAccountId,
            view.GrniAccountId,
            view.ReorderPoint,
            view.ReorderQuantity,
            view.SlowMovingDays,
            view.NonMovingDays,
            view.IsActive,
            view.RowVersion);

    private static UomConversionResponse ToResponse(UomConversionView view) =>
        new(
            view.Id,
            view.ItemId,
            view.UomCode,
            view.ConversionFactor,
            view.IsActive,
            view.RowVersion);

    private static WarehouseResponse ToResponse(WarehouseView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.Code,
            view.Name,
            view.BranchId,
            view.CostCenterId,
            view.IsActive,
            view.RowVersion);

    private static ValuationPolicyResponse ToResponse(ValuationPolicyView view) =>
        new(
            view.Id,
            view.CompanyId,
            view.EffectiveFromDate,
            view.ValuationMethod,
            view.AllowNegativeStock,
            view.Notes,
            view.CreatedAtUtc,
            view.RowVersion);

    private static StockLedgerEntryResponse ToResponse(StockLedgerEntryView view) =>
        new(
            view.Id,
            view.DocumentNumber,
            view.MovementType,
            view.WarehouseId,
            view.ItemId,
            view.MovementDate,
            view.QuantityBaseUom,
            view.EnteredQuantity,
            view.EnteredUomCode,
            view.UnitCostBase,
            view.TotalCostBase,
            view.CurrencyCode,
            view.ExchangeRate,
            view.LandedCostBase,
            view.BatchOrSerialNumber,
            view.JournalEntryId,
            view.Status,
            view.Description,
            view.RowVersion);

    private static StockTransferResponse ToResponse(StockTransferView view) =>
        new(
            ToResponse(view.TransferOut),
            ToResponse(view.TransferIn));

    private static PhysicalCountResponse ToResponse(PhysicalCountView view) =>
        new(
            view.Id,
            view.CountNumber,
            view.WarehouseId,
            view.ItemId,
            view.CountDate,
            view.SystemQuantity,
            view.CountedQuantity,
            view.VarianceQuantity,
            view.VarianceValueBase,
            view.AdjustmentLedgerEntryId,
            view.JournalEntryId,
            view.Status,
            view.Notes,
            view.RowVersion);

    private static InventoryValuationReportResponse ToResponse(InventoryValuationReportView view) =>
        new(
            view.AsOfDate,
            view.BaseCurrencyCode,
            view.ActiveValuationMethod,
            view.TotalSubledgerValuation,
            view.GlInventoryControlBalance,
            view.ReconciliationDifference,
            view.IsReconciled,
            view.Items.Select(item => new StockBalanceItemResponse(
                item.WarehouseId,
                item.WarehouseCode,
                item.ItemId,
                item.Sku,
                item.ItemName,
                item.QuantityOnHand,
                item.AverageUnitCost,
                item.TotalCostValue,
                item.ReorderPoint,
                item.NeedsReorder,
                item.SlowMovingClassification)).ToArray());
}
