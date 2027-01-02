using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IEInvoicingApiClient
{
    void SetAccessToken(string? token);

    Task<EInvoiceCompanyConfigResponse?> GetConfigAsync(CancellationToken cancellationToken = default);

    Task<EInvoiceCompanyConfigResponse> UpsertConfigAsync(
        UpsertEInvoiceCompanyConfigRequest request,
        CancellationToken cancellationToken = default);

    Task<EInvoiceSubmissionPageResponse> GetSubmissionsAsync(
        string? status = null,
        long? customerDocumentId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default);

    Task<EInvoiceSubmissionResponse> SubmitDocumentAsync(
        SubmitEInvoiceRequest request,
        CancellationToken cancellationToken = default);

    Task<EInvoiceSubmissionResponse> ReconcileReadbackAsync(
        long submissionId,
        ReconcileEInvoiceReadbackRequest? request = null,
        CancellationToken cancellationToken = default);

    Task<EInvoiceSubmissionResponse> ResubmitAsync(
        long submissionId,
        ResubmitEInvoiceRequest? request = null,
        CancellationToken cancellationToken = default);
}

public sealed class EInvoicingApiClient(HttpClient httpClient) : IEInvoicingApiClient
{
    private const string BasePath = "/api/v1/einvoicing";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<EInvoiceCompanyConfigResponse?> GetConfigAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            BasePath + "/config",
            cancellationToken);
        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            return null;
        }

        return await ReadRequiredAsync<EInvoiceCompanyConfigResponse>(response, cancellationToken);
    }

    public async Task<EInvoiceCompanyConfigResponse> UpsertConfigAsync(
        UpsertEInvoiceCompanyConfigRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PutAsJsonAsync(
            BasePath + "/config",
            request,
            cancellationToken);
        return await ReadRequiredAsync<EInvoiceCompanyConfigResponse>(response, cancellationToken);
    }

    public async Task<EInvoiceSubmissionPageResponse> GetSubmissionsAsync(
        string? status = null,
        long? customerDocumentId = null,
        int page = 1,
        int pageSize = 50,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>
        {
            "page=" + page.ToString(CultureInfo.InvariantCulture),
            "pageSize=" + pageSize.ToString(CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add("status=" + Uri.EscapeDataString(status.Trim()));
        }

        if (customerDocumentId is not null)
        {
            queryParts.Add("customerDocumentId=" + customerDocumentId.Value.ToString(CultureInfo.InvariantCulture));
        }

        var url = BasePath + "/submissions?" + string.Join("&", queryParts);
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<EInvoiceSubmissionPageResponse>(response, cancellationToken);
    }

    public async Task<EInvoiceSubmissionResponse> SubmitDocumentAsync(
        SubmitEInvoiceRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            BasePath + "/submissions",
            request,
            cancellationToken);
        return await ReadRequiredAsync<EInvoiceSubmissionResponse>(response, cancellationToken);
    }

    public async Task<EInvoiceSubmissionResponse> ReconcileReadbackAsync(
        long submissionId,
        ReconcileEInvoiceReadbackRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            SubmissionRoute(submissionId) + "/readback",
            request ?? new ReconcileEInvoiceReadbackRequest(null),
            cancellationToken);
        return await ReadRequiredAsync<EInvoiceSubmissionResponse>(response, cancellationToken);
    }

    public async Task<EInvoiceSubmissionResponse> ResubmitAsync(
        long submissionId,
        ResubmitEInvoiceRequest? request = null,
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.PostAsJsonAsync(
            SubmissionRoute(submissionId) + "/resubmit",
            request ?? new ResubmitEInvoiceRequest(null, null),
            cancellationToken);
        return await ReadRequiredAsync<EInvoiceSubmissionResponse>(response, cancellationToken);
    }

    private static string SubmissionRoute(long submissionId) =>
        BasePath + "/submissions/" + submissionId.ToString(CultureInfo.InvariantCulture);

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new EInvoicingApiException(response.StatusCode, body);
        }

        return await response.Content.ReadFromJsonAsync<T>(cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("The e-invoicing API returned an empty response.");
    }
}

public sealed class EInvoicingApiException(HttpStatusCode statusCode, string responseBody)
    : Exception($"E-invoicing API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;

    public string? ProblemCode
    {
        get
        {
            try
            {
                using var document = JsonDocument.Parse(ResponseBody);
                return document.RootElement.TryGetProperty("code", out var code)
                    ? code.GetString()
                    : null;
            }
            catch (JsonException)
            {
                return null;
            }
        }
    }
}
