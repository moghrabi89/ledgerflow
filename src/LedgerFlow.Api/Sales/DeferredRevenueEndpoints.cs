using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Api.Sales;

public static class DeferredRevenueEndpoints
{
    private const string BasePath = "/api/v1/sales/deferred-revenue";

    public static void MapDeferredRevenueEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("Sales");

        group.MapGet(string.Empty, ListContractsAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsView)
            .WithName("ListDeferredRevenueContracts")
            .Produces<IReadOnlyList<DeferredRevenueContractResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        group.MapGet("/{contractId:long}", GetContractAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsView)
            .WithName("GetDeferredRevenueContract")
            .Produces<DeferredRevenueContractResponse>(StatusCodes.Status200OK)
            .ProducesDeferredRevenueProblems();

        group.MapPost(string.Empty, CreateContractAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsPost)
            .WithName("CreateDeferredRevenueContract")
            .Produces<DeferredRevenueContractResponse>(StatusCodes.Status201Created)
            .ProducesDeferredRevenueProblems();

        group.MapPost("/{contractId:long}/lines/{lineId:long}/recognize", RecognizeLineAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsPost)
            .WithName("RecognizeDeferredRevenueLine")
            .Produces<DeferredRevenueContractResponse>(StatusCodes.Status200OK)
            .ProducesDeferredRevenueProblems(includeLocked: true);

        group.MapPost("/{contractId:long}/cancel", CancelContractAsync)
            .RequireAuthorization(PermissionKeys.SalesDocumentsPost)
            .WithName("CancelDeferredRevenueContract")
            .Produces<DeferredRevenueContractResponse>(StatusCodes.Status200OK)
            .ProducesDeferredRevenueProblems();
    }

    private static RouteHandlerBuilder ProducesDeferredRevenueProblems(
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

    private static async Task<IResult> ListContractsAsync(
        long? customerPartyId,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IDeferredRevenueService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (customerPartyId is <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                DeferredRevenueIssueCodes.ValidationFailed,
                "Validation failed",
                "CustomerPartyId must be positive when supplied.");
        }

        DeferredRevenueContractStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseName<DeferredRevenueContractStatus>(status, out var contractStatus))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    DeferredRevenueIssueCodes.ValidationFailed,
                    "Validation failed",
                    "Status must be Active, Completed, or Cancelled.");
            }

            parsedStatus = contractStatus;
        }

        var contracts = await service.ListContractsAsync(
            actor.CompanyId,
            customerPartyId,
            parsedStatus,
            cancellationToken);
        return Results.Ok(contracts.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetContractAsync(
        long contractId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IDeferredRevenueService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var contract = await service.GetContractAsync(actor.CompanyId, contractId, cancellationToken);
        return contract is null
            ? ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                DeferredRevenueIssueCodes.ResourceNotFound,
                "Resource not found",
                "The deferred revenue contract was not found.")
            : Results.Ok(ToResponse(contract));
    }

    private static async Task<IResult> CreateContractAsync(
        CreateDeferredRevenueContractRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IDeferredRevenueService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseName<DeferredRevenueRecognitionMethod>(request.RecognitionMethod, out var method))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                DeferredRevenueIssueCodes.ValidationFailed,
                "Validation failed",
                "RecognitionMethod must be StraightLineMonthly, ExactDaysProRata, or MilestoneManual.");
        }

        var milestones = request.Milestones?
            .Select(static item => new DeferredRevenueMilestoneCommand(item.RecognitionDate, item.Amount))
            .ToArray();

        var result = await service.CreateContractAsync(
            actor,
            new CreateDeferredRevenueContractCommand(
                request.CommandId,
                request.ContractNo ?? string.Empty,
                request.CustomerPartyId,
                request.CustomerDocumentId,
                request.DeferredRevenueAccountId,
                request.RevenueAccountId,
                method,
                request.StartDate,
                request.EndDate,
                request.TotalAmount,
                milestones,
                request.Notes),
            cancellationToken);

        return result.Status == DeferredRevenueOperationStatus.Success && result.Value is { } contract
            ? Results.Created(
                $"{BasePath}/{contract.Id.ToString(CultureInfo.InvariantCulture)}",
                ToResponse(contract))
            : Failure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> RecognizeLineAsync(
        long contractId,
        long lineId,
        RecognizeDeferredRevenueLineRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IDeferredRevenueService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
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

        var result = await service.RecognizeLineAsync(
            actor,
            new RecognizeDeferredRevenueLineCommand(
                request.CommandId,
                contractId,
                lineId,
                request.PostingDate,
                expectedRowVersion),
            cancellationToken);

        return result.Status == DeferredRevenueOperationStatus.Success && result.Value is { } contract
            ? Results.Ok(ToResponse(contract))
            : Failure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> CancelContractAsync(
        long contractId,
        CancelDeferredRevenueContractRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IDeferredRevenueService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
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

        var result = await service.CancelContractAsync(
            actor,
            new CancelDeferredRevenueContractCommand(
                contractId,
                request.Reason,
                expectedRowVersion),
            cancellationToken);

        return result.Status == DeferredRevenueOperationStatus.Success && result.Value is { } contract
            ? Results.Ok(ToResponse(contract))
            : Failure(httpContext, result.Status, result.Issues);
    }

    private static IResult Failure(
        HttpContext context,
        DeferredRevenueOperationStatus status,
        IReadOnlyList<DeferredRevenueIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : DeferredRevenueIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(static issue => issue.Message));
        var errors = issues.Select(static issue => issue.Message).ToArray();
        return status switch
        {
            DeferredRevenueOperationStatus.NotFound => ApiProblemResults.Create(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            DeferredRevenueOperationStatus.ValidationFailed => ApiProblemResults.Create(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            DeferredRevenueOperationStatus.Duplicate => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Duplicate contract", detail, errors),
            DeferredRevenueOperationStatus.LifecycleConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            DeferredRevenueOperationStatus.CommandConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            DeferredRevenueOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            DeferredRevenueOperationStatus.PeriodLocked => ApiProblemResults.Create(
                context, StatusCodes.Status423Locked, code, "Period locked", detail, errors),
            _ => throw new InvalidOperationException("Unknown deferred revenue failure.")
        };
    }

    private static DeferredRevenueContractResponse ToResponse(DeferredRevenueContractDetail contract) =>
        new(
            contract.Id,
            contract.ContractNo,
            contract.CustomerPartyId,
            contract.CustomerDocumentId,
            contract.DeferredRevenueAccountId,
            contract.RevenueAccountId,
            contract.RecognitionMethod.ToString(),
            contract.StartDate,
            contract.EndDate,
            contract.TotalAmount,
            contract.RecognizedAmount,
            contract.UnrecognizedAmount,
            contract.Status.ToString(),
            contract.CommandId,
            contract.Notes,
            contract.CreatedByUserId,
            contract.CreatedAtUtc,
            contract.CancelledByUserId,
            contract.CancelledAtUtc,
            contract.Lines
                .Select(static line => new DeferredRevenueScheduleLineResponse(
                    line.Id,
                    line.DeferredRevenueContractId,
                    line.SequenceNo,
                    line.PeriodStartDate,
                    line.PeriodEndDate,
                    line.RecognitionDate,
                    line.Amount,
                    line.Status.ToString(),
                    line.JournalEntryId,
                    line.ReversalJournalEntryId,
                    line.RecognizedByUserId,
                    line.RecognizedAtUtc,
                    Convert.ToBase64String(line.RowVersion)))
                .ToArray(),
            Convert.ToBase64String(contract.RowVersion));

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
            DeferredRevenueIssueCodes.ValidationFailed,
            "Validation failed",
            "RowVersion must be a valid Base64 SQL Server rowversion token.");
}
