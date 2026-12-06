using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.FiscalPeriods;

public static class FiscalPeriodEndpoints
{
    public static void MapFiscalPeriodEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/fiscal-years", ListFiscalYearsAsync)
            .WithTags("Fiscal Periods")
            .WithName("ListFiscalYears")
            .Produces<IReadOnlyList<FiscalYearResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized);

        endpoints.MapPost("/api/v1/fiscal-years", CreateFiscalYearAsync)
            .WithTags("Fiscal Periods")
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("CreateFiscalYear")
            .Produces<FiscalYearResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapGet("/api/v1/fiscal-years/{id:long}/periods", ListPeriodsAsync)
            .WithTags("Fiscal Periods")
            .WithName("ListAccountingPeriods")
            .Produces<IReadOnlyList<AccountingPeriodResponse>>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPost("/api/v1/fiscal-years/{id:long}/periods", GeneratePeriodsAsync)
            .WithTags("Fiscal Periods")
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("GenerateAccountingPeriods")
            .Produces<IReadOnlyList<AccountingPeriodResponse>>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/periods/{id:long}/lock", LockPeriodAsync)
            .WithTags("Fiscal Periods")
            .RequireAuthorization(PermissionKeys.PeriodsLock)
            .WithName("LockAccountingPeriod")
            .Produces<AccountingPeriodResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        endpoints.MapPost("/api/v1/periods/{id:long}/reopen", ReopenPeriodAsync)
            .WithTags("Fiscal Periods")
            .RequireAuthorization(PermissionKeys.PeriodsReopen)
            .WithName("ReopenAccountingPeriod")
            .Produces<AccountingPeriodResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> ListFiscalYearsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ListFiscalYearsAsync(actor, cancellationToken);
        return Results.Ok(result.Value!.Select(ToResponse).ToArray());
    }

    private static async Task<IResult> CreateFiscalYearAsync(
        CreateFiscalYearRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.CreateFiscalYearAsync(
            actor,
            new CreateFiscalYearCommand(
                request.Code ?? string.Empty,
                request.StartDate,
                request.EndDate,
                request.IsCurrent),
            cancellationToken);

        if (result.Status == FiscalPeriodOperationStatus.Success && result.Value is not null)
        {
            var response = ToResponse(result.Value);
            return Results.Created($"/api/v1/fiscal-years/{response.Id}", response);
        }

        return WriteFailure(httpContext, result.Status, result.Errors, "FISCAL_YEAR_CONFLICT");
    }

    private static async Task<IResult> ListPeriodsAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.ListPeriodsAsync(actor, id, cancellationToken);
        return result.Status switch
        {
            FiscalPeriodOperationStatus.Success when result.Value is not null =>
                Results.Ok(result.Value.Select(ToResponse).ToArray()),
            FiscalPeriodOperationStatus.NotFound => ResourceNotFound(
                httpContext,
                "Fiscal year not found"),
            _ => throw new InvalidOperationException("Unknown fiscal-period list result.")
        };
    }

    private static async Task<IResult> GeneratePeriodsAsync(
        long id,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        if (!TryActor(principal, httpContext, timeProvider, out var actor))
        {
            return AuthenticationRequired(httpContext);
        }

        var result = await service.GeneratePeriodsAsync(actor, id, cancellationToken);
        if (result.Status == FiscalPeriodOperationStatus.Success && result.Value is not null)
        {
            return Results.Created(
                $"/api/v1/fiscal-years/{id}/periods",
                result.Value.Select(ToResponse).ToArray());
        }

        return WriteFailure(httpContext, result.Status, result.Errors, "FISCAL_PERIOD_CONFLICT");
    }

    private static Task<IResult> LockPeriodAsync(
        long id,
        PeriodStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangePeriodStateAsync(
            id,
            true,
            request,
            principal,
            httpContext,
            service,
            timeProvider,
            cancellationToken);

    private static Task<IResult> ReopenPeriodAsync(
        long id,
        PeriodStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken) =>
        ChangePeriodStateAsync(
            id,
            false,
            request,
            principal,
            httpContext,
            service,
            timeProvider,
            cancellationToken);

    private static async Task<IResult> ChangePeriodStateAsync(
        long id,
        bool lockPeriod,
        PeriodStateChangeRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        FiscalPeriodService service,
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
                ["RowVersion must be a valid Base64 SQL Server rowversion token."]);
        }

        var result = lockPeriod
            ? await service.LockPeriodAsync(
                actor,
                id,
                rowVersion,
                request.Reason ?? string.Empty,
                cancellationToken)
            : await service.ReopenPeriodAsync(
                actor,
                id,
                rowVersion,
                request.Reason ?? string.Empty,
                cancellationToken);

        if (result.Status == FiscalPeriodOperationStatus.Success && result.Value is not null)
        {
            return Results.Ok(ToResponse(result.Value));
        }

        return WriteFailure(httpContext, result.Status, result.Errors, "PERIOD_STATE_CONFLICT");
    }

    private static FiscalYearResponse ToResponse(FiscalYearSnapshot year) =>
        new(
            year.Id,
            year.Code,
            year.StartDate,
            year.EndDate,
            year.Status.ToString(),
            year.IsCurrent,
            Convert.ToBase64String(year.RowVersion));

    private static AccountingPeriodResponse ToResponse(AccountingPeriodSnapshot period) =>
        new(
            period.Id,
            period.FiscalYearId,
            period.PeriodNo,
            period.Name,
            period.StartDate,
            period.EndDate,
            period.Status.ToString(),
            period.LockedAtUtc,
            period.LockedByUserId,
            period.LockReason,
            Convert.ToBase64String(period.RowVersion));

    private static IResult WriteFailure(
        HttpContext context,
        FiscalPeriodOperationStatus status,
        IReadOnlyList<string> errors,
        string conflictCode) =>
        status switch
        {
            FiscalPeriodOperationStatus.Forbidden => PermissionDenied(context),
            FiscalPeriodOperationStatus.NotFound => ResourceNotFound(context, "Fiscal resource not found"),
            FiscalPeriodOperationStatus.ValidationFailed => ValidationFailed(context, errors),
            FiscalPeriodOperationStatus.ConcurrencyConflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "The fiscal resource changed after it was loaded. Reload it and retry."),
            FiscalPeriodOperationStatus.Conflict => Problem(
                context,
                StatusCodes.Status409Conflict,
                conflictCode,
                "Fiscal state conflict",
                string.Join(" ", errors)),
            _ => throw new InvalidOperationException("Unknown fiscal-period operation result.")
        };

    private static bool TryActor(
        ClaimsPrincipal principal,
        HttpContext context,
        TimeProvider timeProvider,
        out FiscalPeriodActor actor)
    {
        actor = default!;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        if (!long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out var companyId) ||
            !long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out var userId))
        {
            return false;
        }

        actor = new FiscalPeriodActor(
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

    private static IResult ResourceNotFound(HttpContext context, string detail) =>
        Problem(
            context,
            StatusCodes.Status404NotFound,
            "RESOURCE_NOT_FOUND",
            "Resource not found",
            detail);

    private static IResult ValidationFailed(
        HttpContext context,
        IReadOnlyList<string> errors) =>
        Problem(
            context,
            StatusCodes.Status400BadRequest,
            "VALIDATION_FAILED",
            "Validation failed",
            string.Join(" ", errors),
            errors);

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
