using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IBudgetingApiClient
{
    void SetAccessToken(string? token);

    Task<IReadOnlyList<BudgetVersionSummaryResponse>> ListVersionsAsync(
        long? fiscalYearId = null,
        string? budgetCode = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<BudgetVersionDetailResponse> GetVersionDetailAsync(
        long versionId,
        CancellationToken cancellationToken = default);

    Task<BudgetVarianceReportResponse> GetVarianceReportAsync(
        long versionId,
        int? fromPeriodNo = null,
        int? toPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        bool? includeUnbudgeted = null,
        CancellationToken cancellationToken = default);

    Task<RollingForecastReportResponse> GetRollingForecastReportAsync(
        long versionId,
        int? closedThroughPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        CancellationToken cancellationToken = default);

    Task<BudgetVariancePrintModelResponse> GetVariancePrintModelAsync(
        long versionId,
        int? fromPeriodNo = null,
        int? toPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        bool? includeUnbudgeted = null,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<RollingForecastPrintModelResponse> GetRollingForecastPrintModelAsync(
        long versionId,
        int? closedThroughPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<BudgetVersionDetailResponse> CreateVersionDraftAsync(
        CreateBudgetVersionDraftRequest request,
        CancellationToken cancellationToken = default);

    Task<BudgetVersionDetailResponse> ReplaceVersionLinesAsync(
        long versionId,
        ReplaceBudgetVersionLinesRequest request,
        CancellationToken cancellationToken = default);

    Task<BudgetVersionDetailResponse> ApproveVersionAsync(
        long versionId,
        ApproveBudgetVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<BudgetVersionDetailResponse> LockVersionAsync(
        long versionId,
        LockBudgetVersionRequest request,
        CancellationToken cancellationToken = default);

    Task<BudgetRevisionResponse> CreateRevisionDraftAsync(
        long versionId,
        CreateBudgetRevisionDraftRequest request,
        CancellationToken cancellationToken = default);

    Task<BudgetRevisionResponse> ApproveRevisionAsync(
        long revisionId,
        ApproveBudgetRevisionRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class BudgetingApiClient(HttpClient httpClient) : IBudgetingApiClient
{
    private const string BasePath = "/api/v1/budgeting";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<BudgetVersionSummaryResponse>> ListVersionsAsync(
        long? fiscalYearId = null,
        string? budgetCode = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(3);
        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(budgetCode))
        {
            queryParts.Add($"budgetCode={Uri.EscapeDataString(budgetCode.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/versions"
            : $"{BasePath}/versions?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<BudgetVersionSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<BudgetVersionDetailResponse> GetVersionDetailAsync(
        long versionId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<BudgetVersionDetailResponse>(response, cancellationToken);
    }

    public async Task<BudgetVarianceReportResponse> GetVarianceReportAsync(
        long versionId,
        int? fromPeriodNo = null,
        int? toPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        bool? includeUnbudgeted = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildVarianceQueryString(
            fromPeriodNo,
            toPeriodNo,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId,
            includeUnbudgeted,
            purpose: null);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/variance"
            : $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/variance?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<BudgetVarianceReportResponse>(response, cancellationToken);
    }

    public async Task<RollingForecastReportResponse> GetRollingForecastReportAsync(
        long versionId,
        int? closedThroughPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildRollingForecastQueryString(
            closedThroughPeriodNo,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId,
            purpose: null);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/rolling-forecast"
            : $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/rolling-forecast?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<RollingForecastReportResponse>(response, cancellationToken);
    }

    public async Task<BudgetVariancePrintModelResponse> GetVariancePrintModelAsync(
        long versionId,
        int? fromPeriodNo = null,
        int? toPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        bool? includeUnbudgeted = null,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildVarianceQueryString(
            fromPeriodNo,
            toPeriodNo,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId,
            includeUnbudgeted,
            purpose);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/variance/print-model"
            : $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/variance/print-model?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<BudgetVariancePrintModelResponse>(response, cancellationToken);
    }

    public async Task<RollingForecastPrintModelResponse> GetRollingForecastPrintModelAsync(
        long versionId,
        int? closedThroughPeriodNo = null,
        long? accountId = null,
        long? branchId = null,
        long? departmentId = null,
        long? costCenterId = null,
        long? projectId = null,
        long? profitCenterId = null,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildRollingForecastQueryString(
            closedThroughPeriodNo,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId,
            purpose);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/rolling-forecast/print-model"
            : $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/rolling-forecast/print-model?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<RollingForecastPrintModelResponse>(response, cancellationToken);
    }

    public Task<BudgetVersionDetailResponse> CreateVersionDraftAsync(
        CreateBudgetVersionDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetVersionDetailResponse>(
                request.CommandId,
                "CreateBudgetVersionDraft",
                "BudgetVersion",
                null,
                "budget version draft creation",
                token => SendCreateVersionDraftAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<BudgetVersionDetailResponse> ReplaceVersionLinesAsync(
        long versionId,
        ReplaceBudgetVersionLinesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetVersionDetailResponse>(
                request.CommandId,
                "ReplaceBudgetVersionLines",
                "BudgetVersion",
                versionId,
                "budget version lines update",
                token => SendReplaceVersionLinesAsync(versionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<BudgetVersionDetailResponse> ApproveVersionAsync(
        long versionId,
        ApproveBudgetVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetVersionDetailResponse>(
                request.CommandId,
                "ApproveBudgetVersion",
                "BudgetVersion",
                versionId,
                "budget version approval",
                token => SendApproveVersionAsync(versionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<BudgetVersionDetailResponse> LockVersionAsync(
        long versionId,
        LockBudgetVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetVersionDetailResponse>(
                request.CommandId,
                "LockBudgetVersion",
                "BudgetVersion",
                versionId,
                "budget version locking",
                token => SendLockVersionAsync(versionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<BudgetRevisionResponse> CreateRevisionDraftAsync(
        long versionId,
        CreateBudgetRevisionDraftRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetRevisionResponse>(
                request.CommandId,
                "CreateBudgetRevisionDraft",
                "BudgetRevision",
                null,
                "budget revision draft creation",
                token => SendCreateRevisionDraftAsync(versionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public Task<BudgetRevisionResponse> ApproveRevisionAsync(
        long revisionId,
        ApproveBudgetRevisionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<BudgetRevisionResponse>(
                request.CommandId,
                "ApproveBudgetRevision",
                "BudgetRevision",
                revisionId,
                "budget revision approval",
                token => SendApproveRevisionAsync(revisionId, request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new BudgetingOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<BudgetVersionDetailResponse> SendCreateVersionDraftAsync(
        CreateBudgetVersionDraftRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/versions",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetVersionDetailResponse>(response, cancellationToken);
    }

    private async Task<BudgetVersionDetailResponse> SendReplaceVersionLinesAsync(
        long versionId,
        ReplaceBudgetVersionLinesRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/lines",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetVersionDetailResponse>(response, cancellationToken);
    }

    private async Task<BudgetVersionDetailResponse> SendApproveVersionAsync(
        long versionId,
        ApproveBudgetVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/approve",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetVersionDetailResponse>(response, cancellationToken);
    }

    private async Task<BudgetVersionDetailResponse> SendLockVersionAsync(
        long versionId,
        LockBudgetVersionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/lock",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetVersionDetailResponse>(response, cancellationToken);
    }

    private async Task<BudgetRevisionResponse> SendCreateRevisionDraftAsync(
        long versionId,
        CreateBudgetRevisionDraftRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/versions/{versionId.ToString(CultureInfo.InvariantCulture)}/revisions",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetRevisionResponse>(response, cancellationToken);
    }

    private async Task<BudgetRevisionResponse> SendApproveRevisionAsync(
        long revisionId,
        ApproveBudgetRevisionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/revisions/{revisionId.ToString(CultureInfo.InvariantCulture)}/approve",
            request,
            cancellationToken);
        return await ReadRequiredAsync<BudgetRevisionResponse>(response, cancellationToken);
    }

    private static string BuildVarianceQueryString(
        int? fromPeriodNo,
        int? toPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        bool? includeUnbudgeted,
        string? purpose)
    {
        var queryParts = new List<string>(10);
        if (fromPeriodNo.HasValue)
        {
            queryParts.Add($"fromPeriodNo={fromPeriodNo.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (toPeriodNo.HasValue)
        {
            queryParts.Add($"toPeriodNo={toPeriodNo.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        AppendCommonDimensionFilters(
            queryParts,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId);

        if (includeUnbudgeted.HasValue)
        {
            queryParts.Add($"includeUnbudgeted={(includeUnbudgeted.Value ? "true" : "false")}");
        }

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            queryParts.Add($"purpose={Uri.EscapeDataString(purpose.Trim())}");
        }

        return string.Join("&", queryParts);
    }

    private static string BuildRollingForecastQueryString(
        int? closedThroughPeriodNo,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        string? purpose)
    {
        var queryParts = new List<string>(8);
        if (closedThroughPeriodNo.HasValue)
        {
            queryParts.Add($"closedThroughPeriodNo={closedThroughPeriodNo.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        AppendCommonDimensionFilters(
            queryParts,
            accountId,
            branchId,
            departmentId,
            costCenterId,
            projectId,
            profitCenterId);

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            queryParts.Add($"purpose={Uri.EscapeDataString(purpose.Trim())}");
        }

        return string.Join("&", queryParts);
    }

    private static void AppendCommonDimensionFilters(
        List<string> queryParts,
        long? accountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId)
    {
        if (accountId.HasValue)
        {
            queryParts.Add($"accountId={accountId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (branchId.HasValue)
        {
            queryParts.Add($"branchId={branchId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (departmentId.HasValue)
        {
            queryParts.Add($"departmentId={departmentId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (costCenterId.HasValue)
        {
            queryParts.Add($"costCenterId={costCenterId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (projectId.HasValue)
        {
            queryParts.Add($"projectId={projectId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (profitCenterId.HasValue)
        {
            queryParts.Add($"profitCenterId={profitCenterId.Value.ToString(CultureInfo.InvariantCulture)}");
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
               ?? throw new InvalidOperationException("The budgeting API returned an empty response.");
    }

    private static async Task<BudgetingApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new BudgetingApiException(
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

public sealed class BudgetingApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Budgeting API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class BudgetingOutcomeUnknownException : Exception
{
    public BudgetingOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
