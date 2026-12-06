using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IFiscalPeriodsApiClient
{
    void SetAccessToken(string accessToken);

    Task<IReadOnlyList<FiscalYearResponse>> ListFiscalYearsAsync(
        CancellationToken cancellationToken);

    Task<FiscalYearResponse> CreateFiscalYearAsync(
        CreateFiscalYearRequest request,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingPeriodResponse>> ListPeriodsAsync(
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingPeriodResponse>> GeneratePeriodsAsync(
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<AccountingPeriodResponse> LockPeriodAsync(
        long periodId,
        string rowVersion,
        string reason,
        CancellationToken cancellationToken);

    Task<AccountingPeriodResponse> ReopenPeriodAsync(
        long periodId,
        string rowVersion,
        string reason,
        CancellationToken cancellationToken);
}

public sealed class FiscalPeriodsApiClient(HttpClient httpClient) : IFiscalPeriodsApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<IReadOnlyList<FiscalYearResponse>> ListFiscalYearsAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/fiscal-years",
            cancellationToken);
        return await ReadRequiredAsync<FiscalYearResponse[]>(response, cancellationToken);
    }

    public async Task<FiscalYearResponse> CreateFiscalYearAsync(
        CreateFiscalYearRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/fiscal-years",
            request,
            cancellationToken);
        return await ReadRequiredAsync<FiscalYearResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountingPeriodResponse>> ListPeriodsAsync(
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/fiscal-years/{fiscalYearId}/periods",
            cancellationToken);
        return await ReadRequiredAsync<AccountingPeriodResponse[]>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountingPeriodResponse>> GeneratePeriodsAsync(
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"/api/v1/fiscal-years/{fiscalYearId}/periods",
            null,
            cancellationToken);
        return await ReadRequiredAsync<AccountingPeriodResponse[]>(response, cancellationToken);
    }

    public async Task<AccountingPeriodResponse> LockPeriodAsync(
        long periodId,
        string rowVersion,
        string reason,
        CancellationToken cancellationToken) =>
        await ChangeStateAsync(
            periodId,
            "lock",
            rowVersion,
            reason,
            cancellationToken);

    public async Task<AccountingPeriodResponse> ReopenPeriodAsync(
        long periodId,
        string rowVersion,
        string reason,
        CancellationToken cancellationToken) =>
        await ChangeStateAsync(
            periodId,
            "reopen",
            rowVersion,
            reason,
            cancellationToken);

    private async Task<AccountingPeriodResponse> ChangeStateAsync(
        long periodId,
        string action,
        string rowVersion,
        string reason,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/periods/{periodId}/{action}",
            new PeriodStateChangeRequest(rowVersion, reason),
            cancellationToken);
        return await ReadRequiredAsync<AccountingPeriodResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new FiscalPeriodApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The fiscal-period API returned an empty response.");
    }
}

public sealed class FiscalPeriodApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Fiscal-period API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
