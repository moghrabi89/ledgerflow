using System.Globalization;
using System.Security.Claims;
using System.Text;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Api.Analytics;

public static class AnalyticsEndpoints
{
    private const string BasePath = "/api/v1/analytics";
    private const string ForbiddenCode = "ANALYTICS_FORBIDDEN";

    public static void MapAnalyticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Analytics")
            .RequireAuthorization();

        group.MapGet("/scorecard", GetScorecardAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsScorecard")
            .Produces<AnalyticsKpiScorecardResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/scorecard/export.csv", ExportScorecardCsvAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsExport)
            .WithName("ExportAnalyticsScorecardCsv")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesAnalyticsProblems();

        group.MapGet("/scorecard/print-model", GetScorecardPrintModelAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsScorecardPrintModel")
            .Produces<AnalyticsExecutiveScorecardPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/trends", GetTrendsAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsTrends")
            .Produces<AnalyticsMultiPeriodTrendResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/trends/export.csv", ExportTrendsCsvAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsExport)
            .WithName("ExportAnalyticsTrendsCsv")
            .Produces(StatusCodes.Status200OK, contentType: "text/csv")
            .ProducesAnalyticsProblems();

        group.MapGet("/dimensions", GetDimensionalBreakdownAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsDimensionalBreakdown")
            .Produces<AnalyticsDimensionalBreakdownResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/kpi-targets", ListKpiTargetsAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("ListAnalyticsKpiTargets")
            .Produces<IReadOnlyList<AnalyticsKpiTargetResponse>>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapPost("/kpi-targets", UpsertKpiTargetAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsManage)
            .WithName("UpsertAnalyticsKpiTarget")
            .Produces<AnalyticsKpiTargetResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapPost("/kpi-targets/{targetId:long}/archive", ArchiveKpiTargetAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsManage)
            .WithName("ArchiveAnalyticsKpiTarget")
            .Produces<AnalyticsKpiTargetResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/saved-reports", ListSavedReportsAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("ListAnalyticsSavedReports")
            .Produces<IReadOnlyList<AnalyticsSavedReportResponse>>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapPost("/saved-reports", SaveReportAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsManage)
            .WithName("SaveAnalyticsReport")
            .Produces<AnalyticsSavedReportResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapPost("/saved-reports/{reportId:long}/lock", LockSavedReportAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsManage)
            .WithName("LockAnalyticsSavedReport")
            .Produces<AnalyticsSavedReportResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/management-packs", ListManagementPacksAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("ListAnalyticsManagementPacks")
            .Produces<IReadOnlyList<AnalyticsManagementPackSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/management-packs/{packId:long}", GetManagementPackAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsManagementPack")
            .Produces<AnalyticsManagementPackDetailResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapPost("/management-packs", GenerateManagementPackAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsManage)
            .WithName("GenerateAnalyticsManagementPack")
            .Produces<AnalyticsManagementPackDetailResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/management-packs/{packId:long}/verify", VerifyManagementPackAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("VerifyAnalyticsManagementPack")
            .Produces<AnalyticsManagementPackVerificationResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems();

        group.MapGet("/management-packs/{packId:long}/print-model", GetManagementPackPrintModelAsync)
            .RequireAuthorization(PermissionKeys.AnalyticsView)
            .WithName("GetAnalyticsManagementPackPrintModel")
            .Produces<AnalyticsManagementPackPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesAnalyticsProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static RouteHandlerBuilder ProducesAnalyticsProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

    private static async Task<IResult> GetScorecardAsync(
        long? fiscalYearId,
        long? accountingPeriodId,
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new AnalyticsScorecardQuery(fiscalYearId, accountingPeriodId, asOfDate);
        var result = await service.GetKpiScorecardAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ExportScorecardCsvAsync(
        long? fiscalYearId,
        long? accountingPeriodId,
        DateOnly? asOfDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new AnalyticsScorecardQuery(fiscalYearId, accountingPeriodId, asOfDate);
        var result = await service.ExportScorecardCsvAsync(actor, query, cancellationToken);
        return ToCsvHttpResult(httpContext, result);
    }

    private static async Task<IResult> GetScorecardPrintModelAsync(
        long? fiscalYearId,
        long? accountingPeriodId,
        DateOnly? asOfDate,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        AnalyticsPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        if (fiscalYearId is <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.InvalidFiscalYear,
                "Invalid fiscal year",
                "FiscalYearId must be positive.");
        }

        if (accountingPeriodId is <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.InvalidPeriod,
                "Invalid accounting period",
                "AccountingPeriodId must be positive.");
        }

        var query = new AnalyticsScorecardQuery(fiscalYearId, accountingPeriodId, asOfDate);
        var result = await printModelService.ExecutiveScorecardAsync(
            actor,
            query,
            cancellationToken,
            outputPurpose);

        if (result.Status == AnalyticsPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new AnalyticsExecutiveScorecardPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Scorecard)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static async Task<IResult> GetTrendsAsync(
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new AnalyticsTrendQuery(fiscalYearId);
        var result = await service.GetMultiPeriodTrendAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ExportTrendsCsvAsync(
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new AnalyticsTrendQuery(fiscalYearId);
        var result = await service.ExportTrendCsvAsync(actor, query, cancellationToken);
        return ToCsvHttpResult(httpContext, result);
    }

    private static async Task<IResult> GetDimensionalBreakdownAsync(
        string? dimensionType,
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(dimensionType, out OrganizationalDimensionType parsedDimensionType))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.InvalidDimension,
                "Invalid dimension type",
                $"DimensionType '{dimensionType}' is required and must be one of CostCenter, Department, Branch, Project, or ProfitCenter.");
        }

        var query = new AnalyticsDimensionalBreakdownQuery(
            parsedDimensionType,
            fiscalYearId,
            fromDate,
            toDate);
        var result = await service.GetDimensionalBreakdownAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListKpiTargetsAsync(
        long? fiscalYearId,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        AnalyticsKpiTargetStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out AnalyticsKpiTargetStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    AnalyticsIssueCodes.ValidationFailed,
                    "Invalid KPI target status",
                    $"KPI target status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var query = new AnalyticsKpiTargetQuery(fiscalYearId, parsedStatus);
        var result = await service.ListKpiTargetsAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, targets => targets.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> UpsertKpiTargetAsync(
        UpsertAnalyticsKpiTargetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Direction, out AnalyticsKpiDirection direction))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.ValidationFailed,
                "Invalid KPI direction",
                $"KPI direction '{request.Direction}' is invalid. Allowed values are HigherIsBetter or LowerIsBetter.");
        }

        byte[]? expectedRowVersion = null;
        if (!string.IsNullOrWhiteSpace(request.ExpectedRowVersionBase64) &&
            !TryDecodeRowVersion(request.ExpectedRowVersionBase64, httpContext, out expectedRowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new UpsertAnalyticsKpiTargetCommand(
            CommandId: request.CommandId,
            FiscalYearId: request.FiscalYearId,
            KpiCode: request.KpiCode ?? string.Empty,
            Direction: direction,
            TargetValue: request.TargetValue,
            WarningThreshold: request.WarningThreshold,
            CriticalThreshold: request.CriticalThreshold,
            Notes: request.Notes,
            ExpectedRowVersion: expectedRowVersion);

        var result = await service.UpsertKpiTargetAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ArchiveKpiTargetAsync(
        long targetId,
        ArchiveAnalyticsKpiTargetRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new ArchiveAnalyticsKpiTargetCommand(rowVersion, request.Notes);
        var result = await service.ArchiveKpiTargetAsync(actor, targetId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListSavedReportsAsync(
        string? kind,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        AnalyticsSavedReportKind? parsedKind = null;
        if (!string.IsNullOrWhiteSpace(kind))
        {
            if (!TryParseEnum(kind, out AnalyticsSavedReportKind kindValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    AnalyticsIssueCodes.ValidationFailed,
                    "Invalid saved report kind",
                    $"Saved report kind '{kind}' is invalid.");
            }

            parsedKind = kindValue;
        }

        AnalyticsSavedReportStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out AnalyticsSavedReportStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    AnalyticsIssueCodes.ValidationFailed,
                    "Invalid saved report status",
                    $"Saved report status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        var query = new AnalyticsSavedReportQuery(parsedKind, parsedStatus);
        var result = await service.ListSavedReportsAsync(actor, query, cancellationToken);
        return ToHttpResult(httpContext, result, reports => reports.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> SaveReportAsync(
        SaveAnalyticsReportRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Kind, out AnalyticsSavedReportKind kind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.ValidationFailed,
                "Invalid saved report kind",
                $"Saved report kind '{request.Kind}' is invalid.");
        }

        OrganizationalDimensionType? filterDimensionType = null;
        if (!string.IsNullOrWhiteSpace(request.Filters?.DimensionType))
        {
            if (!TryParseEnum(request.Filters.DimensionType, out OrganizationalDimensionType parsedDim))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    AnalyticsIssueCodes.InvalidDimension,
                    "Invalid filter dimension type",
                    $"Filter dimension type '{request.Filters.DimensionType}' is invalid.");
            }

            filterDimensionType = parsedDim;
        }

        var filters = new AnalyticsSavedReportFilterDefinition(
            FiscalYearId: request.Filters?.FiscalYearId,
            AccountingPeriodId: request.Filters?.AccountingPeriodId,
            FromDate: request.Filters?.FromDate,
            ToDate: request.Filters?.ToDate,
            DimensionType: filterDimensionType,
            DimensionId: request.Filters?.DimensionId,
            KpiCodes: request.Filters?.KpiCodes);

        byte[]? expectedRowVersion = null;
        if (!string.IsNullOrWhiteSpace(request.ExpectedRowVersionBase64) &&
            !TryDecodeRowVersion(request.ExpectedRowVersionBase64, httpContext, out expectedRowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new SaveAnalyticsReportDefinitionCommand(
            CommandId: request.CommandId,
            ReportCode: request.ReportCode ?? string.Empty,
            NameEn: request.NameEn ?? string.Empty,
            NameAr: request.NameAr ?? string.Empty,
            Kind: kind,
            Filters: filters,
            IsShared: request.IsShared,
            Description: request.Description,
            ExpectedRowVersion: expectedRowVersion);

        var result = await service.SaveReportDefinitionAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> LockSavedReportAsync(
        long reportId,
        LockAnalyticsSavedReportRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryDecodeRowVersion(request.RowVersionBase64, httpContext, out var rowVersion, out var rowVersionProblem))
        {
            return rowVersionProblem!;
        }

        var command = new LockAnalyticsSavedReportCommand(rowVersion);
        var result = await service.LockSavedReportAsync(actor, reportId, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> ListManagementPacksAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.ListManagementPacksAsync(actor, cancellationToken);
        return ToHttpResult(httpContext, result, packs => packs.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> GetManagementPackAsync(
        long packId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.GetManagementPackAsync(actor, packId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GenerateManagementPackAsync(
        GenerateAnalyticsManagementPackRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var command = new GenerateAnalyticsManagementPackCommand(
            CommandId: request.CommandId,
            FiscalYearId: request.FiscalYearId,
            AccountingPeriodId: request.AccountingPeriodId,
            AsOfDate: request.AsOfDate,
            TitleEn: request.TitleEn,
            TitleAr: request.TitleAr,
            Notes: request.Notes);

        var result = await service.GenerateManagementPackAsync(actor, command, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> VerifyManagementPackAsync(
        long packId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        IAnalyticsService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var result = await service.VerifyManagementPackAsync(actor, packId, cancellationToken);
        return ToHttpResult(httpContext, result, ToResponse);
    }

    private static async Task<IResult> GetManagementPackPrintModelAsync(
        long packId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        AnalyticsPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, httpContext, timeProvider, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        if (packId <= 0)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.ValidationFailed,
                "Invalid management pack ID",
                "PackId must be positive.");
        }

        var result = await printModelService.ManagementPackSummaryAsync(
            actor,
            packId,
            cancellationToken,
            outputPurpose);

        if (result.Status == AnalyticsPrintOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new AnalyticsManagementPackPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.PackSummary),
                ToResponse(result.Value.Verification)));
        }

        return WritePrintFailure(httpContext, result);
    }

    private static IResult ToCsvHttpResult(
        HttpContext httpContext,
        AnalyticsResult<AnalyticsCsvExportPayload> result)
    {
        if (result.Status == AnalyticsOperationStatus.Success && result.Value is not null)
        {
            var safeFileName = SanitizeDownloadFileName(result.Value.FileName);
            httpContext.Response.Headers["X-Content-Type-Options"] = "nosniff";
            httpContext.Response.Headers.ContentDisposition = $"attachment; filename=\"{safeFileName}\"";
            return Results.Bytes(result.Value.ContentBytes, result.Value.ContentType);
        }

        return ToFailureResult(httpContext, result.Status, result.Issues);
    }

    private static IResult ToHttpResult<TSource, TResponse>(
        HttpContext httpContext,
        AnalyticsResult<TSource> result,
        Func<TSource, TResponse> map)
    {
        if (result.Status == AnalyticsOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(map(result.Value));
        }

        return ToFailureResult(httpContext, result.Status, result.Issues);
    }

    private static IResult ToFailureResult(
        HttpContext httpContext,
        AnalyticsOperationStatus status,
        IReadOnlyList<AnalyticsIssue> issues)
    {
        var primary = issues.Count > 0 ? issues[0] : null;
        var detail = issues.Count > 1
            ? string.Join(" ", issues.Select(issue => issue.Message))
            : primary?.Message;

        return status switch
        {
            AnalyticsOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                primary?.Code ?? ForbiddenCode,
                "Forbidden",
                detail ?? "The authenticated user is not permitted to perform this analytics operation."),
            AnalyticsOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                primary?.Code ?? AnalyticsIssueCodes.ResourceNotFound,
                "Analytics resource not found",
                detail ?? "The requested analytics resource was not found."),
            AnalyticsOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                primary?.Code ?? AnalyticsIssueCodes.ValidationFailed,
                "Analytics validation failed",
                detail ?? "The analytics request failed validation."),
            AnalyticsOperationStatus.Conflict or
            AnalyticsOperationStatus.ConcurrencyConflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                primary?.Code ?? (status == AnalyticsOperationStatus.ConcurrencyConflict
                    ? AnalyticsIssueCodes.ConcurrencyConflict
                    : AnalyticsIssueCodes.Conflict),
                "Analytics operation conflict",
                detail ?? "The analytics operation could not be completed due to a state or concurrency conflict."),
            _ => throw new InvalidOperationException("Unknown analytics operation result.")
        };
    }

    private static IResult WritePrintFailure<T>(
        HttpContext httpContext,
        AnalyticsPrintResult<T> result)
    {
        var issue = result.Issues.Count > 0 ? result.Issues[0] : null;

        return result.Status switch
        {
            AnalyticsPrintOperationStatus.Forbidden => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                ForbiddenCode,
                "Forbidden",
                "The authenticated user is not permitted to output this analytics document."),
            AnalyticsPrintOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? AnalyticsIssueCodes.ResourceNotFound,
                "Analytics resource not found",
                issue?.Message ?? "The requested analytics document was not found."),
            AnalyticsPrintOperationStatus.Conflict => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status409Conflict,
                issue?.Code ?? AnalyticsIssueCodes.Conflict,
                "Analytics document not printable",
                issue?.Message ?? "The requested analytics document cannot be printed in its current state."),
            AnalyticsPrintOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? AnalyticsPrintIssueCodes.CompanyProfileMissing,
                "Analytics output integrity fault",
                issue?.Message ?? "The analytics print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown analytics print operation result.")
        };
    }

    private static string SanitizeDownloadFileName(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return "analytics-export.csv";
        }

        var sb = new StringBuilder(fileName.Length);
        foreach (var ch in fileName.Trim())
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.')
            {
                sb.Append(ch);
            }
            else
            {
                sb.Append('_');
            }
        }

        var sanitized = sb.ToString().Trim('.');
        if (string.IsNullOrWhiteSpace(sanitized))
        {
            return "analytics-export.csv";
        }

        if (!sanitized.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
        {
            sanitized += ".csv";
        }

        return sanitized;
    }

    private static bool TryParseOutputPurpose(
        string? purpose,
        HttpContext httpContext,
        out AnalyticsPrintOutputPurpose parsed,
        out IResult? problem)
    {
        parsed = AnalyticsPrintOutputPurpose.Print;
        problem = null;
        if (string.IsNullOrWhiteSpace(purpose))
        {
            return true;
        }

        if (TryParseEnum(purpose, out parsed))
        {
            return true;
        }

        problem = ApiProblemResults.Create(
            httpContext,
            StatusCodes.Status400BadRequest,
            AnalyticsIssueCodes.ValidationFailed,
            "Invalid output purpose",
            $"Output purpose '{purpose}' is invalid. Allowed values are Print or Export.");
        return false;
    }

    private static bool TryDecodeRowVersion(
        string? rowVersionBase64,
        HttpContext httpContext,
        out byte[] rowVersion,
        out IResult? problem)
    {
        rowVersion = [];
        problem = null;
        if (string.IsNullOrWhiteSpace(rowVersionBase64))
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.ValidationFailed,
                "Missing row version",
                "RowVersionBase64 is required and must be a valid base64-encoded 8-byte token.");
            return false;
        }

        try
        {
            var decoded = Convert.FromBase64String(rowVersionBase64.Trim());
            if (decoded.Length != 8)
            {
                problem = ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    AnalyticsIssueCodes.ValidationFailed,
                    "Invalid row version",
                    "RowVersionBase64 must decode to an 8-byte SQL Server rowversion token.");
                return false;
            }

            rowVersion = decoded;
            return true;
        }
        catch (FormatException)
        {
            problem = ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                AnalyticsIssueCodes.ValidationFailed,
                "Invalid row version",
                "RowVersionBase64 is not a valid base64 string.");
            return false;
        }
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
        TimeProvider timeProvider,
        out AnalyticsActor actor)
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
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();
        var clientMachine = httpContext.Request.Headers["X-Client-Machine"].FirstOrDefault()
            ?? httpContext.Connection.RemoteIpAddress?.ToString();

        actor = new AnalyticsActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow(),
            clientMachine);
        return true;
    }

    private static bool TryPrintActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TimeProvider timeProvider,
        out AnalyticsPrintActor actor)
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
        var correlationId = Guid.TryParse(httpContext.TraceIdentifier, out var parsedCorrelation)
            ? parsedCorrelation
            : Guid.NewGuid();

        actor = new AnalyticsPrintActor(
            companyId,
            userId,
            permissions,
            correlationId,
            timeProvider.GetUtcNow());
        return true;
    }

    private static AnalyticsFinancialInputsResponse ToResponse(AnalyticsFinancialInputs inputs) =>
        new(
            inputs.CurrentAssets,
            inputs.Inventory,
            inputs.TotalAssets,
            inputs.CurrentLiabilities,
            inputs.TotalLiabilities,
            inputs.TotalEquity,
            inputs.Revenue,
            inputs.CostOfGoodsSold,
            inputs.OperatingExpenses,
            inputs.NetIncome,
            inputs.EndingReceivables,
            inputs.EndingPayables,
            inputs.AverageInventory,
            inputs.PeriodDays,
            inputs.BudgetTotal,
            inputs.BudgetActualTotal,
            inputs.CurrencyScale);

    private static AnalyticsKpiEvaluationResponse ToResponse(AnalyticsKpiEvaluation evaluation) =>
        new(
            evaluation.KpiCode,
            evaluation.Category.ToString(),
            evaluation.NameEn,
            evaluation.NameAr,
            evaluation.FormulaDocumentation,
            evaluation.Unit,
            evaluation.Value,
            evaluation.IndicatorClassification,
            evaluation.AlertStatus.ToString(),
            evaluation.TargetValue,
            evaluation.WarningThreshold,
            evaluation.CriticalThreshold);

    private static AnalyticsKpiScorecardResponse ToResponse(AnalyticsKpiScorecardSnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.FiscalYearId,
            snapshot.FiscalYearCode,
            snapshot.AccountingPeriodId,
            snapshot.FromDate,
            snapshot.AsOfDate,
            snapshot.BaseCurrencyCode,
            snapshot.CurrencyScale,
            snapshot.IndicatorClassification,
            snapshot.DisclaimerEn,
            snapshot.DisclaimerAr,
            snapshot.GeneratedAtUtc,
            snapshot.HealthyCount,
            snapshot.WarningCount,
            snapshot.CriticalCount,
            snapshot.NotComputableCount,
            ToResponse(snapshot.Inputs),
            snapshot.Kpis.Select(ToResponse).ToArray());

    private static AnalyticsPeriodTrendPointResponse ToResponse(AnalyticsPeriodTrendPoint point) =>
        new(
            point.AccountingPeriodId,
            point.PeriodNo,
            point.PeriodName,
            point.StartDate,
            point.EndDate,
            point.Revenue,
            point.CostOfGoodsSold,
            point.OperatingExpenses,
            point.GrossProfit,
            point.NetIncome,
            point.GrossMarginPct,
            point.NetProfitMarginPct,
            point.BudgetAmount);

    private static AnalyticsMultiPeriodTrendResponse ToResponse(AnalyticsMultiPeriodTrendSnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.FiscalYearId,
            snapshot.FiscalYearCode,
            snapshot.BaseCurrencyCode,
            snapshot.CurrencyScale,
            snapshot.IndicatorClassification,
            snapshot.DisclaimerEn,
            snapshot.DisclaimerAr,
            snapshot.GeneratedAtUtc,
            snapshot.TotalRevenue,
            snapshot.TotalCostOfGoodsSold,
            snapshot.TotalOperatingExpenses,
            snapshot.TotalNetIncome,
            snapshot.TotalBudget,
            snapshot.Periods.Select(ToResponse).ToArray());

    private static AnalyticsDimensionalSliceRowResponse ToResponse(AnalyticsDimensionalSliceRow row) =>
        new(
            row.DimensionId,
            row.DimensionCode,
            row.DimensionNameEn,
            row.DimensionNameAr,
            row.IsUnassigned,
            row.Revenue,
            row.Expenses,
            row.NetContribution,
            row.ShareOfRevenuePct,
            row.ShareOfExpensesPct);

    private static AnalyticsDimensionalBreakdownResponse ToResponse(AnalyticsDimensionalBreakdownSnapshot snapshot) =>
        new(
            snapshot.CompanyId,
            snapshot.FiscalYearId,
            snapshot.FiscalYearCode,
            snapshot.DimensionType.ToString(),
            snapshot.FromDate,
            snapshot.ToDate,
            snapshot.BaseCurrencyCode,
            snapshot.CurrencyScale,
            snapshot.IsDimensionalSubset,
            snapshot.IndicatorClassification,
            snapshot.DisclaimerEn,
            snapshot.DisclaimerAr,
            snapshot.GeneratedAtUtc,
            snapshot.TotalRevenue,
            snapshot.TotalExpenses,
            snapshot.TotalNetContribution,
            snapshot.Slices.Select(ToResponse).ToArray());

    private static AnalyticsKpiTargetResponse ToResponse(AnalyticsKpiTargetSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.FiscalYearId,
            snapshot.KpiCode,
            snapshot.Direction.ToString(),
            snapshot.TargetValue,
            snapshot.WarningThreshold,
            snapshot.CriticalThreshold,
            snapshot.Status.ToString(),
            snapshot.Notes,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.UpdatedByUserId,
            snapshot.UpdatedAtUtc,
            snapshot.CommandId,
            Convert.ToBase64String(snapshot.RowVersion));

    private static AnalyticsSavedReportResponse ToResponse(AnalyticsSavedReportSnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.ReportCode,
            snapshot.NameEn,
            snapshot.NameAr,
            snapshot.Kind.ToString(),
            snapshot.Status.ToString(),
            snapshot.DefinitionJson,
            snapshot.IsShared,
            snapshot.Description,
            snapshot.CreatedByUserId,
            snapshot.CreatedAtUtc,
            snapshot.UpdatedByUserId,
            snapshot.UpdatedAtUtc,
            snapshot.CommandId,
            Convert.ToBase64String(snapshot.RowVersion));

    private static AnalyticsManagementPackSummaryResponse ToResponse(AnalyticsManagementPackSummarySnapshot snapshot) =>
        new(
            snapshot.Id,
            snapshot.CompanyId,
            snapshot.PackCode,
            snapshot.FiscalYearId,
            snapshot.AccountingPeriodId,
            snapshot.AsOfDate,
            snapshot.TitleEn,
            snapshot.TitleAr,
            snapshot.KpiCount,
            snapshot.WarningCount,
            snapshot.CriticalCount,
            snapshot.ManifestSha256Hex,
            snapshot.GeneratedByUserId,
            snapshot.GeneratedAtUtc,
            snapshot.Notes,
            snapshot.CommandId);

    private static AnalyticsManagementPackDetailResponse ToResponse(AnalyticsManagementPackDetailSnapshot snapshot) =>
        new(
            ToResponse(snapshot.Summary),
            snapshot.ManifestJson);

    private static AnalyticsManagementPackVerificationResponse ToResponse(AnalyticsManagementPackVerificationSnapshot snapshot) =>
        new(
            snapshot.PackId,
            snapshot.CompanyId,
            snapshot.PackCode,
            snapshot.IsManifestHashValid,
            snapshot.ExpectedManifestSha256Hex,
            snapshot.ComputedManifestSha256Hex,
            snapshot.VerifiedAtUtc,
            snapshot.FailureReason);

    private static AnalyticsPrintContextResponse ToResponse(AnalyticsPrintContext context) =>
        new(
            context.CompanyId,
            context.CompanyCode,
            context.CompanyNameEn,
            context.CompanyNameAr,
            context.BaseCurrencyCode,
            context.CurrencyScale,
            context.DocumentType,
            context.TitleEn,
            context.TitleAr,
            context.GeneratedAtUtc,
            context.GeneratedByUserId,
            context.IsStatutoryStatement,
            context.IndicatorClassification,
            context.DisclaimerEn,
            context.DisclaimerAr,
            context.TaxRegistrationNo,
            context.NationalOrCompanyNo,
            context.ReportHeaderEn,
            context.ReportHeaderAr,
            context.ReportLogoAssetName);
}
