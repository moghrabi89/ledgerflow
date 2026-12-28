using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Reporting;

namespace LedgerFlow.Api.FinancialStatements;

public static class FinancialStatementEndpoints
{
    private const string BasePath = "/api/v1/financial-statements";

    public static void MapFinancialStatementEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Financial Statements")
            .RequireAuthorization();

        group.MapGet("/package", GetPackageAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetFinancialStatementPackage")
            .Produces<FinancialStatementPackageResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/sofp", GetStatementOfFinancialPositionAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetStatementOfFinancialPosition")
            .Produces<StatementOfFinancialPositionResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/sopl", GetStatementOfProfitOrLossAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetStatementOfProfitOrLoss")
            .Produces<StatementOfProfitOrLossResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/soce", GetStatementOfChangesInEquityAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetStatementOfChangesInEquity")
            .Produces<StatementOfChangesInEquityResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/cash-flow", GetStatementOfCashFlowsAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetStatementOfCashFlows")
            .Produces<StatementOfCashFlowsResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/drilldown", GetDrilldownAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetFinancialStatementDrilldown")
            .Produces<FinancialStatementDrilldownResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/package/print-model", GetPackagePrintModelAsync)
            .WithName("GetFinancialStatementPackagePrintModel")
            .Produces<FinancialStatementPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/packages", ListPublishedPackagesAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("ListPublishedFinancialStatementPackages")
            .Produces<IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapGet("/packages/{packageId:long}", GetPublishedPackageAsync)
            .RequireAuthorization(PermissionKeys.ReportsView)
            .WithName("GetPublishedFinancialStatementPackage")
            .Produces<PublishedFinancialStatementPackageDetailResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();

        group.MapPost("/packages/publish", PublishPackageAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FinancialStatementsPublish)
            .WithName("PublishFinancialStatementPackage")
            .Produces<PublishedFinancialStatementPackageDetailResponse>(StatusCodes.Status200OK)
            .ProducesFinancialStatementProblems();
    }

    private static RouteHandlerBuilder ProducesFinancialStatementProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> GetPackageAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        bool? includeNotes,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: includeNotes ?? true);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var package = await service.GeneratePackageAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(package));
            });
    }

    private static async Task<IResult> GetStatementOfFinancialPositionAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: false);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var package = await service.GeneratePackageAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(package.Sofp));
            });
    }

    private static async Task<IResult> GetStatementOfProfitOrLossAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: false);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var package = await service.GeneratePackageAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(package.Sopl));
            });
    }

    private static async Task<IResult> GetStatementOfChangesInEquityAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: false);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var package = await service.GeneratePackageAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(package.Soce));
            });
    }

    private static async Task<IResult> GetStatementOfCashFlowsAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: false);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var package = await service.GeneratePackageAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(package.CashFlows));
            });
    }

    private static async Task<IResult> GetDrilldownAsync(
        long? reportMappingVersionId,
        string? lineCode,
        DateOnly? fromDate,
        DateOnly? toDate,
        string? dimensionKind,
        long? dimensionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!reportMappingVersionId.HasValue || reportMappingVersionId.Value < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementService.InvalidCommandErrorCode,
                "Invalid report mapping version identifier",
                "The reportMappingVersionId query parameter is required and must be a positive identifier.");
        }

        if (string.IsNullOrWhiteSpace(lineCode))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementRules.InvalidInputErrorCode,
                "Invalid line code",
                "The lineCode query parameter is required.");
        }

        if (!fromDate.HasValue || !toDate.HasValue)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementRules.InvalidInputErrorCode,
                "Invalid date range",
                "The fromDate and toDate query parameters are required.");
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var drilldown = await service.GetLineDrilldownAsync(
                    actor,
                    new FinancialStatementDrilldownQuery(
                        reportMappingVersionId.Value,
                        lineCode.Trim(),
                        fromDate.Value,
                        toDate.Value,
                        parsedDimensionKind,
                        dimensionId),
                    cancellationToken);
                return Results.Ok(ToResponse(drilldown));
            });
    }

    private static async Task<IResult> GetPackagePrintModelAsync(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        bool? includeNotes,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FinancialStatementPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseDimensionKind(dimensionKind, out var parsedDimensionKind))
        {
            return InvalidDimensionKindProblem(httpContext, dimensionKind);
        }

        var outputPurpose = ReportOutputPurpose.Print;
        if (!string.IsNullOrWhiteSpace(purpose) &&
            !TryParseEnum(purpose, out outputPurpose))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementRules.InvalidInputErrorCode,
                "Invalid output purpose",
                $"Output purpose '{purpose}' is invalid. Allowed values are Print or Export.");
        }

        var query = new GenerateFinancialStatementQuery(
            FiscalYearId: fiscalYearId,
            FromDate: fromDate,
            ToDate: toDate,
            ComparativeFiscalYearId: comparativeFiscalYearId,
            ComparativeFromDate: comparativeFromDate,
            ComparativeToDate: comparativeToDate,
            ReportMappingVersionId: reportMappingVersionId,
            DimensionKind: parsedDimensionKind,
            DimensionId: dimensionId,
            IncludeNotes: includeNotes ?? true);

        var result = await printModelService.PackageAsync(
            actor,
            query,
            cancellationToken,
            outputPurpose);

        if (result.Status == ReportOperationStatus.Success && result.Value is not null)
        {
            var packageResponse = ToResponse(result.Value.Report);
            return Results.Ok(new FinancialStatementPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                packageResponse.LegalClaimDisclaimer,
                packageResponse));
        }

        return WritePrintModelFailure(httpContext, result);
    }

    private static async Task<IResult> ListPublishedPackagesAsync(
        string? packageCode,
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (fiscalYearId.HasValue && fiscalYearId.Value < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementService.InvalidCommandErrorCode,
                "Invalid fiscal year identifier",
                "The fiscalYearId query parameter must be a positive identifier when provided.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var packages = await service.ListPublishedPackagesAsync(
                    actor,
                    string.IsNullOrWhiteSpace(packageCode) ? null : packageCode.Trim(),
                    fiscalYearId,
                    cancellationToken);
                return Results.Ok(packages.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> GetPublishedPackageAsync(
        long packageId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (packageId < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                FinancialStatementService.InvalidCommandErrorCode,
                "Invalid package identifier",
                "The packageId route parameter must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var detail = await service.GetPublishedPackageAsync(actor, packageId, cancellationToken);
                if (detail is null)
                {
                    return ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        FinancialStatementService.ResourceNotFoundErrorCode,
                        "Published financial statement package not found",
                        $"Published financial statement package {packageId} was not found.");
                }

                return Results.Ok(ToResponse(detail));
            });
    }

    private static async Task<IResult> PublishPackageAsync(
        PublishFinancialStatementPackageRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IFinancialStatementService service,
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
                var detail = await service.PublishPackageAsync(
                    actor,
                    new PublishFinancialStatementPackageCommand(
                        CommandId: request.CommandId,
                        PackageCode: request.PackageCode ?? string.Empty,
                        FiscalYearId: request.FiscalYearId,
                        FromDate: request.FromDate,
                        ToDate: request.ToDate,
                        ComparativeFiscalYearId: request.ComparativeFiscalYearId,
                        ComparativeFromDate: request.ComparativeFromDate,
                        ComparativeToDate: request.ComparativeToDate,
                        ReportMappingVersionId: request.ReportMappingVersionId,
                        DimensionKind: FinancialStatementDimensionKind.None,
                        DimensionId: null,
                        WorkflowApprovalRequestId: request.WorkflowApprovalRequestId),
                    cancellationToken);
                return Results.Ok(ToResponse(detail));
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
        catch (FinancialStatementDomainException ex)
        {
            return MapDomainException(httpContext, ex.ErrorCode, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                FinancialStatementService.ResourceNotFoundErrorCode,
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                FinancialStatementService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static IResult WritePrintModelFailure<T>(
        HttpContext httpContext,
        ReportResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            ReportOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                FinancialStatementService.PermissionDeniedErrorCode,
                "Forbidden",
                "The authenticated user is not permitted to output this financial statement package."),
            ReportOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? FinancialStatementService.ResourceNotFoundErrorCode,
                "Resource not found",
                issue?.Message ?? "The requested financial statement resource was not found."),
            ReportOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                issue?.Code ?? FinancialStatementRules.InvalidInputErrorCode,
                "Invalid financial statement request",
                issue?.Message ?? "The financial statement print-model request is invalid."),
            ReportOperationStatus.IntegrityFault when issue is not null &&
                issue.Code.StartsWith("FS_", StringComparison.Ordinal) =>
                MapDomainException(httpContext, issue.Code, issue.Message),
            ReportOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? ReportIssueCodes.ProjectionIntegrityFault,
                "Reporting integrity fault",
                issue?.Message ?? "The financial statement print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown report operation result.")
        };
    }

    private static IResult MapDomainException(
        HttpContext httpContext,
        string errorCode,
        string message)
    {
        if (string.Equals(errorCode, FinancialStatementService.PermissionDeniedErrorCode, StringComparison.Ordinal))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                errorCode,
                "Forbidden",
                message);
        }

        if (string.Equals(errorCode, FinancialStatementService.ResourceNotFoundErrorCode, StringComparison.Ordinal))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                errorCode,
                "Resource not found",
                message);
        }

        if (IsBadRequestErrorCode(errorCode))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                errorCode,
                "Invalid financial statement request",
                message);
        }

        var isConflict = IsConflictErrorCode(errorCode);
        return ApiProblemResults.Create(
            httpContext,
            isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
            errorCode,
            isConflict ? "Financial statement state conflict" : "Financial statement validation failed",
            message);
    }

    private static bool IsBadRequestErrorCode(string errorCode) =>
        string.Equals(errorCode, FinancialStatementService.InvalidCommandErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, FinancialStatementRules.InvalidInputErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        string.Equals(errorCode, FinancialStatementService.WorkflowApprovalRequiredErrorCode, StringComparison.Ordinal) ||
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase);

    private static IResult InvalidDimensionKindProblem(HttpContext httpContext, string? dimensionKind) =>
        ApiProblemResults.Create(
            httpContext,
            StatusCodes.Status400BadRequest,
            FinancialStatementRules.InvalidInputErrorCode,
            "Invalid dimension kind",
            $"Financial statement dimension kind '{dimensionKind}' is invalid.");

    private static bool TryParseDimensionKind(
        string? value,
        out FinancialStatementDimensionKind parsed)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            parsed = FinancialStatementDimensionKind.None;
            return true;
        }

        return TryParseEnum(value, out parsed);
    }

    private static bool TryParseEnum<TEnum>(string? value, out TEnum parsed)
        where TEnum : struct, Enum
    {
        parsed = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        if (int.TryParse(trimmed, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
        {
            return false;
        }

        return Enum.TryParse(trimmed, ignoreCase: true, out parsed) && Enum.IsDefined(parsed);
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out FinancialStatementActor actor)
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

        actor = new FinancialStatementActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static bool TryPrintActor(
        ClaimsPrincipal principal,
        out ReportPrintActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new ReportPrintActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal));
        return true;
    }

    private static ReportPrintContextResponse ToResponse(ReportPrintContext context) =>
        new(
            context.CompanyId,
            context.CompanyCode,
            context.CompanyNameEn,
            context.CompanyNameAr,
            context.BaseCurrencyCode,
            context.CurrencyScale,
            context.ReportType,
            context.GeneratedAtUtc,
            context.GeneratedByUserId,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);

    private static FinancialStatementLineResponse ToResponse(FinancialStatementLineResult line) =>
        new(
            line.StatementKind.ToString(),
            line.SectionCode,
            line.LineCode,
            line.DisplayOrder,
            line.NameEn,
            line.NameAr,
            line.LinkedPolicyCode,
            line.CurrentAmount,
            line.ComparativeAmount,
            line.VarianceAmount,
            line.VariancePercent,
            line.IsComputedTotal,
            line.MappedAccountIds);

    private static StatementOfFinancialPositionResponse ToResponse(StatementOfFinancialPositionResult sofp) =>
        new(
            sofp.Lines.Select(ToResponse).ToArray(),
            sofp.TotalAssets,
            sofp.TotalLiabilities,
            sofp.MappedEquity,
            sofp.PriorUnclosedEarnings,
            sofp.CurrentPeriodUnclosedEarnings,
            sofp.TotalEquity,
            sofp.AccountingEquationDifference,
            sofp.ComparativeTotalAssets,
            sofp.ComparativeTotalLiabilities,
            sofp.ComparativeTotalEquity,
            sofp.IsBalanced);

    private static StatementOfProfitOrLossResponse ToResponse(StatementOfProfitOrLossResult sopl) =>
        new(
            sopl.Lines.Select(ToResponse).ToArray(),
            sopl.TotalRevenue,
            sopl.TotalExpenses,
            sopl.NetIncome,
            sopl.OtherComprehensiveIncome,
            sopl.TotalComprehensiveIncome,
            sopl.ComparativeTotalRevenue,
            sopl.ComparativeTotalExpenses,
            sopl.ComparativeNetIncome);

    private static StatementOfChangesInEquityResponse ToResponse(StatementOfChangesInEquityResult soce) =>
        new(
            soce.OpeningEquity,
            soce.NetIncome,
            soce.OtherComprehensiveIncome,
            soce.OtherEquityMovements,
            soce.ClosingEquity,
            soce.ReconciliationDifferenceToSofp,
            soce.ComparativeOpeningEquity,
            soce.ComparativeNetIncome,
            soce.ComparativeOtherEquityMovements,
            soce.ComparativeClosingEquity,
            soce.IsReconciled);

    private static CashFlowLineResponse ToResponse(CashFlowLineResult line) =>
        new(
            line.Section.ToString(),
            line.LineCode,
            line.NameEn,
            line.NameAr,
            line.CurrentAmount,
            line.ComparativeAmount,
            line.VarianceAmount,
            line.VariancePercent);

    private static StatementOfCashFlowsResponse ToResponse(StatementOfCashFlowsResult cashFlows) =>
        new(
            cashFlows.Lines.Select(ToResponse).ToArray(),
            cashFlows.OperatingCashFlow,
            cashFlows.InvestingCashFlow,
            cashFlows.FinancingCashFlow,
            cashFlows.NetChangeInCash,
            cashFlows.OpeningCash,
            cashFlows.ClosingCash,
            cashFlows.ReconciliationDifference,
            cashFlows.SofpCashAndBankTotal,
            cashFlows.CashToSofpDifference,
            cashFlows.ComparativeOperatingCashFlow,
            cashFlows.ComparativeInvestingCashFlow,
            cashFlows.ComparativeFinancingCashFlow,
            cashFlows.ComparativeOpeningCash,
            cashFlows.ComparativeClosingCash,
            cashFlows.IsReconciled);

    private static FinancialStatementActivationGateResponse ToResponse(ProductionActivationEvaluation gate) =>
        new(
            gate.Status.ToString(),
            gate.HasPrIfrsSignOff,
            gate.StaleOrMissingAuthorities,
            gate.BlockingReasons);

    private static FinancialStatementNotesResponse ToResponse(FinancialStatementNotesDto notes) =>
        new(
            notes.AsOfDate,
            notes.ActivePolicies
                .Select(policy => new FinancialStatementPolicyNoteResponse(
                    policy.PolicyVersionId,
                    policy.PolicyCode,
                    policy.Title,
                    policy.Scope.ToString(),
                    policy.EntityProfile.ToString(),
                    policy.StandardReference,
                    policy.StandardVersion,
                    policy.VersionNumber,
                    policy.EffectiveFrom,
                    policy.EffectiveTo,
                    policy.ApprovedTreatment,
                    policy.ReportMappingImpact))
                .ToArray(),
            ToResponse(notes.ProductionActivationGate),
            new FinancialStatementPpeDisclosureResponse(
                notes.PropertyPlantAndEquipment.ActiveAssetCount,
                notes.PropertyPlantAndEquipment.GrossCostBase,
                notes.PropertyPlantAndEquipment.AccumulatedDepreciationBase,
                notes.PropertyPlantAndEquipment.NetBookValueBase),
            new FinancialStatementInventoryDisclosureResponse(
                notes.Inventory.StockedItemCount,
                notes.Inventory.TotalCarryingValueBase,
                notes.Inventory.ActiveValuationMethod?.ToString(),
                notes.Inventory.PolicyEffectiveFromDate,
                notes.Inventory.AllowNegativeStock),
            notes.CashAndBankAccounts
                .Select(account => new FinancialStatementCashBankAccountDisclosureResponse(
                    account.AccountId,
                    account.AccountCode,
                    account.AccountNameEn,
                    account.AccountNameAr,
                    account.IsCashAccount,
                    account.IsBankAccount,
                    account.ClosingBalance))
                .ToArray(),
            new FinancialStatementPeriodCloseStatusResponse(
                notes.PeriodCloseStatus.FiscalYearId,
                notes.PeriodCloseStatus.FiscalYearCode,
                notes.PeriodCloseStatus.IsYearClosed,
                notes.PeriodCloseStatus.LatestYearEndCloseStatus?.ToString(),
                notes.PeriodCloseStatus.ClosedAtUtc,
                notes.PeriodCloseStatus.OpenPeriodCount,
                notes.PeriodCloseStatus.SoftClosedPeriodCount,
                notes.PeriodCloseStatus.HardClosedPeriodCount));

    private static FinancialStatementPackageResponse ToResponse(FinancialStatementPackageDto dto) =>
        new(
            dto.CompanyId,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.FromDate,
            dto.ToDate,
            dto.IsYearClosed,
            dto.ComparativeFiscalYearId,
            dto.ComparativeFiscalYearCode,
            dto.ComparativeFromDate,
            dto.ComparativeToDate,
            dto.ComparativeIsYearClosed,
            dto.ReportMappingVersionId,
            dto.MappingCode,
            dto.MappingVersionNumber,
            dto.MappingCompletenessSha256,
            dto.ComparativeReportMappingVersionId,
            dto.ComparativeMappingCode,
            dto.ComparativeMappingVersionNumber,
            dto.ComparativeMappingDrifted,
            dto.EntityProfile.ToString(),
            dto.DimensionKind.ToString(),
            dto.DimensionId,
            dto.DimensionLabel,
            dto.IsDimensionalSubset,
            dto.BaseCurrencyCode,
            dto.BaseCurrencyScale,
            ToResponse(dto.Sofp),
            ToResponse(dto.Sopl),
            ToResponse(dto.Soce),
            ToResponse(dto.CashFlows),
            dto.HasComparative,
            dto.Warnings,
            dto.ContentSha256,
            dto.LegalClaimDisclaimer,
            dto.Notes is null ? null : ToResponse(dto.Notes));

    private static FinancialStatementDrilldownResponse ToResponse(FinancialStatementDrilldownDto dto) =>
        new(
            dto.ReportMappingVersionId,
            dto.MappingCode,
            dto.StatementKind.ToString(),
            dto.SectionCode,
            dto.LineCode,
            dto.NameEn,
            dto.NameAr,
            dto.FromDate,
            dto.ToDate,
            dto.DimensionKind.ToString(),
            dto.DimensionId,
            dto.DimensionLabel,
            dto.TotalDebit,
            dto.TotalCredit,
            dto.SignedLineAmount,
            dto.Entries
                .Select(entry => new FinancialStatementDrilldownEntryResponse(
                    entry.JournalEntryId,
                    entry.JournalEntryNumber,
                    entry.PostingDate,
                    entry.JournalType.ToString(),
                    entry.JournalStatus.ToString(),
                    entry.JournalEntryLineId,
                    entry.LineNo,
                    entry.AccountId,
                    entry.AccountCode,
                    entry.AccountNameEn,
                    entry.AccountNameAr,
                    entry.Debit,
                    entry.Credit,
                    entry.Description,
                    entry.ReferenceNo))
                .ToArray());

    private static PublishedFinancialStatementPackageSummaryResponse ToResponse(
        PublishedFinancialStatementPackageSummaryDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.PackageCode,
            dto.VersionNumber,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.ComparativeFiscalYearId,
            dto.ComparativeFiscalYearCode,
            dto.FromDate,
            dto.ToDate,
            dto.ComparativeFromDate,
            dto.ComparativeToDate,
            dto.ReportMappingVersionId,
            dto.MappingCompletenessSha256,
            dto.EntityProfile.ToString(),
            dto.DimensionKind.ToString(),
            dto.DimensionId,
            dto.Status.ToString(),
            dto.IsYearClosed,
            dto.TotalAssets,
            dto.TotalLiabilities,
            dto.TotalEquity,
            dto.NetIncome,
            dto.ClosingCash,
            dto.ContentSha256,
            dto.LegalClaimDisclaimer,
            dto.WorkflowApprovalRequestId,
            dto.CommandId,
            dto.PublishedByUserId,
            dto.PublishedAtUtc,
            dto.SupersededAtUtc,
            dto.RowVersion);

    private static PublishedFinancialStatementPackageLineResponse ToResponse(
        PublishedFinancialStatementPackageLineDto dto) =>
        new(
            dto.Id,
            dto.StatementKind.ToString(),
            dto.SectionCode,
            dto.LineCode,
            dto.DisplayOrder,
            dto.NameEn,
            dto.NameAr,
            dto.LinkedPolicyCode,
            dto.CurrentAmount,
            dto.ComparativeAmount,
            dto.VarianceAmount,
            dto.VariancePercent,
            dto.IsComputedTotal);

    private static PublishedFinancialStatementPackageDetailResponse ToResponse(
        PublishedFinancialStatementPackageDetailDto dto) =>
        new(
            ToResponse(dto.Summary),
            dto.Lines.Select(ToResponse).ToArray(),
            dto.Package is null ? null : ToResponse(dto.Package),
            dto.PayloadJson);
}
