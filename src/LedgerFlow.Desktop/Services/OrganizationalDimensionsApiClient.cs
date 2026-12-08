using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IOrganizationalDimensionsApiClient
{
    void SetAccessToken(string accessToken);

    Task<PagedOrganizationalDimensionResponse> SearchAsync(
        string dimensionType,
        string? search,
        bool activeOnly,
        DateOnly? effectiveOn,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<OrganizationalDimensionResponse> CreateAsync(
        CreateOrganizationalDimensionRequest request,
        CancellationToken cancellationToken);

    Task<OrganizationalDimensionResponse> UpdateAsync(
        string dimensionType,
        long dimensionId,
        UpdateOrganizationalDimensionRequest request,
        CancellationToken cancellationToken);

    Task<OrganizationalDimensionResponse> DeactivateAsync(
        string dimensionType,
        long dimensionId,
        string rowVersion,
        CancellationToken cancellationToken);

    Task<OrganizationalDimensionResponse> ReactivateAsync(
        string dimensionType,
        long dimensionId,
        string rowVersion,
        CancellationToken cancellationToken);

    Task<PagedDimensionPolicyResponse> SearchPoliciesAsync(
        string? dimensionType,
        bool activeOnly,
        DateOnly? effectiveOn,
        int page,
        int pageSize,
        CancellationToken cancellationToken);

    Task<DimensionPolicyResponse> CreatePolicyAsync(
        CreateDimensionPolicyRequest request,
        CancellationToken cancellationToken);

    Task<DimensionPolicyResponse> UpdatePolicyAsync(
        long policyId,
        UpdateDimensionPolicyRequest request,
        CancellationToken cancellationToken);

    Task<DimensionPolicyResponse> DeactivatePolicyAsync(
        long policyId,
        string rowVersion,
        CancellationToken cancellationToken);

    Task<DimensionPolicyResponse> ReactivatePolicyAsync(
        long policyId,
        string rowVersion,
        CancellationToken cancellationToken);

    Task<DimensionAssignmentValidationResponse> ValidateAssignmentAsync(
        DimensionAssignmentValidationRequest request,
        CancellationToken cancellationToken);
}

public sealed class OrganizationalDimensionsApiClient(HttpClient httpClient)
    : IOrganizationalDimensionsApiClient
{
    public void SetAccessToken(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        httpClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", accessToken);
    }

    public async Task<PagedOrganizationalDimensionResponse> SearchAsync(
        string dimensionType,
        string? search,
        bool activeOnly,
        DateOnly? effectiveOn,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dimensionType);

        var query = new List<string>
        {
            $"type={Uri.EscapeDataString(dimensionType.Trim())}",
            $"activeOnly={activeOnly.ToString().ToLowerInvariant()}",
            $"page={page.ToString(CultureInfo.InvariantCulture)}",
            $"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}"
        };

        if (!string.IsNullOrWhiteSpace(search))
        {
            query.Add($"search={Uri.EscapeDataString(search.Trim())}");
        }

        if (effectiveOn is { } date)
        {
            query.Add($"effectiveOn={date:yyyy-MM-dd}");
        }

        using var response = await httpClient.GetAsync(
            $"/api/v1/dimensions?{string.Join("&", query)}",
            cancellationToken);

        return await ReadRequiredAsync<PagedOrganizationalDimensionResponse>(
            response,
            cancellationToken);
    }

    public async Task<OrganizationalDimensionResponse> CreateAsync(
        CreateOrganizationalDimensionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/dimensions",
            request,
            cancellationToken);

        return await ReadRequiredAsync<OrganizationalDimensionResponse>(
            response,
            cancellationToken);
    }

    public async Task<OrganizationalDimensionResponse> UpdateAsync(
        string dimensionType,
        long dimensionId,
        UpdateOrganizationalDimensionRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/dimensions/{Uri.EscapeDataString(dimensionType)}/{dimensionId}",
            request,
            cancellationToken);

        return await ReadRequiredAsync<OrganizationalDimensionResponse>(
            response,
            cancellationToken);
    }

    public Task<OrganizationalDimensionResponse> DeactivateAsync(
        string dimensionType,
        long dimensionId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        ChangeStateAsync(
            dimensionType,
            dimensionId,
            "deactivate",
            rowVersion,
            cancellationToken);

    public Task<OrganizationalDimensionResponse> ReactivateAsync(
        string dimensionType,
        long dimensionId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        ChangeStateAsync(
            dimensionType,
            dimensionId,
            "reactivate",
            rowVersion,
            cancellationToken);

    public async Task<PagedDimensionPolicyResponse> SearchPoliciesAsync(
        string? dimensionType,
        bool activeOnly,
        DateOnly? effectiveOn,
        int page,
        int pageSize,
        CancellationToken cancellationToken)
    {
        var query = new List<string>
        {
            $"activeOnly={activeOnly.ToString().ToLowerInvariant()}",
            $"page={page.ToString(CultureInfo.InvariantCulture)}",
            $"pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}"
        };

        if (!string.IsNullOrWhiteSpace(dimensionType))
        {
            query.Add($"dimensionType={Uri.EscapeDataString(dimensionType.Trim())}");
        }

        if (effectiveOn is { } date)
        {
            query.Add($"effectiveOn={date:yyyy-MM-dd}");
        }

        using var response = await httpClient.GetAsync(
            $"/api/v1/dimension-policies?{string.Join("&", query)}",
            cancellationToken);

        return await ReadRequiredAsync<PagedDimensionPolicyResponse>(
            response,
            cancellationToken);
    }

    public async Task<DimensionPolicyResponse> CreatePolicyAsync(
        CreateDimensionPolicyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/dimension-policies",
            request,
            cancellationToken);

        return await ReadRequiredAsync<DimensionPolicyResponse>(
            response,
            cancellationToken);
    }

    public async Task<DimensionPolicyResponse> UpdatePolicyAsync(
        long policyId,
        UpdateDimensionPolicyRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PutAsJsonAsync(
            $"/api/v1/dimension-policies/{policyId}",
            request,
            cancellationToken);

        return await ReadRequiredAsync<DimensionPolicyResponse>(
            response,
            cancellationToken);
    }

    public Task<DimensionPolicyResponse> DeactivatePolicyAsync(
        long policyId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        ChangePolicyStateAsync(
            policyId,
            "deactivate",
            rowVersion,
            cancellationToken);

    public Task<DimensionPolicyResponse> ReactivatePolicyAsync(
        long policyId,
        string rowVersion,
        CancellationToken cancellationToken) =>
        ChangePolicyStateAsync(
            policyId,
            "reactivate",
            rowVersion,
            cancellationToken);

    public async Task<DimensionAssignmentValidationResponse> ValidateAssignmentAsync(
        DimensionAssignmentValidationRequest request,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            "/api/v1/dimensions/validate-assignment",
            request,
            cancellationToken);

        return await ReadRequiredAsync<DimensionAssignmentValidationResponse>(
            response,
            cancellationToken);
    }

    private async Task<OrganizationalDimensionResponse> ChangeStateAsync(
        string dimensionType,
        long dimensionId,
        string action,
        string rowVersion,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/dimensions/{Uri.EscapeDataString(dimensionType)}/{dimensionId}/{action}",
            new OrganizationalDimensionStateChangeRequest(rowVersion),
            cancellationToken);

        return await ReadRequiredAsync<OrganizationalDimensionResponse>(
            response,
            cancellationToken);
    }

    private async Task<DimensionPolicyResponse> ChangePolicyStateAsync(
        long policyId,
        string action,
        string rowVersion,
        CancellationToken cancellationToken)
    {
        using var response = await httpClient.PostAsJsonAsync(
            $"/api/v1/dimension-policies/{policyId}/{action}",
            new DimensionPolicyStateChangeRequest(rowVersion),
            cancellationToken);

        return await ReadRequiredAsync<DimensionPolicyResponse>(
            response,
            cancellationToken);
    }

    private static async Task<T> ReadRequiredAsync<T>(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new OrganizationalDimensionApiException(
                response.StatusCode,
                body);
        }

        return await response.Content.ReadFromJsonAsync<T>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException(
                   "The organizational dimension API returned an empty response.");
    }
}

public sealed class OrganizationalDimensionApiException(
    HttpStatusCode statusCode,
    string responseBody)
    : Exception($"Organizational dimension API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string ResponseBody { get; } = responseBody;
}
