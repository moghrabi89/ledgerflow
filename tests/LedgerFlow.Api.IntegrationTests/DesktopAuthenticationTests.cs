using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class DesktopAuthenticationTests
{
    private static readonly AuthenticatedUserResponse SampleUser = new(
        42,
        "accountant",
        "Jordan Accountant",
        [PermissionKeys.JournalCreate, PermissionKeys.ReportsView]);

    [Fact]
    public void AuthSessionStoreSetAndClearRaiseExpectedEvents()
    {
        var store = new AuthSessionStore();
        var sessionChangedCount = 0;
        var sessionExpiredCount = 0;
        store.SessionChanged += (_, _) => sessionChangedCount++;
        store.SessionExpired += (_, _) => sessionExpiredCount++;

        Assert.False(store.IsAuthenticated);
        Assert.Null(store.AccessToken);
        Assert.Null(store.CurrentUser);
        Assert.Null(store.ExpiresAtUtc);

        var expiresAt = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        store.SetSession("  opaque-token-123  ", expiresAt, SampleUser);

        Assert.True(store.IsAuthenticated);
        Assert.Equal("opaque-token-123", store.AccessToken);
        Assert.Equal(expiresAt, store.ExpiresAtUtc);
        Assert.Equal(SampleUser, store.CurrentUser);
        Assert.Equal(1, sessionChangedCount);
        Assert.Equal(0, sessionExpiredCount);

        store.ClearSession(expired: false);

        Assert.False(store.IsAuthenticated);
        Assert.Null(store.AccessToken);
        Assert.Null(store.CurrentUser);
        Assert.Null(store.ExpiresAtUtc);
        Assert.Equal(2, sessionChangedCount);
        Assert.Equal(0, sessionExpiredCount);

        // Clearing when already unauthenticated should not fire duplicate events.
        store.ClearSession(expired: true);
        Assert.Equal(2, sessionChangedCount);
        Assert.Equal(0, sessionExpiredCount);

        // Expiring an active session raises both SessionChanged and SessionExpired.
        store.SetSession("opaque-token-456", expiresAt, SampleUser);
        store.ClearSession(expired: true);

        Assert.False(store.IsAuthenticated);
        Assert.Equal(4, sessionChangedCount);
        Assert.Equal(1, sessionExpiredCount);
    }

    [Fact]
    public async Task BearerHandlerAttachesTokenPerRequestAndClearsSessionOnProtectedUnauthorized()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new AuthSessionStore();
        var expiredCount = 0;
        store.SessionExpired += (_, _) => expiredCount++;
        store.SetSession("token-abc", DateTimeOffset.UtcNow.AddHours(1), SampleUser);

        AuthenticationHeaderValue? observedAuth = null;
        var inner = new StubHttpMessageHandler((request, _) =>
        {
            observedAuth = request.Headers.Authorization;
            return Task.FromResult(request.RequestUri?.AbsolutePath == "/api/v1/protected"
                ? new HttpResponseMessage(HttpStatusCode.OK)
                : new HttpResponseMessage(HttpStatusCode.Unauthorized));
        });

        using var httpClient = new HttpClient(new BearerSessionDelegatingHandler(store, inner))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };

        using var okResponse = await httpClient.GetAsync("/api/v1/protected", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);
        Assert.NotNull(observedAuth);
        Assert.Equal("Bearer", observedAuth.Scheme);
        Assert.Equal("token-abc", observedAuth.Parameter);
        Assert.Null(httpClient.DefaultRequestHeaders.Authorization);
        Assert.True(store.IsAuthenticated);
        Assert.Equal(0, expiredCount);

        using var unauthorizedResponse = await httpClient.GetAsync("/api/v1/journals", cancellationToken);
        Assert.Equal(HttpStatusCode.Unauthorized, unauthorizedResponse.StatusCode);
        Assert.False(store.IsAuthenticated);
        Assert.Null(store.AccessToken);
        Assert.Equal(1, expiredCount);
    }

    [Fact]
    public async Task BearerHandlerIgnoresUnauthorizedResponseFromLoginEndpoint()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new AuthSessionStore();
        var expiredCount = 0;
        store.SessionExpired += (_, _) => expiredCount++;
        store.SetSession("existing-token", DateTimeOffset.UtcNow.AddHours(1), SampleUser);

        var inner = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)));

        using var httpClient = new HttpClient(new BearerSessionDelegatingHandler(store, inner))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };

        using var response = await httpClient.PostAsync(
            "/api/v1/auth/login",
            content: null,
            cancellationToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.True(store.IsAuthenticated);
        Assert.Equal(0, expiredCount);
    }

    [Fact]
    public async Task AuthenticationApiClientHandlesLoginChangePasswordLogoutAndProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new AuthSessionStore();
        var expiresUtc = new DateTime(2026, 12, 31, 18, 0, 0, DateTimeKind.Utc);
        var returnLockedProblem = false;

        var inner = new StubHttpMessageHandler((request, _) =>
        {
            var path = request.RequestUri?.AbsolutePath;
            if (path == "/api/v1/auth/login")
            {
                if (returnLockedProblem)
                {
                    var problemJson = JsonSerializer.Serialize(new
                    {
                        type = "https://ledgerflow.local/problems/auth_account_locked",
                        title = "Authentication temporarily blocked",
                        status = 429,
                        detail = "The account is temporarily locked.",
                        code = "AUTH_ACCOUNT_LOCKED",
                        correlationId = "corr-99",
                        retryAfterSeconds = 45
                    });
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.TooManyRequests)
                    {
                        Content = new StringContent(problemJson, Encoding.UTF8, "application/problem+json")
                    });
                }

                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    new LoginResponse("session-token-1", expiresUtc, SampleUser)));
            }

            if (path == "/api/v1/auth/change-password")
            {
                Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
                Assert.Equal("session-token-1", request.Headers.Authorization?.Parameter);
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            if (path == "/api/v1/auth/logout")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var httpClient = new HttpClient(new BearerSessionDelegatingHandler(store, inner))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var client = new AuthenticationApiClient(httpClient, store);

        var login = await client.LoginAsync("accountant", "ValidPass123!", "JO01", cancellationToken);
        Assert.Equal("session-token-1", login.AccessToken);
        Assert.True(store.IsAuthenticated);
        Assert.Equal("session-token-1", store.AccessToken);
        Assert.NotNull(store.CurrentUser);
        Assert.Equal(SampleUser.Id, store.CurrentUser.Id);
        Assert.Equal(SampleUser.Username, store.CurrentUser.Username);
        Assert.Equal(SampleUser.DisplayName, store.CurrentUser.DisplayName);
        Assert.Equal(SampleUser.Permissions, store.CurrentUser.Permissions);

        await client.ChangePasswordAsync("ValidPass123!", "NewStrongPassword123!", cancellationToken);
        Assert.False(store.IsAuthenticated);
        Assert.Null(store.AccessToken);

        store.SetSession("stale-token", DateTimeOffset.UtcNow.AddMinutes(5), SampleUser);
        await client.LogoutAsync(cancellationToken);
        Assert.False(store.IsAuthenticated);

        returnLockedProblem = true;
        var exception = await Assert.ThrowsAsync<AuthenticationApiException>(() =>
            client.LoginAsync("accountant", "WrongPass", null, cancellationToken));

        Assert.Equal(HttpStatusCode.TooManyRequests, exception.StatusCode);
        Assert.Equal("AUTH_ACCOUNT_LOCKED", exception.ProblemCode);
        Assert.Equal("corr-99", exception.CorrelationId);
        Assert.Equal(45, exception.RetryAfterSeconds);
        Assert.Equal("The account is temporarily locked.", exception.Detail);
    }

    [Fact]
    public async Task LoginDialogViewModelValidatesInputsHandlesErrorsAndSwitchesCulture()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var localization = new LocalizationService("en-US");
        var fakeAuth = new FakeAuthenticationApiClient();
        var viewModel = new LoginDialogViewModel(fakeAuth, localization, sessionExpired: true);

        Assert.True(viewModel.IsSessionExpiredNoticeVisible);
        Assert.Equal(FlowDirection.LeftToRight, viewModel.LayoutDirection);

        var missingUsername = await viewModel.SignInAsync("secret", cancellationToken);
        Assert.False(missingUsername);
        Assert.True(viewModel.HasError);
        Assert.False(viewModel.IsSessionExpiredNoticeVisible);
        Assert.Equal("Username is required.", viewModel.StatusMessage);

        localization.SetCulture("ar-JO");
        Assert.Equal(FlowDirection.RightToLeft, viewModel.LayoutDirection);
        Assert.Equal("اسم المستخدم مطلوب.", viewModel.StatusMessage);

        viewModel.Username = "accountant";
        var missingSecretResult = await viewModel.SignInAsync(string.Empty, cancellationToken);
        Assert.False(missingSecretResult);
        Assert.Equal("كلمة المرور مطلوبة.", viewModel.StatusMessage);

        fakeAuth.LoginException = new AuthenticationApiException(
            HttpStatusCode.Unauthorized,
            "AUTH_INVALID_CREDENTIALS",
            "Authentication failed",
            "Invalid",
            null,
            null,
            string.Empty);

        localization.SetCulture("en-US");
        var invalidCreds = await viewModel.SignInAsync("wrong", cancellationToken);
        Assert.False(invalidCreds);
        Assert.True(viewModel.HasError);
        Assert.Equal("Invalid username or password.", viewModel.StatusMessage);

        fakeAuth.LoginException = null;
        fakeAuth.NextLoginResponse = new LoginResponse(
            "tok-777",
            DateTime.UtcNow.AddHours(1),
            SampleUser);

        var succeeded = await viewModel.SignInAsync("ValidPassword123!", cancellationToken);
        Assert.True(succeeded);
        Assert.False(viewModel.HasError);
        Assert.NotNull(viewModel.AuthenticatedSession);
        Assert.Equal("Signed in as Jordan Accountant.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task ChangePasswordDialogViewModelValidatesPolicyMismatchAndSwitchesCulture()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var localization = new LocalizationService("en-US");
        var fakeAuth = new FakeAuthenticationApiClient();
        var viewModel = new ChangePasswordDialogViewModel(fakeAuth, localization);

        Assert.False(await viewModel.ChangePasswordAsync(string.Empty, "NewPassword123!", "NewPassword123!", cancellationToken));
        Assert.True(viewModel.HasError);
        Assert.Equal("Current password is required.", viewModel.StatusMessage);

        Assert.False(await viewModel.ChangePasswordAsync("CurrentPass123!", "short", "short", cancellationToken));
        Assert.Equal("New password must contain between 12 and 256 non-blank characters.", viewModel.StatusMessage);

        Assert.False(await viewModel.ChangePasswordAsync("CurrentPass123!", "NewStrongPass123!", "MismatchPass123!", cancellationToken));
        Assert.Equal("New password and confirmation do not match.", viewModel.StatusMessage);

        localization.SetCulture("ar-JO");
        Assert.Equal(FlowDirection.RightToLeft, viewModel.LayoutDirection);
        Assert.Equal("كلمة المرور الجديدة وتأكيدها غير متطابقين.", viewModel.StatusMessage);

        var changed = await viewModel.ChangePasswordAsync(
            "CurrentPass123!",
            "NewStrongPass123!",
            "NewStrongPass123!",
            cancellationToken);
        Assert.True(changed);
        Assert.True(viewModel.PasswordChanged);
        Assert.False(viewModel.HasError);
        Assert.Equal("تم تحديث كلمة المرور بنجاح. يرجى تسجيل الدخول مجدداً.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task MainWindowViewModelCoordinatesLoginCompatibilitySignOutAndExpiry()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var store = new AuthSessionStore();
        var localization = new LocalizationService("en-US");

        var inner = new StubHttpMessageHandler((request, _) =>
        {
            var path = request.RequestUri?.AbsolutePath;
            if (path is "/health/live" or "/health/ready")
            {
                return Task.FromResult(JsonResponse(HttpStatusCode.OK, new HealthResponse("Healthy")));
            }

            if (path == "/api/v1/system/version")
            {
                if (request.Headers.Authorization?.Parameter != "valid-token")
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized));
                }

                return Task.FromResult(JsonResponse(
                    HttpStatusCode.OK,
                    new SystemVersionResponse(
                        "LedgerFlow",
                        "1.0",
                        "0.1.0",
                        "0.1.0",
                        TestSystemReadinessProbe.SchemaVersion,
                        TestSystemReadinessProbe.SchemaVersion,
                        true,
                        false)));
            }

            if (path == "/api/v1/auth/logout")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        });

        using var httpClient = new HttpClient(new BearerSessionDelegatingHandler(store, inner))
        {
            BaseAddress = new Uri("https://ledgerflow.test")
        };
        var authClient = new AuthenticationApiClient(httpClient, store);
        var viewModel = new MainWindowViewModel(
            new ServerHealthClient(httpClient),
            localization,
            authSessionStore: store,
            authenticationApiClient: authClient);

        var loginRequests = new List<bool>();
        viewModel.LoginRequested += (_, expired) => loginRequests.Add(expired);

        await viewModel.InitializeAsync(cancellationToken);
        Assert.Equal(ServerConnectionState.AuthenticationRequired, viewModel.ConnectionState);
        Assert.True(viewModel.CanSignIn);
        Assert.False(viewModel.IsAuthenticated);
        Assert.Single(loginRequests, false);

        store.SetSession("valid-token", DateTimeOffset.UtcNow.AddHours(1), SampleUser);
        await viewModel.CompleteLoginAsync(SampleUser, cancellationToken);

        Assert.True(viewModel.IsAuthenticated);
        Assert.False(viewModel.CanSignIn);
        Assert.True(viewModel.CanSignOut);
        Assert.True(viewModel.CanChangePassword);
        Assert.Equal(ServerConnectionState.Compatible, viewModel.ConnectionState);

        // Simulate 401 session expiry from a background API call.
        store.ClearSession(expired: true);
        Assert.False(viewModel.IsAuthenticated);
        Assert.Equal(ServerConnectionState.AuthenticationRequired, viewModel.ConnectionState);
        Assert.Equal("Session expired — sign in required", viewModel.ConnectionStatus);
        Assert.Equal(2, loginRequests.Count);
        Assert.True(loginRequests[1]);

        // Re-authenticate then sign out explicitly.
        store.SetSession("valid-token", DateTimeOffset.UtcNow.AddHours(1), SampleUser);
        await viewModel.SignOutAsync(cancellationToken);
        Assert.False(viewModel.IsAuthenticated);
        Assert.False(store.IsAuthenticated);
        Assert.Equal("Signed out — sign in to continue", viewModel.ConnectionStatus);
    }

    private static HttpResponseMessage JsonResponse<T>(HttpStatusCode statusCode, T payload) =>
        new(statusCode)
        {
            Content = new StringContent(
                JsonSerializer.Serialize(payload),
                Encoding.UTF8,
                "application/json")
        };

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, cancellationToken);
    }

    private sealed class FakeAuthenticationApiClient : IAuthenticationApiClient
    {
        public AuthenticationApiException? LoginException { get; set; }

        public LoginResponse NextLoginResponse { get; set; } = new(
            "token",
            DateTime.UtcNow.AddHours(1),
            SampleUser);

        public Task<LoginResponse> LoginAsync(
            string username,
            string password,
            string? companyCode = null,
            CancellationToken cancellationToken = default)
        {
            if (LoginException is not null)
            {
                throw LoginException;
            }

            return Task.FromResult(NextLoginResponse);
        }

        public Task<AuthenticatedUserResponse> GetCurrentUserAsync(
            CancellationToken cancellationToken = default) =>
            Task.FromResult(SampleUser);

        public Task ChangePasswordAsync(
            string currentPassword,
            string newPassword,
            CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task LogoutAsync(CancellationToken cancellationToken = default) =>
            Task.CompletedTask;
    }
}
