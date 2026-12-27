using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IFixedAssetsApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<AssetCategoryResponse>> ListCategoriesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FixedAssetResponse>> ListAssetsAsync(
        CancellationToken cancellationToken = default);

    Task<FixedAssetRegisterReportResponse> GetRegisterReportAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);
}

public sealed class FixedAssetsApiClient(HttpClient httpClient) : IFixedAssetsApiClient
{
    private const string BasePath = "/api/v1/fixed-assets";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<AssetCategoryResponse>> ListCategoriesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/categories",
            cancellationToken);
        return await ReadRequiredAsync<AssetCategoryResponse[]>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<FixedAssetResponse>> ListAssetsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/assets",
            cancellationToken);
        return await ReadRequiredAsync<FixedAssetResponse[]>(response, cancellationToken);
    }

    public async Task<FixedAssetRegisterReportResponse> GetRegisterReportAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = asOfDate is null
            ? BasePath + "/register-report"
            : BasePath + "/register-report?asOfDate=" + asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<FixedAssetRegisterReportResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new FixedAssetsApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The fixed assets API returned an empty response.");
    }
}

public sealed class FixedAssetsApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Fixed assets API request failed with HTTP {(int)statusCode}.")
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
