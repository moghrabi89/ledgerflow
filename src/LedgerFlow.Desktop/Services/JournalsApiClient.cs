using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IJournalsApiClient
{
    void SetAccessToken(string accessToken);

    Task<JournalResponse> GetAsync(
        long journalId,
        CancellationToken cancellationToken);

    Task<JournalDocumentPrintModelResponse> GetPrintModelAsync(
        long journalId,
        CancellationToken cancellationToken);

    Task<JournalResponse> CreateDraftAsync(
        CreateJournalDraftRequest request,
        CancellationToken cancellationToken);

    Task<JournalResponse> ReplaceDraftAsync(
        long journalId,
        ReplaceJournalDraftRequest request,
        CancellationToken cancellationToken);

    Task DiscardDraftAsync(
        long journalId,
        JournalDraftDiscardRequest request,
        CancellationToken cancellationToken);

    Task<WorkflowResponse> SubmitForApprovalAsync(
        long journalId,
        SubmitJournalApprovalRequest request,
        CancellationToken cancellationToken);

    Task<JournalPostResponse> PostAsync(
        long journalId,
        PostJournalRequest request,
        CancellationToken cancellationToken);

    Task<JournalReversalResponse> ReverseAsync(
        long journalId,
        ReverseJournalRequest request,
        CancellationToken cancellationToken);
}

public sealed class JournalsApiClient(HttpClient httpClient) : IJournalsApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<JournalResponse> GetAsync(
        long journalId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/journals/{journalId}",
            cancellationToken);
        return await ReadRequiredAsync<JournalResponse>(response, cancellationToken);
    }

    public async Task<JournalDocumentPrintModelResponse> GetPrintModelAsync(
        long journalId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/journals/{journalId}/print-model",
            cancellationToken);
        return await ReadRequiredAsync<JournalDocumentPrintModelResponse>(
            response,
            cancellationToken);
    }

    public async Task<JournalResponse> CreateDraftAsync(
        CreateJournalDraftRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/journals",
            request,
            cancellationToken);
        return await ReadRequiredAsync<JournalResponse>(response, cancellationToken);
    }

    public async Task<JournalResponse> ReplaceDraftAsync(
        long journalId,
        ReplaceJournalDraftRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/journals/{journalId}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<JournalResponse>(response, cancellationToken);
    }

    public async Task DiscardDraftAsync(
        long journalId,
        JournalDraftDiscardRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/journals/{journalId}/discard",
            request,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }
    }

    public async Task<WorkflowResponse> SubmitForApprovalAsync(
        long journalId,
        SubmitJournalApprovalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/journals/{journalId}/submit-approval",
            request,
            cancellationToken);
        return await ReadRequiredAsync<WorkflowResponse>(response, cancellationToken);
    }

    public Task<JournalPostResponse> PostAsync(
        long journalId,
        PostJournalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<JournalPostResponse>(
                request.CommandId,
                "PostManualJournal",
                null,
                journalId,
                "Journal posting",
                token => SendPostAsync(journalId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new JournalOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<JournalPostResponse> SendPostAsync(
        long journalId,
        PostJournalRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/journals/{journalId}/post",
            request,
            cancellationToken);
        return await ReadRequiredAsync<JournalPostResponse>(response, cancellationToken);
    }

    public Task<JournalReversalResponse> ReverseAsync(
        long journalId,
        ReverseJournalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<JournalReversalResponse>(
                request.CommandId,
                "ReversePostedJournal",
                null,
                journalId,
                "Journal reversal",
                token => SendReverseAsync(journalId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new JournalOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<JournalReversalResponse> SendReverseAsync(
        long journalId,
        ReverseJournalRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/journals/{journalId}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<JournalReversalResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The Journal API returned an empty response.");
    }

    private static async Task<JournalApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new JournalApiException(
            response.StatusCode,
            code,
            correlationId,
            body);
    }

    private static string? TryProblemExtension(string body, string propertyName)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.TryGetProperty(propertyName, out var property) &&
                   property.ValueKind == JsonValueKind.String
                ? property.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}

public sealed class JournalApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Journal API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class JournalOutcomeUnknownException : Exception
{
    public JournalOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
