using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IIfrsReadinessApiClient
{
    void SetAccessToken(string? token);

    Task<IfrsWorkspaceSummaryResponse> GetWorkspaceAsync(
        long? fiscalYearId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<AccountingPolicyVersionResponse> ResolveEffectivePolicyAsync(
        string policyCode,
        string entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken = default);

    Task<ReportMappingCompletenessResponse> EvaluateMappingCompletenessAsync(
        long mappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken = default);

    Task<ProductionActivationGateResponse> EvaluateProductionActivationGateAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<AccountingPolicyVersionResponse> CreatePolicyVersionDraftAsync(
        CreateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<AccountingPolicyVersionResponse> UpdatePolicyVersionDraftAsync(
        long policyVersionId,
        UpdateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<AccountingPolicyVersionResponse> ActivatePolicyVersionAsync(
        long policyVersionId,
        ActivateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<ReportMappingVersionResponse> CreateReportMappingVersionDraftAsync(
        CreateReportMappingVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<ReportMappingVersionResponse> ActivateReportMappingVersionAsync(
        long mappingVersionId,
        ActivateReportMappingVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<IfrsAuthorityVerificationResponse> RecordAuthorityVerificationAsync(
        RecordIfrsAuthorityVerificationRequest request,
        CancellationToken cancellationToken = default);

    Task<Ifrs18ReadinessAssessmentResponse> SaveIfrs18ReadinessAssessmentAsync(
        SaveIfrs18ReadinessAssessmentRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class IfrsReadinessApiClient(HttpClient httpClient) : IIfrsReadinessApiClient
{
    private const string BasePath = "/api/v1/ifrs";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IfrsWorkspaceSummaryResponse> GetWorkspaceAsync(
        long? fiscalYearId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (asOfDate.HasValue)
        {
            queryParts.Add($"asOfDate={asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/workspace"
            : $"{BasePath}/workspace?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<IfrsWorkspaceSummaryResponse>(response, cancellationToken);
    }

    public async Task<AccountingPolicyVersionResponse> ResolveEffectivePolicyAsync(
        string policyCode,
        string entityProfile,
        DateOnly asOfDate,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policyCode);
        ArgumentException.ThrowIfNullOrWhiteSpace(entityProfile);

        var url =
            $"{BasePath}/policies/resolve?policyCode={Uri.EscapeDataString(policyCode.Trim())}" +
            $"&entityProfile={Uri.EscapeDataString(entityProfile.Trim())}" +
            $"&asOfDate={asOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AccountingPolicyVersionResponse>(response, cancellationToken);
    }

    public async Task<ReportMappingCompletenessResponse> EvaluateMappingCompletenessAsync(
        long mappingVersionId,
        long fiscalYearId,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"{BasePath}/mappings/{mappingVersionId.ToString(CultureInfo.InvariantCulture)}/completeness" +
            $"?fiscalYearId={fiscalYearId.ToString(CultureInfo.InvariantCulture)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ReportMappingCompletenessResponse>(response, cancellationToken);
    }

    public async Task<ProductionActivationGateResponse> EvaluateProductionActivationGateAsync(
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = asOfDate.HasValue
            ? $"{BasePath}/activation-gate?asOfDate={asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
            : $"{BasePath}/activation-gate";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<ProductionActivationGateResponse>(response, cancellationToken);
    }

    public Task<AccountingPolicyVersionResponse> CreatePolicyVersionDraftAsync(
        CreateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AccountingPolicyVersionResponse>(
                request.CommandId,
                "IfrsCreatePolicyVersionDraft",
                "AccountingPolicyVersion",
                null,
                "IFRS policy version draft creation",
                token => SendCreatePolicyVersionDraftAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<AccountingPolicyVersionResponse> UpdatePolicyVersionDraftAsync(
        long policyVersionId,
        UpdateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AccountingPolicyVersionResponse>(
                request.CommandId,
                "IfrsUpdatePolicyVersionDraft",
                "AccountingPolicyVersion",
                policyVersionId,
                "IFRS policy version draft update",
                token => SendUpdatePolicyVersionDraftAsync(policyVersionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<AccountingPolicyVersionResponse> ActivatePolicyVersionAsync(
        long policyVersionId,
        ActivateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AccountingPolicyVersionResponse>(
                request.CommandId,
                "IfrsActivatePolicyVersion",
                "AccountingPolicyVersion",
                policyVersionId,
                "IFRS policy version activation",
                token => SendActivatePolicyVersionAsync(policyVersionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<ReportMappingVersionResponse> CreateReportMappingVersionDraftAsync(
        CreateReportMappingVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<ReportMappingVersionResponse>(
                request.CommandId,
                "IfrsCreateReportMappingVersionDraft",
                "ReportMappingVersion",
                null,
                "IFRS report mapping draft creation",
                token => SendCreateReportMappingVersionDraftAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<ReportMappingVersionResponse> ActivateReportMappingVersionAsync(
        long mappingVersionId,
        ActivateReportMappingVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<ReportMappingVersionResponse>(
                request.CommandId,
                "IfrsActivateReportMappingVersion",
                "ReportMappingVersion",
                mappingVersionId,
                "IFRS report mapping activation",
                token => SendActivateReportMappingVersionAsync(mappingVersionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<IfrsAuthorityVerificationResponse> RecordAuthorityVerificationAsync(
        RecordIfrsAuthorityVerificationRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<IfrsAuthorityVerificationResponse>(
                request.CommandId,
                "IfrsRecordAuthorityVerification",
                "IfrsAuthorityVerification",
                null,
                "IFRS authority verification recording",
                token => SendRecordAuthorityVerificationAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<Ifrs18ReadinessAssessmentResponse> SaveIfrs18ReadinessAssessmentAsync(
        SaveIfrs18ReadinessAssessmentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<Ifrs18ReadinessAssessmentResponse>(
                request.CommandId,
                "IfrsSaveIfrs18ReadinessAssessment",
                "Ifrs18ReadinessAssessment",
                null,
                "IFRS 18 readiness assessment save",
                token => SendSaveIfrs18ReadinessAssessmentAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new IfrsReadinessOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<AccountingPolicyVersionResponse> SendCreatePolicyVersionDraftAsync(
        CreateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/policies",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AccountingPolicyVersionResponse>(response, cancellationToken);
    }

    private async Task<AccountingPolicyVersionResponse> SendUpdatePolicyVersionDraftAsync(
        long policyVersionId,
        UpdateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"{BasePath}/policies/{policyVersionId.ToString(CultureInfo.InvariantCulture)}",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AccountingPolicyVersionResponse>(response, cancellationToken);
    }

    private async Task<AccountingPolicyVersionResponse> SendActivatePolicyVersionAsync(
        long policyVersionId,
        ActivateAccountingPolicyVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/policies/{policyVersionId.ToString(CultureInfo.InvariantCulture)}/activate",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AccountingPolicyVersionResponse>(response, cancellationToken);
    }

    private async Task<ReportMappingVersionResponse> SendCreateReportMappingVersionDraftAsync(
        CreateReportMappingVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/mappings",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ReportMappingVersionResponse>(response, cancellationToken);
    }

    private async Task<ReportMappingVersionResponse> SendActivateReportMappingVersionAsync(
        long mappingVersionId,
        ActivateReportMappingVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/mappings/{mappingVersionId.ToString(CultureInfo.InvariantCulture)}/activate",
            request,
            cancellationToken);
        return await ReadRequiredAsync<ReportMappingVersionResponse>(response, cancellationToken);
    }

    private async Task<IfrsAuthorityVerificationResponse> SendRecordAuthorityVerificationAsync(
        RecordIfrsAuthorityVerificationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/authorities/verifications",
            request,
            cancellationToken);
        return await ReadRequiredAsync<IfrsAuthorityVerificationResponse>(response, cancellationToken);
    }

    private async Task<Ifrs18ReadinessAssessmentResponse> SendSaveIfrs18ReadinessAssessmentAsync(
        SaveIfrs18ReadinessAssessmentRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/ifrs18-assessments",
            request,
            cancellationToken);
        return await ReadRequiredAsync<Ifrs18ReadinessAssessmentResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The IFRS readiness API returned an empty response.");
    }

    private static async Task<IfrsReadinessApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new IfrsReadinessApiException(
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

public sealed class IfrsReadinessApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"IFRS readiness API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class IfrsReadinessOutcomeUnknownException : Exception
{
    public IfrsReadinessOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
