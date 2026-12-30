using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed class IntegrationPlatformApiClient(HttpClient httpClient) : IIntegrationPlatformApiClient
{
    private const string BasePath = "/api/v1/integrations";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IntegrationRuntimeStatusResponse> GetRuntimeStatusAsync(
        string systemKey,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(systemKey);

        var url = $"{BasePath}/status/{Uri.EscapeDataString(systemKey.Trim())}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<IntegrationRuntimeStatusResponse>(response, cancellationToken);
    }

    public async Task<IntegrationOutboxResponse> GetOutboxMessageAsync(
        long outboxMessageId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(outboxMessageId, 1);

        var url = $"{BasePath}/outbox/{outboxMessageId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<IntegrationOutboxResponse>(response, cancellationToken);
    }

    public async Task<IntegrationExecutionResponse> ExecuteOutboxMessageAsync(
        long outboxMessageId,
        CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(outboxMessageId, 1);

        var url = $"{BasePath}/outbox/{outboxMessageId.ToString(CultureInfo.InvariantCulture)}/execute";
        using var response = await httpClient.PostAsync(url, content: null, cancellationToken);
        return await ReadRequiredAsync<IntegrationExecutionResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The integration platform API returned an empty response.");
    }

    private static async Task<IntegrationPlatformApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new IntegrationPlatformApiException(
            response.StatusCode,
            code,
            correlationId,
            body);
    }

    private static string? TryProblemExtension(string body, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(propertyName, out var property) &&
                   property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class IntegrationPlatformApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Integration platform API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}
