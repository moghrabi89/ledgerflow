using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IFinancialStatementsApiClient
{
    void SetAccessToken(string? token);

    Task<FinancialStatementPackageResponse> GetPackageAsync(
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        long? comparativeFiscalYearId = null,
        DateOnly? comparativeFromDate = null,
        DateOnly? comparativeToDate = null,
        long? reportMappingVersionId = null,
        string? dimensionKind = null,
        long? dimensionId = null,
        bool includeNotes = true,
        CancellationToken cancellationToken = default);

    Task<FinancialStatementDrilldownResponse> GetLineDrilldownAsync(
        long reportMappingVersionId,
        string lineCode,
        DateOnly fromDate,
        DateOnly toDate,
        string? dimensionKind = null,
        long? dimensionId = null,
        CancellationToken cancellationToken = default);

    Task<FinancialStatementPrintModelResponse> GetPackagePrintModelAsync(
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        long? comparativeFiscalYearId = null,
        DateOnly? comparativeFromDate = null,
        DateOnly? comparativeToDate = null,
        long? reportMappingVersionId = null,
        string? dimensionKind = null,
        long? dimensionId = null,
        bool includeNotes = true,
        string? purpose = null,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse>> ListPublishedPackagesAsync(
        string? packageCode = null,
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default);

    Task<PublishedFinancialStatementPackageDetailResponse> GetPublishedPackageAsync(
        long packageId,
        CancellationToken cancellationToken = default);

    Task<PublishedFinancialStatementPackageDetailResponse> PublishPackageAsync(
        PublishFinancialStatementPackageRequest request,
        CancellationToken cancellationToken = default);
}

public sealed class FinancialStatementsApiClient(HttpClient httpClient) : IFinancialStatementsApiClient
{
    private const string BasePath = "/api/v1/financial-statements";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<FinancialStatementPackageResponse> GetPackageAsync(
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        long? comparativeFiscalYearId = null,
        DateOnly? comparativeFromDate = null,
        DateOnly? comparativeToDate = null,
        long? reportMappingVersionId = null,
        string? dimensionKind = null,
        long? dimensionId = null,
        bool includeNotes = true,
        CancellationToken cancellationToken = default)
    {
        var query = BuildPackageQueryString(
            fiscalYearId,
            fromDate,
            toDate,
            comparativeFiscalYearId,
            comparativeFromDate,
            comparativeToDate,
            reportMappingVersionId,
            dimensionKind,
            dimensionId,
            includeNotes,
            purpose: null);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/package"
            : $"{BasePath}/package?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<FinancialStatementPackageResponse>(response, cancellationToken);
    }

    public async Task<FinancialStatementDrilldownResponse> GetLineDrilldownAsync(
        long reportMappingVersionId,
        string lineCode,
        DateOnly fromDate,
        DateOnly toDate,
        string? dimensionKind = null,
        long? dimensionId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(lineCode);

        var queryParts = new List<string>(6)
        {
            $"reportMappingVersionId={reportMappingVersionId.ToString(CultureInfo.InvariantCulture)}",
            $"lineCode={Uri.EscapeDataString(lineCode.Trim())}",
            $"fromDate={fromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}",
            $"toDate={toDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}"
        };

        if (!string.IsNullOrWhiteSpace(dimensionKind))
        {
            queryParts.Add($"dimensionKind={Uri.EscapeDataString(dimensionKind.Trim())}");
        }

        if (dimensionId.HasValue)
        {
            queryParts.Add($"dimensionId={dimensionId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        var url = $"{BasePath}/drilldown?{string.Join("&", queryParts)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<FinancialStatementDrilldownResponse>(response, cancellationToken);
    }

    public async Task<FinancialStatementPrintModelResponse> GetPackagePrintModelAsync(
        long? fiscalYearId = null,
        DateOnly? fromDate = null,
        DateOnly? toDate = null,
        long? comparativeFiscalYearId = null,
        DateOnly? comparativeFromDate = null,
        DateOnly? comparativeToDate = null,
        long? reportMappingVersionId = null,
        string? dimensionKind = null,
        long? dimensionId = null,
        bool includeNotes = true,
        string? purpose = null,
        CancellationToken cancellationToken = default)
    {
        var query = BuildPackageQueryString(
            fiscalYearId,
            fromDate,
            toDate,
            comparativeFiscalYearId,
            comparativeFromDate,
            comparativeToDate,
            reportMappingVersionId,
            dimensionKind,
            dimensionId,
            includeNotes,
            purpose);

        var url = string.IsNullOrEmpty(query)
            ? $"{BasePath}/package/print-model"
            : $"{BasePath}/package/print-model?{query}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<FinancialStatementPrintModelResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse>> ListPublishedPackagesAsync(
        string? packageCode = null,
        long? fiscalYearId = null,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(2);
        if (!string.IsNullOrWhiteSpace(packageCode))
        {
            queryParts.Add($"packageCode={Uri.EscapeDataString(packageCode.Trim())}");
        }

        if (fiscalYearId.HasValue)
        {
            queryParts.Add($"fiscalYearId={fiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        var url = queryParts.Count == 0
            ? $"{BasePath}/packages"
            : $"{BasePath}/packages?{string.Join("&", queryParts)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PublishedFinancialStatementPackageSummaryResponse[]>(response, cancellationToken);
    }

    public async Task<PublishedFinancialStatementPackageDetailResponse> GetPublishedPackageAsync(
        long packageId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{BasePath}/packages/{packageId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PublishedFinancialStatementPackageDetailResponse>(response, cancellationToken);
    }

    public Task<PublishedFinancialStatementPackageDetailResponse> PublishPackageAsync(
        PublishFinancialStatementPackageRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        return FinancialCommandHttpExecutor.ExecuteAsync(
            httpClient,
            new FinancialCommandRecoverySpec<PublishedFinancialStatementPackageDetailResponse>(
                request.CommandId,
                "PublishFinancialStatementPackage",
                "FinancialStatementPackage",
                null,
                "financial statement package publication",
                token => SendPublishPackageAsync(request, token),
                async (response, token) => await CreateExceptionAsync(response, token),
                (commandId, message, inner) => new FinancialStatementsOutcomeUnknownException(commandId, message, inner)),
            cancellationToken);
    }

    private async Task<PublishedFinancialStatementPackageDetailResponse> SendPublishPackageAsync(
        PublishFinancialStatementPackageRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/packages/publish",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PublishedFinancialStatementPackageDetailResponse>(response, cancellationToken);
    }

    private static string BuildPackageQueryString(
        long? fiscalYearId,
        DateOnly? fromDate,
        DateOnly? toDate,
        long? comparativeFiscalYearId,
        DateOnly? comparativeFromDate,
        DateOnly? comparativeToDate,
        long? reportMappingVersionId,
        string? dimensionKind,
        long? dimensionId,
        bool includeNotes,
        string? purpose)
    {
        var queryParts = new List<string>(11);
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

        if (comparativeFiscalYearId.HasValue)
        {
            queryParts.Add($"comparativeFiscalYearId={comparativeFiscalYearId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (comparativeFromDate.HasValue)
        {
            queryParts.Add($"comparativeFromDate={comparativeFromDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (comparativeToDate.HasValue)
        {
            queryParts.Add($"comparativeToDate={comparativeToDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}");
        }

        if (reportMappingVersionId.HasValue)
        {
            queryParts.Add($"reportMappingVersionId={reportMappingVersionId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        if (!string.IsNullOrWhiteSpace(dimensionKind))
        {
            queryParts.Add($"dimensionKind={Uri.EscapeDataString(dimensionKind.Trim())}");
        }

        if (dimensionId.HasValue)
        {
            queryParts.Add($"dimensionId={dimensionId.Value.ToString(CultureInfo.InvariantCulture)}");
        }

        queryParts.Add($"includeNotes={(includeNotes ? "true" : "false")}");

        if (!string.IsNullOrWhiteSpace(purpose))
        {
            queryParts.Add($"purpose={Uri.EscapeDataString(purpose.Trim())}");
        }

        return string.Join("&", queryParts);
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
               ?? throw new InvalidOperationException("The financial statements API returned an empty response.");
    }

    private static async Task<FinancialStatementsApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new FinancialStatementsApiException(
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

public sealed class FinancialStatementsApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Financial statements API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}

public sealed class FinancialStatementsOutcomeUnknownException : Exception
{
    public FinancialStatementsOutcomeUnknownException(
        Guid commandId,
        string message,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CommandId = commandId;
    }

    public Guid CommandId { get; }
}
