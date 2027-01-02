using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPurchasingApiClient
{
    Task<IReadOnlyList<SupplierDocumentResponse>> ListDocumentsAsync(
        long? supplierPartyId = null,
        string? status = null,
        int take = 100,
        CancellationToken cancellationToken = default);

    Task<SupplierDocumentResponse> CreateDraftAsync(
        CreateSupplierDocumentRequest request,
        CancellationToken cancellationToken = default);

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
    public async Task<IReadOnlyList<SupplierDocumentResponse>> ListDocumentsAsync(
        long? supplierPartyId = null,
        string? status = null,
        int take = 100,
        CancellationToken cancellationToken = default)
    {
        var query = "?take=" + Math.Clamp(take, 1, 500).ToString(CultureInfo.InvariantCulture);
        if (supplierPartyId is not null)
        {
            query += "&supplierPartyId=" +
                     supplierPartyId.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query += "&status=" + Uri.EscapeDataString(status.Trim());
        }

        using var response = await httpClient.GetAsync(
            "/api/v1/purchasing/supplier-documents" + query,
            cancellationToken);
        return await ReadRequiredAsync<SupplierDocumentResponse[]>(response, cancellationToken);
    }

    public async Task<SupplierDocumentResponse> CreateDraftAsync(
        CreateSupplierDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/purchasing/supplier-documents",
            request,
            cancellationToken);
        return await ReadRequiredAsync<SupplierDocumentResponse>(response, cancellationToken);
    }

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

    public Task<TaxDocumentPostResponse> PostSupplierDocumentAsync(
        long supplierDocumentId,
        PostSupplierDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<TaxDocumentPostResponse>(
                request.CommandId,
                "PostSupplierDocument",
                "SupplierDocument",
                supplierDocumentId,
                "supplier document posting",
                token => SendPostSupplierDocumentAsync(supplierDocumentId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new PurchasingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<TaxDocumentReversalResponse> ReverseSupplierDocumentAsync(
        long supplierDocumentId,
        ReverseSupplierDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<TaxDocumentReversalResponse>(
                request.CommandId,
                "ReverseSupplierDocument",
                "SupplierDocument",
                supplierDocumentId,
                "supplier document reversal",
                token => SendReverseSupplierDocumentAsync(supplierDocumentId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new PurchasingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<TaxDocumentPostResponse> SendPostSupplierDocumentAsync(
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

    private async Task<TaxDocumentReversalResponse> SendReverseSupplierDocumentAsync(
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
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The purchasing API returned an empty response.");
    }

    private static async Task<Exception> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new PurchasingApiException(response.StatusCode, body);
    }
}

public sealed class PurchasingOutcomeUnknownException(
    Guid commandId,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public Guid CommandId { get; } = commandId;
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
