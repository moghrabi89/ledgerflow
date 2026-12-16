using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPurchasingApiClient
{
    Task<SupplierDocumentResponse?> GetSupplierDocumentAsync(
        long supplierDocumentId,
        CancellationToken cancellationToken);

    Task<TaxDocumentPostResponse> PostSupplierDocumentAsync(
        long supplierDocumentId,
        PostSupplierDocumentRequest request,
        CancellationToken cancellationToken);

    Task<TaxDocumentReversalResponse> ReverseSupplierDocumentAsync(
        long supplierDocumentId,
        ReverseSupplierDocumentRequest request,
        CancellationToken cancellationToken);

    Task<PayablesAgingResponse> GetPayablesAgingAsync(
        DateOnly asOfDate,
        long? supplierPartyId,
        CancellationToken cancellationToken);
}

public sealed class PurchasingApiClient(HttpClient httpClient) : IPurchasingApiClient
{
    public async Task<SupplierDocumentResponse?> GetSupplierDocumentAsync(
        long supplierDocumentId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            DocumentRoute(supplierDocumentId),
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<SupplierDocumentResponse>(response, cancellationToken);
    }

    public async Task<TaxDocumentPostResponse> PostSupplierDocumentAsync(
        long supplierDocumentId,
        PostSupplierDocumentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            DocumentRoute(supplierDocumentId) + "/post",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxDocumentPostResponse>(response, cancellationToken);
    }

    public async Task<TaxDocumentReversalResponse> ReverseSupplierDocumentAsync(
        long supplierDocumentId,
        ReverseSupplierDocumentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            DocumentRoute(supplierDocumentId) + "/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxDocumentReversalResponse>(response, cancellationToken);
    }

    public async Task<PayablesAgingResponse> GetPayablesAgingAsync(
        DateOnly asOfDate,
        long? supplierPartyId,
        CancellationToken cancellationToken)
    {
        var query = "?asOfDate=" + asOfDate.ToString("O", CultureInfo.InvariantCulture);
        if (supplierPartyId is not null)
        {
            query += "&supplierPartyId=" +
                     supplierPartyId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var response = await httpClient.GetAsync(
            "/api/v1/purchasing/payables/aging" + query,
            cancellationToken);
        return await ReadRequiredAsync<PayablesAgingResponse>(response, cancellationToken);
    }

    private static string DocumentRoute(long supplierDocumentId) =>
        "/api/v1/purchasing/supplier-documents/" +
        supplierDocumentId.ToString(CultureInfo.InvariantCulture);

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new PurchasingApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The purchasing API returned an empty response.");
    }
}

public sealed class PurchasingApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Purchasing API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;

    public string? ProblemCode
    {
        get
        {
            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(ResponseBody);
                return document.RootElement.TryGetProperty("code", out var code)
                    ? code.GetString()
                    : null;
            }
            catch (System.Text.Json.JsonException)
            {
                return null;
            }
        }
    }
}
