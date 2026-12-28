using System.Net;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IAuthenticationApiClient
{
    Task<LoginResponse> LoginAsync(
        string username,
        string password,
        string? companyCode = null,
        CancellationToken cancellationToken = default);

    Task<AuthenticatedUserResponse> GetCurrentUserAsync(
        CancellationToken cancellationToken = default);

    Task ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default);

    Task LogoutAsync(CancellationToken cancellationToken = default);
}

public sealed class AuthenticationApiClient : IAuthenticationApiClient
{
    private const string BasePath = "/api/v1/auth";
    private readonly HttpClient _httpClient;
    private readonly IAuthSessionStore _sessionStore;

    public AuthenticationApiClient(
        HttpClient httpClient,
        IAuthSessionStore sessionStore)
    {
        ArgumentNullException.ThrowIfNull(httpClient);
        ArgumentNullException.ThrowIfNull(sessionStore);
        _httpClient = httpClient;
        _sessionStore = sessionStore;
    }

    public async Task<LoginResponse> LoginAsync(
        string username,
        string password,
        string? companyCode = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrEmpty(password);

        var request = new LoginRequest(
            username.Trim(),
            password,
            Environment.MachineName,
            NormalizeOptional(companyCode));

        using var response = await _httpClient.PostAsJsonAsync(
            $"{BasePath}/login",
            request,
            cancellationToken);

        var loginResponse = await ReadRequiredAsync<LoginResponse>(response, cancellationToken);
        var expiresAtUtc = new DateTimeOffset(
            DateTime.SpecifyKind(loginResponse.ExpiresAtUtc, DateTimeKind.Utc));
        _sessionStore.SetSession(loginResponse.AccessToken, expiresAtUtc, loginResponse.User);
        return loginResponse;
    }

    public async Task<AuthenticatedUserResponse> GetCurrentUserAsync(
        CancellationToken cancellationToken = default)
    {
        using var response = await _httpClient.GetAsync($"{BasePath}/me", cancellationToken);
        return await ReadRequiredAsync<AuthenticatedUserResponse>(response, cancellationToken);
    }

    public async Task ChangePasswordAsync(
        string currentPassword,
        string newPassword,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(currentPassword);
        ArgumentException.ThrowIfNullOrEmpty(newPassword);

        var request = new ChangePasswordRequest(currentPassword, newPassword);
        using var response = await _httpClient.PostAsJsonAsync(
            $"{BasePath}/change-password",
            request,
            cancellationToken);

        if (!response.IsSuccessStatusCode)
        {
            throw await CreateExceptionAsync(response, cancellationToken);
        }

        _sessionStore.ClearSession(expired: false);
    }

    public async Task LogoutAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await _httpClient.PostAsync(
                $"{BasePath}/logout",
                content: null,
                cancellationToken);

            if (!response.IsSuccessStatusCode &&
                response.StatusCode != HttpStatusCode.Unauthorized)
            {
                throw await CreateExceptionAsync(response, cancellationToken);
            }
        }
        finally
        {
            _sessionStore.ClearSession(expired: false);
        }
    }

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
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
               ?? throw new InvalidOperationException(
                   "The authentication API returned an empty response.");
    }

    private static async Task<AuthenticationApiException> CreateExceptionAsync(
        HttpResponseMessage response,
        CancellationToken cancellationToken)
    {
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        string? problemCode = null;
        string? title = null;
        string? detail = null;
        string? correlationId = null;
        int? retryAfterSeconds = null;

        if (!string.IsNullOrWhiteSpace(body))
        {
            try
            {
                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;
                problemCode = TryGetString(root, "code");
                title = TryGetString(root, "title");
                detail = TryGetString(root, "detail");
                correlationId = TryGetString(root, "correlationId");
                retryAfterSeconds = TryGetInt32(root, "retryAfterSeconds");
            }
            catch (JsonException)
            {
                // Preserve raw body if response is not RFC 9457 JSON.
            }
        }

        return new AuthenticationApiException(
            response.StatusCode,
            problemCode,
            title,
            detail,
            correlationId,
            retryAfterSeconds,
            body);
    }

    private static string? TryGetString(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.String
            ? property.GetString()
            : null;

    private static int? TryGetInt32(JsonElement root, string propertyName) =>
        root.TryGetProperty(propertyName, out var property) &&
        property.ValueKind == JsonValueKind.Number &&
        property.TryGetInt32(out var value)
            ? value
            : null;
}

public sealed class AuthenticationApiException(
    HttpStatusCode statusCode,
    string? problemCode,
    string? title,
    string? detail,
    string? correlationId,
    int? retryAfterSeconds,
    string responseBody)
    : Exception($"Authentication API request failed with HTTP {(int)statusCode}.")
{
    public HttpStatusCode StatusCode { get; } = statusCode;

    public string? ProblemCode { get; } = problemCode;

    public string? Title { get; } = title;

    public string? Detail { get; } = detail;

    public string? CorrelationId { get; } = correlationId;

    public int? RetryAfterSeconds { get; } = retryAfterSeconds;

    public string ResponseBody { get; } = responseBody;
}
