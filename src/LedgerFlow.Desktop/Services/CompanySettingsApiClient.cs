using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ICompanySettingsApiClient
{
    void SetAccessToken(string accessToken);

    Task<CompanyResponse> GetCompanyAsync(CancellationToken cancellationToken);

    Task<CompanySettingsResponse> GetSettingsAsync(CancellationToken cancellationToken);

    Task<CompanySettingsResponse> UpdateSettingsAsync(
        UpdateCompanySettingsRequest request,
        CancellationToken cancellationToken);
}

public sealed class CompanySettingsApiClient(HttpClient httpClient) : ICompanySettingsApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<CompanyResponse> GetCompanyAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/api/v1/company", cancellationToken);
        return await ReadRequiredAsync<CompanyResponse>(response, cancellationToken);
    }

    public async Task<CompanySettingsResponse> GetSettingsAsync(CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/company/settings",
            cancellationToken);
        return await ReadRequiredAsync<CompanySettingsResponse>(response, cancellationToken);
    }

    public async Task<CompanySettingsResponse> UpdateSettingsAsync(
        UpdateCompanySettingsRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PutAsJsonAsync(
            "/api/v1/company/settings",
            request,
            cancellationToken);
        return await ReadRequiredAsync<CompanySettingsResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new CompanySettingsApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "The company-settings API returned an empty response.");
    }
}

public sealed class CompanySettingsApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Company-settings API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
