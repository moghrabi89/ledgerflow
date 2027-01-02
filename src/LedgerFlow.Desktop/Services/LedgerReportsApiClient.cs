using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed class LedgerReportsApiClient(HttpClient httpClient) : ILedgerReportsApiClient
{
    private const string ReportsBasePath = "/api/v1/reports";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<TrialBalanceReportResponse> GetTrialBalanceAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/trial-balance?fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<TrialBalanceReportResponse>(response, cancellationToken);
    }

    public async Task<TrialBalancePrintModelResponse> GetTrialBalancePrintModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string purpose = "Print",
        CancellationToken cancellationToken = default)
    {
        var segment = string.Equals(purpose, "Export", StringComparison.OrdinalIgnoreCase)
            ? "export-model"
            : "print-model";
        var url = $"{ReportsBasePath}/trial-balance/{segment}?fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<TrialBalancePrintModelResponse>(response, cancellationToken);
    }

    public async Task<GeneralLedgerReportResponse> GetGeneralLedgerAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/general-ledger?accountId={accountId.ToString(CultureInfo.InvariantCulture)}&fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<GeneralLedgerReportResponse>(response, cancellationToken);
    }

    public async Task<AccountStatementReportResponse> GetAccountStatementAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/account-statement?accountId={accountId.ToString(CultureInfo.InvariantCulture)}&fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<AccountStatementReportResponse>(response, cancellationToken);
    }

    public async Task<PartyStatementReportResponse> GetCustomerStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/customer-statement?partyId={partyId.ToString(CultureInfo.InvariantCulture)}&fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PartyStatementReportResponse>(response, cancellationToken);
    }

    public async Task<PartyStatementReportResponse> GetSupplierStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/supplier-statement?partyId={partyId.ToString(CultureInfo.InvariantCulture)}&fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PartyStatementReportResponse>(response, cancellationToken);
    }

    public async Task<GeneralJournalReportResponse> GetGeneralJournalAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default)
    {
        var url = $"{ReportsBasePath}/general-journal?fromDate={FormatDate(fromDate)}&toDate={FormatDate(toDate)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<GeneralJournalReportResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AccountResponse>> ListPostingAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            "/api/v1/accounts?postingOnly=true&activeOnly=true&page=1&pageSize=200",
            cancellationToken);
        var paged = await ReadRequiredAsync<PagedAccountResponse>(response, cancellationToken);
        return paged.Items;
    }

    public async Task<IReadOnlyList<PartyResponse>> ListPartiesAsync(
        string? partyType = null,
        CancellationToken cancellationToken = default)
    {
        var url = string.IsNullOrWhiteSpace(partyType)
            ? "/api/v1/parties?page=1&pageSize=200"
            : $"/api/v1/parties?page=1&pageSize=200&type={Uri.EscapeDataString(partyType.Trim())}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        var paged = await ReadRequiredAsync<PagedPartyResponse>(response, cancellationToken);
        return paged.Items;
    }

    private static string FormatDate(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The ledger reports API returned an empty response.");
    }

    private static async Task<LedgerReportsApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new LedgerReportsApiException(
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

public sealed class LedgerReportsApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Ledger reports API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}
