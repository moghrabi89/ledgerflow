using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Api.Sales;

public static class SalesEndpoints
{
    private const string BasePath = "/api/v1/sales";

    public static void MapSalesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var sales = endpoints.MapGroup(BasePath).WithTags("Sales");

        MapProfileEndpoints(sales);
        MapQuotationEndpoints(sales);
        MapOrderEndpoints(sales);
        MapCustomerDocumentEndpoints(sales);
        MapSettlementEndpoints(sales);
    }

    private static void MapProfileEndpoints(RouteGroupBuilder sales)
    {
        sales.MapGet("/customers/{customerPartyId:long}/profile", GetProfileAsync)
            .RequireAuthorization(PermissionKeys.SalesProfileView)
            .WithName("GetCustomerSalesProfile")
            .Produces<CustomerSalesProfileResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapPut("/customers/{customerPartyId:long}/profile", SaveProfileAsync)
            .RequireAuthorization(PermissionKeys.SalesProfileManage)
            .WithName("SaveCustomerSalesProfile")
            .Produces<CustomerSalesProfileResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();
    }

    private static void MapQuotationEndpoints(RouteGroupBuilder sales)
    {
        sales.MapGet("/quotations", ListQuotationsAsync)
            .RequireAuthorization(PermissionKeys.SalesQuotationsView)
            .WithName("ListSalesQuotations")
            .Produces<IReadOnlyList<SalesQuotationResponse>>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapPost("/quotations", CreateQuotationAsync)
            .RequireAuthorization(PermissionKeys.SalesQuotationsCreate)
            .WithName("CreateSalesQuotation")
            .Produces<SalesQuotationResponse>(StatusCodes.Status201Created)
            .ProducesSalesProblems();

        sales.MapGet("/quotations/{id:long}", GetQuotationAsync)
            .RequireAuthorization(PermissionKeys.SalesQuotationsView)
            .WithName("GetSalesQuotation")
            .Produces<SalesQuotationResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        MapQuotationAction(sales, "submit", SalesQuotationAction.Submit, PermissionKeys.SalesQuotationsCreate, "SubmitSalesQuotation");
        MapQuotationAction(sales, "approve", SalesQuotationAction.Approve, PermissionKeys.SalesQuotationsApprove, "ApproveSalesQuotation");
        MapQuotationAction(sales, "reject", SalesQuotationAction.Reject, PermissionKeys.SalesQuotationsApprove, "RejectSalesQuotation");
        MapQuotationAction(sales, "send", SalesQuotationAction.Send, PermissionKeys.SalesQuotationsCreate, "SendSalesQuotation");
        MapQuotationAction(sales, "expire", SalesQuotationAction.Expire, PermissionKeys.SalesQuotationsCreate, "ExpireSalesQuotation");
        MapQuotationAction(sales, "cancel", SalesQuotationAction.Cancel, PermissionKeys.SalesQuotationsCreate, "CancelSalesQuotation");
    }

    private static void MapOrderEndpoints(RouteGroupBuilder sales)
    {
        sales.MapGet("/orders", ListOrdersAsync)
            .RequireAuthorization(PermissionKeys.SalesOrdersView)
            .WithName("ListSalesOrders")
            .Produces<IReadOnlyList<SalesOrderResponse>>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapPost("/orders", CreateOrderAsync)
            .RequireAuthorization(PermissionKeys.SalesOrdersCreate)
            .WithName("CreateSalesOrder")
            .Produces<SalesOrderResponse>(StatusCodes.Status201Created)
            .ProducesSalesProblems();

        sales.MapGet("/orders/{id:long}", GetOrderAsync)
            .RequireAuthorization(PermissionKeys.SalesOrdersView)
            .WithName("GetSalesOrder")
            .Produces<SalesOrderResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        MapOrderAction(sales, "submit", SalesOrderAction.Submit, PermissionKeys.SalesOrdersCreate, "SubmitSalesOrder");
        MapOrderAction(sales, "approve", SalesOrderAction.Approve, PermissionKeys.SalesOrdersApprove, "ApproveSalesOrder");
        MapOrderAction(sales, "reject", SalesOrderAction.Reject, PermissionKeys.SalesOrdersApprove, "RejectSalesOrder");
        MapOrderAction(sales, "issue", SalesOrderAction.Issue, PermissionKeys.SalesOrdersCreate, "IssueSalesOrder");
        MapOrderAction(sales, "close", SalesOrderAction.Close, PermissionKeys.SalesOrdersCreate, "CloseSalesOrder");
        MapOrderAction(sales, "cancel", SalesOrderAction.Cancel, PermissionKeys.SalesOrdersCreate, "CancelSalesOrder");
    }

    private static void MapCustomerDocumentEndpoints(RouteGroupBuilder sales)
    {
        sales.MapGet("/documents", ListCustomerDocumentsAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsView)
            .WithName("ListCustomerDocuments")
            .Produces<IReadOnlyList<CustomerDocumentResponse>>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapPost("/documents", CreateCustomerDocumentAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsCreate)
            .WithName("CreateCustomerDocument")
            .Produces<CustomerDocumentResponse>(StatusCodes.Status201Created)
            .ProducesSalesProblems();

        sales.MapGet("/documents/{id:long}", GetCustomerDocumentAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsView)
            .WithName("GetCustomerDocument")
            .Produces<CustomerDocumentResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapPost("/documents/{id:long}/post", PostCustomerDocumentAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsPost)
            .WithName("PostCustomerDocument")
            .Produces<TaxDocumentPostResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems(includeLocked: true);

        sales.MapPost("/documents/{id:long}/reverse", ReverseCustomerDocumentAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsReverse)
            .WithName("ReverseCustomerDocument")
            .Produces<TaxDocumentReversalResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems(includeLocked: true);
    }

    private static void MapSettlementEndpoints(RouteGroupBuilder sales)
    {
        sales.MapPost("/settlements/allocate", AllocateSettlementAsync)
            .RequireAuthorization(PermissionKeys.SalesSettlementsManage)
            .WithName("AllocateCustomerSettlement")
            .Produces<CustomerAllocationResponse>(StatusCodes.Status201Created)
            .ProducesSalesProblems();

        sales.MapPost("/settlements/{allocationId:long}/release", ReleaseAllocationAsync)
            .RequireAuthorization(PermissionKeys.SalesSettlementsManage)
            .WithName("ReleaseCustomerSettlement")
            .Produces<CustomerAllocationResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

        sales.MapGet("/aging", GetAgingAsync)
            .RequireAuthorization(PermissionKeys.SalesAgingView)
            .WithName("GetReceivablesAging")
            .Produces<ReceivablesAgingResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static void MapQuotationAction(
        RouteGroupBuilder sales,
        string segment,
        SalesQuotationAction action,
        string permission,
        string name) =>
        sales.MapPost(
                $"/quotations/{{id:long}}/{segment}",
                (
                    long id,
                    SalesDocumentActionRequest request,
                    ClaimsPrincipal principal,
                    HttpContext httpContext,
                    SalesOperationsService service,
                    TimeProvider timeProvider,
                    CancellationToken cancellationToken) =>
                    TransitionQuotationAsync(
                        id,
                        action,
                        request,
                        principal,
                        httpContext,
                        service,
                        timeProvider,
                        cancellationToken))
            .RequireAuthorization(permission)
            .WithName(name)
            .Produces<SalesQuotationResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

    private static void MapOrderAction(
        RouteGroupBuilder sales,
        string segment,
        SalesOrderAction action,
        string permission,
        string name) =>
        sales.MapPost(
                $"/orders/{{id:long}}/{segment}",
                (
                    long id,
                    SalesDocumentActionRequest request,
                    ClaimsPrincipal principal,
                    HttpContext httpContext,
                    SalesOperationsService service,
                    TimeProvider timeProvider,
                    CancellationToken cancellationToken) =>
                    TransitionOrderAsync(
                        id,
                        action,
                        request,
                        principal,
                        httpContext,
                        service,
                        timeProvider,
                        cancellationToken))
            .RequireAuthorization(permission)
            .WithName(name)
            .Produces<SalesOrderResponse>(StatusCodes.Status200OK)
            .ProducesSalesProblems();

    private static RouteHandlerBuilder ProducesSalesProblems(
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
        long customerPartyId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var profile = await service.GetCustomerProfileAsync(actor.CompanyId, customerPartyId, cancellationToken);
        return profile is null
            ? ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                SalesIssueCodes.ResourceNotFound,
                "Resource not found",
                "The customer sales profile was not found.")
            : Results.Ok(ToResponse(profile));
    }

    private static async Task<IResult> SaveProfileAsync(
        long customerPartyId,
        SaveCustomerSalesProfileRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseName<CustomerOrigin>(request.Origin, out var origin) ||
            !TryParseName<CustomerCreditPolicy>(request.CreditPolicy, out var creditPolicy))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                SalesIssueCodes.ValidationFailed,
                "Validation failed",
                "Origin and CreditPolicy must be supported names.");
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

        var result = await service.SaveCustomerProfileAsync(
            actor,
            new SaveCustomerSalesProfileCommand(
                customerPartyId,
                origin,
                request.DefaultCurrencyCode ?? string.Empty,
                request.NetPaymentTermsDays,
                request.CreditLimit,
                creditPolicy,
                request.IsActive,
                expectedRowVersion),
            cancellationToken);
        return result.Status == SalesOperationStatus.Success && result.Value is { } profile
            ? Results.Ok(ToResponse(profile))
            : SalesFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateQuotationAsync(
        CreateSalesQuotationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.CreateQuotationAsync(
            actor,
            new CreateSalesQuotationCommand(
                request.QuotationNo ?? string.Empty,
                request.CustomerPartyId,
                request.QuotationDate,
                request.ValidUntilDate,
                request.Description,
                (request.Lines ?? [])
                    .Select(line => new SalesQuotationLineCommand(
                        line.LineNo,
                        line.Description ?? string.Empty,
                        line.RevenueAccountId,
                        line.TaxCodeId,
                        line.Quantity,
                        line.UnitPrice))
                    .ToArray()),
            cancellationToken);
        return result.Status == SalesOperationStatus.Success && result.Value is { } quotation
            ? Results.Created($"{BasePath}/quotations/{quotation.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(quotation))
            : SalesFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ListQuotationsAsync(
        long? customerPartyId,
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var items = await service.ListQuotationsAsync(actor.CompanyId, customerPartyId, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> ListOrdersAsync(
        long? customerPartyId,
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var items = await service.ListOrdersAsync(actor.CompanyId, customerPartyId, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> ListCustomerDocumentsAsync(
        long? customerPartyId,
        string? status,
        int? take,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        CustomerDocumentStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseName<CustomerDocumentStatus>(status, out var statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    SalesIssueCodes.ValidationFailed,
                    "Validation failed",
                    "Status must be a supported customer document status name.");
            }

            parsedStatus = statusValue;
        }

        var items = await service.ListAsync(actor.CompanyId, customerPartyId, parsedStatus, take ?? 100, cancellationToken);
        return Results.Ok(items.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetQuotationAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var quotation = await service.GetQuotationAsync(actor.CompanyId, id, cancellationToken);
        return quotation is null
            ? ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                SalesIssueCodes.ResourceNotFound,
                "Resource not found",
                "The sales quotation was not found.")
            : Results.Ok(ToResponse(quotation));
    }

    private static async Task<IResult> TransitionQuotationAsync(
        long id,
        SalesQuotationAction action,
        SalesDocumentActionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.TransitionQuotationAsync(actor, id, action, rowVersion, cancellationToken);
        return result.Status == SalesOperationStatus.Success && result.Value is { } quotation
            ? Results.Ok(ToResponse(quotation))
            : SalesFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateOrderAsync(
        CreateSalesOrderRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.CreateOrderAsync(
            actor,
            new CreateSalesOrderCommand(
                request.OrderNo ?? string.Empty,
                request.CustomerPartyId,
                request.SalesQuotationId,
                request.OrderDate,
                request.RequestedDeliveryDate,
                request.Description,
                (request.Lines ?? [])
                    .Select(line => new SalesOrderLineCommand(
                        line.LineNo,
                        line.Description ?? string.Empty,
                        line.RevenueAccountId,
                        line.TaxCodeId,
                        line.Quantity,
                        line.UnitPrice))
                    .ToArray()),
            cancellationToken);
        return result.Status == SalesOperationStatus.Success && result.Value is { } order
            ? Results.Created($"{BasePath}/orders/{order.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(order))
            : SalesFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetOrderAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var order = await service.GetOrderAsync(actor.CompanyId, id, cancellationToken);
        return order is null
            ? ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                SalesIssueCodes.ResourceNotFound,
                "Resource not found",
                "The sales order was not found.")
            : Results.Ok(ToResponse(order));
    }

    private static async Task<IResult> TransitionOrderAsync(
        long id,
        SalesOrderAction action,
        SalesDocumentActionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        SalesOperationsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.TransitionOrderAsync(actor, id, action, rowVersion, cancellationToken);
        return result.Status == SalesOperationStatus.Success && result.Value is { } order
            ? Results.Ok(ToResponse(order))
            : SalesFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CreateCustomerDocumentAsync(
        CreateCustomerDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseName<CustomerDocumentKind>(request.Kind, out var kind) ||
            !TryParseName<CustomerDocumentSettlement>(request.Settlement, out var settlement) ||
            !TryParseName<TaxPricingBasis>(request.PricingBasis, out var pricingBasis))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                CustomerDocumentIssueCodes.ValidationFailed,
                "Validation failed",
                "Kind, Settlement and PricingBasis must be supported names.");
        }

        var result = await service.CreateDraftAsync(
            actor,
            new CreateCustomerDocumentCommand(
                request.CustomerPartyId,
                kind,
                settlement,
                request.DocumentNumber ?? string.Empty,
                request.DocumentDate,
                request.OriginalCustomerDocumentId,
                request.SalesOrderId,
                request.SettlementAccountId,
                pricingBasis,
                (request.Lines ?? [])
                    .Select(line => new CustomerDocumentLineCommand(
                        line.LineNo,
                        line.SalesOrderLineId,
                        line.RevenueAccountId,
                        line.TaxCodeId,
                        line.Quantity,
                        line.UnitPrice,
                        line.Amount,
                        line.Description))
                    .ToArray()),
            cancellationToken);
        return result.Status == CustomerDocumentOperationStatus.Success && result.Value is { } document
            ? Results.Created($"{BasePath}/documents/{document.Id.ToString(CultureInfo.InvariantCulture)}", ToResponse(document))
            : CustomerDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetCustomerDocumentAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var document = await service.GetByIdAsync(actor.CompanyId, id, cancellationToken);
        return document is null
            ? ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                CustomerDocumentIssueCodes.ResourceNotFound,
                "Resource not found",
                "The customer document was not found.")
            : Results.Ok(ToResponse(document));
    }

    private static async Task<IResult> PostCustomerDocumentAsync(
        long id,
        PostCustomerDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.PostAsync(
            actor,
            id,
            new PostCustomerDocumentCommand(request.CommandId, request.PostingDate, rowVersion),
            cancellationToken);
        if (result.Status == CustomerDocumentOperationStatus.Success && result.Value is { } outcome)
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

        return CustomerDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReverseCustomerDocumentAsync(
        long id,
        ReverseCustomerDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ReverseAsync(
            actor,
            id,
            new ReverseCustomerDocumentCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);
        if (result.Status == CustomerDocumentOperationStatus.Success && result.Value is { } outcome)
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

        return CustomerDocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> AllocateSettlementAsync(
        AllocateCustomerSettlementRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerSettlementService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseName<CustomerSettlementSourceKind>(request.SourceKind, out var sourceKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                CustomerSettlementIssueCodes.ValidationFailed,
                "Validation failed",
                "SourceKind must be ReceiptVoucher, CreditNote, SalesReturn or CustomerAdvance.");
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
            new AllocateCustomerSettlementCommand(
                request.CommandId,
                request.TargetCustomerDocumentId,
                sourceKind,
                request.SourceId,
                request.Amount,
                request.AllocationDate,
                expectedRowVersion),
            cancellationToken);
        return result.Status == CustomerSettlementOperationStatus.Success && result.Value is { } allocation
            ? Results.Json(ToResponse(allocation), statusCode: StatusCodes.Status201Created)
            : SettlementFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReleaseAllocationAsync(
        long allocationId,
        ReleaseCustomerSettlementRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerSettlementService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ReleaseAsync(
            actor,
            allocationId,
            new ReleaseCustomerSettlementCommand(request.Reason ?? string.Empty, rowVersion),
            cancellationToken);
        return result.Status == CustomerSettlementOperationStatus.Success && result.Value is { } allocation
            ? Results.Ok(ToResponse(allocation))
            : SettlementFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetAgingAsync(
        DateOnly asOfDate,
        long? customerPartyId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CustomerSettlementService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (asOfDate == default || customerPartyId is <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                CustomerSettlementIssueCodes.ValidationFailed,
                "Validation failed",
                "A valid as-of date and, when supplied, a positive customer Party are required.");
        }

        var report = await service.GetAgingAsync(
            actor.CompanyId,
            new ReceivablesAgingQuery(asOfDate, customerPartyId),
            cancellationToken);
        return Results.Ok(ToResponse(report, customerPartyId));
    }

    private static IResult SalesFailure(
        HttpContext context,
        SalesOperationStatus status,
        IReadOnlyList<SalesIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : SalesIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            SalesOperationStatus.NotFound => ApiProblemResults.Create(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            SalesOperationStatus.ValidationFailed => ApiProblemResults.Create(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            SalesOperationStatus.Duplicate => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Duplicate document number", detail, errors),
            SalesOperationStatus.LifecycleConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            SalesOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown sales failure.")
        };
    }

    private static IResult CustomerDocumentFailure(
        HttpContext context,
        CustomerDocumentOperationStatus status,
        IReadOnlyList<CustomerDocumentIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : CustomerDocumentIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            CustomerDocumentOperationStatus.NotFound => ApiProblemResults.Create(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            CustomerDocumentOperationStatus.ValidationFailed => ApiProblemResults.Create(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            CustomerDocumentOperationStatus.PeriodLocked => ApiProblemResults.Create(
                context, StatusCodes.Status423Locked, code, "Period locked", detail, errors),
            CustomerDocumentOperationStatus.CommandConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            CustomerDocumentOperationStatus.LifecycleConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            CustomerDocumentOperationStatus.Duplicate => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Duplicate customer document", detail, errors),
            _ => throw new InvalidOperationException("Unknown customer document failure.")
        };
    }

    private static IResult SettlementFailure(
        HttpContext context,
        CustomerSettlementOperationStatus status,
        IReadOnlyList<CustomerSettlementIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : CustomerSettlementIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            CustomerSettlementOperationStatus.NotFound => ApiProblemResults.Create(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            CustomerSettlementOperationStatus.ValidationFailed => ApiProblemResults.Create(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            CustomerSettlementOperationStatus.LifecycleConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            CustomerSettlementOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            CustomerSettlementOperationStatus.CommandConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown customer settlement failure.")
        };
    }

    private static CustomerSalesProfileResponse ToResponse(CustomerSalesProfileSnapshot profile) =>
        new(
            profile.Id,
            profile.PartyId,
            profile.Origin.ToString(),
            profile.DefaultCurrencyCode,
            profile.NetPaymentTermsDays,
            profile.CreditLimit,
            profile.CreditPolicy.ToString(),
            profile.IsActive,
            Convert.ToBase64String(profile.RowVersion));

    private static SalesQuotationResponse ToResponse(SalesQuotationSnapshot quotation) =>
        new(
            quotation.Id,
            quotation.QuotationNo,
            quotation.CustomerPartyId,
            quotation.QuotationDate,
            quotation.ValidUntilDate,
            quotation.CurrencyCode,
            quotation.Status.ToString(),
            quotation.Description,
            quotation.CreatedByUserId,
            quotation.ConvertedSalesOrderId,
            quotation.GrossTotal,
            quotation.Lines
                .Select(line => new SalesQuotationLineResponse(
                    line.Id,
                    line.LineNo,
                    line.Description,
                    line.RevenueAccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount))
                .ToArray(),
            Convert.ToBase64String(quotation.RowVersion));

    private static SalesOrderResponse ToResponse(SalesOrderSnapshot order) =>
        new(
            order.Id,
            order.OrderNo,
            order.CustomerPartyId,
            order.SalesQuotationId,
            order.OrderDate,
            order.RequestedDeliveryDate,
            order.CurrencyCode,
            order.Status.ToString(),
            order.Description,
            order.NetPaymentTermsDays,
            order.CreditLimit,
            order.CreditPolicy.ToString(),
            order.CreatedByUserId,
            order.GrossTotal,
            order.Lines
                .Select(line => new SalesOrderLineResponse(
                    line.Id,
                    line.LineNo,
                    line.Description,
                    line.RevenueAccountId,
                    line.TaxCodeId,
                    line.Quantity,
                    line.UnitPrice,
                    line.Amount,
                    line.InvoicedQuantity))
                .ToArray(),
            Convert.ToBase64String(order.RowVersion));

    private static CustomerDocumentResponse ToResponse(CustomerDocumentSnapshot document) =>
        new(
            document.Id,
            document.CustomerPartyId,
            document.Kind.ToString(),
            document.Settlement.ToString(),
            document.DocumentNumber,
            document.NormalizedNumber,
            document.Fingerprint,
            document.DocumentDate,
            document.DueDate,
            document.OriginalCustomerDocumentId,
            document.SalesOrderId,
            document.SettlementAccountId,
            document.CurrencyCode,
            document.GrossAmount,
            document.Status.ToString(),
            document.JournalEntryId,
            document.ReversalJournalEntryId,
            Convert.ToBase64String(document.RowVersion));

    private static CustomerAllocationResponse ToResponse(CustomerAllocationSnapshot allocation) =>
        new(
            allocation.Id,
            allocation.CustomerPartyId,
            allocation.TargetCustomerDocumentId,
            allocation.SourceKind.ToString(),
            allocation.ReceiptVoucherId,
            allocation.SourceCustomerDocumentId,
            allocation.Amount,
            allocation.AllocationDate,
            allocation.Status.ToString(),
            allocation.ReleasedAtUtc,
            Convert.ToBase64String(allocation.RowVersion));

    private static ReceivablesAgingTotalsResponse ToResponse(ReceivablesAgingTotals totals) =>
        new(
            totals.NotDue,
            totals.Days1To30,
            totals.Days31To60,
            totals.Days61To90,
            totals.Over90,
            totals.Total);

    private static ReceivablesAgingResponse ToResponse(ReceivablesAgingReport report, long? customerPartyId) =>
        new(
            report.AsOfDate,
            customerPartyId,
            ToResponse(report.OpenDocuments),
            report.UnappliedReceipts,
            report.UnappliedCredits,
            report.NetOpenItems,
            report.LedgerBalance,
            report.Difference,
            report.IsReconciled,
            report.Rows
                .Select(row => new ReceivablesAgingRowResponse(
                    row.CustomerPartyId,
                    row.PartyCode,
                    row.PartyName,
                    ToResponse(row.OpenDocuments),
                    row.UnappliedReceipts,
                    row.UnappliedCredits,
                    row.NetOpenItems,
                    row.LedgerBalance,
                    row.Difference,
                    row.Documents
                        .Select(document => new ReceivablesOpenDocumentResponse(
                            document.CustomerDocumentId,
                            document.DocumentNumber,
                            document.Kind.ToString(),
                            document.DocumentDate,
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
        out SalesActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new SalesActor(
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
        ApiProblemResults.Create(
            context,
            StatusCodes.Status400BadRequest,
            SalesIssueCodes.ValidationFailed,
            "Validation failed",
            "RowVersion must be a valid Base64 SQL Server rowversion token.");
}
