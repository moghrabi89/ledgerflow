using System.Globalization;
using System.Security.Claims;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;

namespace LedgerFlow.Api.Foundation;

public static class CompanyEndpoints
{
    public static void MapCompanyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);

        endpoints.MapGet("/api/v1/company", GetCompanyAsync)
            .WithTags("Company")
            .WithName("CompanyProfile")
            .Produces<CompanyResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapGet("/api/v1/company/settings", GetSettingsAsync)
            .WithTags("Company")
            .WithName("CompanySettings")
            .Produces<CompanySettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status404NotFound);

        endpoints.MapPut("/api/v1/company/settings", UpdateSettingsAsync)
            .WithTags("Company")
            .RequireAuthorization(PermissionKeys.SettingsManage)
            .WithName("UpdateCompanySettings")
            .Produces<CompanySettingsResponse>(StatusCodes.Status200OK)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);
    }

    private static async Task<IResult> GetCompanyAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CompanySettingsService service,
        CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(principal, out var companyId, out _))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var company = await service.GetCompanyAsync(companyId, cancellationToken);
        return company is null
            ? Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Company not found",
                "The authenticated company is not available.")
            : Results.Ok(ToResponse(company));
    }

    private static async Task<IResult> GetSettingsAsync(
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CompanySettingsService service,
        CancellationToken cancellationToken)
    {
        if (!TryGetIdentity(principal, out var companyId, out _))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        var companySettings = await service.GetSettingsAsync(companyId, cancellationToken);
        return companySettings is null
            ? Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Company settings not found",
                "Settings for the authenticated company are not available.")
            : Results.Ok(ToResponse(companySettings));
    }

    private static async Task<IResult> UpdateSettingsAsync(
        UpdateCompanySettingsRequest request,
        ClaimsPrincipal principal,
        HttpContext httpContext,
        CompanySettingsService service,
        TimeProvider timeProvider,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (!TryGetIdentity(principal, out var companyId, out var userId))
        {
            return Problem(
                httpContext,
                StatusCodes.Status401Unauthorized,
                "AUTHENTICATION_REQUIRED",
                "Authentication required",
                "A valid bearer credential is required.");
        }

        if (!TryDecodeRowVersion(request.RowVersion, out var rowVersion))
        {
            return Problem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "VALIDATION_FAILED",
                "Validation failed",
                "RowVersion must be a valid Base64 SQL Server rowversion token.");
        }

        var actor = new CompanySettingsActor(
            companyId,
            userId,
            principal.FindAll(LedgerFlowClaimTypes.Permission)
                .Select(claim => claim.Value)
                .ToHashSet(StringComparer.Ordinal),
            CorrelationId(httpContext),
            timeProvider.GetUtcNow().UtcDateTime);

        var result = await service.UpdateSettingsAsync(
            actor,
            new UpdateCompanySettingsCommand(
                request.DefaultFiscalStartMonth,
                request.DefaultFiscalStartDay,
                request.RetentionYears,
                request.LegalHoldEnabled,
                request.AllowSoftClose,
                request.RequireReversalReason,
                request.TimeZoneId ?? string.Empty,
                rowVersion,
                request.ReportHeaderEn,
                request.ReportHeaderAr,
                request.ReportLogoAssetName),
            cancellationToken);

        return result.Status switch
        {
            CompanySettingsUpdateStatus.Updated when result.Settings is not null =>
                Results.Ok(ToResponse(result.Settings)),
            CompanySettingsUpdateStatus.NotFound => Problem(
                httpContext,
                StatusCodes.Status404NotFound,
                "RESOURCE_NOT_FOUND",
                "Company settings not found",
                "Settings for the authenticated company are not available."),
            CompanySettingsUpdateStatus.Forbidden => Problem(
                httpContext,
                StatusCodes.Status403Forbidden,
                "PERMISSION_DENIED",
                "Permission denied",
                "The authenticated user is not permitted to update company settings."),
            CompanySettingsUpdateStatus.ConcurrencyConflict => Problem(
                httpContext,
                StatusCodes.Status409Conflict,
                "CONCURRENCY_CONFLICT",
                "Concurrency conflict",
                "Company settings changed after they were loaded. Reload the current settings and retry."),
            CompanySettingsUpdateStatus.ValidationFailed => Problem(
                httpContext,
                StatusCodes.Status400BadRequest,
                "VALIDATION_FAILED",
                "Validation failed",
                string.Join(" ", result.ValidationErrors),
                result.ValidationErrors),
            _ => throw new InvalidOperationException("Unknown company settings update result.")
        };
    }

    private static CompanyResponse ToResponse(CompanyProfileSnapshot company) =>
        new(
            company.Id,
            company.Code,
            company.NameEn,
            company.NameAr,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            company.IsActive,
            Convert.ToBase64String(company.RowVersion));

    private static CompanySettingsResponse ToResponse(CompanySettingsSnapshot settings) =>
        new(
            settings.DefaultFiscalStartMonth,
            settings.DefaultFiscalStartDay,
            settings.RetentionYears,
            settings.LegalHoldEnabled,
            settings.AllowSoftClose,
            settings.RequireReversalReason,
            settings.TimeZoneId,
            Convert.ToBase64String(settings.RowVersion),
            settings.ReportHeaderEn,
            settings.ReportHeaderAr,
            settings.ReportLogoAssetName);

    private static bool TryGetIdentity(
        ClaimsPrincipal principal,
        out long companyId,
        out long userId)
    {
        companyId = 0;
        userId = 0;

        var companyValue = principal.FindFirst(LedgerFlowClaimTypes.CompanyId)?.Value;
        var userValue = principal.FindFirst(ClaimTypes.NameIdentifier)?.Value;

        return long.TryParse(companyValue, NumberStyles.None, CultureInfo.InvariantCulture, out companyId) &&
               long.TryParse(userValue, NumberStyles.None, CultureInfo.InvariantCulture, out userId);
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
