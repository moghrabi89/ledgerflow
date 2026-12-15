using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Api.Taxes;

public static class TaxEndpoints
{
    public static void MapTaxEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var tax = endpoints.MapGroup("/api/v1/tax").WithTags("Tax");

        tax.MapPost("/documents", PostDocumentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TaxDocumentsPost)
            .WithName("PostTaxDocument")
            .Produces<TaxDocumentPostResponse>(StatusCodes.Status201Created)
            .Produces<TaxDocumentPostResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        tax.MapPost("/documents/{journalEntryId:long}/reverse", ReverseDocumentAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TaxDocumentsReverse)
            .WithName("ReverseTaxDocument")
            .Produces<TaxDocumentReversalResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        tax.MapGet("/periods", ListPeriodsAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("ListTaxPeriods")
            .Produces<IReadOnlyList<TaxPeriodResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        tax.MapPost("/periods", CreatePeriodAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("CreateTaxPeriod")
            .Produces<TaxPeriodResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        tax.MapPost("/periods/{taxPeriodId:long}/status", ChangePeriodStatusAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TaxPeriodsManage)
            .WithName("ChangeTaxPeriodStatus")
            .Produces<TaxPeriodResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tax.MapGet("/activation", GetActivationAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("GetTaxActivation")
            .Produces<TaxActivationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        tax.MapPut("/activation", SetActivationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.TaxActivationManage)
            .WithName("SetTaxActivation")
            .Produces<TaxActivationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        tax.MapGet("/reconciliation", GetReconciliationAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("GetTaxReconciliation")
            .Produces<TaxReconciliationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        tax.MapGet("/subledger", GetSubledgerAsync)
            .RequireAuthorization(PermissionKeys.TaxReportsView)
            .WithName("GetTaxSubledger")
            .Produces<TaxSubledgerResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);
    }

    private static async Task<IResult> PostDocumentAsync(
        PostTaxDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxDocumentService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryParseName<TaxFlowDirection>(request.Direction, out var direction) ||
            !TryParseName<TaxAdjustmentKind>(request.AdjustmentKind, out var adjustmentKind) ||
            !TryParseName<TaxPricingBasis>(request.PricingBasis, out var pricingBasis))
        {
            return Problem(
                httpContext,
                StatusCodes.Status400BadRequest,
                TaxDocumentIssueCodes.ValidationFailed,
                "Validation failed",
                "Direction, AdjustmentKind and PricingBasis must be supported names.");
        }

        var command = new PostTaxDocumentCommand(
            request.CommandId,
            direction,
            adjustmentKind,
            pricingBasis,
            request.DocumentDate,
            request.PostingDate,
            request.TaxPointDate,
            request.OriginalTaxPointDate,
            request.CounterpartyAccountId,
            request.CounterpartyPartyId,
            request.ReferenceNo,
            request.Description ?? string.Empty,
            (request.Lines ?? [])
                .Select(line => new TaxDocumentLineCommand(
                    line.LineNo,
                    line.AccountId,
                    line.TaxCodeId,
                    line.Amount,
                    line.Description))
                .ToArray());

        var result = await service.PostAsync(actor, command, cancellationToken);
        if (result.Status == TaxDocumentOperationStatus.Success && result.Value is { } outcome)
        {
            var response = new TaxDocumentPostResponse(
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
                outcome.PostedAtUtc);
            return outcome.PostedAtUtc == actor.OccurredAtUtc
                ? Results.Created($"/api/v1/journals/{outcome.JournalEntryId}", response)
                : Results.Ok(response);
        }

        return DocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReverseDocumentAsync(
        long journalEntryId,
        ReverseTaxDocumentRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxDocumentService service,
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
            journalEntryId,
            new ReverseTaxDocumentCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty),
            cancellationToken);
        if (result.Status == TaxDocumentOperationStatus.Success && result.Value is { } outcome)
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

        return DocumentFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ListPeriodsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var periods = await service.ListPeriodsAsync(actor.CompanyId, cancellationToken);
        return Results.Ok(periods.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreatePeriodAsync(
        CreateTaxPeriodRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.CreatePeriodAsync(
            actor,
            new CreateTaxPeriodCommand(request.StartDate, request.EndDate),
            cancellationToken);
        return result.Status == TaxComplianceOperationStatus.Success && result.Value is { } period
            ? Results.Created($"/api/v1/tax/periods/{period.Id}", ToResponse(period))
            : ComplianceFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ChangePeriodStatusAsync(
        long taxPeriodId,
        ChangeTaxPeriodStatusRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        if (!TryParseName<TaxPeriodStatus>(request.Status, out var status))
        {
            return Problem(
                httpContext,
                StatusCodes.Status400BadRequest,
                TaxComplianceIssueCodes.ValidationFailed,
                "Validation failed",
                "Status must be Open, Closed or Filed.");
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return InvalidRowVersion(httpContext);
        }

        var result = await service.ChangePeriodStatusAsync(
            actor,
            taxPeriodId,
            new ChangeTaxPeriodStatusCommand(status, rowVersion, request.Reason ?? string.Empty),
            cancellationToken);
        return result.Status == TaxComplianceOperationStatus.Success && result.Value is { } period
            ? Results.Ok(ToResponse(period))
            : ComplianceFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetActivationAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var activation = await service.GetActivationAsync(actor.CompanyId, cancellationToken);
        return activation is null
            ? Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                TaxComplianceIssueCodes.ResourceNotFound,
                "Resource not found",
                "No tax regime activation is recorded for the company.")
            : Results.Ok(ToResponse(activation));
    }

    private static async Task<IResult> SetActivationAsync(
        SetTaxActivationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        byte[]? rowVersion = null;
        if (request.RowVersion is not null)
        {
            if (!TryDecodeRowVersion(request.RowVersion, out var decoded))
            {
                return InvalidRowVersion(httpContext);
            }

            rowVersion = decoded;
        }

        var result = await service.SetActivationAsync(
            actor,
            new SetTaxActivationCommand(
                request.IsActive,
                request.AuthorityReference ?? string.Empty,
                request.AuthorityVerifiedOn,
                request.ProfessionalReviewReference ?? string.Empty,
                request.ReviewValidUntil,
                rowVersion,
                request.Reason ?? string.Empty),
            cancellationToken);
        return result.Status == TaxComplianceOperationStatus.Success && result.Value is { } activation
            ? Results.Ok(ToResponse(activation))
            : ComplianceFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> GetSubledgerAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetSubledgerAsync(actor.CompanyId, fromDate, toDate, cancellationToken);
        if (result.Status != TaxComplianceOperationStatus.Success || result.Value is not { } summary)
        {
            return ComplianceFailure(httpContext, result.Status, result.Issues);
        }

        return Results.Ok(new TaxSubledgerResponse(
            summary.FromDate,
            summary.ToDate,
            summary.CurrencyCode,
            summary.OutputTax,
            summary.RecoverableInputTax,
            summary.NonRecoverableInputTax,
            summary.NetTaxPayable,
            summary.CodeTotals
                .Select(total => new TaxSubledgerCodeTotalResponse(
                    total.TaxCode,
                    total.Direction.ToString(),
                    total.Treatment.ToString(),
                    total.EntryCount,
                    total.NetAmount,
                    total.TaxAmount,
                    total.RecoverableTaxAmount,
                    total.NonRecoverableTaxAmount))
                .ToArray(),
            summary.Lines
                .Select(line => new TaxSubledgerLineResponse(
                    line.Entry.TaxFactId,
                    line.Entry.JournalEntryId,
                    line.Entry.JournalNo,
                    line.Entry.PostingDate,
                    line.Entry.TaxPointDate,
                    line.Entry.TaxCode,
                    line.Entry.Direction.ToString(),
                    line.Entry.Treatment.ToString(),
                    line.Entry.AdjustmentKind.ToString(),
                    line.Entry.IsReversal,
                    line.EffectSign,
                    line.SignedNetAmount,
                    line.SignedTaxAmount,
                    line.SignedRecoverableTaxAmount,
                    line.SignedNonRecoverableTaxAmount))
                .ToArray()));
    }

    private static async Task<IResult> GetReconciliationAsync(
        DateOnly fromDate,
        DateOnly toDate,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        TaxComplianceService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetReconciliationAsync(actor.CompanyId, fromDate, toDate, cancellationToken);
        if (result.Status != TaxComplianceOperationStatus.Success || result.Value is not { } report)
        {
            return ComplianceFailure(httpContext, result.Status, result.Issues);
        }

        return Results.Ok(new TaxReconciliationResponse(
            report.FromDate,
            report.ToDate,
            report.IsBalanced,
            report.Accounts
                .Select(account => new TaxReconciliationAccountResponse(
                    account.AccountId,
                    account.AccountCode,
                    account.ExpectedNetDebit,
                    account.LedgerNetDebit,
                    account.Difference,
                    account.IsBalanced))
                .ToArray()));
    }

    private static IResult DocumentFailure(
        HttpContext context,
        TaxDocumentOperationStatus status,
        IReadOnlyList<TaxDocumentIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : TaxDocumentIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            TaxDocumentOperationStatus.NotFound => Problem(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            TaxDocumentOperationStatus.ValidationFailed => Problem(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            TaxDocumentOperationStatus.PeriodLocked => Problem(
                context, StatusCodes.Status423Locked, code, "Period locked", detail, errors),
            TaxDocumentOperationStatus.CommandConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Command conflict", detail, errors),
            TaxDocumentOperationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown tax document failure.")
        };
    }

    private static IResult ComplianceFailure(
        HttpContext context,
        TaxComplianceOperationStatus status,
        IReadOnlyList<TaxComplianceIssue> issues)
    {
        var code = issues.Count > 0 ? issues[0].Code : TaxComplianceIssueCodes.ValidationFailed;
        var detail = string.Join(" ", issues.Select(issue => issue.Message));
        var errors = issues.Select(issue => issue.Message).ToArray();
        return status switch
        {
            TaxComplianceOperationStatus.NotFound => Problem(
                context, StatusCodes.Status404NotFound, code, "Resource not found", detail, errors),
            TaxComplianceOperationStatus.ValidationFailed => Problem(
                context, StatusCodes.Status400BadRequest, code, "Validation failed", detail, errors),
            TaxComplianceOperationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Lifecycle conflict", detail, errors),
            TaxComplianceOperationStatus.ConcurrencyConflict => Problem(
                context, StatusCodes.Status409Conflict, code, "Concurrency conflict", detail, errors),
            _ => throw new InvalidOperationException("Unknown tax compliance failure.")
        };
    }

    private static TaxPeriodResponse ToResponse(TaxPeriodSnapshot period) =>
        new(
            period.Id,
            period.StartDate,
            period.EndDate,
            period.Status.ToString(),
            period.StatusChangedByUserId,
            period.StatusChangedAtUtc,
            period.StatusReason,
            Convert.ToBase64String(period.RowVersion));

    private static TaxActivationResponse ToResponse(TaxActivationSnapshot activation) =>
        new(
            activation.IsActive,
            activation.AuthorityReference,
            activation.AuthorityVerifiedOn,
            activation.ProfessionalReviewReference,
            activation.ReviewValidUntil,
            activation.UpdatedByUserId,
            activation.UpdatedAtUtc,
            Convert.ToBase64String(activation.RowVersion));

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
        out TaxDocumentActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new TaxDocumentActor(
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
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            TaxComplianceIssueCodes.ValidationFailed,
            "Validation failed",
            "RowVersion must be a valid Base64 SQL Server rowversion token.");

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
        IReadOnlyList<string>? errors = null)
    {
        var extensions = new Dictionary<string, object?>
        {
            ["code"] = code,
            ["traceId"] = context.TraceIdentifier
        };
        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        return Results.Problem(
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }
}
