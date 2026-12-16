using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IFxAdministrationApiClient
{
    void SetAccessToken(string accessToken);

    Task<IReadOnlyList<CurrencyResponse>> ListCurrenciesAsync(
        CancellationToken cancellationToken);

    Task<CurrencyResponse> CreateCurrencyAsync(
        CreateCurrencyRequest request,
        CancellationToken cancellationToken);

    Task<CurrencyResponse> SetCurrencyStateAsync(
        string code,
        SetCurrencyStateRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ExchangeRateResponse>> ListExchangeRatesAsync(
        CancellationToken cancellationToken);

    Task<ExchangeRateResponse> RecordExchangeRateAsync(
        RecordExchangeRateRequest request,
        CancellationToken cancellationToken);

    Task<FxRevaluationPageResponse> ListRevaluationsAsync(
        CancellationToken cancellationToken);

    Task<FxRevaluationMutationResponse> ReverseRevaluationAsync(
        long runId,
        ReverseFxRevaluationRequest request,
        CancellationToken cancellationToken);
}

public sealed class FxAdministrationApiClient(HttpClient httpClient) : IFxAdministrationApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<IReadOnlyList<CurrencyResponse>> ListCurrenciesAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/api/v1/currencies", cancellationToken);
        return await ReadRequiredAsync<CurrencyResponse[]>(response, cancellationToken);
    }

    public async Task<CurrencyResponse> CreateCurrencyAsync(
        CreateCurrencyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/currencies",
            request,
            cancellationToken);
        return await ReadRequiredAsync<CurrencyResponse>(response, cancellationToken);
    }

    public async Task<CurrencyResponse> SetCurrencyStateAsync(
        string code,
        SetCurrencyStateRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/currencies/{Uri.EscapeDataString(code)}/state",
            request,
            cancellationToken);
        return await ReadRequiredAsync<CurrencyResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<ExchangeRateResponse>> ListExchangeRatesAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/exchange-rates?limit=200",
            cancellationToken);
        return await ReadRequiredAsync<ExchangeRateResponse[]>(response, cancellationToken);
    }

    public async Task<ExchangeRateResponse> RecordExchangeRateAsync(
        RecordExchangeRateRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/exchange-rates",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ExchangeRateResponse>(response, cancellationToken);
    }

    public async Task<FxRevaluationPageResponse> ListRevaluationsAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/fx/revaluations?pageSize=100",
            cancellationToken);
        return await ReadRequiredAsync<FxRevaluationPageResponse>(response, cancellationToken);
    }

    public Task<FxRevaluationMutationResponse> ReverseRevaluationAsync(
        long runId,
        ReverseFxRevaluationRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<FxRevaluationMutationResponse>(
                request.CommandId,
                "ReverseFxRevaluation",
                "FxRevaluationRun",
                runId,
                "FX revaluation reversal",
                token => SendReverseRevaluationAsync(runId, request, token),
                CreateExceptionAsync,
                (commandId, message, inner) => new FxAdministrationOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<FxRevaluationMutationResponse> SendReverseRevaluationAsync(
        long runId,
        ReverseFxRevaluationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/fx/revaluations/{runId}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<FxRevaluationMutationResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The FX administration API returned an empty response.");
    }

    private static async Task<Exception> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new FxAdministrationApiException(response.StatusCode, body);
    }
}

public sealed class FxAdministrationOutcomeUnknownException(
    Guid commandId,
    string message,
    Exception? innerException = null)
    : Exception(message, innerException)
{
    public Guid CommandId { get; } = commandId;
}

public sealed class FxAdministrationApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"FX administration API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
