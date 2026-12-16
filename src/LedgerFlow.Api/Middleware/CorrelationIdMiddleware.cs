using System.Text.RegularExpressions;
using Microsoft.Extensions.Primitives;

namespace LedgerFlow.Api.Middleware;

public sealed partial class CorrelationIdMiddleware
{
    public const string HeaderName = "X-Correlation-ID";

    private readonly RequestDelegate _next;
    private readonly ILogger<CorrelationIdMiddleware> _logger;

    public CorrelationIdMiddleware(RequestDelegate next, ILogger<CorrelationIdMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        var correlationId = ResolveCorrelationId(context);
        context.TraceIdentifier = correlationId;

        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        using (_logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId }))
        {
            await _next(context);
        }
    }

    private static string ResolveCorrelationId(HttpContext context)
    {
        if (context.Request.Headers.TryGetValue(HeaderName, out StringValues requested) &&
            !StringValues.IsNullOrEmpty(requested))
        {
            var candidate = requested.ToString();
            if (ValidCorrelationIdRegex().IsMatch(candidate))
            {
                return candidate;
            }
        }

        return Guid.NewGuid().ToString("D");
    }

    [GeneratedRegex("^[A-Za-z0-9\\-_]{1,64}$", RegexOptions.CultureInvariant)]
    private static partial Regex ValidCorrelationIdRegex();
}
