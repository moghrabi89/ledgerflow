using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface IAuthSessionStore
{
    string? AccessToken { get; }

    DateTimeOffset? ExpiresAtUtc { get; }

    AuthenticatedUserResponse? CurrentUser { get; }

    bool IsAuthenticated { get; }

    event EventHandler? SessionChanged;

    event EventHandler? SessionExpired;

    void SetSession(
        string accessToken,
        DateTimeOffset expiresAtUtc,
        AuthenticatedUserResponse user);

    void ClearSession(bool expired = false);
}

public sealed class AuthSessionStore : IAuthSessionStore
{
    private readonly object _gate = new();
    private string? _accessToken;
    private DateTimeOffset? _expiresAtUtc;
    private AuthenticatedUserResponse? _currentUser;

    public string? AccessToken
    {
        get
        {
            lock (_gate)
            {
                return _accessToken;
            }
        }
    }

    public DateTimeOffset? ExpiresAtUtc
    {
        get
        {
            lock (_gate)
            {
                return _expiresAtUtc;
            }
        }
    }

    public AuthenticatedUserResponse? CurrentUser
    {
        get
        {
            lock (_gate)
            {
                return _currentUser;
            }
        }
    }

    public bool IsAuthenticated
    {
        get
        {
            lock (_gate)
            {
                return !string.IsNullOrWhiteSpace(_accessToken) && _currentUser is not null;
            }
        }
    }

    public event EventHandler? SessionChanged;

    public event EventHandler? SessionExpired;

    public void SetSession(
        string accessToken,
        DateTimeOffset expiresAtUtc,
        AuthenticatedUserResponse user)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        ArgumentNullException.ThrowIfNull(user);

        lock (_gate)
        {
            _accessToken = accessToken.Trim();
            _expiresAtUtc = expiresAtUtc;
            _currentUser = user;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
    }

    public void ClearSession(bool expired = false)
    {
        bool wasAuthenticated;
        lock (_gate)
        {
            wasAuthenticated =
                !string.IsNullOrWhiteSpace(_accessToken) ||
                _currentUser is not null ||
                _expiresAtUtc is not null;
            _accessToken = null;
            _expiresAtUtc = null;
            _currentUser = null;
        }

        if (!wasAuthenticated)
        {
            return;
        }

        SessionChanged?.Invoke(this, EventArgs.Empty);
        if (expired)
        {
            SessionExpired?.Invoke(this, EventArgs.Empty);
        }
    }
}
