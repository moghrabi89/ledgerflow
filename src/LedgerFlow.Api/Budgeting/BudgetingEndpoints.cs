using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Reporting;

namespace LedgerFlow.Api.Budgeting;

public static class BudgetingEndpoints
{
    private const string BasePath = "/api/v1/budgeting";

    public static void MapBudgetingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Budgeting & Forecasting")
            .RequireAuthorization();

        group.MapGet("/versions", ListVersionsAsync)
            .RequireAuthorization(PermissionKeys.BudgetingView)
            .WithName("ListBudgetVersions")
            .Produces<IReadOnlyList<BudgetVersionSummaryResponse>>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapGet("/versions/{versionId:long}", GetVersionDetailAsync)
            .RequireAuthorization(PermissionKeys.BudgetingView)
            .WithName("GetBudgetVersionDetail")
            .Produces<BudgetVersionDetailResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPost("/versions", CreateVersionDraftAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingManage)
            .WithName("CreateBudgetVersionDraft")
            .Produces<BudgetVersionDetailResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPut("/versions/{versionId:long}/lines", ReplaceVersionLinesAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingManage)
            .WithName("ReplaceBudgetVersionLines")
            .Produces<BudgetVersionDetailResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPost("/versions/{versionId:long}/approve", ApproveVersionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingApprove)
            .WithName("ApproveBudgetVersion")
            .Produces<BudgetVersionDetailResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPost("/versions/{versionId:long}/lock", LockVersionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingLock)
            .WithName("LockBudgetVersion")
            .Produces<BudgetVersionDetailResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPost("/versions/{versionId:long}/revisions", CreateRevisionDraftAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingManage)
            .WithName("CreateBudgetRevisionDraft")
            .Produces<BudgetRevisionResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapPost("/revisions/{revisionId:long}/approve", ApproveRevisionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.BudgetingApprove)
            .WithName("ApproveBudgetRevision")
            .Produces<BudgetRevisionResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapGet("/versions/{versionId:long}/variance", GetBudgetVarianceReportAsync)
            .RequireAuthorization(PermissionKeys.BudgetingView)
            .WithName("GetBudgetVarianceReport")
            .Produces<BudgetVarianceReportResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapGet("/versions/{versionId:long}/rolling-forecast", GetRollingForecastReportAsync)
            .RequireAuthorization(PermissionKeys.BudgetingView)
            .WithName("GetRollingForecastReport")
            .Produces<RollingForecastReportResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems();

        group.MapGet("/versions/{versionId:long}/variance/print-model", GetBudgetVariancePrintModelAsync)
            .WithName("GetBudgetVariancePrintModel")
            .Produces<BudgetVariancePrintModelResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        group.MapGet("/versions/{versionId:long}/rolling-forecast/print-model", GetRollingForecastPrintModelAsync)
            .WithName("GetRollingForecastPrintModel")
            .Produces<RollingForecastPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesBudgetingProblems()
            .ProducesProblem(StatusCodes.Status500InternalServerError);
    }

    private static RouteHandlerBuilder ProducesBudgetingProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> ListVersionsAsync(
        long? fiscalYearId,
        string? budgetCode,
        string? status,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        BudgetVersionStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseEnum(status, out BudgetVersionStatus statusValue))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    BudgetingRules.InvalidInputErrorCode,
                    "Invalid budget version status",
                    $"Budget version status '{status}' is invalid.");
            }

            parsedStatus = statusValue;
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var versions = await service.ListVersionsAsync(
                    actor,
                    fiscalYearId,
                    string.IsNullOrWhiteSpace(budgetCode) ? null : budgetCode.Trim(),
                    parsedStatus,
                    cancellationToken);
                return Results.Ok(versions.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> GetVersionDetailAsync(
        long versionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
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
                var detail = await service.GetVersionDetailAsync(actor, versionId, cancellationToken);
                if (detail is null)
                {
                    return ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        BudgetingService.ResourceNotFoundErrorCode,
                        "Budget version not found",
                        $"Budget version {versionId} was not found.");
                }

                return Results.Ok(ToResponse(detail));
            });
    }

    private static async Task<IResult> CreateVersionDraftAsync(
        CreateBudgetVersionDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Kind, out BudgetVersionKind parsedKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                BudgetingRules.InvalidInputErrorCode,
                "Invalid budget version kind",
                $"Budget version kind '{request.Kind}' is invalid.");
        }

        if (!TryMapAnnualAllocations(request.AnnualAllocations, httpContext, out var allocations, out var allocationProblem))
        {
            return allocationProblem!;
        }

        var lines = MapLineInputs(request.Lines);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateVersionDraftAsync(
                    actor,
                    new CreateBudgetVersionDraftCommand(
                        CommandId: request.CommandId,
                        FiscalYearId: request.FiscalYearId,
                        BudgetCode: request.BudgetCode ?? string.Empty,
                        NameEn: request.NameEn ?? string.Empty,
                        NameAr: request.NameAr ?? string.Empty,
                        Kind: parsedKind,
                        WarningThresholdPercent: request.WarningThresholdPercent,
                        ExceededThresholdPercent: request.ExceededThresholdPercent,
                        Notes: request.Notes,
                        Lines: lines,
                        AnnualAllocations: allocations),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ReplaceVersionLinesAsync(
        long versionId,
        ReplaceBudgetVersionLinesRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryMapAnnualAllocations(request.AnnualAllocations, httpContext, out var allocations, out var allocationProblem))
        {
            return allocationProblem!;
        }

        var lines = MapLineInputs(request.Lines);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var updated = await service.ReplaceVersionDraftLinesAsync(
                    actor,
                    new ReplaceBudgetVersionLinesCommand(
                        CommandId: request.CommandId,
                        BudgetVersionId: versionId,
                        ExpectedRowVersion: request.ExpectedRowVersion,
                        Lines: lines,
                        AnnualAllocations: allocations,
                        Notes: request.Notes),
                    cancellationToken);
                return Results.Ok(ToResponse(updated));
            });
    }

    private static async Task<IResult> ApproveVersionAsync(
        long versionId,
        ApproveBudgetVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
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
                var approved = await service.ApproveVersionAsync(
                    actor,
                    new ApproveBudgetVersionCommand(
                        CommandId: request.CommandId,
                        BudgetVersionId: versionId,
                        ExpectedRowVersion: request.ExpectedRowVersion,
                        WorkflowApprovalRequestId: request.WorkflowApprovalRequestId,
                        Reason: request.Reason),
                    cancellationToken);
                return Results.Ok(ToResponse(approved));
            });
    }

    private static async Task<IResult> LockVersionAsync(
        long versionId,
        LockBudgetVersionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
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
                var locked = await service.LockVersionAsync(
                    actor,
                    new LockBudgetVersionCommand(
                        CommandId: request.CommandId,
                        BudgetVersionId: versionId,
                        ExpectedRowVersion: request.ExpectedRowVersion,
                        Reason: request.Reason),
                    cancellationToken);
                return Results.Ok(ToResponse(locked));
            });
    }

    private static async Task<IResult> CreateRevisionDraftAsync(
        long versionId,
        CreateBudgetRevisionDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseEnum(request.Kind, out BudgetRevisionKind parsedKind))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                BudgetingRules.InvalidInputErrorCode,
                "Invalid budget revision kind",
                $"Budget revision kind '{request.Kind}' is invalid.");
        }

        var lines = (request.Lines ?? [])
            .Select(line => new BudgetRevisionLineDraftInput(
                AccountId: line.AccountId,
                AccountingPeriodId: line.AccountingPeriodId,
                Dimensions: ToDimensionSlice(
                    line.BranchId,
                    line.DepartmentId,
                    line.CostCenterId,
                    line.ProjectId,
                    line.ProfitCenterId),
                DeltaAmount: line.DeltaAmount))
            .ToArray();

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var created = await service.CreateRevisionDraftAsync(
                    actor,
                    new CreateBudgetRevisionDraftCommand(
                        CommandId: request.CommandId,
                        BudgetVersionId: versionId,
                        Kind: parsedKind,
                        Reason: request.Reason ?? string.Empty,
                        Lines: lines),
                    cancellationToken);
                return Results.Ok(ToResponse(created));
            });
    }

    private static async Task<IResult> ApproveRevisionAsync(
        long revisionId,
        ApproveBudgetRevisionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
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
                var approved = await service.ApproveRevisionAsync(
                    actor,
                    new ApproveBudgetRevisionCommand(
                        CommandId: request.CommandId,
                        BudgetRevisionId: revisionId,
                        ExpectedRowVersion: request.ExpectedRowVersion,
                        WorkflowApprovalRequestId: request.WorkflowApprovalRequestId,
                        Reason: request.Reason),
                    cancellationToken);
                return Results.Ok(ToResponse(approved));
            });
    }

    private static async Task<IResult> GetBudgetVarianceReportAsync(
        long versionId,
        int? fromPeriodNo,
        int? toPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        bool? includeUnbudgeted,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new BudgetVarianceQuery(
            BudgetVersionId: versionId,
            FromPeriodNo: fromPeriodNo,
            ToPeriodNo: toPeriodNo,
            AccountId: accountId,
            BranchId: branchId,
            DepartmentId: departmentId,
            CostCenterId: costCenterId,
            ProjectId: projectId,
            ProfitCenterId: profitCenterId,
            IncludeUnbudgeted: includeUnbudgeted ?? true);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var report = await service.GetBudgetVarianceReportAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(report));
            });
    }

    private static async Task<IResult> GetRollingForecastReportAsync(
        long versionId,
        int? closedThroughPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IBudgetingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        var query = new RollingForecastQuery(
            BudgetVersionId: versionId,
            ClosedThroughPeriodNo: closedThroughPeriodNo,
            AccountId: accountId,
            BranchId: branchId,
            DepartmentId: departmentId,
            CostCenterId: costCenterId,
            ProjectId: projectId,
            ProfitCenterId: profitCenterId);

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var report = await service.GetRollingForecastReportAsync(actor, query, cancellationToken);
                return Results.Ok(ToResponse(report));
            });
    }

    private static async Task<IResult> GetBudgetVariancePrintModelAsync(
        long versionId,
        int? fromPeriodNo,
        int? toPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        bool? includeUnbudgeted,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        BudgetingPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var query = new BudgetVarianceQuery(
            BudgetVersionId: versionId,
            FromPeriodNo: fromPeriodNo,
            ToPeriodNo: toPeriodNo,
            AccountId: accountId,
            BranchId: branchId,
            DepartmentId: departmentId,
            CostCenterId: costCenterId,
            ProjectId: projectId,
            ProfitCenterId: profitCenterId,
            IncludeUnbudgeted: includeUnbudgeted ?? true);

        var result = await printModelService.BudgetVarianceAsync(
            actor,
            query,
            cancellationToken,
            outputPurpose);

        if (result.Status == ReportOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new BudgetVariancePrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Report)));
        }

        return WritePrintModelFailure(httpContext, result);
    }

    private static async Task<IResult> GetRollingForecastPrintModelAsync(
        long versionId,
        int? closedThroughPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        string? purpose,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        BudgetingPrintModelService printModelService,
        CancellationToken cancellationToken)
    {
        if (!TryPrintActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!TryParseOutputPurpose(purpose, httpContext, out var outputPurpose, out var purposeProblem))
        {
            return purposeProblem!;
        }

        var query = new RollingForecastQuery(
            BudgetVersionId: versionId,
            ClosedThroughPeriodNo: closedThroughPeriodNo,
            AccountId: accountId,
            BranchId: branchId,
            DepartmentId: departmentId,
            CostCenterId: costCenterId,
            ProjectId: projectId,
            ProfitCenterId: profitCenterId);

        var result = await printModelService.RollingForecastAsync(
            actor,
            query,
            cancellationToken,
            outputPurpose);

        if (result.Status == ReportOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(new RollingForecastPrintModelResponse(
                ToResponse(result.Value.Context),
                outputPurpose.ToString(),
                ToResponse(result.Value.Report)));
        }

        return WritePrintModelFailure(httpContext, result);
    }

    private static async Task<IResult> ExecuteAsync(
        HttpContext httpContext,
        Func<Task<IResult>> action)
    {
        try
        {
            return await action();
        }
        catch (BudgetingDomainException ex)
        {
            return MapDomainException(httpContext, ex.ErrorCode, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                BudgetingService.ResourceNotFoundErrorCode,
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                BudgetingService.PermissionDeniedErrorCode,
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
                BudgetingService.PermissionDeniedErrorCode,
                "Forbidden",
                "The authenticated user is not permitted to output this budgeting report."),
            ReportOperationStatus.NotFound => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                issue?.Code ?? BudgetingService.ResourceNotFoundErrorCode,
                "Resource not found",
                issue?.Message ?? "The requested budgeting resource was not found."),
            ReportOperationStatus.ValidationFailed => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                issue?.Code ?? BudgetingRules.InvalidInputErrorCode,
                "Invalid budgeting request",
                issue?.Message ?? "The budgeting print-model request is invalid."),
            ReportOperationStatus.IntegrityFault when issue is not null &&
                issue.Code.StartsWith("BUDGET_", StringComparison.Ordinal) =>
                MapDomainException(httpContext, issue.Code, issue.Message),
            ReportOperationStatus.IntegrityFault => ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status500InternalServerError,
                issue?.Code ?? ReportIssueCodes.ProjectionIntegrityFault,
                "Reporting integrity fault",
                issue?.Message ?? "The budgeting print model failed an integrity check."),
            _ => throw new InvalidOperationException("Unknown report operation result.")
        };
    }

    private static IResult MapDomainException(
        HttpContext httpContext,
        string errorCode,
        string message)
    {
        if (string.Equals(errorCode, BudgetingService.PermissionDeniedErrorCode, StringComparison.Ordinal))
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                errorCode,
                "Forbidden",
                message);
        }

        if (string.Equals(errorCode, BudgetingService.ResourceNotFoundErrorCode, StringComparison.Ordinal))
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
                "Invalid budgeting request",
                message);
        }

        var isConflict = IsConflictErrorCode(errorCode);
        return ApiProblemResults.Create(
            httpContext,
            isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
            errorCode,
            isConflict ? "Budgeting state conflict" : "Budgeting validation failed",
            message);
    }

    private static bool IsBadRequestErrorCode(string errorCode) =>
        string.Equals(errorCode, BudgetingService.InvalidCommandErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, BudgetingRules.InvalidInputErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        string.Equals(errorCode, BudgetingService.WorkflowApprovalRequiredErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, BudgetingService.ContentDriftErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, "BUDGET_INVALID_STATE", StringComparison.Ordinal) ||
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseOutputPurpose(
        string? purpose,
        HttpContext httpContext,
        out ReportOutputPurpose parsed,
        out IResult? problem)
    {
        parsed = ReportOutputPurpose.Print;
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
            BudgetingRules.InvalidInputErrorCode,
            "Invalid output purpose",
            $"Output purpose '{purpose}' is invalid. Allowed values are Print or Export.");
        return false;
    }

    private static BudgetLineDraftInput[]? MapLineInputs(
        IReadOnlyList<BudgetLineInputContract>? lines) =>
        lines?.Select(line => new BudgetLineDraftInput(
            AccountId: line.AccountId,
            AccountingPeriodId: line.AccountingPeriodId,
            Dimensions: ToDimensionSlice(
                line.BranchId,
                line.DepartmentId,
                line.CostCenterId,
                line.ProjectId,
                line.ProfitCenterId),
            PlannedAmount: line.PlannedAmount,
            Notes: line.Notes)).ToArray();

    private static bool TryMapAnnualAllocations(
        IReadOnlyList<BudgetAnnualAllocationContract>? allocations,
        HttpContext httpContext,
        out IReadOnlyList<AnnualBudgetAllocationInput>? mapped,
        out IResult? problem)
    {
        mapped = null;
        problem = null;
        if (allocations is null)
        {
            return true;
        }

        var result = new List<AnnualBudgetAllocationInput>(allocations.Count);
        foreach (var item in allocations)
        {
            var methodText = string.IsNullOrWhiteSpace(item.Method) ? nameof(BudgetAllocationMethod.Even) : item.Method;
            if (!TryParseEnum(methodText, out BudgetAllocationMethod parsedMethod))
            {
                problem = ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    BudgetingRules.InvalidAllocationErrorCode,
                    "Invalid budget allocation method",
                    $"Budget allocation method '{item.Method}' is invalid.");
                return false;
            }

            result.Add(new AnnualBudgetAllocationInput(
                AccountId: item.AccountId,
                Dimensions: ToDimensionSlice(
                    item.BranchId,
                    item.DepartmentId,
                    item.CostCenterId,
                    item.ProjectId,
                    item.ProfitCenterId),
                AnnualAmount: item.AnnualAmount,
                Method: parsedMethod,
                CustomWeights: item.CustomWeights,
                Notes: item.Notes));
        }

        mapped = result;
        return true;
    }

    private static BudgetDimensionSlice ToDimensionSlice(
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId) =>
        new(branchId, departmentId, costCenterId, projectId, profitCenterId);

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
        out BudgetingActor actor)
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

        actor = new BudgetingActor(userId, companyId, permissions, clientMachine);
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

    private static BudgetVersionSummaryResponse ToResponse(BudgetVersionSummaryDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.BudgetCode,
            dto.NameEn,
            dto.NameAr,
            dto.Kind.ToString(),
            dto.VersionNumber,
            dto.Status.ToString(),
            dto.WarningThresholdPercent,
            dto.ExceededThresholdPercent,
            dto.TotalPlannedAmount,
            dto.EffectiveTotalAmount,
            dto.ContentSha256,
            dto.Notes,
            dto.WorkflowApprovalRequestId,
            dto.CommandId,
            dto.CreatedByUserId,
            dto.CreatedAtUtc,
            dto.ApprovedByUserId,
            dto.ApprovedAtUtc,
            dto.LockedByUserId,
            dto.LockedAtUtc,
            dto.SupersededAtUtc,
            dto.RowVersion);

    private static BudgetLineResponse ToResponse(BudgetLineDto dto) =>
        new(
            dto.Id,
            dto.BudgetVersionId,
            dto.AccountId,
            dto.AccountCode,
            dto.AccountNameEn,
            dto.AccountNameAr,
            dto.AccountClass.ToString(),
            dto.AccountingPeriodId,
            dto.PeriodNo,
            dto.PeriodName,
            dto.Dimensions.BranchId,
            dto.Dimensions.DepartmentId,
            dto.Dimensions.CostCenterId,
            dto.Dimensions.ProjectId,
            dto.Dimensions.ProfitCenterId,
            dto.DimensionKey,
            dto.PlannedAmount,
            dto.ApprovedRevisionDelta,
            dto.EffectiveAmount,
            dto.Notes);

    private static BudgetRevisionLineResponse ToResponse(BudgetRevisionLineDto dto) =>
        new(
            dto.Id,
            dto.BudgetRevisionId,
            dto.AccountId,
            dto.AccountCode,
            dto.AccountNameEn,
            dto.AccountNameAr,
            dto.AccountingPeriodId,
            dto.PeriodNo,
            dto.PeriodName,
            dto.Dimensions.BranchId,
            dto.Dimensions.DepartmentId,
            dto.Dimensions.CostCenterId,
            dto.Dimensions.ProjectId,
            dto.Dimensions.ProfitCenterId,
            dto.DimensionKey,
            dto.PreviousAmount,
            dto.DeltaAmount,
            dto.NewAmount);

    private static BudgetRevisionResponse ToResponse(BudgetRevisionDto dto) =>
        new(
            dto.Id,
            dto.CompanyId,
            dto.BudgetVersionId,
            dto.RevisionNo,
            dto.Kind.ToString(),
            dto.Status.ToString(),
            dto.NetDeltaAmount,
            dto.Reason,
            dto.WorkflowApprovalRequestId,
            dto.CommandId,
            dto.CreatedByUserId,
            dto.CreatedAtUtc,
            dto.ApprovedByUserId,
            dto.ApprovedAtUtc,
            dto.RowVersion,
            dto.Lines.Select(ToResponse).ToArray());

    private static BudgetVersionDetailResponse ToResponse(BudgetVersionDetailDto dto) =>
        new(
            ToResponse(dto.Summary),
            dto.Lines.Select(ToResponse).ToArray(),
            dto.Revisions.Select(ToResponse).ToArray());

    private static BudgetVarianceLineResponse ToResponse(BudgetVarianceLineResult line) =>
        new(
            line.AccountId,
            line.AccountCode,
            line.AccountNameEn,
            line.AccountNameAr,
            line.AccountClass.ToString(),
            line.AccountingPeriodId,
            line.PeriodNo,
            line.Dimensions.BranchId,
            line.Dimensions.DepartmentId,
            line.Dimensions.CostCenterId,
            line.Dimensions.ProjectId,
            line.Dimensions.ProfitCenterId,
            line.DimensionKey,
            line.BudgetAmount,
            line.ActualAmount,
            line.RawVariance,
            line.FavorableVariance,
            line.UtilizationPercent,
            line.Favorability.ToString(),
            line.ThresholdSeverity.ToString(),
            line.IsUnbudgetedActual,
            line.IsUnassignedDimension);

    private static BudgetVarianceReportResponse ToResponse(BudgetVarianceReportDto dto) =>
        new(
            dto.CompanyId,
            dto.BudgetVersionId,
            dto.BudgetCode,
            dto.BudgetNameEn,
            dto.BudgetNameAr,
            dto.Kind.ToString(),
            dto.VersionNumber,
            dto.Status.ToString(),
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.FromPeriodNo,
            dto.ToPeriodNo,
            dto.WarningThresholdPercent,
            dto.ExceededThresholdPercent,
            dto.BaseCurrencyCode,
            dto.BaseCurrencyScale,
            dto.Lines.Select(ToResponse).ToArray(),
            dto.TotalBudget,
            dto.TotalBudgetedActuals,
            dto.TotalUnbudgetedActuals,
            dto.TotalGlActuals,
            dto.ReconciliationDifference,
            dto.ExceededCount,
            dto.WarningCount,
            dto.UnbudgetedCount,
            dto.IsReconciled);

    private static RollingForecastLineResponse ToResponse(RollingForecastLineResult line) =>
        new(
            line.AccountId,
            line.AccountCode,
            line.AccountNameEn,
            line.AccountNameAr,
            line.AccountClass.ToString(),
            line.AccountingPeriodId,
            line.PeriodNo,
            line.Dimensions.BranchId,
            line.Dimensions.DepartmentId,
            line.Dimensions.CostCenterId,
            line.Dimensions.ProjectId,
            line.Dimensions.ProfitCenterId,
            line.DimensionKey,
            line.UsesActual,
            line.BudgetAmount,
            line.ActualAmount,
            line.ForecastAmount,
            line.VarianceToBudget);

    private static RollingForecastReportResponse ToResponse(RollingForecastReportDto dto) =>
        new(
            dto.CompanyId,
            dto.BudgetVersionId,
            dto.BudgetCode,
            dto.BudgetNameEn,
            dto.BudgetNameAr,
            dto.Kind.ToString(),
            dto.VersionNumber,
            dto.Status.ToString(),
            dto.FiscalYearId,
            dto.FiscalYearCode,
            dto.ClosedThroughPeriodNo,
            dto.BaseCurrencyCode,
            dto.BaseCurrencyScale,
            dto.Lines.Select(ToResponse).ToArray(),
            dto.TotalBudget,
            dto.TotalActualToDate,
            dto.TotalRemainingForecast,
            dto.TotalFullYearForecast,
            dto.TotalVarianceToBudget);
}
