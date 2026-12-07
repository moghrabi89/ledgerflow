using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed record AuditViewerQuery(
    long? BeforeId,
    long? UserId,
    string? EventType,
    string? EntityType,
    int PageSize = 100);

public interface IAuditViewerApiClient
{
    void SetAccessToken(string accessToken);

    Task<AuditEventPageResponse> QueryAsync(
        AuditViewerQuery query,
        CancellationToken cancellationToken);
}

public sealed class AuditViewerApiClient(HttpClient httpClient) : IAuditViewerApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<AuditEventPageResponse> QueryAsync(
        AuditViewerQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var parameters = new List<string>
        {
            $"pageSize={query.PageSize.ToString(CultureInfo.InvariantCulture)}"
        };

        if (query.BeforeId is { } beforeId)
        {
            parameters.Add($"beforeId={beforeId.ToString(CultureInfo.InvariantCulture)}");
        }

        if (query.UserId is { } userId)
        {
            parameters.Add($"userId={userId.ToString(CultureInfo.InvariantCulture)}");
        }

        AddTextParameter(parameters, "eventType", query.EventType);
        AddTextParameter(parameters, "entityType", query.EntityType);

        using var response = await httpClient.GetAsync(
            $"/api/v1/audit?{string.Join("&", parameters)}",
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new AuditViewerApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<AuditEventPageResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The audit API returned an empty response.");
    }

    private static void AddTextParameter(
        List<string> parameters,
        string name,
        string? value)
    {
        var normalized = value?.Trim();
        if (!string.IsNullOrEmpty(normalized))
        {
            parameters.Add($"{name}={Uri.EscapeDataString(normalized)}");
        }
    }
}

public sealed class AuditViewerApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Audit viewer API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
