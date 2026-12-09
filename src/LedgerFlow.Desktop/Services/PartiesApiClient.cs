using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPartiesApiClient
{
    void SetAccessToken(string accessToken);

    Task<PagedPartyResponse> SearchAsync(
        string? partyType,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<PartyResponse> CreateAsync(
        CreatePartyRequest request,
        CancellationToken cancellationToken);

    Task<WorkflowResponse> SubmitForApprovalAsync(
        long partyId,
        CancellationToken cancellationToken);

    Task<PartyResponse> UpdateAsync(
        long partyId,
        UpdatePartyRequest request,
        CancellationToken cancellationToken);

    Task<PartyResponse> DeactivateAsync(
        long partyId,
        string rowVersion,
        CancellationToken cancellationToken);

    Task<PartyResponse> ReactivateAsync(
        long partyId,
        string rowVersion,
        CancellationToken cancellationToken);
}

public sealed class PartiesApiClient(HttpClient httpClient) : IPartiesApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<PagedPartyResponse> SearchAsync(
        string? partyType,
        string? search,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = new List<string>
        {
            $"page={page}",
            $"pageSize={pageSize}"
        };

        if (!string.IsNullOrWhiteSpace(partyType))
        {
            query.Add($"type={Uri.EscapeDataString(partyType.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        using var response = await httpClient.GetAsync(
            $"/api/v1/parties?{string.Join("&", query)}",
            cancellationToken);
        return await ReadRequiredAsync<PagedPartyResponse>(response, cancellationToken);
    }

    public async Task<PartyResponse> CreateAsync(
        CreatePartyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/parties",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PartyResponse>(response, cancellationToken);
    }

    public async Task<WorkflowResponse> SubmitForApprovalAsync(
        long partyId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsync(
            $"/api/v1/parties/{partyId}/submit-approval",
            null,
            cancellationToken);
        return await ReadRequiredAsync<WorkflowResponse>(response, cancellationToken);
    }

    public async Task<PartyResponse> UpdateAsync(
        long partyId,
        UpdatePartyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/parties/{partyId}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PartyResponse>(response, cancellationToken);
    }

    public async Task<PartyResponse> DeactivateAsync(
        long partyId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        await ChangeStateAsync(partyId, "deactivate", rowVersion, cancellationToken);

    public async Task<PartyResponse> ReactivateAsync(
        long partyId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        await ChangeStateAsync(partyId, "reactivate", rowVersion, cancellationToken);

    private async Task<PartyResponse> ChangeStateAsync(
        long partyId,
        string action,
        string rowVersion,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/parties/{partyId}/{action}",
            new PartyStateChangeRequest(rowVersion),
            cancellationToken);
        return await ReadRequiredAsync<PartyResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new PartyApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The Party API returned an empty response.");
    }
}

public sealed class PartyApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Party API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
