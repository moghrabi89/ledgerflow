using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ITreasuryApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<TreasuryAccountResponse>> ListAccountsAsync(
        CancellationToken cancellationToken = default);

    Task<TreasuryCashPositionResponse> GetCashPositionAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ChequeResponse>> ListChequesAsync(
        long? treasuryAccountId = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<BankReconciliationResponse?> GetReconciliationAsync(
        long reconciliationId,
        CancellationToken cancellationToken = default);
}

public sealed class TreasuryApiClient(HttpClient httpClient) : ITreasuryApiClient
{
    private const string BasePath = "/api/v1/treasury";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<TreasuryAccountResponse>> ListAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/accounts",
            cancellationToken);
        return await ReadRequiredAsync<TreasuryAccountResponse[]>(response, cancellationToken);
    }

    public async Task<TreasuryCashPositionResponse> GetCashPositionAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = asOfDate is null
            ? BasePath + "/cash-position"
            : BasePath + "/cash-position?asOfDate=" + asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<TreasuryCashPositionResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<ChequeResponse>> ListChequesAsync(
        long? treasuryAccountId = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>();

        if (treasuryAccountId is not null)
        {
            queryParts.Add("treasuryAccountId=" + treasuryAccountId.Value.ToString(CultureInfo.InvariantCulture));
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add("status=" + Uri.EscapeDataString(status.Trim()));
        }

        var url = queryParts.Count == 0
            ? BasePath + "/cheques"
            : BasePath + "/cheques?" + string.Join("&", queryParts);

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ChequeResponse[]>(response, cancellationToken);
    }

    public async Task<BankReconciliationResponse?> GetReconciliationAsync(
        long reconciliationId,
        CancellationToken cancellationToken = default)
    {
        var url = BasePath + "/reconciliations/" + reconciliationId.ToString(CultureInfo.InvariantCulture);
        using var response = await httpClient.GetAsync(url, cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<BankReconciliationResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new TreasuryApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The treasury API returned an empty response.");
    }
}

public sealed class TreasuryApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Treasury API request failed with HTTP {(int)statusCode}.")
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
