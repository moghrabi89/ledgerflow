using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ISalesApiClient
{
    Task<IReadOnlyList<CustomerDocumentResponse>> ListDocumentsAsync(
        long? customerPartyId = null,
        string? status = null,
        int take = 100,
        CancellationToken cancellationToken = default);

    Task<CustomerDocumentResponse> CreateDraftAsync(
        CreateCustomerDocumentRequest request,
        CancellationToken cancellationToken = default);

    Task<CustomerDocumentResponse?> GetCustomerDocumentAsync(
        long customerDocumentId,
        CancellationToken cancellationToken);

    Task<TaxDocumentPostResponse> PostCustomerDocumentAsync(
        long customerDocumentId,
        PostCustomerDocumentRequest request,
        CancellationToken cancellationToken);

    Task<TaxDocumentReversalResponse> ReverseCustomerDocumentAsync(
        long customerDocumentId,
        ReverseCustomerDocumentRequest request,
        CancellationToken cancellationToken);

    Task<ReceivablesAgingResponse> GetReceivablesAgingAsync(
        DateOnly asOfDate,
        long? customerPartyId,
        CancellationToken cancellationToken);
}

public sealed class SalesApiClient(HttpClient httpClient) : ISalesApiClient
{
    public async Task<IReadOnlyList<CustomerDocumentResponse>> ListDocumentsAsync(
        long? customerPartyId = null,
        string? status = null,
        int take = 100,
        CancellationToken cancellationToken = default)
    {
        var query = "?take=" + Math.Clamp(take, 1, 500).ToString(CultureInfo.InvariantCulture);
        if (customerPartyId is not null)
        {
            query += "&customerPartyId=" +
                     customerPartyId.Value.ToString(CultureInfo.InvariantCulture);
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            query += "&status=" + Uri.EscapeDataString(status.Trim());
        }

        using var response = await httpClient.GetAsync(
            "/api/v1/sales/documents" + query,
            cancellationToken);
        return await ReadRequiredAsync<CustomerDocumentResponse[]>(response, cancellationToken);
    }

    public async Task<CustomerDocumentResponse> CreateDraftAsync(
        CreateCustomerDocumentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/sales/documents",
            request,
            cancellationToken);
        return await ReadRequiredAsync<CustomerDocumentResponse>(response, cancellationToken);
    }

    public async Task<CustomerDocumentResponse?> GetCustomerDocumentAsync(
        long customerDocumentId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            DocumentRoute(customerDocumentId),
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<CustomerDocumentResponse>(response, cancellationToken);
    }

    public Task<TaxDocumentPostResponse> PostCustomerDocumentAsync(
        long customerDocumentId,
        PostCustomerDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<TaxDocumentPostResponse>(
                request.CommandId,
                "PostCustomerDocument",
                "CustomerDocument",
                customerDocumentId,
                "customer document posting",
                token => SendPostCustomerDocumentAsync(customerDocumentId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new SalesOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<TaxDocumentReversalResponse> ReverseCustomerDocumentAsync(
        long customerDocumentId,
        ReverseCustomerDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<TaxDocumentReversalResponse>(
                request.CommandId,
                "ReverseCustomerDocument",
                "CustomerDocument",
                customerDocumentId,
                "customer document reversal",
                token => SendReverseCustomerDocumentAsync(customerDocumentId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new SalesOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<TaxDocumentPostResponse> SendPostCustomerDocumentAsync(
        long customerDocumentId,
        PostCustomerDocumentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            DocumentRoute(customerDocumentId) + "/post",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxDocumentPostResponse>(response, cancellationToken);
    }

    private async Task<TaxDocumentReversalResponse> SendReverseCustomerDocumentAsync(
        long customerDocumentId,
        ReverseCustomerDocumentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            DocumentRoute(customerDocumentId) + "/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxDocumentReversalResponse>(response, cancellationToken);
    }

    public async Task<ReceivablesAgingResponse> GetReceivablesAgingAsync(
        DateOnly asOfDate,
        long? customerPartyId,
        CancellationToken cancellationToken)
    {
        var query = "?asOfDate=" + asOfDate.ToString("O", CultureInfo.InvariantCulture);
        if (customerPartyId is not null)
        {
            query += "&customerPartyId=" +
                     customerPartyId.Value.ToString(CultureInfo.InvariantCulture);
        }

        using var response = await httpClient.GetAsync(
            "/api/v1/sales/aging" + query,
            cancellationToken);
        return await ReadRequiredAsync<ReceivablesAgingResponse>(response, cancellationToken);
    }

    private static string DocumentRoute(long customerDocumentId) =>
        "/api/v1/sales/documents/" +
        customerDocumentId.ToString(CultureInfo.InvariantCulture);

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The sales API returned an empty response.");
    }

    private static async Task<Exception> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new SalesApiException(response.StatusCode, body);
    }
}

public sealed class SalesOutcomeUnknownException(
    Guid commandId,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public Guid CommandId { get; } = commandId;
}

public sealed class SalesApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Sales API request failed with HTTP {(int)statusCode}.")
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
