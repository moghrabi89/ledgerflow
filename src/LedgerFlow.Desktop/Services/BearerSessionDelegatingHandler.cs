using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace LedgerFlow.Desktop.Services;

public sealed class BearerSessionDelegatingHandler : DelegatingHandler
{
    private const string LoginEndpointPath = "/api/v1/auth/login";
    private readonly IAuthSessionStore _sessionStore;

    public BearerSessionDelegatingHandler(IAuthSessionStore sessionStore)
    {
        ArgumentNullException.ThrowIfNull(sessionStore);
        _sessionStore = sessionStore;
    }

    public BearerSessionDelegatingHandler(
        IAuthSessionStore sessionStore,
        HttpMessageHandler innerHandler)
        : base(innerHandler)
    {
        ArgumentNullException.ThrowIfNull(sessionStore);
        _sessionStore = sessionStore;
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var wasAuthenticated = _sessionStore.IsAuthenticated;
        var token = _sessionStore.AccessToken;
        if (!string.IsNullOrWhiteSpace(token) && request.Headers.Authorization is null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var response = await base.SendAsync(request, cancellationToken).ConfigureAwait(false);
        if (response.StatusCode == HttpStatusCode.Unauthorized &&
            wasAuthenticated &&
            !IsLoginEndpoint(request.RequestUri))
        {
            _sessionStore.ClearSession(expired: true);
        }

        return response;
    }

    private static bool IsLoginEndpoint(Uri? uri)
    {
        if (uri is null)
        {
            return false;
        }

        var path = uri.IsAbsoluteUri
            ? uri.AbsolutePath
            : uri.OriginalString.Split('?', '#')[0];

        return string.Equals(
            path.TrimEnd('/'),
            LoginEndpointPath,
            StringComparison.OrdinalIgnoreCase);
    }
}
