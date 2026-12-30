using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IEnterpriseOperationsApiClient
{
    void SetAccessToken(string? token);

    Task<EnterpriseHealthCapacityResponse> GetHealthCapacityAsync(
        CancellationToken cancellationToken = default);

    Task<OperationsReadinessSummaryPrintModelResponse> GetReadinessSummaryPrintModelAsync(
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OperationalReleaseHistoryItemResponse>> ListReleasesAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OperationalRehearsalRunResponse>> ListRehearsalsAsync(
        string? kind = null,
        string? outcome = null,
        CancellationToken cancellationToken = default);

    Task<OperationalRehearsalRunResponse> GetRehearsalAsync(
        long rehearsalId,
        CancellationToken cancellationToken = default);

    Task<OperationsRehearsalCertificatePrintModelResponse> GetRehearsalPrintModelAsync(
        long rehearsalId,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<OperationalRehearsalRunResponse> RecordRehearsalAsync(
        RecordOperationalRehearsalRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OperationalSlaPolicyResponse>> ListSlaPoliciesAsync(
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<OperationalSlaPolicyResponse> UpsertSlaPolicyAsync(
        UpsertOperationalSlaPolicyRequest request,
        CancellationToken cancellationToken = default);

    Task<OperationalSlaPolicyResponse> ArchiveSlaPolicyAsync(
        long policyId,
        ArchiveOperationalSlaPolicyRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<OperationalDiagnosticsBundleSummaryResponse>> ListDiagnosticsBundlesAsync(
        CancellationToken cancellationToken = default);

    Task<OperationalDiagnosticsBundleDetailResponse> GetDiagnosticsBundleAsync(
        long bundleId,
        CancellationToken cancellationToken = default);

    Task<OperationalDiagnosticsBundleVerificationResponse> VerifyDiagnosticsBundleAsync(
        long bundleId,
        CancellationToken cancellationToken = default);

    Task<OperationalDiagnosticsBundleDetailResponse> GenerateDiagnosticsBundleAsync(
        GenerateOperationalDiagnosticsBundleRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class EnterpriseOperationsApiClient(HttpClient httpClient) : IEnterpriseOperationsApiClient
{
    private const string BasePath = "/api/v1/operations";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<EnterpriseHealthCapacityResponse> GetHealthCapacityAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/health-capacity", cancellationToken);
        return await ReadRequiredAsync<EnterpriseHealthCapacityResponse>(response, cancellationToken);
    }

    public async Task<OperationsReadinessSummaryPrintModelResponse> GetReadinessSummaryPrintModelAsync(
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/health-capacity/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationsReadinessSummaryPrintModelResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<OperationalReleaseHistoryItemResponse>> ListReleasesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/releases", cancellationToken);
        return await ReadRequiredAsync<OperationalReleaseHistoryItemResponse[]>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<OperationalRehearsalRunResponse>> ListRehearsalsAsync(
        string? kind = null,
        string? outcome = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(kind))
        {
            queryParts.Add($"kind={Uri.EscapeDataString(kind.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(outcome))
        {
            queryParts.Add($"outcome={Uri.EscapeDataString(outcome.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/rehearsals"
            : $"{BasePath}/rehearsals?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationalRehearsalRunResponse[]>(response, cancellationToken);
    }

    public async Task<OperationalRehearsalRunResponse> GetRehearsalAsync(
        long rehearsalId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/rehearsals/{rehearsalId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationalRehearsalRunResponse>(response, cancellationToken);
    }

    public async Task<OperationsRehearsalCertificatePrintModelResponse> GetRehearsalPrintModelAsync(
        long rehearsalId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/rehearsals/{rehearsalId.ToString(CultureInfo.InvariantCulture)}/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationsRehearsalCertificatePrintModelResponse>(response, cancellationToken);
    }

    public Task<OperationalRehearsalRunResponse> RecordRehearsalAsync(
        RecordOperationalRehearsalRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<OperationalRehearsalRunResponse>(
                request.CommandId,
                "RecordOperationalRehearsal",
                "OperationalRehearsalRun",
                null,
                "operational rehearsal recording",
                token => SendRecordRehearsalAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new EnterpriseOperationsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<IReadOnlyList<OperationalSlaPolicyResponse>> ListSlaPoliciesAsync(
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(status)
            ? $"{BasePath}/sla-policies"
            : $"{BasePath}/sla-policies?status={Uri.EscapeDataString(status.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationalSlaPolicyResponse[]>(response, cancellationToken);
    }

    public Task<OperationalSlaPolicyResponse> UpsertSlaPolicyAsync(
        UpsertOperationalSlaPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<OperationalSlaPolicyResponse>(
                request.CommandId,
                "UpsertOperationalSlaPolicy",
                "OperationalSlaPolicy",
                null,
                "operational SLA policy upsert",
                token => SendUpsertSlaPolicyAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new EnterpriseOperationsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<OperationalSlaPolicyResponse> ArchiveSlaPolicyAsync(
        long policyId,
        ArchiveOperationalSlaPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/sla-policies/{policyId.ToString(CultureInfo.InvariantCulture)}/archive",
            request,
            cancellationToken);
        return await ReadRequiredAsync<OperationalSlaPolicyResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<OperationalDiagnosticsBundleSummaryResponse>> ListDiagnosticsBundlesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/diagnostics-bundles", cancellationToken);
        return await ReadRequiredAsync<OperationalDiagnosticsBundleSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<OperationalDiagnosticsBundleDetailResponse> GetDiagnosticsBundleAsync(
        long bundleId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/diagnostics-bundles/{bundleId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationalDiagnosticsBundleDetailResponse>(response, cancellationToken);
    }

    public async Task<OperationalDiagnosticsBundleVerificationResponse> VerifyDiagnosticsBundleAsync(
        long bundleId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/diagnostics-bundles/{bundleId.ToString(CultureInfo.InvariantCulture)}/verify";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<OperationalDiagnosticsBundleVerificationResponse>(response, cancellationToken);
    }

    public Task<OperationalDiagnosticsBundleDetailResponse> GenerateDiagnosticsBundleAsync(
        GenerateOperationalDiagnosticsBundleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<OperationalDiagnosticsBundleDetailResponse>(
                request.CommandId,
                "GenerateOperationalDiagnosticsBundle",
                "OperationalDiagnosticsBundle",
                null,
                "operational diagnostics bundle generation",
                token => SendGenerateDiagnosticsBundleAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new EnterpriseOperationsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<OperationalRehearsalRunResponse> SendRecordRehearsalAsync(
        RecordOperationalRehearsalRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/rehearsals",
            request,
            cancellationToken);
        return await ReadRequiredAsync<OperationalRehearsalRunResponse>(response, cancellationToken);
    }

    private async Task<OperationalSlaPolicyResponse> SendUpsertSlaPolicyAsync(
        UpsertOperationalSlaPolicyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/sla-policies",
            request,
            cancellationToken);
        return await ReadRequiredAsync<OperationalSlaPolicyResponse>(response, cancellationToken);
    }

    private async Task<OperationalDiagnosticsBundleDetailResponse> SendGenerateDiagnosticsBundleAsync(
        GenerateOperationalDiagnosticsBundleRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/diagnostics-bundles",
            request,
            cancellationToken);
        return await ReadRequiredAsync<OperationalDiagnosticsBundleDetailResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The enterprise operations API returned an empty response.");
    }

    private static async Task<EnterpriseOperationsApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new EnterpriseOperationsApiException(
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

public sealed class EnterpriseOperationsApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Enterprise operations API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class EnterpriseOperationsOutcomeUnknownException : Exception
{
    public EnterpriseOperationsOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
