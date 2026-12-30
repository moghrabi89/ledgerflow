using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public sealed class SecurityAdministrationApiClient(HttpClient httpClient) : ISecurityAdministrationApiClient
{
    private const string BasePath = "/api/v1/administration";

    public void SetAccessToken(string? token)
    {
        httpClient.DefaultRequestHeaders.Authorization = string.IsNullOrWhiteSpace(token)
            ? null
            : new AuthenticationHeaderValue("Bearer", token.Trim());
    }

    public async Task<IReadOnlyList<AdministrationUserResponse>> ListUsersAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/users", cancellationToken);
        return await ReadRequiredAsync<AdministrationUserResponse[]>(response, cancellationToken);
    }

    public async Task<AdministrationUserResponse> CreateUserAsync(
        CreateAdministrationUserRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/users",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AdministrationUserResponse>(response, cancellationToken);
    }

    public async Task<AdministrationUserResponse> SetUserStateAsync(
        long userId,
        SetAdministrationUserStateRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BasePath}/users/{userId.ToString(CultureInfo.InvariantCulture)}/state";
        using var response = await httpClient.PutAsJsonAsync(url, request, cancellationToken);
        return await ReadRequiredAsync<AdministrationUserResponse>(response, cancellationToken);
    }

    public async Task<AdministrationUserResponse> ResetUserPasswordAsync(
        long userId,
        ResetAdministrationUserPasswordRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BasePath}/users/{userId.ToString(CultureInfo.InvariantCulture)}/password";
        using var response = await httpClient.PutAsJsonAsync(url, request, cancellationToken);
        return await ReadRequiredAsync<AdministrationUserResponse>(response, cancellationToken);
    }

    public async Task<AdministrationUserResponse> SetUserRolesAsync(
        long userId,
        SetAdministrationUserRolesRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BasePath}/users/{userId.ToString(CultureInfo.InvariantCulture)}/roles";
        using var response = await httpClient.PutAsJsonAsync(url, request, cancellationToken);
        return await ReadRequiredAsync<AdministrationUserResponse>(response, cancellationToken);
    }

    public async Task<IReadOnlyList<AdministrationRoleResponse>> ListRolesAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/roles", cancellationToken);
        return await ReadRequiredAsync<AdministrationRoleResponse[]>(response, cancellationToken);
    }

    public async Task<AdministrationRoleResponse> CreateRoleAsync(
        CreateAdministrationRoleRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        using var response = await httpClient.PostAsJsonAsync(
            $"{BasePath}/roles",
            request,
            cancellationToken);
        return await ReadRequiredAsync<AdministrationRoleResponse>(response, cancellationToken);
    }

    public async Task<AdministrationRoleResponse> SetRolePermissionsAsync(
        long roleId,
        SetAdministrationRolePermissionsRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        var url = $"{BasePath}/roles/{roleId.ToString(CultureInfo.InvariantCulture)}/permissions";
        using var response = await httpClient.PutAsJsonAsync(url, request, cancellationToken);
        return await ReadRequiredAsync<AdministrationRoleResponse>(response, cancellationToken);
    }

    public async Task<AdministrationPermissionCatalogResponse> ListPermissionsAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await httpClient.GetAsync($"{BasePath}/permissions", cancellationToken);
        return await ReadRequiredAsync<AdministrationPermissionCatalogResponse>(response, cancellationToken);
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
               ?? throw new InvalidOperationException("The security administration API returned an empty response.");
    }

    private static async Task<SecurityAdministrationApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        var code = TryProblemExtension(body, "code");
        var detail = TryProblemExtension(body, "detail");
        var correlationId = TryProblemExtension(body, "correlationId");

        return new SecurityAdministrationApiException(
            response.StatusCode,
            code,
            detail,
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

public sealed class SecurityAdministrationApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? detail,
    string? correlationId,
    string responseBody)
    : Exception($"Security administration API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? Detail { get; } = detail;

    public string? CorrelationId { get; } = correlationId;

    public string ResponseBody { get; } = responseBody;
}
