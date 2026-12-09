using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IWorkflowApiClient
{
    void SetAccessToken(string accessToken);

    Task<IReadOnlyList<WorkflowResponse>> ListInboxAsync(
        CancellationToken cancellationToken);

    Task<WorkflowResponse> DecideAsync(
        long workflowId,
        DecideWorkflowRequest request,
        CancellationToken cancellationToken);
}

public sealed class WorkflowApiClient(HttpClient httpClient) : IWorkflowApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<IReadOnlyList<WorkflowResponse>> ListInboxAsync(
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/workflows/inbox",
            cancellationToken);
        return await ReadRequiredAsync<WorkflowResponse[]>(response, cancellationToken);
    }

    public async Task<WorkflowResponse> DecideAsync(
        long workflowId,
        DecideWorkflowRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/workflows/{workflowId}/decision",
            request,
            cancellationToken);
        return await ReadRequiredAsync<WorkflowResponse>(response, cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new WorkflowApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The Workflow API returned an empty response.");
    }
}

public sealed class WorkflowApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"Workflow API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;
    public string ResponseBody { get; } = responseBody;
}
