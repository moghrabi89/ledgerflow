using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ITaxAdministrationApiClient
{
    Task<IReadOnlyList<TaxPeriodResponse>> ListPeriodsAsync(
        CancellationToken cancellationToken);

    Task<TaxPeriodResponse> CreatePeriodAsync(
        CreateTaxPeriodRequest request,
        CancellationToken cancellationToken);

    Task<TaxPeriodResponse> ChangePeriodStatusAsync(
        long taxPeriodId,
        ChangeTaxPeriodStatusRequest request,
        CancellationToken cancellationToken);

    Task<TaxActivationResponse?> GetActivationAsync(
        CancellationToken cancellationToken);

    Task<TaxActivationResponse> SetActivationAsync(
        SetTaxActivationRequest request,
        CancellationToken cancellationToken);

    Task<TaxSubledgerResponse> GetSubledgerAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);

    Task<TaxDocumentReversalResponse> ReverseDocumentAsync(
        long journalEntryId,
        ReverseTaxDocumentRequest request,
        CancellationToken cancellationToken);

    Task<TaxReconciliationResponse> GetReconciliationAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);
}

public sealed class TaxAdministrationApiClient(HttpClient httpClient) : ITaxAdministrationApiClient
{
    public async Task<IReadOnlyList<TaxPeriodResponse>> ListPeriodsAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/api/v1/tax/periods", cancellationToken);
        return await ReadRequiredAsync<TaxPeriodResponse[]>(response, cancellationToken);
    }

    public async Task<TaxPeriodResponse> CreatePeriodAsync(
        CreateTaxPeriodRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/tax/periods",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxPeriodResponse>(response, cancellationToken);
    }

    public async Task<TaxPeriodResponse> ChangePeriodStatusAsync(
        long taxPeriodId,
        ChangeTaxPeriodStatusRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/tax/periods/{taxPeriodId.ToString(CultureInfo.InvariantCulture)}/status",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxPeriodResponse>(response, cancellationToken);
    }

    public async Task<TaxActivationResponse?> GetActivationAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/api/v1/tax/activation", cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<TaxActivationResponse>(response, cancellationToken);
    }

    public async Task<TaxActivationResponse> SetActivationAsync(
        SetTaxActivationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            "/api/v1/tax/activation",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxActivationResponse>(response, cancellationToken);
    }

    public async Task<TaxSubledgerResponse> GetSubledgerAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/tax/subledger?fromDate=" +
            fromDate.ToString("O", CultureInfo.InvariantCulture) +
            "&toDate=" +
            toDate.ToString("O", CultureInfo.InvariantCulture),
            cancellationToken);
        return await ReadRequiredAsync<TaxSubledgerResponse>(response, cancellationToken);
    }

    public Task<TaxDocumentReversalResponse> ReverseDocumentAsync(
        long journalEntryId,
        ReverseTaxDocumentRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<TaxDocumentReversalResponse>(
                request.CommandId,
                "ReverseTaxDocument",
                "JournalEntry",
                journalEntryId,
                "tax document reversal",
                token => SendReverseDocumentAsync(journalEntryId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new TaxAdministrationOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<TaxDocumentReversalResponse> SendReverseDocumentAsync(
        long journalEntryId,
        ReverseTaxDocumentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/tax/documents/{journalEntryId.ToString(CultureInfo.InvariantCulture)}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<TaxDocumentReversalResponse>(response, cancellationToken);
    }

    public async Task<TaxReconciliationResponse> GetReconciliationAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/tax/reconciliation?fromDate=" +
            fromDate.ToString("O", CultureInfo.InvariantCulture) +
            "&toDate=" +
            toDate.ToString("O", CultureInfo.InvariantCulture),
            cancellationToken);
        return await ReadRequiredAsync<TaxReconciliationResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The tax administration API returned an empty response.");
    }

    private static async Task<Exception> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new TaxAdministrationApiException(response.StatusCode, body);
    }
}

public sealed class TaxAdministrationOutcomeUnknownException(
    Guid commandId,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public Guid CommandId { get; } = commandId;
}

public sealed class TaxAdministrationApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Tax administration API request failed with HTTP {(int)statusCode}.")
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
