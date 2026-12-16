using System.Diagnostics;

namespace LedgerFlow.Api.Middleware;

public static class ApiProblemResults
{
    public static IResult Create(
        HttpContext context,
        int statusCode,
        string code,
        string title,
        string? detail = null,
        object? errors = null,
        IDictionary<string, object?>? additionalExtensions = null)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        ArgumentException.ThrowIfNullOrWhiteSpace(title);

        var traceId = Activity.Current?.TraceId.ToString() ?? context.TraceIdentifier;
        var extensions = new Dictionary<string, object?>(StringComparer.Ordinal)
        {
            ["code"] = code,
            ["traceId"] = traceId,
            ["correlationId"] = context.TraceIdentifier
        };

        if (errors is not null)
        {
            extensions["errors"] = errors;
        }

        if (additionalExtensions is not null)
        {
            foreach (var (key, value) in additionalExtensions)
            {
                extensions[key] = value;
            }
        }

        return Results.Problem(
            type: $"urn:ledgerflow:problem:{code}",
            instance: context.Request.Path.Value,
            statusCode: statusCode,
            title: title,
            detail: detail,
            extensions: extensions);
    }

    public static IResult Validation(
        HttpContext context,
        IReadOnlyList<string> errors,
        string code = "VALIDATION_FAILED",
        string title = "Validation failed",
        string? detail = null) =>
        Create(
            context,
            StatusCodes.Status400BadRequest,
            code,
            title,
            detail ?? (errors.Count == 0
                ? "One or more validation errors occurred."
                : string.Join(" ", errors)),
            errors);

    public static IResult AuthenticationRequired(HttpContext context) =>
        Create(
            context,
            StatusCodes.Status401Unauthorized,
            "AUTHENTICATION_REQUIRED",
            "Authentication required",
            "A valid bearer credential is required.");
}
