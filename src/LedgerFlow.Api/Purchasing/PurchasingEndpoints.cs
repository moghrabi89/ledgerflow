using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
namespace LedgerFlow.Api.Purchasing;

public static class PurchasingEndpoints
{
    private const string BasePath = "/api/v1/purchasing";

    public static void MapPurchasingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var purchasing = endpoints.MapGroup(BasePath).WithTags("Purchasing");

        MapProfileEndpoints(purchasing);
        MapRequisitionEndpoints(purchasing);
        MapOrderEndpoints(purchasing);
        MapSupplierDocumentEndpoints(purchasing);
        MapSettlementEndpoints(purchasing);
    }

    private static void MapProfileEndpoints(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/suppliers/{partyId:long}/profile", GetProfileAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("GetSupplierPurchasingProfile")
            .Produces<SupplierPurchasingProfileResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapPut("/suppliers/{partyId:long}/profile", SaveProfileAsync)
            .RequireAuthorization(PermissionKeys.PurchasingProfilesManage)
            .WithName("SaveSupplierPurchasingProfile")
            .Produces<SupplierPurchasingProfileResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();
    }

    private static void MapRequisitionEndpoints(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/requisitions", ListRequisitionsAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("ListPurchaseRequisitions")
            .Produces<IReadOnlyList<PurchaseRequisitionResponse>>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapPost("/requisitions", CreateRequisitionAsync)
            .RequireAuthorization(PermissionKeys.PurchasingRequisitionsManage)
            .WithName("CreatePurchaseRequisition")
            .Produces<PurchaseRequisitionResponse>(StatusCodes.Status201Created)
            .ProducesPurchasingProblems();

        purchasing.MapGet("/requisitions/{requisitionId:long}", GetRequisitionAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("GetPurchaseRequisition")
            .Produces<PurchaseRequisitionResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        MapRequisitionAction(purchasing, "submit", PurchaseRequisitionAction.Submit, PermissionKeys.PurchasingRequisitionsManage, "SubmitPurchaseRequisition");
        MapRequisitionAction(purchasing, "approve", PurchaseRequisitionAction.Approve, PermissionKeys.PurchasingRequisitionsApprove, "ApprovePurchaseRequisition");
        MapRequisitionAction(purchasing, "reject", PurchaseRequisitionAction.Reject, PermissionKeys.PurchasingRequisitionsApprove, "RejectPurchaseRequisition");
        MapRequisitionAction(purchasing, "return-to-draft", PurchaseRequisitionAction.ReturnToDraft, PermissionKeys.PurchasingRequisitionsManage, "ReturnPurchaseRequisitionToDraft");
        MapRequisitionAction(purchasing, "cancel", PurchaseRequisitionAction.Cancel, PermissionKeys.PurchasingRequisitionsManage, "CancelPurchaseRequisition");
    }

    private static void MapOrderEndpoints(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/orders", ListOrdersAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("ListPurchaseOrders")
            .Produces<IReadOnlyList<PurchaseOrderResponse>>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapPost("/orders", CreateOrderAsync)
            .RequireAuthorization(PermissionKeys.PurchasingOrdersManage)
            .WithName("CreatePurchaseOrder")
            .Produces<PurchaseOrderResponse>(StatusCodes.Status201Created)
            .ProducesPurchasingProblems();

        purchasing.MapGet("/orders/{orderId:long}", GetOrderAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("GetPurchaseOrder")
            .Produces<PurchaseOrderResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        MapOrderAction(purchasing, "submit", PurchaseOrderAction.Submit, PermissionKeys.PurchasingOrdersManage, "SubmitPurchaseOrder");
        MapOrderAction(purchasing, "approve", PurchaseOrderAction.Approve, PermissionKeys.PurchasingOrdersApprove, "ApprovePurchaseOrder");
        MapOrderAction(purchasing, "return-to-draft", PurchaseOrderAction.ReturnToDraft, PermissionKeys.PurchasingOrdersManage, "ReturnPurchaseOrderToDraft");
        MapOrderAction(purchasing, "issue", PurchaseOrderAction.Issue, PermissionKeys.PurchasingOrdersManage, "IssuePurchaseOrder");
        MapOrderAction(purchasing, "cancel", PurchaseOrderAction.Cancel, PermissionKeys.PurchasingOrdersManage, "CancelPurchaseOrder");
        MapOrderAction(purchasing, "close", PurchaseOrderAction.Close, PermissionKeys.PurchasingOrdersManage, "ClosePurchaseOrder");

        purchasing.MapPost("/orders/{orderId:long}/receipts", RecordReceiptAsync)
            .RequireAuthorization(PermissionKeys.PurchasingReceiptsRecord)
            .WithName("RecordGoodsReceipt")
            .Produces<GoodsReceiptResponse>(StatusCodes.Status201Created)
            .ProducesPurchasingProblems();
    }

    private static void MapSupplierDocumentEndpoints(RouteGroupBuilder purchasing)
    {
        purchasing.MapGet("/supplier-documents", ListSupplierDocumentsAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("ListSupplierDocuments")
            .Produces<IReadOnlyList<SupplierDocumentResponse>>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapPost("/supplier-documents", CreateSupplierDocumentAsync)
            .RequireAuthorization(PermissionKeys.SupplierDocumentsManage)
            .WithName("CreateSupplierDocument")
            .Produces<SupplierDocumentResponse>(StatusCodes.Status201Created)
            .ProducesPurchasingProblems();

        purchasing.MapGet("/supplier-documents/{documentId:long}", GetSupplierDocumentAsync)
            .RequireAuthorization(PermissionKeys.PurchasingView)
            .WithName("GetSupplierDocument")
            .Produces<SupplierDocumentResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapPost("/supplier-documents/{documentId:long}/post", PostSupplierDocumentAsync)
            .RequireAuthorization(PermissionKeys.SupplierDocumentsPost)
            .WithName("PostSupplierDocument")
            .Produces<TaxDocumentPostResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems(includeLocked: true);

        purchasing.MapPost("/supplier-documents/{documentId:long}/reverse", ReverseSupplierDocumentAsync)
            .RequireAuthorization(PermissionKeys.SupplierDocumentsReverse)
            .WithName("ReverseSupplierDocument")
            .Produces<TaxDocumentReversalResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems(includeLocked: true);
    }

    private static void MapSettlementEndpoints(RouteGroupBuilder purchasing)
    {
        purchasing.MapPost("/settlements/allocations", AllocateSettlementAsync)
            .RequireAuthorization(PermissionKeys.SupplierSettlementsManage)
            .WithName("AllocateSupplierSettlement")
            .Produces<SupplierAllocationResponse>(StatusCodes.Status201Created)
            .ProducesPurchasingProblems();

        purchasing.MapPost("/settlements/allocations/{allocationId:long}/release", ReleaseAllocationAsync)
            .RequireAuthorization(PermissionKeys.SupplierSettlementsManage)
            .WithName("ReleaseSupplierAllocation")
            .Produces<SupplierAllocationResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

        purchasing.MapGet("/payables/aging", GetAgingAsync)
            .RequireAuthorization(PermissionKeys.PayablesReportsView)
            .WithName("GetPayablesAging")
            .Produces<PayablesAgingResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapRequisitionAction(
        RouteGroupBuilder purchasing,
        string segment,
        PurchaseRequisitionAction action,
        string permission,
        string name) =>
        purchasing.MapPost(
                $"/requisitions/{{requisitionId:long}}/{segment}",
                (
                    long requisitionId,
                    PurchasingDocumentActionRequest request,
                    ClaimsPrincipal principal,
                    HttpContext httpContext,
                    PurchasingOperationsService service,
                    TimeProvider timeProvider,
                    CancellationToken cancellationToken) =>
                    ChangeRequisitionAsync(
                        requisitionId,
                        action,
                        request,
                        principal,
                        httpContext,
                        service,
                        timeProvider,
                        cancellationToken))
            .RequireAuthorization(permission)
            .WithName(name)
            .Produces<PurchaseRequisitionResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

    private static void MapOrderAction(
        RouteGroupBuilder purchasing,
        string segment,
        PurchaseOrderAction action,
        string permission,
        string name) =>
        purchasing.MapPost(
                $"/orders/{{orderId:long}}/{segment}",
                (
                    long orderId,
                    PurchasingDocumentActionRequest request,
                    ClaimsPrincipal principal,
                    HttpContext httpContext,
                    PurchasingOperationsService service,
                    TimeProvider timeProvider,
                    CancellationToken cancellationToken) =>
                    ChangeOrderAsync(
                        orderId,
                        action,
                        request,
                        principal,
                        httpContext,
                        service,
                        timeProvider,
                        cancellationToken))
            .RequireAuthorization(permission)
            .WithName(name)
            .Produces<PurchaseOrderResponse>(StatusCodes.Status200OK)
            .ProducesPurchasingProblems();

    private static RouteHandlerBuilder ProducesPurchasingProblems(
        this RouteHandlerBuilder builder,
        bool includeLocked = false)
    {
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
        return includeLocked ? builder.ProducesProblem(StatusCodes.Status423Locked) : builder;
    }

    private static async Task<IResult> GetProfileAsync(
        long partyId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var profile = await service.GetProfileAsync(actor.CompanyId, partyId, cancellationToken);
        return profile is null
            ? NotFound(httpContext, "The supplier purchasing profile was not found.")
            : Results.Ok(ToResponse(profile));
    }

    private static async Task<IResult> SaveProfileAsync(
        long partyId,
        SaveSupplierPurchasingProfileRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryParseName<SupplierOrigin>(request.Origin, out var origin) ||
            !TryParseName<PurchaseMatchingMode>(request.DefaultMatchingMode, out var matchingMode))
        {
            return ValidationProblem(httpContext, "Origin and DefaultMatchingMode must be supported names.");
        }

        byte[]? expectedRowVersion = null;
        if (!string.IsNullOrWhiteSpace(request.RowVersion))
        {
            if (!TryDecodeRowVersion(request.RowVersion, out var decoded))
            {
                return InvalidRowVersion(httpContext);
            }

            expectedRowVersion = decoded;
        }

        var result = await service.SaveProfileAsync(
            actor,
            new SaveSupplierPurchasingProfileCommand(
                partyId,
                origin,
                request.DefaultCurrencyCode ?? string.Empty,
                request.PaymentTermsNetDays,
                request.CreditLimit,
                matchingMode,
                request.OverReceiptPercent,
                request.UnderReceiptPercent,
                request.PriceVariancePercent,
                request.IsActive,
                expectedRowVersion),
            cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } profile
            ? Results.Ok(ToResponse(profile))
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateRequisitionAsync(
        CreatePurchaseRequisitionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.CreateRequisitionAsync(
            actor,
            new CreatePurchaseRequisitionCommand(
                request.RequisitionNo ?? string.Empty,
                request.RequestDate,
                request.Description ?? string.Empty,
                (request.Lines ?? [])
                    .Select(line => new PurchaseRequisitionLineCommand(
                        line.LineNo,
                        line.Description ?? string.Empty,
                        line.AccountId,
                        line.Quantity,
                        line.EstimatedUnitPrice))
                    .ToArray()),
            cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } requisition
            ? Results.Created($"{BasePath}/requisitions/{requisition.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(requisition))
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ListRequisitionsAsync(
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var items = await service.ListRequisitionsAsync(actor.CompanyId, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> ListOrdersAsync(
        long? supplierPartyId,
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var items = await service.ListOrdersAsync(actor.CompanyId, supplierPartyId, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> ListSupplierDocumentsAsync(
        long? supplierPartyId,
        string? status,
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        SupplierDocumentStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseName<SupplierDocumentStatus>(status, out var statusValue))
            {
                return ValidationProblem(httpContext, "Status must be a supported supplier document status name.");
            }

            parsedStatus = statusValue;
        }

        var items = await service.ListAsync(actor.CompanyId, supplierPartyId, parsedStatus, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetRequisitionAsync(
        long requisitionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var requisition = await service.GetRequisitionAsync(actor.CompanyId, requisitionId, cancellationToken);
        return requisition is null
            ? NotFound(httpContext, "The purchase requisition was not found.")
            : Results.Ok(ToResponse(requisition));
    }

    private static async Task<IResult> ChangeRequisitionAsync(
        long requisitionId,
        PurchaseRequisitionAction action,
        PurchasingDocumentActionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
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
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ChangeRequisitionAsync(actor, requisitionId, action, rowVersion, cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } requisition
            ? Results.Ok(ToResponse(requisition))
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateOrderAsync(
        CreatePurchaseOrderRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.CreateOrderAsync(
            actor,
            new CreatePurchaseOrderCommand(
                request.OrderNo ?? string.Empty,
                request.SupplierPartyId,
                request.PurchaseRequisitionId,
                request.OrderDate,
                request.ExpectedDate,
                (request.Lines ?? [])
                    .Select(line => new PurchaseOrderLineCommand(
                        line.LineNo,
                        line.Description ?? string.Empty,
                        line.AccountId,
                        line.TaxCodeId,
                        line.Quantity,
                        line.UnitPrice))
                    .ToArray()),
            cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } order
            ? Results.Created($"{BasePath}/orders/{order.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(order))
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetOrderAsync(
        long orderId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var order = await service.GetOrderAsync(actor.CompanyId, orderId, cancellationToken);
        return order is null
            ? NotFound(httpContext, "The purchase order was not found.")
            : Results.Ok(ToResponse(order));
    }

    private static async Task<IResult> ChangeOrderAsync(
        long orderId,
        PurchaseOrderAction action,
        PurchasingDocumentActionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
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
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ChangeOrderAsync(actor, orderId, action, rowVersion, cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } order
            ? Results.Ok(ToResponse(order))
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> RecordReceiptAsync(
        long orderId,
        RecordGoodsReceiptRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        PurchasingOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.OrderRowVersion, out var orderRowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.RecordReceiptAsync(
            actor,
            new RecordGoodsReceiptCommand(
                request.ReceiptNo ?? string.Empty,
                orderId,
                request.ReceiptDate,
                request.Notes,
                (request.Lines ?? [])
                    .Select(line => new GoodsReceiptLineCommand(line.PurchaseOrderLineId, line.Quantity))
                    .ToArray(),
                orderRowVersion),
            cancellationToken);
        return result.Status == PurchasingOperationStatus.Success && result.Value is { } receipt
            ? Results.Json(ToResponse(receipt), statusCode: StatusCodes.Status201Created)
            : PurchasingFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateSupplierDocumentAsync(
        CreateSupplierDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryParseName<SupplierDocumentKind>(request.Kind, out var kind) ||
            !TryParseName<PurchaseSettlementTerms>(request.Settlement, out var settlement) ||
            !TryParseName<TaxPricingBasis>(request.PricingBasis, out var pricingBasis))
        {
            return ValidationProblem(httpContext, "Kind, Settlement and PricingBasis must be supported names.");
        }

        var result = await service.CreateDraftAsync(
            actor,
            new CreateSupplierDocumentCommand(
                request.SupplierPartyId,
                kind,
                settlement,
                request.SupplierInvoiceNumber ?? string.Empty,
                request.InvoiceDate,
                request.OriginalSupplierDocumentId,
                request.PurchaseOrderId,
                request.SettlementAccountId,
                pricingBasis,
                (request.Lines ?? [])
                    .Select(line => new SupplierDocumentLineCommand(
                        line.LineNo,
                        line.PurchaseOrderLineId,
                        line.AccountId,
                        line.TaxCodeId,
                        line.Quantity,
                        line.UnitPrice,
                        line.Amount,
                        line.Description))
                    .ToArray()),
            cancellationToken);
        return result.Status == SupplierDocumentOperationStatus.Success && result.Value is { } document
            ? Results.Created($"{BasePath}/supplier-documents/{document.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(document))
            : SupplierDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetSupplierDocumentAsync(
        long documentId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var document = await service.GetAsync(actor.CompanyId, documentId, cancellationToken);
        return document is null
            ? NotFound(httpContext, "The supplier document was not found.")
            : Results.Ok(ToResponse(document));
    }

    private static async Task<IResult> PostSupplierDocumentAsync(
        long documentId,
        PostSupplierDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierDocumentService service,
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
            return InvalidRowVersion(httpContext);
        }

        var result = await service.PostAsync(
            actor,
            documentId,
            new PostSupplierDocumentCommand(request.CommandId, request.PostingDate, rowVersion),
            cancellationToken);
        if (result.Status == SupplierDocumentOperationStatus.Success && result.Value is { } outcome)
        {
            return Results.Ok(new TaxDocumentPostResponse(
                outcome.JournalEntryId,
                outcome.JournalNo,
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.NetAmount,
                outcome.TaxAmount,
                outcome.GrossAmount,
                outcome.TaxFactCount,
                outcome.PostedByUserId,
                outcome.PostedAtUtc));
        }

        return SupplierDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReverseSupplierDocumentAsync(
        long documentId,
        ReverseSupplierDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierDocumentService service,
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
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ReverseAsync(
            actor,
            documentId,
            new ReverseSupplierDocumentCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);
        if (result.Status == SupplierDocumentOperationStatus.Success && result.Value is { } outcome)
        {
            return Results.Ok(new TaxDocumentReversalResponse(
                outcome.OriginalJournalEntryId,
                outcome.OriginalJournalNo,
                outcome.ReversalJournalEntryId,
                outcome.ReversalJournalNo,
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.TaxFactCount,
                outcome.Reason,
                outcome.ReversedByUserId,
                outcome.ReversedAtUtc));
        }

        return SupplierDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> AllocateSettlementAsync(
        AllocateSupplierSettlementRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierSettlementService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryParseName<SupplierSettlementSourceKind>(request.SourceKind, out var sourceKind))
        {
            return ValidationProblem(httpContext, "SourceKind must be Payment or CreditNote.");
        }

        byte[]? expectedRowVersion = null;
        if (!string.IsNullOrWhiteSpace(request.RowVersion))
        {
            if (!TryDecodeRowVersion(request.RowVersion, out var decoded))
            {
                return InvalidRowVersion(httpContext);
            }

            expectedRowVersion = decoded;
        }

        var result = await service.AllocateAsync(
            actor,
            new AllocateSupplierSettlementCommand(
                request.CommandId,
                request.SupplierDocumentId,
                sourceKind,
                request.SourceId,
                request.Amount,
                request.AllocationDate,
                expectedRowVersion),
            cancellationToken);
        return result.Status == SupplierSettlementOperationStatus.Success && result.Value is { } allocation
            ? Results.Json(ToResponse(allocation), statusCode: StatusCodes.Status201Created)
            : SettlementFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReleaseAllocationAsync(
        long allocationId,
        ReleaseSupplierAllocationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierSettlementService service,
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
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ReleaseAsync(
            actor,
            allocationId,
            new ReleaseSupplierAllocationCommand(request.ReleasedOn, rowVersion),
            cancellationToken);
        return result.Status == SupplierSettlementOperationStatus.Success && result.Value is { } allocation
            ? Results.Ok(ToResponse(allocation))
            : SettlementFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetAgingAsync(
        DateOnly asOfDate,
        long? supplierPartyId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SupplierSettlementService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (asOfDate == default || supplierPartyId is <= 0)
        {
            return ValidationProblem(httpContext, "A valid as-of date and, when supplied, a positive supplier Party are required.");
        }

        var report = await service.AgingAsync(
            actor.CompanyId,
            new PayablesAgingQuery(asOfDate, supplierPartyId),
            cancellationToken);
        return Results.Ok(ToResponse(report));
    }

    private static IResult PurchasingFailure(
        HttpContext context,
        PurchasingOperationStatus status,
        IReadOnlyList<PurchasingIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : PurchasingIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            PurchasingOperationStatus.NotFound => Problem(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            PurchasingOperationStatus.ValidationFailed => Problem(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            PurchasingOperationStatus.Duplicate => Problem(
                context, StatusCodes.Status409Conflict, code, "Duplicate document number", detail, errors),
            PurchasingOperationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            PurchasingOperationStatus.ConcurrencyConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown purchasing failure.")
        };
    }

    private static IResult SupplierDocumentFailure(
        HttpContext context,
        SupplierDocumentOperationStatus status,
        IReadOnlyList<SupplierDocumentIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : SupplierDocumentIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            SupplierDocumentOperationStatus.NotFound => Problem(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            SupplierDocumentOperationStatus.ValidationFailed => Problem(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            SupplierDocumentOperationStatus.PeriodLocked => Problem(
                context, StatusCodes.Status423Locked, code, "Period locked", detail, errors),
            SupplierDocumentOperationStatus.CommandConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            SupplierDocumentOperationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            SupplierDocumentOperationStatus.Duplicate => Problem(
                context, StatusCodes.Status409Conflict, code, "Duplicate supplier invoice", detail, errors),
            _ => throw new InvalidOperationException("Unknown supplier document failure.")
        };
    }

    private static IResult SettlementFailure(
        HttpContext context,
        SupplierSettlementOperationStatus status,
        IReadOnlyList<SupplierSettlementIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : SupplierSettlementIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            SupplierSettlementOperationStatus.NotFound => Problem(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            SupplierSettlementOperationStatus.ValidationFailed => Problem(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            SupplierSettlementOperationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            SupplierSettlementOperationStatus.ConcurrencyConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            SupplierSettlementOperationStatus.CommandConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown supplier settlement failure.")
        };
    }

    private static SupplierPurchasingProfileResponse ToResponse(SupplierPurchasingProfileSnapshot profile) =>
        new(
            profile.Id,
            profile.PartyId,
            profile.Origin.ToString(),
            profile.DefaultCurrencyCode,
            profile.PaymentTermsNetDays,
            profile.CreditLimit,
            profile.DefaultMatchingMode.ToString(),
            profile.OverReceiptPercent,
            profile.UnderReceiptPercent,
            profile.PriceVariancePercent,
            profile.IsActive,
            Convert.ToBase64String(profile.RowVersion));

    private static PurchaseRequisitionResponse ToResponse(PurchaseRequisitionSnapshot requisition) =>
        new(
            requisition.Id,
            requisition.RequisitionNo,
            requisition.RequestDate,
            requisition.Status.ToString(),
            requisition.Description,
            requisition.RequestedByUserId,
            requisition.Lines
                .Select(line => new PurchaseRequisitionLineContract(
                    line.LineNo,
                    line.Description,
                    line.AccountId,
                    line.Quantity,
                    line.EstimatedUnitPrice))
                .ToArray(),
            Convert.ToBase64String(requisition.RowVersion));

    private static PurchaseOrderResponse ToResponse(PurchaseOrderSnapshot order) =>
        new(
            order.Id,
            order.OrderNo,
            order.SupplierPartyId,
            order.PurchaseRequisitionId,
            order.OrderDate,
            order.ExpectedDate,
            order.CurrencyCode,
            order.Status.ToString(),
            order.MatchingMode.ToString(),
            new PurchaseMatchToleranceResponse(
                order.Tolerance.OverReceiptPercent,
                order.Tolerance.UnderReceiptPercent,
                order.Tolerance.PriceVariancePercent),
            order.CreatedByUserId,
            order.TotalAmount,
            order.Lines
                .Select(line => new PurchaseOrderLineResponse(
                    line.Id,
                    line.LineNo,
                    line.Description,
                    line.AccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount,
                    line.ReceivedQuantity,
                    line.InvoicedQuantity))
                .ToArray(),
            Convert.ToBase64String(order.RowVersion));

    private static GoodsReceiptResponse ToResponse(GoodsReceiptSnapshot receipt) =>
        new(
            receipt.Id,
            receipt.ReceiptNo,
            receipt.PurchaseOrderId,
            receipt.ReceiptDate,
            receipt.OrderStatusAfterReceipt.ToString(),
            receipt.Lines
                .Select(line => new GoodsReceiptLineContract(line.PurchaseOrderLineId, line.Quantity))
                .ToArray());

    private static SupplierDocumentResponse ToResponse(SupplierDocumentSnapshot document) =>
        new(
            document.Id,
            document.SupplierPartyId,
            document.Kind.ToString(),
            document.Settlement.ToString(),
            document.SupplierInvoiceNumber,
            document.NormalizedNumber,
            document.Fingerprint,
            document.InvoiceDate,
            document.DueDate,
            document.OriginalSupplierDocumentId,
            document.PurchaseOrderId,
            document.SettlementAccountId,
            document.CurrencyCode,
            document.GrossAmount,
            document.Status.ToString(),
            document.JournalEntryId,
            Convert.ToBase64String(document.RowVersion));

    private static SupplierAllocationResponse ToResponse(SupplierAllocationSnapshot allocation) =>
        new(
            allocation.Id,
            allocation.SupplierPartyId,
            allocation.SupplierDocumentId,
            allocation.SourceKind.ToString(),
            allocation.PaymentVoucherId,
            allocation.CreditSupplierDocumentId,
            allocation.Amount,
            allocation.AllocationDate,
            allocation.Status.ToString(),
            allocation.ReleasedOn,
            Convert.ToBase64String(allocation.RowVersion));

    private static PayablesAgingTotalsResponse ToResponse(PayablesAgingTotals totals) =>
        new(
            totals.NotDue,
            totals.Overdue1To30,
            totals.Overdue31To60,
            totals.Overdue61To90,
            totals.OverdueOver90,
            totals.Total);

    private static PayablesAgingResponse ToResponse(PayablesAgingReport report) =>
        new(
            report.AsOfDate,
            ToResponse(report.OpenDocuments),
            report.UnappliedPayments,
            report.UnappliedCreditNotes,
            report.NetOpenItems,
            report.LedgerBalance,
            report.Difference,
            report.IsReconciled,
            report.Rows
                .Select(row => new PayablesAgingRowResponse(
                    row.SupplierPartyId,
                    row.PartyCode,
                    row.PartyName,
                    ToResponse(row.OpenDocuments),
                    row.UnappliedPayments,
                    row.UnappliedCreditNotes,
                    row.NetOpenItems,
                    row.LedgerBalance,
                    row.Difference,
                    row.Documents
                        .Select(document => new PayablesOpenDocumentResponse(
                            document.SupplierDocumentId,
                            document.SupplierInvoiceNumber,
                            document.InvoiceDate,
                            document.DueDate,
                            document.GrossAmount,
                            document.OpenAmount,
                            document.Bucket.ToString()))
                        .ToArray()))
                .ToArray());

    private static bool TryParseName<TEnum>(string? value, out TEnum result)
        where TEnum : struct, Enum
    {
        result = default;
        var trimmed = value?.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
               trimmed.All(char.IsAsciiLetter) &&
               Enum.TryParse(trimmed, ignoreCase: true, out result) &&
               Enum.IsDefined(result);
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out PurchasingActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new PurchasingActor(
            companyId,
            userId,
            Guid.TryParse(context.TraceIdentifier, out var correlationId) ? correlationId : Guid.NewGuid(),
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

    private static IResult InvalidRowVersion(HttpContext context) =>
        ValidationProblem(context, "RowVersion must be a valid Base64 SQL Server rowversion token.");

    private static IResult ValidationProblem(HttpContext context, string detail) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            PurchasingIssueCodes.ValidationFailed,
            "Validation failed",
            detail);

    private static IResult NotFound(HttpContext context, string detail) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            PurchasingIssueCodes.ResourceNotFound,
            "Resource not found",
            detail);

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<string>? errors = null) =>
        ApiProblemResults.Create(context, statusCode, code, title, detail, errors);
}
