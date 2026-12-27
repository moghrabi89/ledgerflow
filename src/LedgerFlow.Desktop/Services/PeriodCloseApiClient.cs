using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IPeriodCloseApiClient
{
    void SetAccessToken(string? token);

    Task<ClosingWorkspaceSummaryResponse> GetWorkspaceAsync(
        long fiscalYearId,
        CancellationToken cancellationToken = default);

    Task<PeriodCloseChecklistResponse> EvaluateChecklistAsync(
        long periodId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PeriodCloseRunResponse>> GetPeriodRunsAsync(
        long periodId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<YearEndCloseRunResponse>> GetYearEndRunsAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default);

    Task<OpeningBalanceSnapshotResponse> GetOpeningBalanceSnapshotAsync(
        long yearEndCloseRunId,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PeriodCloseAuditEvidenceResponse>> GetYearEndEvidenceAsync(
        long yearEndCloseRunId,
        CancellationToken cancellationToken = default);

    Task<PeriodCloseRunResponse> SoftClosePeriodAsync(
        long periodId,
        SoftClosePeriodRequest request,
        CancellationToken cancellationToken = default);

    Task<PeriodCloseRunResponse> HardClosePeriodAsync(
        long periodId,
        HardClosePeriodRequest request,
        CancellationToken cancellationToken = default);

    Task<PeriodCloseRunResponse> ReopenPeriodAsync(
        long periodId,
        ReopenPeriodRequest request,
        CancellationToken cancellationToken = default);

    Task<YearEndCloseRunResponse> ExecuteYearEndCloseAsync(
        ExecuteYearEndCloseRequest request,
        CancellationToken cancellationToken = default);

    Task<YearEndCloseRunResponse> ReverseYearEndCloseAsync(
        long yearEndCloseRunId,
        ReverseYearEndCloseRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class PeriodCloseApiClient(HttpClient httpClient) : IPeriodCloseApiClient
{
    private const string BasePath = "/api/v1/closing";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<ClosingWorkspaceSummaryResponse> GetWorkspaceAsync(
        long fiscalYearId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{BasePath}/workspace?fiscalYearId={fiscalYearId}",
            cancellationToken);
        return await ReadRequiredAsync<ClosingWorkspaceSummaryResponse>(response, cancellationToken);
    }

    public async Task<PeriodCloseChecklistResponse> EvaluateChecklistAsync(
        long periodId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{BasePath}/periods/{periodId}/checklist",
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseChecklistResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PeriodCloseRunResponse>> GetPeriodRunsAsync(
        long periodId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{BasePath}/periods/{periodId}/runs",
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseRunResponse[]>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<YearEndCloseRunResponse>> GetYearEndRunsAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default)
    {
        var url = fiscalYearId.HasValue
            ? $"{BasePath}/year-end/runs?fiscalYearId={fiscalYearId.Value}"
            : $"{BasePath}/year-end/runs";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<YearEndCloseRunResponse[]>(response, cancellationToken);
    }

    public async Task<OpeningBalanceSnapshotResponse> GetOpeningBalanceSnapshotAsync(
        long yearEndCloseRunId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{BasePath}/year-end/runs/{yearEndCloseRunId}/opening-snapshot",
            cancellationToken);
        return await ReadRequiredAsync<OpeningBalanceSnapshotResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PeriodCloseAuditEvidenceResponse>> GetYearEndEvidenceAsync(
        long yearEndCloseRunId,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{BasePath}/year-end/runs/{yearEndCloseRunId}/evidence",
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseAuditEvidenceResponse[]>(response, cancellationToken);
    }

    public Task<PeriodCloseRunResponse> SoftClosePeriodAsync(
        long periodId,
        SoftClosePeriodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PeriodCloseRunResponse>(
                request.CommandId,
                "SoftClosePeriod",
                "PeriodCloseRun",
                null,
                "Period soft close",
                token => SendSoftCloseAsync(periodId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PeriodCloseOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<PeriodCloseRunResponse> HardClosePeriodAsync(
        long periodId,
        HardClosePeriodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PeriodCloseRunResponse>(
                request.CommandId,
                "HardClosePeriod",
                "PeriodCloseRun",
                null,
                "Period hard close",
                token => SendHardCloseAsync(periodId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PeriodCloseOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<PeriodCloseRunResponse> ReopenPeriodAsync(
        long periodId,
        ReopenPeriodRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PeriodCloseRunResponse>(
                request.CommandId,
                "ReopenPeriod",
                "PeriodCloseRun",
                null,
                "Period reopen",
                token => SendReopenAsync(periodId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PeriodCloseOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<YearEndCloseRunResponse> ExecuteYearEndCloseAsync(
        ExecuteYearEndCloseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<YearEndCloseRunResponse>(
                request.CommandId,
                "ExecuteYearEndClose",
                "YearEndCloseRun",
                null,
                "Year-end close execution",
                token => SendExecuteYearEndCloseAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PeriodCloseOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<YearEndCloseRunResponse> ReverseYearEndCloseAsync(
        long yearEndCloseRunId,
        ReverseYearEndCloseRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<YearEndCloseRunResponse>(
                request.CommandId,
                "ReverseYearEndClose",
                "YearEndCloseRun",
                yearEndCloseRunId,
                "Year-end close reversal",
                token => SendReverseYearEndCloseAsync(yearEndCloseRunId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new PeriodCloseOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<PeriodCloseRunResponse> SendSoftCloseAsync(
        long periodId,
        SoftClosePeriodRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/periods/{periodId}/soft-close",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseRunResponse>(response, cancellationToken);
    }

    private async Task<PeriodCloseRunResponse> SendHardCloseAsync(
        long periodId,
        HardClosePeriodRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/periods/{periodId}/hard-close",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseRunResponse>(response, cancellationToken);
    }

    private async Task<PeriodCloseRunResponse> SendReopenAsync(
        long periodId,
        ReopenPeriodRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/periods/{periodId}/reopen",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PeriodCloseRunResponse>(response, cancellationToken);
    }

    private async Task<YearEndCloseRunResponse> SendExecuteYearEndCloseAsync(
        ExecuteYearEndCloseRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/year-end/close",
            request,
            cancellationToken);
        return await ReadRequiredAsync<YearEndCloseRunResponse>(response, cancellationToken);
    }

    private async Task<YearEndCloseRunResponse> SendReverseYearEndCloseAsync(
        long yearEndCloseRunId,
        ReverseYearEndCloseRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/year-end/runs/{yearEndCloseRunId}/reverse",
            request,
            cancellationToken);
        return await ReadRequiredAsync<YearEndCloseRunResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The period closing API returned an empty response.");
    }

    private static async Task<PeriodCloseApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new PeriodCloseApiException(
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

public sealed class PeriodCloseApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Period closing API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class PeriodCloseOutcomeUnknownException : Exception
{
    public PeriodCloseOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
