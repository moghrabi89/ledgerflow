using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts.Privacy;

namespace LedgerFlow.Desktop.Services;

public sealed class PrivacyGovernanceApiClient(HttpClient httpClient) : IPrivacyGovernanceApiClient
{
    private const string GovernanceBasePath = "/api/v1/privacy/governance";
    private const string SubjectRequestsBasePath = "/api/v1/privacy/subject-requests";
    private const string IncidentsBasePath = "/api/v1/privacy/incidents";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<PrivacyRetentionPolicyResponse>> ListRetentionPoliciesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{GovernanceBasePath}/retention-policies",
            cancellationToken);
        return await ReadRequiredAsync<PrivacyRetentionPolicyResponse[]>(response, cancellationToken);
    }

    public async Task<PrivacyRetentionPolicyResponse> CreateRetentionPolicyAsync(
        CreatePrivacyRetentionPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/retention-policies",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyRetentionPolicyResponse>(response, cancellationToken);
    }

    public async Task<PrivacyLegalHoldResponse> PlaceLegalHoldAsync(
        PlacePrivacyLegalHoldRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/legal-holds",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyLegalHoldResponse>(response, cancellationToken);
    }

    public async Task<PrivacyLegalHoldResponse> ReleaseLegalHoldAsync(
        long legalHoldId,
        ReleasePrivacyLegalHoldRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/legal-holds/{legalHoldId.ToString(CultureInfo.InvariantCulture)}/release",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyLegalHoldResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PrivacyNoticeVersionResponse>> ListNoticeVersionsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{GovernanceBasePath}/notices",
            cancellationToken);
        return await ReadRequiredAsync<PrivacyNoticeVersionResponse[]>(response, cancellationToken);
    }

    public async Task<PrivacyNoticeVersionResponse> CreateNoticeVersionAsync(
        CreatePrivacyNoticeVersionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/notices",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyNoticeVersionResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PrivacyProcessingActivityResponse>> ListProcessingActivitiesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync(
            $"{GovernanceBasePath}/processing-activities",
            cancellationToken);
        return await ReadRequiredAsync<PrivacyProcessingActivityResponse[]>(response, cancellationToken);
    }

    public async Task<PrivacyProcessingActivityResponse> CreateProcessingActivityAsync(
        CreatePrivacyProcessingActivityRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/processing-activities",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyProcessingActivityResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<PrivacyConsentResponse>> ListConsentsAsync(
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken = default)
    {
        var url =
            $"{GovernanceBasePath}/consents?subjectType={Uri.EscapeDataString(subjectType.Trim())}" +
            $"&subjectId={subjectId.ToString(CultureInfo.InvariantCulture)}";

        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PrivacyConsentResponse[]>(response, cancellationToken);
    }

    public async Task<PrivacyConsentResponse> GrantConsentAsync(
        GrantPrivacyConsentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/consents",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyConsentResponse>(response, cancellationToken);
    }

    public async Task<PrivacyConsentResponse> WithdrawConsentAsync(
        long consentId,
        WithdrawPrivacyConsentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{GovernanceBasePath}/consents/{consentId.ToString(CultureInfo.InvariantCulture)}/withdraw",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyConsentResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestPageResponse> SearchSubjectRequestsAsync(
        string? status = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        queryParts.Add($"page={page.ToString(CultureInfo.InvariantCulture)}");
        queryParts.Add($"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}");

        var url = $"{SubjectRequestsBasePath}?{string.Join("&", queryParts)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestPageResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestResponse> GetSubjectRequestAsync(
        long requestId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{SubjectRequestsBasePath}/{requestId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestResponse> CreateSubjectRequestAsync(
        CreatePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            SubjectRequestsBasePath,
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestResponse> StartSubjectRequestReviewAsync(
        long requestId,
        ReviewPrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{SubjectRequestsBasePath}/{requestId.ToString(CultureInfo.InvariantCulture)}/review",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestResponse> DecideSubjectRequestAsync(
        long requestId,
        DecidePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{SubjectRequestsBasePath}/{requestId.ToString(CultureInfo.InvariantCulture)}/decision",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestResponse>(response, cancellationToken);
    }

    public async Task<PrivacySubjectRequestResponse> CompleteSubjectRequestAsync(
        long requestId,
        CompletePrivacySubjectRequestRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{SubjectRequestsBasePath}/{requestId.ToString(CultureInfo.InvariantCulture)}/complete",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacySubjectRequestResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentPageResponse> SearchIncidentsAsync(
        string? status = null,
        int page = 1,
        int pageSize = 100,
        CancellationToken cancellationToken = default)
    {
        var queryParts = new List<string>(3);
        if (!string.IsNullOrWhiteSpace(status))
        {
            queryParts.Add($"status={Uri.EscapeDataString(status.Trim())}");
        }

        queryParts.Add($"page={page.ToString(CultureInfo.InvariantCulture)}");
        queryParts.Add($"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}");

        var url = $"{IncidentsBasePath}?{string.Join("&", queryParts)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentPageResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentResponse> GetIncidentAsync(
        long incidentId,
        CancellationToken cancellationToken = default)
    {
        var url = $"{IncidentsBasePath}/{incidentId.ToString(CultureInfo.InvariantCulture)}";
        using var response = await httpClient.GetAsync(url, cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentResponse> CreateIncidentAsync(
        CreatePrivacyIncidentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            IncidentsBasePath,
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentResponse> AssessIncidentAsync(
        long incidentId,
        AssessPrivacyIncidentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{IncidentsBasePath}/{incidentId.ToString(CultureInfo.InvariantCulture)}/assessment",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentResponse> RecordIncidentNotificationsAsync(
        long incidentId,
        RecordPrivacyIncidentNotificationsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{IncidentsBasePath}/{incidentId.ToString(CultureInfo.InvariantCulture)}/notifications",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentResponse>(response, cancellationToken);
    }

    public async Task<PrivacyIncidentResponse> CloseIncidentAsync(
        long incidentId,
        ClosePrivacyIncidentRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{IncidentsBasePath}/{incidentId.ToString(CultureInfo.InvariantCulture)}/close",
            request,
            cancellationToken);
        return await ReadRequiredAsync<PrivacyIncidentResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The privacy governance API returned an empty response.");
    }

    private static async Task<PrivacyGovernanceApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new PrivacyGovernanceApiException(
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

public sealed class PrivacyGovernanceApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? correlationId,
    string responseBody)
    : Exception($"Privacy governance API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}
