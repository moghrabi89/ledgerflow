using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Closing;

namespace LedgerFlow.Api.Closing;

public static class PeriodCloseEndpoints
{
    private const string BasePath = "/api/v1/closing";

    public static void MapPeriodCloseEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints
            .MapGroup(BasePath)
            .WithTags("Period Closing")
            .RequireAuthorization();

        group.MapGet("/workspace", GetWorkspaceSummaryAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("GetClosingWorkspace")
            .Produces<ClosingWorkspaceSummaryResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/periods/{periodId:long}/checklist", EvaluateChecklistAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("EvaluatePeriodCloseChecklist")
            .Produces<PeriodCloseChecklistResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/periods/{periodId:long}/runs", ListPeriodCloseRunsAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("ListPeriodCloseRuns")
            .Produces<IReadOnlyList<PeriodCloseRunResponse>>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/runs/{runId:long}/evidence", ListPeriodCloseRunEvidenceAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("ListPeriodCloseRunEvidence")
            .Produces<IReadOnlyList<PeriodCloseAuditEvidenceResponse>>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapPost("/periods/{periodId:long}/soft-close", SoftClosePeriodAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ClosingManage)
            .WithName("SoftClosePeriod")
            .Produces<PeriodCloseRunResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapPost("/periods/{periodId:long}/hard-close", HardClosePeriodAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ClosingManage)
            .WithName("HardClosePeriod")
            .Produces<PeriodCloseRunResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapPost("/periods/{periodId:long}/reopen", ReopenPeriodAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ClosingReopen)
            .WithName("ReopenPeriod")
            .Produces<PeriodCloseRunResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/year-end/runs", ListYearEndCloseRunsAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("ListYearEndCloseRuns")
            .Produces<IReadOnlyList<YearEndCloseRunResponse>>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/year-end/runs/{yearEndCloseRunId:long}/opening-snapshot", GetOpeningBalanceSnapshotAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("GetYearEndOpeningBalanceSnapshot")
            .Produces<OpeningBalanceSnapshotResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapGet("/year-end/runs/{yearEndCloseRunId:long}/evidence", ListYearEndCloseEvidenceAsync)
            .RequireAuthorization(PermissionKeys.ClosingView)
            .WithName("ListYearEndCloseEvidence")
            .Produces<IReadOnlyList<PeriodCloseAuditEvidenceResponse>>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapPost("/year-end/close", ExecuteYearEndCloseAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ClosingYearEnd)
            .WithName("ExecuteYearEndClose")
            .Produces<YearEndCloseRunResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();

        group.MapPost("/year-end/runs/{yearEndCloseRunId:long}/reverse", ReverseYearEndCloseAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.ClosingYearEnd)
            .WithName("ReverseYearEndClose")
            .Produces<YearEndCloseRunResponse>(StatusCodes.Status200OK)
            .ProducesClosingProblems();
    }

    private static RouteHandlerBuilder ProducesClosingProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> GetWorkspaceSummaryAsync(
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (!fiscalYearId.HasValue || fiscalYearId.Value < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PeriodCloseService.InvalidCommandErrorCode,
                "Invalid fiscal year identifier",
                "The fiscalYearId query parameter is required and must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var summary = await service.GetWorkspaceSummaryAsync(actor, fiscalYearId.Value, cancellationToken);
                return Results.Ok(ToResponse(summary));
            });
    }

    private static async Task<IResult> EvaluateChecklistAsync(
        long periodId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var checklist = await service.EvaluateChecklistAsync(
                    actor,
                    new EvaluatePeriodCloseChecklistQuery(periodId),
                    cancellationToken);
                return Results.Ok(ToResponse(checklist));
            });
    }

    private static async Task<IResult> ListPeriodCloseRunsAsync(
        long periodId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (periodId < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PeriodCloseService.InvalidCommandErrorCode,
                "Invalid accounting period identifier",
                "The periodId route parameter must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var runs = await service.ListPeriodCloseRunsAsync(
                    actor,
                    fiscalYearId: null,
                    accountingPeriodId: periodId,
                    cancellationToken);
                return Results.Ok(runs.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> ListPeriodCloseRunEvidenceAsync(
        long runId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (runId < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PeriodCloseService.InvalidCommandErrorCode,
                "Invalid close run identifier",
                "The runId route parameter must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var evidence = await service.ListAuditEvidenceAsync(
                    actor,
                    periodCloseRunId: runId,
                    yearEndCloseRunId: null,
                    cancellationToken);
                return Results.Ok(evidence.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> SoftClosePeriodAsync(
        long periodId,
        SoftClosePeriodRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var run = await service.SoftClosePeriodAsync(
                    actor,
                    new SoftClosePeriodCommand(
                        periodId,
                        request.CommandId,
                        request.Notes,
                        ToManualInputs(request.ManualChecklistItems)),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
            });
    }

    private static async Task<IResult> HardClosePeriodAsync(
        long periodId,
        HardClosePeriodRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var run = await service.HardClosePeriodAsync(
                    actor,
                    new HardClosePeriodCommand(
                        periodId,
                        request.CommandId,
                        request.Notes,
                        ToManualInputs(request.ManualChecklistItems)),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
            });
    }

    private static async Task<IResult> ReopenPeriodAsync(
        long periodId,
        ReopenPeriodRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var run = await service.ReopenPeriodAsync(
                    actor,
                    new ReopenPeriodCommand(
                        periodId,
                        request.CommandId,
                        request.Reason ?? string.Empty,
                        request.WorkflowApprovalRequestId),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
            });
    }

    private static async Task<IResult> ListYearEndCloseRunsAsync(
        long? fiscalYearId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                PeriodCloseService.InvalidCommandErrorCode,
                "Invalid fiscal year identifier",
                "The fiscalYearId query parameter must be a positive identifier when provided.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var runs = await service.ListYearEndCloseRunsAsync(actor, fiscalYearId, cancellationToken);
                return Results.Ok(runs.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> GetOpeningBalanceSnapshotAsync(
        long yearEndCloseRunId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var snapshot = await service.GetOpeningBalanceSnapshotAsync(actor, yearEndCloseRunId, cancellationToken);
                return Results.Ok(ToResponse(snapshot));
            });
    }

    private static async Task<IResult> ListYearEndCloseEvidenceAsync(
        long yearEndCloseRunId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        if (yearEndCloseRunId < 1)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status400BadRequest,
                PeriodCloseService.InvalidCommandErrorCode,
                "Invalid year-end close run identifier",
                "The yearEndCloseRunId route parameter must be a positive identifier.");
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var evidence = await service.ListAuditEvidenceAsync(
                    actor,
                    periodCloseRunId: null,
                    yearEndCloseRunId: yearEndCloseRunId,
                    cancellationToken);
                return Results.Ok(evidence.Select(ToResponse).ToArray());
            });
    }

    private static async Task<IResult> ExecuteYearEndCloseAsync(
        ExecuteYearEndCloseRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var run = await service.ExecuteYearEndCloseAsync(
                    actor,
                    new ExecuteYearEndCloseCommand(
                        request.FiscalYearId,
                        request.RetainedEarningsAccountId,
                        request.CommandId,
                        request.Notes),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
            });
    }

    private static async Task<IResult> ReverseYearEndCloseAsync(
        long yearEndCloseRunId,
        ReverseYearEndCloseRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IPeriodCloseService service,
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
                var run = await service.ReverseYearEndCloseAsync(
                    actor,
                    new ReverseYearEndCloseCommand(
                        yearEndCloseRunId,
                        request.CommandId,
                        request.Reason ?? string.Empty),
                    cancellationToken);
                return Results.Ok(ToResponse(run));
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
        catch (PeriodCloseDomainException ex)
        {
            if (string.Equals(ex.ErrorCode, PeriodCloseService.PermissionDeniedErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status403Forbidden,
                    ex.ErrorCode,
                    "Forbidden",
                    ex.Message);
            }

            if (string.Equals(ex.ErrorCode, PeriodCloseService.ResourceNotFoundErrorCode, StringComparison.Ordinal))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status404NotFound,
                    ex.ErrorCode,
                    "Resource not found",
                    ex.Message);
            }

            if (IsBadRequestErrorCode(ex.ErrorCode))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    ex.ErrorCode,
                    "Invalid closing request",
                    ex.Message);
            }

            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "Period closing state conflict" : "Period closing validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                PeriodCloseService.ResourceNotFoundErrorCode,
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                PeriodCloseService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsBadRequestErrorCode(string errorCode) =>
        string.Equals(errorCode, PeriodCloseService.InvalidCommandErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.InvalidInputErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.ReopenReasonRequiredErrorCode, StringComparison.Ordinal);

    private static bool IsConflictErrorCode(string errorCode) =>
        string.Equals(errorCode, PeriodCloseRules.InvalidTransitionErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.SoftCloseDisabledErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.ChronologicalOrderViolationErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.ChecklistBlockedErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.LifoReopenViolationErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.FiscalYearClosedErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.ActiveYearEndCloseErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.ReopenApprovalRequiredErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.YearEndEligibilityErrorCode, StringComparison.Ordinal) ||
        string.Equals(errorCode, PeriodCloseRules.UnbalancedClosingErrorCode, StringComparison.Ordinal) ||
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("IN_PROGRESS", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REUSE_MISMATCH", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("REVERSAL_FAILED", StringComparison.OrdinalIgnoreCase);

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        out PeriodCloseActor actor)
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

        actor = new PeriodCloseActor(userId, companyId, permissions, clientMachine);
        return true;
    }

    private static ManualChecklistItemInput[]? ToManualInputs(
        IReadOnlyList<ManualChecklistItemRequest>? items) =>
        items?.Select(item => new ManualChecklistItemInput(
            item.Code ?? string.Empty,
            item.Name ?? string.Empty,
            item.IsMandatoryBlocker,
            item.IsCompleted,
            item.Summary)).ToArray();

    private static PeriodCloseChecklistItemResponse ToResponse(PeriodCloseChecklistItemView view) =>
        new(
            view.Category.ToString(),
            view.Code,
            view.Name,
            view.IsMandatoryBlocker,
            view.VarianceAmount,
            view.OpenExceptionCount,
            view.IsCompleted,
            view.Status.ToString(),
            view.Summary);

    private static PeriodCloseChecklistResponse ToResponse(PeriodCloseChecklistResult result) =>
        new(
            result.FiscalYearId,
            result.FiscalYearCode,
            result.FiscalYearStatus.ToString(),
            result.IsFiscalYearClosed,
            result.AccountingPeriodId,
            result.PeriodNumber,
            result.PeriodName,
            result.PeriodStartDate,
            result.PeriodEndDate,
            result.PeriodStatus.ToString(),
            result.AllowSoftClose,
            result.CanSoftClose,
            result.CanHardClose,
            result.BlockingCount,
            result.WarningCount,
            result.Items.Select(ToResponse).ToArray());

    private static PeriodCloseRunResponse ToResponse(PeriodCloseRunSummary view) =>
        new(
            view.Id,
            view.CompanyId,
            view.FiscalYearId,
            view.AccountingPeriodId,
            view.Mode.ToString(),
            view.Status.ToString(),
            view.CommandId,
            view.BlockingCount,
            view.WarningCount,
            view.InitiatedByUserId,
            view.InitiatedAtUtc,
            view.CompletedByUserId,
            view.CompletedAtUtc,
            view.ReopenedByUserId,
            view.ReopenedAtUtc,
            view.ReopenReason,
            view.ReopenWorkflowRequestId,
            view.Notes,
            view.RowVersion,
            view.Items.Select(ToResponse).ToArray());

    private static YearEndCloseRunResponse ToResponse(YearEndCloseRunSummary view) =>
        new(
            view.Id,
            view.CompanyId,
            view.FiscalYearId,
            view.RetainedEarningsAccountId,
            view.ClosingJournalEntryId,
            view.ClosingJournalNo,
            view.ReversalJournalEntryId,
            view.ReversalJournalNo,
            view.Status.ToString(),
            view.NetIncome,
            view.TotalDebit,
            view.TotalCredit,
            view.SnapshotSha256,
            view.CommandId,
            view.ClosedByUserId,
            view.ClosedAtUtc,
            view.ReversedByUserId,
            view.ReversedAtUtc,
            view.ReversalReason,
            view.OpeningBalanceAccountCount,
            view.RowVersion);

    private static OpeningBalanceSnapshotResponse ToResponse(OpeningBalanceSnapshotView view) =>
        new(
            view.YearEndCloseRunId,
            view.FiscalYearId,
            view.SnapshotSha256,
            view.TotalOpeningDebit,
            view.TotalOpeningCredit,
            view.AccountCount,
            view.Lines.Select(line => new OpeningBalanceSnapshotLineResponse(
                line.Id,
                line.AccountId,
                line.AccountCode,
                line.AccountName,
                line.AccountClass.ToString(),
                line.OpeningDebit,
                line.OpeningCredit)).ToArray());

    private static PeriodCloseAuditEvidenceResponse ToResponse(PeriodCloseEvidenceView view) =>
        new(
            view.Id,
            view.PeriodCloseRunId,
            view.YearEndCloseRunId,
            view.EvidenceType.ToString(),
            view.Summary,
            view.ContentSha256,
            view.PayloadJson,
            view.CapturedByUserId,
            view.CapturedAtUtc);

    private static ClosingPeriodOverviewItemResponse ToResponse(ClosingPeriodOverviewItem view) =>
        new(
            view.PeriodId,
            view.PeriodNumber,
            view.PeriodName,
            view.StartDate,
            view.EndDate,
            view.Status.ToString(),
            view.LockedAtUtc,
            view.LockedByUserId,
            view.LockReason,
            view.LatestCloseRunId,
            view.LatestCloseMode?.ToString(),
            view.LatestCloseStatus?.ToString(),
            view.RowVersion);

    private static ClosingWorkspaceSummaryResponse ToResponse(ClosingWorkspaceSummary view) =>
        new(
            view.FiscalYearId,
            view.FiscalYearCode,
            view.StartDate,
            view.EndDate,
            view.FiscalYearStatus.ToString(),
            view.ClosedAtUtc,
            view.ClosedByUserId,
            view.AllowSoftClose,
            view.HasActiveYearEndClose,
            view.ActiveYearEndClose is null ? null : ToResponse(view.ActiveYearEndClose),
            view.Periods.Select(ToResponse).ToArray(),
            view.RecentCloseRuns.Select(ToResponse).ToArray(),
            view.YearEndCloseRuns.Select(ToResponse).ToArray());
}
