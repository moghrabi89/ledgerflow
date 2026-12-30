using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed record AnalyticsCsvDownloadResponse(
    string FileName,
    string ContentType,
    byte[] ContentBytes);

public interface IAnalyticsApiClient
{
    void SetAccessToken(string? token);

    Task<AnalyticsKpiScorecardResponse> GetScorecardAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsCsvDownloadResponse> ExportScorecardCsvAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsExecutiveScorecardPrintModelResponse> GetScorecardPrintModelAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsMultiPeriodTrendResponse> GetTrendsAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsCsvDownloadResponse> ExportTrendsCsvAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsDimensionalBreakdownResponse> GetDimensionalBreakdownAsync(
        string dimensionType,
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnalyticsKpiTargetResponse>> ListKpiTargetsAsync(
        long? fiscalYearId = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsKpiTargetResponse> UpsertKpiTargetAsync(
        UpsertAnalyticsKpiTargetRequest request,
        CancellationToken cancellationToken = default);

    Task<AnalyticsKpiTargetResponse> ArchiveKpiTargetAsync(
        long targetId,
        ArchiveAnalyticsKpiTargetRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnalyticsSavedReportResponse>> ListSavedReportsAsync(
        string? kind = null,
        string? status = null,
        CancellationToken cancellationToken = default);

    Task<AnalyticsSavedReportResponse> SaveReportAsync(
        SaveAnalyticsReportRequest request,
        CancellationToken cancellationToken = default);

    Task<AnalyticsSavedReportResponse> LockSavedReportAsync(
        long reportId,
        LockAnalyticsSavedReportRequest request,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AnalyticsManagementPackSummaryResponse>> ListManagementPacksAsync(
        CancellationToken cancellationToken = default);

    Task<AnalyticsManagementPackDetailResponse> GetManagementPackAsync(
        long packId,
        CancellationToken cancellationToken = default);

    Task<AnalyticsManagementPackDetailResponse> GenerateManagementPackAsync(
        GenerateAnalyticsManagementPackRequest request,
        CancellationToken cancellationToken = default);

    Task<AnalyticsManagementPackVerificationResponse> VerifyManagementPackAsync(
        long packId,
        CancellationToken cancellationToken = default);

    Task<AnalyticsManagementPackPrintModelResponse> GetManagementPackPrintModelAsync(
        long packId,
        string? purpose = null,
        CancellationToken cancellationToken = default);
}

public sealed class AnalyticsApiClient(HttpClient httpClient) : IAnalyticsApiClient
{
    private const string BasePath = "/api/v1/analytics";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<AnalyticsKpiScorecardResponse> GetScorecardAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = BuildScorecardUrl($"{BasePath}/scorecard", fiscalYearId, accountingPeriodId, asOfDate, purpose: null);
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsKpiScorecardResponse>(response, cancellationToken);
    }

    public async Task<AnalyticsCsvDownloadResponse> ExportScorecardCsvAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        CancellationToken cancellationToken = default)
    {
        var url = BuildScorecardUrl($"{BasePath}/scorecard/export.csv", fiscalYearId, accountingPeriodId, asOfDate, purpose: null);
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadCsvAsync(response, "analytics-scorecard.csv", cancellationToken);
    }

    public async Task<AnalyticsExecutiveScorecardPrintModelResponse> GetScorecardPrintModelAsync(
        long? fiscalYearId = null,
        long? accountingPeriodId = null,
        DateOnly? asOfDate = null,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var url = BuildScorecardUrl($"{BasePath}/scorecard/print-model", fiscalYearId, accountingPeriodId, asOfDate, purpose);
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsExecutiveScorecardPrintModelResponse>(response, cancellationToken);
    }

    public async Task<AnalyticsMultiPeriodTrendResponse> GetTrendsAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default)
    {
        var url = fiscalYearId.HasValue
            ? $"{BasePath}/trends?fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}"
            : $"{BasePath}/trends";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsMultiPeriodTrendResponse>(response, cancellationToken);
    }

    public async Task<AnalyticsCsvDownloadResponse> ExportTrendsCsvAsync(
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default)
    {
        var url = fiscalYearId.HasValue
            ? $"{BasePath}/trends/export.csv?fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}"
            : $"{BasePath}/trends/export.csv";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadCsvAsync(response, "analytics-trends.csv", cancellationToken);
    }

    public async Task<AnalyticsDimensionalBreakdownResponse> GetDimensionalBreakdownAsync(
        string dimensionType,
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dimensionType);

        var queryParts = new List<string>(4)
        {
            $"dimensionType={Uri.EscapeDataString(dimensionType.Trim())}"
        };

        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (fromDate.HasValue)
        {
            queryParts.Add($"fromDate={fromDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (toDate.HasValue)
        {
            queryParts.Add($"toDate={toDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        var url = $"{BasePath}/dimensions?{string.Join("&", queryParts)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsDimensionalBreakdownResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AnalyticsKpiTargetResponse>> ListKpiTargetsAsync(
        long? fiscalYearId = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/kpi-targets"
            : $"{BasePath}/kpi-targets?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsKpiTargetResponse[]>(response, cancellationToken);
    }

    public Task<AnalyticsKpiTargetResponse> UpsertKpiTargetAsync(
        UpsertAnalyticsKpiTargetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AnalyticsKpiTargetResponse>(
                request.CommandId,
                "UpsertAnalyticsKpiTarget",
                "AnalyticsKpiTarget",
                null,
                "KPI target upsert",
                token => SendUpsertKpiTargetAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new AnalyticsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<AnalyticsKpiTargetResponse> ArchiveKpiTargetAsync(
        long targetId,
        ArchiveAnalyticsKpiTargetRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/kpi-targets/{targetId.ToString(CultureInfo.InvariantCulture)}/archive",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AnalyticsKpiTargetResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AnalyticsSavedReportResponse>> ListSavedReportsAsync(
        string? kind = null,
        string? status = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(kind))
        {
            queryParts.Add($"kind={Uri.EscapeDataString(kind.Trim())}");
        }

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/saved-reports"
            : $"{BasePath}/saved-reports?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsSavedReportResponse[]>(response, cancellationToken);
    }

    public Task<AnalyticsSavedReportResponse> SaveReportAsync(
        SaveAnalyticsReportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AnalyticsSavedReportResponse>(
                request.CommandId,
                "SaveAnalyticsReport",
                "AnalyticsSavedReport",
                null,
                "analytics saved report definition",
                token => SendSaveReportAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new AnalyticsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<AnalyticsSavedReportResponse> LockSavedReportAsync(
        long reportId,
        LockAnalyticsSavedReportRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/saved-reports/{reportId.ToString(CultureInfo.InvariantCulture)}/lock",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AnalyticsSavedReportResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AnalyticsManagementPackSummaryResponse>> ListManagementPacksAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/management-packs", cancellationToken);
        return await ReadRequiredAsync<AnalyticsManagementPackSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<AnalyticsManagementPackDetailResponse> GetManagementPackAsync(
        long packId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/management-packs/{packId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsManagementPackDetailResponse>(response, cancellationToken);
    }

    public Task<AnalyticsManagementPackDetailResponse> GenerateManagementPackAsync(
        GenerateAnalyticsManagementPackRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<AnalyticsManagementPackDetailResponse>(
                request.CommandId,
                "GenerateAnalyticsManagementPack",
                "AnalyticsManagementPack",
                null,
                "analytics management pack generation",
                token => SendGenerateManagementPackAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new AnalyticsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    public async Task<AnalyticsManagementPackVerificationResponse> VerifyManagementPackAsync(
        long packId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/management-packs/{packId.ToString(CultureInfo.InvariantCulture)}/verify";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsManagementPackVerificationResponse>(response, cancellationToken);
    }

    public async Task<AnalyticsManagementPackPrintModelResponse> GetManagementPackPrintModelAsync(
        long packId,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var baseUrl = $"{BasePath}/management-packs/{packId.ToString(CultureInfo.InvariantCulture)}/print-model";
        var url = string.IsNullOrWhiteSpace(purpose)
            ? baseUrl
            : $"{baseUrl}?purpose={Uri.EscapeDataString(purpose.Trim())}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AnalyticsManagementPackPrintModelResponse>(response, cancellationToken);
    }

    private async Task<AnalyticsKpiTargetResponse> SendUpsertKpiTargetAsync(
        UpsertAnalyticsKpiTargetRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/kpi-targets",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AnalyticsKpiTargetResponse>(response, cancellationToken);
    }

    private async Task<AnalyticsSavedReportResponse> SendSaveReportAsync(
        SaveAnalyticsReportRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/saved-reports",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AnalyticsSavedReportResponse>(response, cancellationToken);
    }

    private async Task<AnalyticsManagementPackDetailResponse> SendGenerateManagementPackAsync(
        GenerateAnalyticsManagementPackRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/management-packs",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AnalyticsManagementPackDetailResponse>(response, cancellationToken);
    }

    private static string BuildScorecardUrl(
        string baseUrl,
        long? fiscalYearId,
        long? accountingPeriodId,
        DateOnly? asOfDate,
        string? purpose)
    {
        var queryParts = new List<string>(4);
        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (accountingPeriodId.HasValue)
        {
            queryParts.Add($"accountingPeriodId={accountingPeriodId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (asOfDate.HasValue)
        {
            queryParts.Add($"asOfDate={asOfDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            queryParts.Add($"purpose={Uri.EscapeDataString(purpose.Trim())}");
        }

        return queryParts.Count == 0
            ? baseUrl
            : $"{baseUrl}?{string.Join("&", queryParts)}";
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
               ?? throw new InvalidOperationException("The analytics API returned an empty response.");
    }

    private static async Task<AnalyticsCsvDownloadResponse> ReadCsvAsync(
        HttpResponseMessage response,
        string fallbackFileName,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "text/csv";
        var rawFileName = response.Content.Headers.ContentDisposition?.FileNameStar
            ?? response.Content.Headers.ContentDisposition?.FileName;
        var fileName = string.IsNullOrWhiteSpace(rawFileName)
            ? fallbackFileName
            : rawFileName.Trim().Trim('"');

        return new AnalyticsCsvDownloadResponse(fileName, contentType, bytes);
    }

    private static async Task<AnalyticsApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new AnalyticsApiException(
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

public sealed class AnalyticsApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Analytics API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class AnalyticsOutcomeUnknownException : Exception
{
    public AnalyticsOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
