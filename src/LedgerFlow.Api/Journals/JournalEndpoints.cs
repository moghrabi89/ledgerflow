using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Printing;
using LedgerFlow.Api.Security;
using LedgerFlow.Api.Workflow;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Api.Journals;

public static class JournalEndpoints
{
    public static void MapJournalEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/journals/{id:long}", GetAsync)
            .WithTags("Journals")
            .RequireAuthorization(PermissionKeys.JournalView)
            .WithName("JournalById")
            .Produces<JournalResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGet("/api/v1/journals/{id:long}/print-model", PrintModelAsync)
            .WithTags("Journals")
            .RequireAuthorization(PermissionKeys.JournalView)
            .WithName("JournalPrintModel")
            .Produces<JournalDocumentPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapPost("/api/v1/journals", CreateAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalCreate)
            .WithName("CreateJournalDraft")
            .Produces<JournalResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPut("/api/v1/journals/{id:long}", ReplaceAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalEditDraft)
            .WithName("ReplaceJournalDraft")
            .Produces<JournalResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/journals/{id:long}/discard", DiscardAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalEditDraft)
            .WithName("DiscardJournalDraft")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/journals/{id:long}/submit-approval", SubmitApprovalAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalPost, PermissionKeys.WorkflowSubmit)
            .WithName("SubmitManualJournalApproval")
            .Produces<WorkflowResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/journals/{id:long}/post", PostAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalPost)
            .WithName("PostManualJournal")
            .Produces<JournalPostResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/journals/{id:long}/reverse", ReverseAsync)
            .WithTags("Journals")
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.JournalPost)
            .WithName("ReversePostedJournal")
            .Produces<JournalReversalResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> PrintModelAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        AccountingDocumentPrintModelService service,
        CancellationToken cancellationToken)
    {
        if (!AccountingDocumentPrintHttp.TryActor(principal, out var actor))
        {
            return AccountingDocumentPrintHttp.AuthenticationRequired(httpContext);
        }

        var result = await service.JournalAsync(actor, id, cancellationToken);
        return result.Status == AccountingDocumentPrintOperationStatus.Success &&
               result.Value is not null
            ? Results.Ok(AccountingDocumentPrintHttp.ToResponse(result.Value))
            : AccountingDocumentPrintHttp.WriteFailure(httpContext, result);
    }

    private static async Task<IResult> GetAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetAsync(actor, id, cancellationToken);
        return result.Status switch
        {
            JournalOperationStatus.Success when result.Value is not null =>
                Results.Ok(ToResponse(result.Value)),
            JournalOperationStatus.Forbidden => PermissionDenied(httpContext),
            JournalOperationStatus.NotFound => ResourceNotFound(httpContext),
            _ => throw new InvalidOperationException("Unknown Journal query result.")
        };
    }

    private static async Task<IResult> CreateAsync(
        CreateJournalDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryJournalType(request.JournalType, out var journalType))
        {
            return ValidationFailed(
                httpContext,
                [new JournalIssue(JournalIssueCodes.ValidationFailed, "JournalType is invalid.")]);
        }

        var command = new CreateJournalDraftCommand(
            journalType,
            request.DocumentDate,
            request.PostingDate,
            request.ReferenceNo,
            request.Description ?? string.Empty,
            ToCommands(request.Lines));

        var result = await service.CreateDraftAsync(actor, command, cancellationToken);
        if (result.Status == JournalOperationStatus.Success && result.Value is not null)
        {
            var response = ToResponse(result.Value);
            return Results.Created($"/api/v1/journals/{response.Id}", response);
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> ReplaceAsync(
        long id,
        ReplaceJournalDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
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
            return ValidationFailed(
                httpContext,
                [new JournalIssue(
                    JournalIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        if (!TryJournalType(request.JournalType, out var journalType))
        {
            return ValidationFailed(
                httpContext,
                [new JournalIssue(JournalIssueCodes.ValidationFailed, "JournalType is invalid.")]);
        }

        var command = new ReplaceJournalDraftCommand(
            journalType,
            request.DocumentDate,
            request.PostingDate,
            request.ReferenceNo,
            request.Description ?? string.Empty,
            ToCommands(request.Lines),
            rowVersion);

        var result = await service.ReplaceDraftAsync(actor, id, command, cancellationToken);
        return result.Status == JournalOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> DiscardAsync(
        long id,
        JournalDraftDiscardRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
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
            return ValidationFailed(
                httpContext,
                [new JournalIssue(
                    JournalIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.DiscardDraftAsync(actor, id, rowVersion, cancellationToken);
        return result.Status == JournalOperationStatus.Success
            ? Results.NoContent()
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> SubmitApprovalAsync(
        long id,
        SubmitJournalApprovalRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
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
            return ValidationFailed(
                httpContext,
                [new JournalIssue(
                    JournalIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.SubmitForApprovalAsync(
            actor,
            id,
            rowVersion,
            cancellationToken);

        return result.Status switch
        {
            JournalOperationStatus.Success when result.Value is not null =>
                Results.Json(
                    WorkflowHttp.ToResponse(result.Value),
                    statusCode: StatusCodes.Status201Created),
            _ => WriteFailure(httpContext, result)
        };
    }

    private static async Task<IResult> PostAsync(
        long id,
        PostJournalRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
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
            return ValidationFailed(
                httpContext,
                [new JournalIssue(
                    JournalIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.PostAsync(
            actor,
            id,
            request.CommandId,
            rowVersion,
            cancellationToken);

        if (result.Status == JournalOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(ToPostResponse(result.Value));
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> ReverseAsync(
        long id,
        ReverseJournalRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        JournalService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ReverseAsync(
            actor,
            id,
            new ReverseJournalCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty),
            cancellationToken);

        if (result.Status == JournalOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(ToReversalResponse(result.Value));
        }

        return WriteFailure(httpContext, result);
    }

    private static JournalLineCommand[] ToCommands(
        IReadOnlyList<JournalLineRequest>? lines) =>
        (lines ?? [])
            .Select(line => new JournalLineCommand(
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo,
                line.Dimensions is null
                    ? null
                    : new DimensionAssignment(
                        line.Dimensions.CostCenterId,
                        line.Dimensions.DepartmentId,
                        line.Dimensions.BranchId,
                        line.Dimensions.ProjectId,
                        line.Dimensions.ProfitCenterId)))
            .ToArray();

    private static bool TryJournalType(string? value, out JournalType journalType) =>
        Enum.TryParse(value, true, out journalType) &&
        Enum.IsDefined(journalType);

    private static JournalResponse ToResponse(JournalSnapshot journal) =>
        new(
            journal.Id,
            journal.JournalNo,
            journal.JournalType.ToString(),
            journal.DocumentDate,
            journal.PostingDate,
            journal.ReferenceNo,
            journal.Description,
            journal.Status.ToString(),
            journal.TotalDebit,
            journal.TotalCredit,
            journal.PostedAtUtc,
            Convert.ToBase64String(journal.RowVersion),
            journal.Lines.Select(line => new JournalLineResponse(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo,
                    line.Dimensions is null
                        ? null
                        : new DimensionAssignmentResponse(
                            line.Dimensions.CostCenterId,
                            line.Dimensions.DepartmentId,
                            line.Dimensions.BranchId,
                            line.Dimensions.ProjectId,
                            line.Dimensions.ProfitCenterId)))
                .ToArray());

    private static JournalPostResponse ToPostResponse(JournalPostOutcomeSnapshot outcome)
    {
        if (outcome.Status != JournalStatus.Posted ||
            string.IsNullOrWhiteSpace(outcome.JournalNo))
        {
            throw new InvalidOperationException(
                "Successful Journal posting did not return authoritative Posted state.");
        }

        return new JournalPostResponse(
            outcome.JournalEntryId,
            outcome.JournalNo,
            outcome.Status.ToString(),
            outcome.PostingDate,
            outcome.TotalDebit,
            outcome.TotalCredit,
            outcome.PostedAtUtc,
            Convert.ToBase64String(outcome.RowVersion));
    }

    private static JournalReversalResponse ToReversalResponse(
        JournalReversalOutcomeSnapshot outcome)
    {
        if (outcome.Status != JournalStatus.Posted ||
            string.IsNullOrWhiteSpace(outcome.JournalNo))
        {
            throw new InvalidOperationException(
                "Successful Journal reversal did not return authoritative Posted state.");
        }

        return new JournalReversalResponse(
            outcome.OriginalJournalEntryId,
            outcome.ReversalJournalEntryId,
            outcome.JournalNo,
            outcome.Status.ToString(),
            outcome.PostingDate,
            outcome.TotalDebit,
            outcome.TotalCredit,
            outcome.Reason,
            outcome.PostedAtUtc,
            Convert.ToBase64String(outcome.RowVersion));
    }

    private static IResult WriteFailure<T>(
        HttpContext context,
        JournalResult<T> result)
    {
        var code = result.Issues.Count > 0
            ? result.Issues[0].Code
            : JournalIssueCodes.ValidationFailed;
        var detail = result.Issues.Count == 0
            ? "The Journal operation could not be completed."
            : string.Join(" ", result.Issues.Select(issue => issue.Message));

        return result.Status switch
        {
            JournalOperationStatus.Forbidden => PermissionDenied(context),
            JournalOperationStatus.NotFound => ResourceNotFound(context),
            JournalOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                code,
                "Journal validation failed",
                detail,
                result.Issues),
            JournalOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Concurrency conflict",
                detail,
                result.Issues),
            JournalOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Journal state conflict",
                detail,
                result.Issues),
            JournalOperationStatus.PeriodLocked => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Posting period is locked",
                detail,
                result.Issues),
            _ => throw new InvalidOperationException("Unknown Journal operation result.")
        };
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out JournalActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new JournalActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
            timeProvider.GetUtcNow().UtcDateTime);
        return true;
    }

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();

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

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status403Forbidden,
            "PERMISSION_DENIED",
            "Permission denied",
            "The authenticated user is not permitted to perform this operation.");

    private static IResult ResourceNotFound(HttpContext context) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            JournalIssueCodes.ResourceNotFound,
            "Journal not found",
            "The Journal is not available in the authenticated company.");

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<JournalIssue> issues) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            issues.Count > 0 ? issues[0].Code : JournalIssueCodes.ValidationFailed,
            "Validation failed",
            string.Join(" ", issues.Select(issue => issue.Message)),
            issues);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<JournalIssue>? issues = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["correlationId"] = context.TraceIdentifier,
            ["traceId"] = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier
        };

        if (issues is not null)
        {
            extensions["errors"] = issues
                .Select(issue => new
                {
                    issue.Code,
                    issue.Message,
                    issue.LineNo
                })
                .ToArray();
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
