using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Api.EInvoicing;

public static class EInvoicingEndpoints
{
    private const string BasePath = "/api/v1/einvoicing";

    public static void MapEInvoicingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var group = endpoints.MapGroup(BasePath).WithTags("EInvoicing");

        group.MapGet("/config", GetConfigAsync)
            .RequireAuthorization(PermissionKeys.EInvoicingView)
            .WithName("GetEInvoicingConfig")
            .Produces<EInvoiceCompanyConfigResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapPut("/config", UpsertConfigAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.EInvoicingConfigure)
            .WithName("UpsertEInvoicingConfig")
            .Produces<EInvoiceCompanyConfigResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapPost("/config/activate-production", ActivateProductionAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.EInvoicingActivate)
            .WithName("ActivateEInvoicingProduction")
            .Produces<EInvoiceCompanyConfigResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapPost("/submissions", SubmitAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.EInvoicingSubmit)
            .WithName("SubmitEInvoice")
            .Produces<EInvoiceSubmissionResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapGet("/submissions", GetQueuePageAsync)
            .RequireAuthorization(PermissionKeys.EInvoicingView)
            .WithName("ListEInvoiceSubmissions")
            .Produces<EInvoiceSubmissionPageResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapGet("/submissions/{submissionId:long}", GetSubmissionAsync)
            .RequireAuthorization(PermissionKeys.EInvoicingView)
            .WithName("GetEInvoiceSubmission")
            .Produces<EInvoiceSubmissionResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapPost("/submissions/{submissionId:long}/readback", ReconcileReadbackAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.EInvoicingSubmit)
            .WithName("ReconcileEInvoiceReadback")
            .Produces<EInvoiceSubmissionResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();

        group.MapPost("/submissions/{submissionId:long}/resubmit", ResubmitAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.EInvoicingResubmit)
            .WithName("ResubmitEInvoice")
            .Produces<EInvoiceSubmissionResponse>(StatusCodes.Status200OK)
            .ProducesEInvoicingProblems();
    }

    private static RouteHandlerBuilder ProducesEInvoicingProblems(this RouteHandlerBuilder builder) =>
        builder
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity);

    private static async Task<IResult> GetConfigAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var config = await service.GetCompanyConfigAsync(actor, cancellationToken);
                return config is null
                    ? ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        EInvoicingService.ConfigNotFoundErrorCode,
                        "Configuration not found",
                        "E-invoicing configuration was not found for the company.")
                    : Results.Ok(ToResponse(config));
            });
    }

    private static async Task<IResult> UpsertConfigAsync(
        UpsertEInvoiceCompanyConfigRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var config = await service.UpsertCompanyConfigAsync(
                    actor,
                    new UpsertEInvoiceCompanyConfigCommand(
                        request.EnvironmentKey ?? string.Empty,
                        request.EndpointUrl ?? string.Empty,
                        request.CredentialKey ?? string.Empty,
                        request.IsEnabled,
                        request.IsSandboxVerified,
                        null,
                        null,
                        null,
                        null),
                    cancellationToken);
                return Results.Ok(ToResponse(config));
            });
    }

    private static async Task<IResult> ActivateProductionAsync(
        ActivateEInvoiceProductionRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var config = await service.ActivateProductionAsync(
                    actor,
                    new ActivateEInvoiceProductionCommand(
                        request.IstdGuideReference ?? string.Empty,
                        null,
                        request.ProfessionalReviewReference ?? string.Empty,
                        null),
                    cancellationToken);
                return Results.Ok(ToResponse(config));
            });
    }

    private static async Task<IResult> SubmitAsync(
        SubmitEInvoiceRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var dispatch = await service.SubmitCustomerDocumentAsync(
                    actor,
                    new SubmitCustomerDocumentEInvoiceCommand(
                        request.CustomerDocumentId,
                        request.CreditNoteReason),
                    cancellationToken);
                return Results.Ok(ToResponse(dispatch.Submission));
            });
    }

    private static async Task<IResult> GetQueuePageAsync(
        string? status,
        long? customerDocumentId,
        int? page,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        EInvoiceSubmissionStatus? parsedStatus = null;
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!TryParseStatus(status, out var validStatus))
            {
                return ApiProblemResults.Create(
                    httpContext,
                    StatusCodes.Status400BadRequest,
                    "EINV_INVALID_STATUS_FILTER",
                    "Invalid status filter",
                    "The status query parameter must be a supported e-invoice submission status name.");
            }

            parsedStatus = validStatus;
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var result = await service.GetQueuePageAsync(
                    actor,
                    new EInvoiceQueueQuery(
                        parsedStatus,
                        customerDocumentId,
                        page ?? 1,
                        pageSize ?? 50),
                    cancellationToken);
                return Results.Ok(new EInvoiceSubmissionPageResponse(
                    result.Items.Select(ToResponse).ToArray(),
                    result.TotalCount,
                    result.Page,
                    result.PageSize));
            });
    }

    private static async Task<IResult> GetSubmissionAsync(
        long submissionId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var submission = await service.GetSubmissionAsync(actor, submissionId, cancellationToken);
                return submission is null
                    ? ApiProblemResults.Create(
                        httpContext,
                        StatusCodes.Status404NotFound,
                        EInvoicingService.SubmissionNotFoundErrorCode,
                        "Submission not found",
                        "The e-invoice submission was not found.")
                    : Results.Ok(ToResponse(submission));
            });
    }

    private static async Task<IResult> ReconcileReadbackAsync(
        long submissionId,
        ReconcileEInvoiceReadbackRequest? request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        _ = request;
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var dispatch = await service.ReconcileReadbackAsync(
                    actor,
                    new ReconcileEInvoiceReadbackCommand(submissionId),
                    cancellationToken);
                return Results.Ok(ToResponse(dispatch.Submission));
            });
    }

    private static async Task<IResult> ResubmitAsync(
        long submissionId,
        ResubmitEInvoiceRequest? request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        IEInvoicingService service,
        CancellationToken cancellationToken)
    {
        _ = request;
        if (!TryActor(principal, out var actor))
        {
            return ApiProblemResults.AuthenticationRequired(httpContext);
        }

        return await ExecuteAsync(
            httpContext,
            async () =>
            {
                var dispatch = await service.ResubmitAsync(
                    actor,
                    new ResubmitEInvoiceCommand(submissionId),
                    cancellationToken);
                return Results.Ok(ToResponse(dispatch.Submission));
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
        catch (EInvoicingDomainException ex)
        {
            var isConflict = IsConflictErrorCode(ex.ErrorCode);
            return ApiProblemResults.Create(
                httpContext,
                isConflict ? StatusCodes.Status409Conflict : StatusCodes.Status422UnprocessableEntity,
                ex.ErrorCode,
                isConflict ? "E-invoicing state conflict" : "E-invoicing validation failed",
                ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status404NotFound,
                "EINV_RESOURCE_NOT_FOUND",
                "Resource not found",
                ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            return ApiProblemResults.Create(
                httpContext,
                StatusCodes.Status403Forbidden,
                EInvoicingService.PermissionDeniedErrorCode,
                "Forbidden",
                ex.Message);
        }
    }

    private static bool IsConflictErrorCode(string errorCode) =>
        errorCode.Contains("IMMUTABLE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("CONFLICT", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("ALREADY_", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("STATE", StringComparison.OrdinalIgnoreCase) ||
        errorCode.Contains("DUPLICATE", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseStatus(string value, out EInvoiceSubmissionStatus status)
    {
        status = default;
        var trimmed = value.Trim();
        return !string.IsNullOrEmpty(trimmed) &&
               trimmed.All(char.IsAsciiLetter) &&
               Enum.TryParse(trimmed, ignoreCase: true, out status) &&
               Enum.IsDefined(status);
    }

    private static bool TryActor(ClaimsPrincipal principal, out EInvoicingActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        var permissions = principal
            .FindAll(LedgerFlowClaimTypes.Permission)
            .Select(claim => claim.Value)
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        actor = new EInvoicingActor(companyId, userId, permissions);
        return true;
    }

    private static EInvoiceCompanyConfigResponse ToResponse(EInvoiceCompanyConfigView config) =>
        new(
            config.Id,
            config.CompanyId,
            config.EnvironmentKey,
            config.EndpointUrl,
            config.CredentialKey,
            config.IsEnabled,
            config.IsSandboxVerified,
            config.IstdGuideReference,
            config.IstdGuideVerifiedOnUtc,
            config.ProfessionalReviewReference,
            config.ProfessionalReviewValidUntilUtc,
            config.ActivationState.ToString(),
            config.UpdatedAtUtc,
            string.Empty);

    private static EInvoiceSubmissionResponse ToResponse(EInvoiceSubmissionView submission) =>
        new(
            submission.Id,
            submission.CompanyId,
            submission.CustomerDocumentId,
            submission.OutboxMessageId,
            submission.InvoiceUuid,
            (int)submission.DocumentTypeCode,
            submission.SubtypeCode,
            submission.Status.ToString(),
            submission.PayloadSha256Hex,
            submission.CreditNoteReason,
            submission.OriginalInvoiceUuid,
            submission.QrCode,
            submission.SignedXmlSha256Hex,
            submission.LastHttpStatusCode,
            submission.LastErrorCode,
            submission.LastSafeMessage,
            submission.AttemptCount,
            submission.SubmittedAtUtc,
            submission.AcceptedAtUtc,
            submission.CreatedAtUtc,
            submission.UpdatedAtUtc,
            string.Empty);
}
