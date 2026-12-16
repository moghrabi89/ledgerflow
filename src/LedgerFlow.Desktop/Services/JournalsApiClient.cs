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
}

public sealed class JournalsApiClient(HttpClient httpClient) : IJournalsApiClient
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);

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

    public async Task<JournalPostResponse> PostAsync(
        long journalId,
        PostJournalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        try
        {
            return await SendPostAsync(journalId, request, cancellationToken);
        }
        catch (Exception initialFailure) when (FinancialCommandTransportFailure.IsAmbiguous(initialFailure, cancellationToken))
        {
            return await RecoverPostOutcomeAsync(
                journalId,
                request,
                initialFailure,
                cancellationToken);
        }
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

    private async Task<JournalPostResponse> RecoverPostOutcomeAsync(
        long journalId,
        PostJournalRequest request,
        Exception initialFailure,
        CancellationToken cancellationToken)
    {
        HttpResponseMessage outcomeResponse;
        try
        {
            outcomeResponse = await httpClient.GetAsync(
                $"/api/v1/commands/{request.CommandId}",
                cancellationToken);
        }
        catch (Exception recoveryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(recoveryFailure, cancellationToken))
        {
            throw new JournalOutcomeUnknownException(
                request.CommandId,
                "The posting response and durable command outcome could not be reached.",
                new AggregateException(initialFailure, recoveryFailure));
        }

        using (outcomeResponse)
        {
            if (outcomeResponse.StatusCode == HttpStatusCode.NotFound)
            {
                try
                {
                    return await SendPostAsync(journalId, request, cancellationToken);
                }
                catch (Exception retryFailure) when (FinancialCommandTransportFailure.IsAmbiguous(retryFailure, cancellationToken))
                {
                    throw new JournalOutcomeUnknownException(
                        request.CommandId,
                        "The posting outcome remains unknown after a safe same-command retry.",
                        new AggregateException(initialFailure, retryFailure));
                }
            }

            if (!outcomeResponse.IsSuccessStatusCode)
            {
                throw new JournalOutcomeUnknownException(
                    request.CommandId,
                    "The durable financial-command outcome could not be confirmed.",
                    await CreateExceptionAsync(outcomeResponse, cancellationToken));
            }

            var outcome = await outcomeResponse.Content.ReadFromJsonAsync<FinancialCommandOutcomeResponse>(
                cancellationToken: cancellationToken)
                ?? throw new JournalOutcomeUnknownException(
                    request.CommandId,
                    "The durable financial-command outcome response was empty.");

            if (!string.Equals(outcome.CommandType, "PostManualJournal", StringComparison.Ordinal) ||
                !string.Equals(outcome.Status, "Succeeded", StringComparison.Ordinal) ||
                outcome.TargetEntityId != journalId)
            {
                throw new JournalOutcomeUnknownException(
                    request.CommandId,
                    "The durable command outcome does not match this Journal posting request.");
            }

            return outcome.Result.Deserialize<JournalPostResponse>(WebJsonOptions)
                   ?? throw new JournalOutcomeUnknownException(
                       request.CommandId,
                       "The durable Journal posting result could not be decoded.");
        }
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
