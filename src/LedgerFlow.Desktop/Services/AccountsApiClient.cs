using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IAccountsApiClient
{
    void SetAccessToken(string accessToken);

    Task<PagedAccountResponse> SearchAsync(
        string? search,
        bool postingOnly,
        bool activeOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountTreeNodeResponse>> GetTreeAsync(CancellationToken cancellationToken);

    Task<AccountResponse> CreateAsync(
        CreateAccountRequest request,
        CancellationToken cancellationToken);

    Task<AccountResponse> UpdateAsync(
        long accountId,
        UpdateAccountRequest request,
        CancellationToken cancellationToken);

    Task<AccountResponse> DeactivateAsync(long accountId, CancellationToken cancellationToken);

    Task<AccountResponse> ReactivateAsync(long accountId, CancellationToken cancellationToken);
}

public sealed class AccountsApiClient(HttpClient httpClient) : IAccountsApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<PagedAccountResponse> SearchAsync(
        string? search,
        bool postingOnly,
        bool activeOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = new List<string>
        {
            $"postingOnly={postingOnly.ToString().ToLowerInvariant()}",
            $"activeOnly={activeOnly.ToString().ToLowerInvariant()}",
            $"page={page}",
            $"pageSize={pageSize}"
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        using var response = await httpClient.GetAsync(
            $"/api/v1/accounts?{string.Join("&", query)}",
            cancellationToken);
        return await ReadRequiredAsync<PagedAccountResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountTreeNodeResponse>> GetTreeAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync("/api/v1/accounts/tree", cancellationToken);
        return await ReadRequiredAsync<AccountTreeNodeResponse[]>(response, cancellationToken);
    }

    public async Task<AccountResponse> CreateAsync(
        CreateAccountRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/accounts",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AccountResponse>(response, cancellationToken);
    }

    public async Task<AccountResponse> UpdateAsync(
        long accountId,
        UpdateAccountRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/accounts/{accountId}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AccountResponse>(response, cancellationToken);
    }

    public async Task<AccountResponse> DeactivateAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"/api/v1/accounts/{accountId}/deactivate",
            null,
            cancellationToken);
        return await ReadRequiredAsync<AccountResponse>(response, cancellationToken);
    }

    public async Task<AccountResponse> ReactivateAsync(
        long accountId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"/api/v1/accounts/{accountId}/reactivate",
            null,
            cancellationToken);
        return await ReadRequiredAsync<AccountResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new AccountApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The account API returned an empty response.");
    }
}

public sealed class AccountApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Account API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
