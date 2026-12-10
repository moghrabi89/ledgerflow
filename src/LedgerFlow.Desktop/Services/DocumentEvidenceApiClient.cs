using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts.Documents;

namespace LedgerFlow.Desktop.Services;

public sealed record DocumentEvidenceUploadRequest(
    string RecordType,
    long RecordId,
    string DocumentType,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    Stream Content,
    string ContentHashSha256);

public sealed record DocumentEvidenceVersionUploadRequest(
    long DocumentEvidenceId,
    string FileName,
    string ContentType,
    long ContentLengthBytes,
    Stream Content,
    string ContentHashSha256);

public sealed record DocumentEvidenceDownloadedContent(
    byte[] Content,
    string? ContentType,
    string? FileName);

public interface IDocumentEvidenceApiClient
{
    void SetAccessToken(string accessToken);

    Task<DocumentEvidencePolicyResponse> GetPolicyAsync(
        string recordType,
        long recordId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentEvidenceResponse>> ListAsync(
        string recordType,
        long recordId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<DocumentEvidenceVersionResponse>> ListVersionsAsync(
        long documentEvidenceId,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceResponse> UploadAsync(
        DocumentEvidenceUploadRequest request,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceResponse> AddVersionAsync(
        DocumentEvidenceVersionUploadRequest request,
        CancellationToken cancellationToken);

    Task<DocumentEvidenceDownloadedContent> DownloadAsync(
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken);
}

public sealed class DocumentEvidenceApiClient(HttpClient httpClient)
    : IDocumentEvidenceApiClient
{
    private const string ExpectedHashHeader = "X-Content-SHA256";

    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<DocumentEvidencePolicyResponse> GetPolicyAsync(
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        var uri =
            "/api/v1/documents/policy" +
            $"?recordType={Encode(recordType)}" +
            $"&recordId={recordId.ToString(CultureInfo.InvariantCulture)}";

        using var response = await httpClient.GetAsync(uri, cancellationToken);
        return await ReadRequiredAsync<DocumentEvidencePolicyResponse>(
            response,
            cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentEvidenceResponse>> ListAsync(
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        var uri =
            "/api/v1/documents" +
            $"?recordType={Encode(recordType)}" +
            $"&recordId={recordId.ToString(CultureInfo.InvariantCulture)}";

        using var response = await httpClient.GetAsync(uri, cancellationToken);
        return await ReadRequiredAsync<DocumentEvidenceResponse[]>(
            response,
            cancellationToken);
    }

    public async Task<IReadOnlyList<DocumentEvidenceVersionResponse>> ListVersionsAsync(
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.GetAsync(
            $"/api/v1/documents/{documentEvidenceId.ToString(CultureInfo.InvariantCulture)}/versions",
            cancellationToken);
        return await ReadRequiredAsync<DocumentEvidenceVersionResponse[]>(
            response,
            cancellationToken);
    }

    public async Task<DocumentEvidenceResponse> UploadAsync(
        DocumentEvidenceUploadRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        var uri =
            "/api/v1/documents" +
            $"?recordType={Encode(request.RecordType)}" +
            $"&recordId={request.RecordId.ToString(CultureInfo.InvariantCulture)}" +
            $"&documentType={Encode(request.DocumentType)}" +
            $"&fileName={Encode(request.FileName)}" +
            $"&contentType={Encode(request.ContentType)}" +
            "&requestedClassification=0" +
            "&requestedRetentionDays=1";

        using var message = new HttpRequestMessage(HttpMethod.Post, uri);
        message.Headers.TryAddWithoutValidation(
            ExpectedHashHeader,
            request.ContentHashSha256);
        message.Content = Content(
            request.Content,
            request.ContentType,
            request.ContentLengthBytes);

        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        return await ReadRequiredAsync<DocumentEvidenceResponse>(
            response,
            cancellationToken);
    }

    public async Task<DocumentEvidenceResponse> AddVersionAsync(
        DocumentEvidenceVersionUploadRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Content);

        var uri =
            $"/api/v1/documents/{request.DocumentEvidenceId.ToString(CultureInfo.InvariantCulture)}/versions" +
            $"?fileName={Encode(request.FileName)}" +
            $"&contentType={Encode(request.ContentType)}";

        using var message = new HttpRequestMessage(HttpMethod.Post, uri);
        message.Headers.TryAddWithoutValidation(
            ExpectedHashHeader,
            request.ContentHashSha256);
        message.Content = Content(
            request.Content,
            request.ContentType,
            request.ContentLengthBytes);

        using var response = await httpClient.SendAsync(
            message,
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);
        return await ReadRequiredAsync<DocumentEvidenceResponse>(
            response,
            cancellationToken);
    }

    public async Task<DocumentEvidenceDownloadedContent> DownloadAsync(
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken)
    {
        var suffix = versionNumber is { } version
            ? $"/versions/{version.ToString(CultureInfo.InvariantCulture)}/content"
            : "/content";

        using var response = await httpClient.GetAsync(
            $"/api/v1/documents/{documentEvidenceId.ToString(CultureInfo.InvariantCulture)}{suffix}",
            HttpCompletionOption.ResponseHeadersRead,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        var content = await response.Content.ReadAsByteArrayAsync(cancellationToken);
        var fileName = response.Content.Headers.ContentDisposition?.FileNameStar ??
                       response.Content.Headers.ContentDisposition?.FileName;

        return new(
            content,
            response.Content.Headers.ContentType?.MediaType,
            fileName?.Trim('"'));
    }

    private static StreamContent Content(
        Stream stream,
        string contentType,
        long contentLengthBytes)
    {
        var content = new StreamContent(stream);
        content.Headers.ContentLength = contentLengthBytes;
        content.Headers.ContentType = new MediaTypeHeaderValue(contentType);
        return content;
    }

    private static string Encode(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        return Uri.EscapeDataString(value.Trim());
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        return await response.Content.ReadFromJsonAsync<T>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "The document-evidence API returned an empty response.");
    }

    private static async Task<DocumentEvidenceApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        return new(
            response.StatusCode,
            ProblemValue(body, "code"),
            ProblemValue(body, "detail"),
            body);
    }

    private static string? ProblemValue(string body, string propertyName)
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

public sealed class DocumentEvidenceApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? problemDetail,
    string responseBody)
    : Exception($"Document evidence API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? ProblemDetail { get; } = problemDetail;

    public string ResponseBody { get; } = responseBody;
}
