using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Operations;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Api.Currencies;

public static class CurrencyFxEndpoints
{
    public static void MapCurrencyFxEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        var currencies = endpoints.MapGroup("/api/v1/currencies").WithTags("Currencies");
        currencies.MapGet("", ListCurrenciesAsync)
            .RequireAuthorization(PermissionKeys.CurrenciesView)
            .WithName("ListCurrencies")
            .Produces<IReadOnlyList<CurrencyResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        currencies.MapPost("", CreateCurrencyAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.CurrenciesManage)
            .WithName("CreateCurrency")
            .Produces<CurrencyResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        currencies.MapPut("/{code}/state", SetCurrencyStateAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.CurrenciesManage)
            .WithName("SetCurrencyState")
            .Produces<CurrencyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var rates = endpoints.MapGroup("/api/v1/exchange-rates").WithTags("Currencies");
        rates.MapGet("", ListExchangeRatesAsync)
            .RequireAuthorization(PermissionKeys.CurrenciesView)
            .WithName("ListExchangeRates")
            .Produces<IReadOnlyList<ExchangeRateResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        rates.MapPost("", RecordExchangeRateAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.CurrenciesManage)
            .WithName("RecordExchangeRate")
            .Produces<ExchangeRateResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        var revaluations = endpoints.MapGroup("/api/v1/fx/revaluations").WithTags("FX Revaluation");
        revaluations.MapGet("", ListRevaluationsAsync)
            .RequireAuthorization(PermissionKeys.FxRevaluationView)
            .WithName("ListFxRevaluations")
            .Produces<FxRevaluationPageResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden);

        revaluations.MapGet("/{runId:long}", GetRevaluationAsync)
            .RequireAuthorization(PermissionKeys.FxRevaluationView)
            .WithName("GetFxRevaluation")
            .Produces<FxRevaluationRunResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound);

        revaluations.MapPost("", PostRevaluationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FxRevaluationPost)
            .WithName("PostFxRevaluation")
            .Produces<FxRevaluationMutationResponse>(StatusCodes.Status201Created)
            .Produces<FxRevaluationMutationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);

        revaluations.MapPost("/{runId:long}/reverse", ReverseRevaluationAsync)
            .WithMetadata(FinancialWriteMetadata.Instance)
            .RequireAuthorization(PermissionKeys.FxRevaluationReverse)
            .WithName("ReverseFxRevaluation")
            .Produces<FxRevaluationMutationResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status423Locked);
    }

    private static async Task<IResult> ListCurrenciesAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ListCurrenciesAsync(actor, cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Ok(result.Value.Select(ToResponse).ToArray()),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            _ => throw new InvalidOperationException("Unknown currency-list result.")
        };
    }

    private static async Task<IResult> CreateCurrencyAsync(
        CreateCurrencyRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.CreateCurrencyAsync(
            actor,
            new CreateCurrencyAdministrationCommand(request.Code ?? string.Empty, request.Scale),
            cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Created("/api/v1/currencies", ToResponse(result.Value)),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            FxAdministrationStatus.Conflict => Conflict(httpContext, result.Issues),
            FxAdministrationStatus.NotFound => NotFound(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown currency-create result.")
        };
    }

    private static async Task<IResult> SetCurrencyStateAsync(
        string code,
        SetCurrencyStateRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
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
                [new FxAdministrationIssue(
                    "VALIDATION_FAILED",
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.SetCurrencyStateAsync(
            actor,
            new SetCurrencyStateAdministrationCommand(
                code,
                request.IsActive,
                rowVersion),
            cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Ok(ToResponse(result.Value)),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            FxAdministrationStatus.NotFound => NotFound(httpContext, result.Issues),
            FxAdministrationStatus.ConcurrencyConflict => Concurrency(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown currency-state result.")
        };
    }

    private static async Task<IResult> ListExchangeRatesAsync(
        string? transactionCurrencyCode,
        DateOnly? effectiveFrom,
        DateOnly? effectiveTo,
        int? limit,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ListExchangeRatesAsync(
            actor,
            transactionCurrencyCode,
            effectiveFrom,
            effectiveTo,
            limit ?? 200,
            cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Ok(result.Value.Select(ToResponse).ToArray()),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown exchange-rate query result.")
        };
    }

    private static async Task<IResult> RecordExchangeRateAsync(
        RecordExchangeRateRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.RecordExchangeRateAsync(
            actor,
            new RecordExchangeRateAdministrationCommand(
                new ExchangeRateQuote(
                    request.TransactionCurrencyCode ?? string.Empty,
                    request.BaseCurrencyCode ?? string.Empty,
                    request.Rate,
                    request.EffectiveDate,
                    request.Source ?? string.Empty,
                    request.SourceReference)),
            cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                result.Value.CreatedAtUtc == actor.OccurredAtUtc
                    ? Results.Created("/api/v1/exchange-rates", ToResponse(result.Value))
                    : Results.Ok(ToResponse(result.Value)),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            FxAdministrationStatus.Conflict => Conflict(httpContext, result.Issues),
            FxAdministrationStatus.NotFound => NotFound(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown exchange-rate write result.")
        };
    }

    private static async Task<IResult> ListRevaluationsAsync(
        long? beforeId,
        int? pageSize,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ListRevaluationRunsAsync(
            actor,
            beforeId,
            pageSize ?? 100,
            cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Ok(new FxRevaluationPageResponse(
                    result.Value.Items.Select(ToResponse).ToArray(),
                    result.Value.NextBeforeId)),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown FX-revaluation list result.")
        };
    }

    private static async Task<IResult> GetRevaluationAsync(
        long runId,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GetRevaluationRunAsync(actor, runId, cancellationToken);
        return result.Status switch
        {
            FxAdministrationStatus.Success when result.Value is not null =>
                Results.Ok(ToResponse(result.Value)),
            FxAdministrationStatus.Forbidden => PermissionDenied(httpContext),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(httpContext, result.Issues),
            FxAdministrationStatus.NotFound => NotFound(httpContext, result.Issues),
            _ => throw new InvalidOperationException("Unknown FX-revaluation get result.")
        };
    }

    private static async Task<IResult> PostRevaluationAsync(
        PostFxRevaluationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var exposures = new List<FxRevaluationExposureCommand>(request.Exposures?.Count ?? 0);
        var parseIssues = new List<FxAdministrationIssue>();
        foreach (var exposure in request.Exposures ?? [])
        {
            if (!Enum.TryParse<FxExposureKind>(exposure.Kind, true, out var kind) ||
                !Enum.IsDefined(kind))
            {
                parseIssues.Add(new FxAdministrationIssue(
                    "VALIDATION_FAILED",
                    $"Exposure kind '{exposure.Kind}' is invalid."));
                continue;
            }

            exposures.Add(new FxRevaluationExposureCommand(
                exposure.JournalLineCurrencyFactId,
                kind,
                new CurrencyAmount(
                    (exposure.TransactionCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
                    exposure.OpenTransactionAmount),
                new CurrencyAmount(
                    (exposure.BaseCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
                    exposure.BaseCarryingAmount)));
        }

        if (parseIssues.Count > 0)
        {
            return ValidationFailed(httpContext, parseIssues);
        }

        var command = new PostFxRevaluationCommand(
            request.CommandId,
            request.RunKey ?? string.Empty,
            request.RevaluationDate,
            request.PostingDate,
            new ExchangeRateQuote(
                (request.TransactionCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
                (request.BaseCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
                request.Rate,
                request.RateEffectiveDate,
                request.RateSource ?? string.Empty,
                request.RateSourceReference),
            request.ExchangeRateRecordId,
            request.UnrealizedGainAccountId,
            request.UnrealizedLossAccountId,
            exposures);

        var result = await service.PostRevaluationAsync(actor, command, cancellationToken);
        if (result.Status == FxAdministrationStatus.Success && result.Value is not null)
        {
            var response = ToResponse(result.Value);
            return result.Value.CompletedAtUtc == actor.OccurredAtUtc
                ? Results.Created($"/api/v1/fx/revaluations/{result.Value.RunId}", response)
                : Results.Ok(response);
        }

        return RevaluationFailure(httpContext, result.Status, result.Issues);
    }

    private static async Task<IResult> ReverseRevaluationAsync(
        long runId,
        ReverseFxRevaluationRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FxAdministrationService service,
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
                [new FxAdministrationIssue(
                    "VALIDATION_FAILED",
                    "RowVersion must be a valid Base64 SQL Server rowversion token.")]);
        }

        var result = await service.ReverseRevaluationAsync(
            actor,
            runId,
            new ReverseFxRevaluationCommand(
                request.CommandId,
                request.PostingDate,
                request.Reason ?? string.Empty,
                rowVersion),
            cancellationToken);
        return result.Status == FxAdministrationStatus.Success && result.Value is not null
            ? Results.Ok(ToResponse(result.Value))
            : RevaluationFailure(httpContext, result.Status, result.Issues);
    }

    private static IResult RevaluationFailure(
        HttpContext context,
        FxAdministrationStatus status,
        IReadOnlyList<FxAdministrationIssue> issues) =>
        status switch
        {
            FxAdministrationStatus.Forbidden => PermissionDenied(context),
            FxAdministrationStatus.NotFound => NotFound(context, issues),
            FxAdministrationStatus.ValidationFailed => ValidationFailed(context, issues),
            FxAdministrationStatus.PeriodLocked => Problem(
                context, StatusCodes.Status423Locked, "PERIOD_LOCKED", "Period locked", Detail(issues)),
            FxAdministrationStatus.ConcurrencyConflict => Concurrency(context, issues),
            FxAdministrationStatus.Conflict => Conflict(context, issues),
            FxAdministrationStatus.CommandConflict => Problem(
                context, StatusCodes.Status409Conflict, "COMMAND_ID_REUSE_MISMATCH", "Command conflict", Detail(issues)),
            FxAdministrationStatus.LifecycleConflict => Problem(
                context, StatusCodes.Status409Conflict, "LIFECYCLE_CONFLICT", "Lifecycle conflict", Detail(issues)),
            _ => throw new InvalidOperationException("Unknown FX-revaluation failure.")
        };

    private static CurrencyResponse ToResponse(CurrencyAdministrationSnapshot item) =>
        new(item.Code, item.Scale, item.IsActive, Convert.ToBase64String(item.RowVersion));

    private static ExchangeRateResponse ToResponse(ExchangeRateAdministrationSnapshot item) =>
        new(
            item.Id,
            item.TransactionCurrencyCode,
            item.BaseCurrencyCode,
            item.Rate,
            item.EffectiveDate,
            item.Source,
            item.SourceReference,
            item.CreatedAtUtc,
            Convert.ToBase64String(item.RowVersion));

    private static FxRevaluationRunResponse ToResponse(FxRevaluationRunAdministrationSnapshot item) =>
        new(
            item.Id,
            item.RunKey,
            item.RevaluationDate,
            item.PostingDate,
            item.TransactionCurrencyCode,
            item.BaseCurrencyCode,
            item.Rate,
            item.RateEffectiveDate,
            item.RateSource,
            item.RateSourceReference,
            item.ExchangeRateRecordId,
            item.UnrealizedGainAccountId,
            item.UnrealizedLossAccountId,
            item.Status.ToString(),
            item.JournalEntryId,
            item.JournalNo,
            item.ReversalJournalEntryId,
            item.ReversalJournalNo,
            item.CreatedByUserId,
            item.CreatedAtUtc,
            item.ReversedByUserId,
            item.ReversedAtUtc,
            Convert.ToBase64String(item.RowVersion),
            item.Lines.Select(line => new FxRevaluationLineResponse(
                line.SourceJournalLineCurrencyFactId,
                line.ExposureKind.ToString(),
                line.OpenTransactionAmount,
                line.PriorBaseCarryingAmount,
                line.RevaluedBaseAmount,
                line.SignedGainLossAmount,
                line.IsActiveEffect)).ToArray());

    private static FxRevaluationMutationResponse ToResponse(FxRevaluationPostOutcomeSnapshot item) =>
        new(
            item.RunId,
            item.RunKey,
            item.Status.ToString(),
            item.JournalEntryId,
            item.JournalNo,
            null,
            null,
            item.PostingDate,
            item.TotalDebit,
            item.TotalCredit,
            Convert.ToBase64String(item.RowVersion));

    private static FxRevaluationMutationResponse ToResponse(FxRevaluationReversalOutcomeSnapshot item) =>
        new(
            item.RunId,
            item.RunKey,
            item.Status.ToString(),
            item.OriginalJournalEntryId,
            null,
            item.ReversalJournalEntryId,
            item.ReversalJournalNo,
            item.PostingDate,
            item.TotalDebit,
            item.TotalCredit,
            Convert.ToBase64String(item.RowVersion));

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out FxAdministrationActor actor)
    {
        actor = default!;
        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new FxAdministrationActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(context),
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

    private static Guid CorrelationId(HttpContext context) =>
        Guid.TryParse(context.TraceIdentifier, out var correlationId)
            ? correlationId
            : Guid.NewGuid();

    private static string Detail(IReadOnlyList<FxAdministrationIssue> issues) =>
        string.Join(" ", issues.Select(issue => issue.Message));

    private static IResult AuthenticationRequired(HttpContext context) =>
        Problem(context, StatusCodes.Status401Unauthorized, "AUTHENTICATION_REQUIRED", "Authentication required", "A valid bearer credential is required.");

    private static IResult PermissionDenied(HttpContext context) =>
        Problem(context, StatusCodes.Status403Forbidden, "PERMISSION_DENIED", "Permission denied", "The authenticated user is not permitted to perform this FX operation.");

    private static IResult NotFound(HttpContext context, IReadOnlyList<FxAdministrationIssue> issues) =>
        Problem(context, StatusCodes.Status404NotFound, "RESOURCE_NOT_FOUND", "Resource not found", Detail(issues));

    private static IResult ValidationFailed(HttpContext context, IReadOnlyList<FxAdministrationIssue> issues) =>
        Problem(context, StatusCodes.Status400BadRequest, "VALIDATION_FAILED", "Validation failed", Detail(issues), issues.Select(issue => issue.Message).ToArray());

    private static IResult Conflict(HttpContext context, IReadOnlyList<FxAdministrationIssue> issues) =>
        Problem(context, StatusCodes.Status409Conflict, issues.Count > 0 ? issues[0].Code : "CONFLICT", "Conflict", Detail(issues));

    private static IResult Concurrency(HttpContext context, IReadOnlyList<FxAdministrationIssue> issues) =>
        Problem(context, StatusCodes.Status409Conflict, "CONCURRENCY_CONFLICT", "Concurrency conflict", Detail(issues));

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
