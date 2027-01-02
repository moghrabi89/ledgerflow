using System.Diagnostics;
using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Middleware;
using LedgerFlow.Api.Printing;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Vouchers;
namespace LedgerFlow.Api.Vouchers;

public static class VoucherEndpoints
{
    public static void MapVoucherEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/receipts/{id:long}", GetReceiptAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.ReceiptRead)
            .WithName("ReceiptById")
            .Produces<VoucherResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGet("/api/v1/payments/{id:long}", GetPaymentAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.PaymentRead)
            .WithName("PaymentById")
            .Produces<VoucherResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPost("/api/v1/receipts", CreateReceiptAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionKeys.ReceiptCreate)
            .WithName("CreateReceiptDraft")
            .Produces<VoucherResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/payments", CreatePaymentAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionKeys.PaymentCreate)
            .WithName("CreatePaymentDraft")
            .Produces<VoucherResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapGet("/api/v1/receipts/{id:long}/print-model", ReceiptPrintModelAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionKeys.ReceiptPrint)
            .WithName("ReceiptPrintModel")
            .Produces<VoucherDocumentPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapGet("/api/v1/payments/{id:long}/print-model", PaymentPrintModelAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionKeys.PaymentPrint)
            .WithName("PaymentPrintModel")
            .Produces<VoucherDocumentPrintModelResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status500InternalServerError);

        endpoints.MapPut("/api/v1/vouchers/{id:long}", ReplaceVoucherAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.VoucherDraftMutation)
            .WithName("ReplaceVoucherDraft")
            .Produces<VoucherResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/vouchers/{id:long}/discard", DiscardVoucherAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.VoucherDraftMutation)
            .WithName("DiscardVoucherDraft")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/vouchers/{id:long}/post", PostVoucherAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.VoucherPost)
            .WithName("PostVoucher")
            .Produces<VoucherPostResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/vouchers/{id:long}/reverse", ReverseVoucherAsync)
            .WithTags("Vouchers")
            .RequireAuthorization(PermissionPolicyNames.VoucherPost)
            .WithName("ReverseVoucher")
            .Produces<VoucherReversalResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> GetReceiptAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetReceiptAsync(actor, id, cancellationToken);
        return result.Status == VoucherOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> GetPaymentAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetPaymentAsync(actor, id, cancellationToken);
        return result.Status == VoucherOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> ReceiptPrintModelAsync(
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

        var result = await service.ReceiptAsync(actor, id, cancellationToken);
        return result.Status == AccountingDocumentPrintOperationStatus.Success &&
               result.Value is not null
            ? Results.Ok(AccountingDocumentPrintHttp.ToResponse(result.Value))
            : AccountingDocumentPrintHttp.WriteFailure(httpContext, result);
    }

    private static async Task<IResult> PaymentPrintModelAsync(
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

        var result = await service.PaymentAsync(actor, id, cancellationToken);
        return result.Status == AccountingDocumentPrintOperationStatus.Success &&
               result.Value is not null
            ? Results.Ok(AccountingDocumentPrintHttp.ToResponse(result.Value))
            : AccountingDocumentPrintHttp.WriteFailure(httpContext, result);
    }

    private static async Task<IResult> CreateReceiptAsync(
        CreateReceiptDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryPaymentMethod(request.PaymentMethod, out var paymentMethod))
        {
            return ValidationFailed(
                httpContext,
                [new VoucherIssue(VoucherIssueCodes.ValidationFailed, "PaymentMethod is invalid.")]);
        }

        var command = new CreateReceiptDraftCommand(
            request.VoucherDate,
            request.PostingDate,
            request.CashBankAccountId,
            request.PrimaryPartyId,
            request.CounterpartyName,
            request.ReferenceNo,
            paymentMethod,
            request.Description ?? string.Empty,
            ToCommands(request.Lines));

        var result = await service.CreateReceiptDraftAsync(actor, command, cancellationToken);
        if (result.Status == VoucherOperationStatus.Success && result.Value is not null)
        {
            return Results.Json(ToResponse(result.Value), statusCode: StatusCodes.Status201Created);
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> CreatePaymentAsync(
        CreatePaymentDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryPaymentMethod(request.PaymentMethod, out var paymentMethod))
        {
            return ValidationFailed(
                httpContext,
                [new VoucherIssue(VoucherIssueCodes.ValidationFailed, "PaymentMethod is invalid.")]);
        }

        var command = new CreatePaymentDraftCommand(
            request.VoucherDate,
            request.PostingDate,
            request.CashBankAccountId,
            request.PrimaryPartyId,
            request.CounterpartyName,
            request.ReferenceNo,
            paymentMethod,
            request.Description ?? string.Empty,
            ToCommands(request.Lines));

        var result = await service.CreatePaymentDraftAsync(actor, command, cancellationToken);
        if (result.Status == VoucherOperationStatus.Success && result.Value is not null)
        {
            return Results.Json(ToResponse(result.Value), statusCode: StatusCodes.Status201Created);
        }

        return WriteFailure(httpContext, result);
    }

    private static async Task<IResult> ReplaceVoucherAsync(
        long id,
        ReplaceVoucherDraftRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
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
                [new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        if (!TryPaymentMethod(request.PaymentMethod, out var paymentMethod))
        {
            return ValidationFailed(
                httpContext,
                [new VoucherIssue(VoucherIssueCodes.ValidationFailed, "PaymentMethod is invalid.")]);
        }

        var command = new ReplaceVoucherDraftCommand(
            request.VoucherDate,
            request.PostingDate,
            request.CashBankAccountId,
            request.PrimaryPartyId,
            request.CounterpartyName,
            request.ReferenceNo,
            paymentMethod,
            request.Description ?? string.Empty,
            ToCommands(request.Lines),
            rowVersion);

        var result = await service.ReplaceVoucherDraftAsync(actor, id, command, cancellationToken);
        return result.Status == VoucherOperationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> DiscardVoucherAsync(
        long id,
        VoucherDraftDiscardRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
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
                [new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.DiscardVoucherDraftAsync(actor, id, rowVersion, cancellationToken);
        return result.Status == VoucherOperationStatus.Success
            ? Results.NoContent()
            : WriteFailure(httpContext, result);
    }

    private static async Task<IResult> PostVoucherAsync(
        long id,
        PostVoucherRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherDraftService service,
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
                [new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.PostVoucherAsync(
            actor,
            id,
            request.CommandId,
            rowVersion,
            cancellationToken);

        if (result.Status == VoucherOperationStatus.Success && result.Value is not null)
        {
            var value = result.Value;
            return Results.Ok(new VoucherPostResponse(
                value.VoucherId,
                value.VoucherNo,
                value.Status.ToString(),
                value.Amount,
                value.JournalEntryId,
                value.JournalNo,
                value.PostingDate,
                value.PostedAtUtc,
                Convert.ToBase64String(value.RowVersion)));
        }

        return WritePostFailure(httpContext, result);
    }

    private static async Task<IResult> ReverseVoucherAsync(
        long id,
        ReverseVoucherRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        VoucherReversalService service,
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
                [new VoucherIssue(
                    VoucherIssueCodes.ValidationFailed,
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.ReverseVoucherAsync(
            actor,
            id,
            new ReverseVoucherCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);

        if (result.Status == VoucherOperationStatus.Success && result.Value is not null)
        {
            var value = result.Value;
            return Results.Ok(new VoucherReversalResponse(
                value.VoucherId,
                value.VoucherNo,
                value.Status.ToString(),
                value.Amount,
                value.OriginalJournalEntryId,
                value.ReversalJournalEntryId,
                value.ReversalJournalNo,
                value.PostingDate,
                value.TotalDebit,
                value.TotalCredit,
                value.Reason,
                value.ReversedAtUtc,
                Convert.ToBase64String(value.RowVersion)));
        }

        return WriteReversalFailure(httpContext, result);
    }

    private static VoucherLineCommand[] ToCommands(IReadOnlyList<VoucherLineRequest>? lines) =>
        (lines ?? [])
            .Select(line => new VoucherLineCommand(
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo))
            .ToArray();

    private static bool TryPaymentMethod(string? value, out PaymentMethod paymentMethod) =>
        Enum.TryParse(value, true, out paymentMethod) &&
        Enum.IsDefined(paymentMethod);

    private static VoucherResponse ToResponse(VoucherSnapshot voucher) =>
        new(
            voucher.Id,
            voucher.VoucherType.ToString(),
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            voucher.PaymentMethod.ToString(),
            voucher.Description,
            voucher.Amount,
            voucher.Status.ToString(),
            voucher.JournalEntryId,
            voucher.PostedAtUtc,
            Convert.ToBase64String(voucher.RowVersion),
            voucher.Lines.Select(line => new VoucherLineResponse(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private static IResult WriteFailure(
        HttpContext context,
        VoucherResult<VoucherSnapshot> result)
    {
        var code = result.Issues.Count > 0
            ? result.Issues[0].Code
            : VoucherIssueCodes.ValidationFailed;
        var detail = result.Issues.Count == 0
            ? "The Voucher operation could not be completed."
            : string.Join(" ", result.Issues.Select(issue => issue.Message));

        return result.Status switch
        {
            VoucherOperationStatus.Forbidden => PermissionDenied(context),
            VoucherOperationStatus.NotFound => ResourceNotFound(context),
            VoucherOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                code,
                "Voucher validation failed",
                detail,
                result.Issues),
            VoucherOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Concurrency conflict",
                detail,
                result.Issues),
            VoucherOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Voucher state conflict",
                detail,
                result.Issues),
            _ => throw new InvalidOperationException("Unknown Voucher operation result.")
        };
    }

    private static IResult WritePostFailure(
        HttpContext context,
        VoucherResult<VoucherPostOutcomeSnapshot> result)
    {
        var code = result.Issues.Count > 0
            ? result.Issues[0].Code
            : VoucherIssueCodes.ValidationFailed;
        var detail = result.Issues.Count == 0
            ? "The Voucher posting operation could not be completed."
            : string.Join(" ", result.Issues.Select(issue => issue.Message));

        return result.Status switch
        {
            VoucherOperationStatus.Forbidden => PermissionDenied(context),
            VoucherOperationStatus.NotFound => ResourceNotFound(context),
            VoucherOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                code,
                "Voucher posting validation failed",
                detail,
                result.Issues),
            VoucherOperationStatus.PeriodLocked => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Posting period locked",
                detail,
                result.Issues),
            VoucherOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Concurrency conflict",
                detail,
                result.Issues),
            VoucherOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Voucher posting conflict",
                detail,
                result.Issues),
            _ => throw new InvalidOperationException("Unknown Voucher posting result.")
        };
    }

    private static IResult WriteReversalFailure(
        HttpContext context,
        VoucherResult<VoucherReversalOutcomeSnapshot> result)
    {
        var code = result.Issues.Count > 0
            ? result.Issues[0].Code
            : VoucherIssueCodes.ValidationFailed;
        var detail = result.Issues.Count == 0
            ? "The Voucher reversal operation could not be completed."
            : string.Join(" ", result.Issues.Select(issue => issue.Message));

        return result.Status switch
        {
            VoucherOperationStatus.Forbidden => PermissionDenied(context),
            VoucherOperationStatus.NotFound => ResourceNotFound(context),
            VoucherOperationStatus.ValidationFailed => Problem(
                context,
                StatusCodes.Status400BadRequest,
                code,
                "Voucher reversal validation failed",
                detail,
                result.Issues),
            VoucherOperationStatus.PeriodLocked => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Reversal period locked",
                detail,
                result.Issues),
            VoucherOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Concurrency conflict",
                detail,
                result.Issues),
            VoucherOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                code,
                "Voucher reversal conflict",
                detail,
                result.Issues),
            _ => throw new InvalidOperationException(
                "Unknown Voucher reversal result.")
        };
    }

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out VoucherActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new VoucherActor(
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
            VoucherIssueCodes.ResourceNotFound,
            "Voucher not found",
            "The Voucher is not available in the authenticated company.");

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<VoucherIssue> issues) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            issues.Count > 0 ? issues[0].Code : VoucherIssueCodes.ValidationFailed,
            "Validation failed",
            string.Join(" ", issues.Select(issue => issue.Message)),
            issues);

    private static IResult Problem(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string detail,
        IReadOnlyList<VoucherIssue>? issues = null) =>
        ApiProblemResults.Create(
            context,
            statusCode,
            code,
            title,
            detail,
            issues?.Select(issue => new
            {
                issue.Code,
                issue.Message,
                issue.LineNo
            }).ToArray());
}
