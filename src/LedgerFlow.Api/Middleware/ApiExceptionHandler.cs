using Microsoft.AspNetCore.Diagnostics;

namespace LedgerFlow.Api.Middleware;

public sealed class ApiExceptionHandler(ILogger<ApiExceptionHandler> logger) : IExceptionHandler
{
    private static readonly Action<ILogger, string, string, string, Exception?> LogUnhandledException =
        LoggerMessage.Define<string, string, string>(
            LogLevel.Error,
            new EventId(5000, "UnhandledApiException"),
            "Unhandled exception for {Method} {Path} (CorrelationId={CorrelationId}).");

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        ArgumentNullException.ThrowIfNull(exception);

        if (exception is BadHttpRequestException badHttpRequest)
        {
            var statusCode = badHttpRequest.StatusCode is >= 400 and < 500
                ? badHttpRequest.StatusCode
                : StatusCodes.Status400BadRequest;
            var code = statusCode == StatusCodes.Status400BadRequest
                ? "BAD_REQUEST"
                : $"HTTP_{statusCode}";

            var badRequestResult = ApiProblemResults.Create(
                httpContext,
                statusCode,
                code,
                "Bad request",
                "The request payload or parameters are malformed.");

            await badRequestResult.ExecuteAsync(httpContext);
            return true;
        }

        LogUnhandledException(
            logger,
            httpContext.Request.Method,
            httpContext.Request.Path.Value ?? "/",
            httpContext.TraceIdentifier,
            exception);

        var result = ApiProblemResults.Create(
            httpContext,
            StatusCodes.Status500InternalServerError,
            "INTERNAL_SERVER_ERROR",
            "An unexpected error occurred",
            "An unexpected server error occurred. Provide the correlation ID when contacting support.");

        await result.ExecuteAsync(httpContext);
        return true;
    }
}
