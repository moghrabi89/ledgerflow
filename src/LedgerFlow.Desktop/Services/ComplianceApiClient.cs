using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IComplianceApiClient
{
    void SetAccessToken(string? token);

    Task<ComplianceDashboardResponse> GetDashboardAsync(
        CancellationToken cancellationToken = default);

    Task<ComplianceExecutivePrintModelResponse> GetDashboardPrintModelAsync(
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditChainSealResponse>> ListSealsAsync(
        CancellationToken cancellationToken = default);

    Task<AuditChainSealResponse> SealAuditChainAsync(
        SealAuditChainRequest request,
        CancellationToken cancellationToken = default);

    Task<AuditChainVerificationResponse> VerifyAuditChainAsync(
        CancellationToken cancellationToken = default);

    Task<ComplianceScanSummaryResponse> RunComplianceScanAsync(
        RunComplianceScanRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ComplianceFindingResponse>> ListFindingsAsync(
        string? category = null,
        string? severity = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<ComplianceFindingResponse> AcknowledgeFindingAsync(
        long findingId,
        AcknowledgeComplianceFindingRequest request,
        CancellationToken cancellationToken = default);

    Task<ComplianceFindingResponse> ResolveFindingAsync(
        long findingId,
        ResolveComplianceFindingRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<ComplianceAttestationResponse>> ListAttestationsAsync(
        string? checkpointKey = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<ComplianceAttestationResponse> RecordAttestationAsync(
        RecordComplianceAttestationRequest request,
        CancellationToken cancellationToken = default);

    Task<ComplianceAttestationResponse> RevokeAttestationAsync(
        long attestationId,
        RevokeComplianceAttestationRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AuditEvidencePackSummaryResponse>> ListEvidencePacksAsync(
        CancellationToken cancellationToken = default);

    Task<AuditEvidencePackDetailResponse> GetEvidencePackAsync(
        long packId,
        CancellationToken cancellationToken = default);

    Task<AuditEvidencePackDetailResponse> GenerateEvidencePackAsync(
        GenerateAuditEvidencePackRequest request,
        CancellationToken cancellationToken = default);

    Task<AuditEvidencePackVerificationResponse> VerifyEvidencePackAsync(
        long packId,
        CancellationToken cancellationToken = default);

    Task<ComplianceEvidencePackPrintModelResponse> GetEvidencePackPrintModelAsync(
        long packId,
        string? purpose = null,
        CancellationToken cancellationToken = default);
}

public sealed class ComplianceApiClient(HttpClient httpClient) : IComplianceApiClient
{
    private const string BasePath = "/api/v1/compliance";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<ComplianceDashboardResponse> GetDashboardAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/dashboard", cancellationToken);
        return await ReadRequiredAsync<ComplianceDashboardResponse>(response, cancellationToken);
    }

    public async Task<ComplianceExecutivePrintModelResponse> GetDashboardPrintModelAsync(
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/dashboard/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ComplianceExecutivePrintModelResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AuditChainSealResponse>> ListSealsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/seals", cancellationToken);
        return await ReadRequiredAsync<AuditChainSealResponse[]>(response, cancellationToken);
    }

    public Task<AuditChainSealResponse> SealAuditChainAsync(
        SealAuditChainRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AuditChainSealResponse>(
                request.CommandId,
                "SealAuditChain",
                "AuditChainSeal",
                null,
                "audit chain sealing",
                token => SendSealAuditChainAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new ComplianceOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<AuditChainVerificationResponse> VerifyAuditChainAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/seals/verify", cancellationToken);
        return await ReadRequiredAsync<AuditChainVerificationResponse>(response, cancellationToken);
    }

    public async Task<ComplianceScanSummaryResponse> RunComplianceScanAsync(
        RunComplianceScanRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/scans",
            request ?? new RunComplianceScanRequest(),
            cancellationToken);
        return await ReadRequiredAsync<ComplianceScanSummaryResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<ComplianceFindingResponse>> ListFindingsAsync(
        string? category = null,
        string? severity = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(category))
        {
            queryParts.Add($"category={Uri.EscapeDataString(category.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(severity))
        {
            queryParts.Add($"severity={Uri.EscapeDataString(severity.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/findings"
            : $"{BasePath}/findings?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ComplianceFindingResponse[]>(response, cancellationToken);
    }

    public async Task<ComplianceFindingResponse> AcknowledgeFindingAsync(
        long findingId,
        AcknowledgeComplianceFindingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/findings/{findingId.ToString(CultureInfo.InvariantCulture)}/acknowledge",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ComplianceFindingResponse>(response, cancellationToken);
    }

    public async Task<ComplianceFindingResponse> ResolveFindingAsync(
        long findingId,
        ResolveComplianceFindingRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/findings/{findingId.ToString(CultureInfo.InvariantCulture)}/resolve",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ComplianceFindingResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<ComplianceAttestationResponse>> ListAttestationsAsync(
        string? checkpointKey = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(checkpointKey))
        {
            queryParts.Add($"checkpointKey={Uri.EscapeDataString(checkpointKey.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/attestations"
            : $"{BasePath}/attestations?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ComplianceAttestationResponse[]>(response, cancellationToken);
    }

    public async Task<ComplianceAttestationResponse> RecordAttestationAsync(
        RecordComplianceAttestationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/attestations",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ComplianceAttestationResponse>(response, cancellationToken);
    }

    public async Task<ComplianceAttestationResponse> RevokeAttestationAsync(
        long attestationId,
        RevokeComplianceAttestationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/attestations/{attestationId.ToString(CultureInfo.InvariantCulture)}/revoke",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ComplianceAttestationResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AuditEvidencePackSummaryResponse>> ListEvidencePacksAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/evidence-packs", cancellationToken);
        return await ReadRequiredAsync<AuditEvidencePackSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<AuditEvidencePackDetailResponse> GetEvidencePackAsync(
        long packId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/evidence-packs/{packId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AuditEvidencePackDetailResponse>(response, cancellationToken);
    }

    public Task<AuditEvidencePackDetailResponse> GenerateEvidencePackAsync(
        GenerateAuditEvidencePackRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AuditEvidencePackDetailResponse>(
                request.CommandId,
                "GenerateAuditEvidencePack",
                "AuditEvidencePack",
                null,
                "audit evidence pack generation",
                token => SendGenerateEvidencePackAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new ComplianceOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<AuditEvidencePackVerificationResponse> VerifyEvidencePackAsync(
        long packId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/evidence-packs/{packId.ToString(CultureInfo.InvariantCulture)}/verify";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AuditEvidencePackVerificationResponse>(response, cancellationToken);
    }

    public async Task<ComplianceEvidencePackPrintModelResponse> GetEvidencePackPrintModelAsync(
        long packId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/evidence-packs/{packId.ToString(CultureInfo.InvariantCulture)}/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ComplianceEvidencePackPrintModelResponse>(response, cancellationToken);
    }

    private async Task<AuditChainSealResponse> SendSealAuditChainAsync(
        SealAuditChainRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/seals",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AuditChainSealResponse>(response, cancellationToken);
    }

    private async Task<AuditEvidencePackDetailResponse> SendGenerateEvidencePackAsync(
        GenerateAuditEvidencePackRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/evidence-packs",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AuditEvidencePackDetailResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The compliance API returned an empty response.");
    }

    private static async Task<ComplianceApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new ComplianceApiException(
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

public sealed class ComplianceApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Compliance API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class ComplianceOutcomeUnknownException : Exception
{
    public ComplianceOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
