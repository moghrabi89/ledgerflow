using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IInventoryApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<InventoryItemResponse>> ListItemsAsync(
        CancellationToken cancellationToken = default);

    Task<InventoryItemResponse> CreateItemAsync(
        CreateInventoryItemRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<WarehouseResponse>> ListWarehousesAsync(
        CancellationToken cancellationToken = default);

    Task<ValuationPolicyResponse?> GetActiveValuationPolicyAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<InventoryValuationReportResponse> GetValuationReportAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);
}

public sealed class InventoryApiClient(HttpClient httpClient) : IInventoryApiClient
{
    private const string BasePath = "/api/v1/inventory";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<InventoryItemResponse>> ListItemsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/items",
            cancellationToken);
        return await ReadRequiredAsync<InventoryItemResponse[]>(response, cancellationToken);
    }

    public async Task<InventoryItemResponse> CreateItemAsync(
        CreateInventoryItemRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            BasePath + "/items",
            request,
            cancellationToken);
        return await ReadRequiredAsync<InventoryItemResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<WarehouseResponse>> ListWarehousesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/warehouses",
            cancellationToken);
        return await ReadRequiredAsync<WarehouseResponse[]>(response, cancellationToken);
    }

    public async Task<ValuationPolicyResponse?> GetActiveValuationPolicyAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = asOfDate is null
            ? BasePath + "/valuation-policy"
            : BasePath + "/valuation-policy?asOfDate=" + asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var response = await httpClient.GetAsync(url, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<ValuationPolicyResponse>(response, cancellationToken);
    }

    public async Task<InventoryValuationReportResponse> GetValuationReportAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = asOfDate is null
            ? BasePath + "/valuation-report"
            : BasePath + "/valuation-report?asOfDate=" + asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<InventoryValuationReportResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new InventoryApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The inventory API returned an empty response.");
    }
}

public sealed class InventoryApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Inventory API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;

    public string? ProblemCode
    {
        get
        {
            try
            {
                using var document = JsonDocument.Parse(ResponseBody);
                return document.RootElement.TryGetProperty("code", out var code)
                    ? code.GetString()
                    : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
