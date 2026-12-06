using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Api.Security;

public sealed record IssuedSession(string AccessToken, DateTime ExpiresAtUtc);

public sealed record AuthenticatedSession(long UserId, long CompanyId, DateTime ExpiresAtUtc);

public sealed class OpaqueSessionStore(SecurityRuntimeOptions options)
{
    private readonly ConcurrentDictionary<string, AuthenticatedSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeSpan _sessionLifetime = options.SessionLifetime;

    public IssuedSession Create(long userId, long companyId, DateTime nowUtc)
    {
        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expiresAtUtc = nowUtc.Add(_sessionLifetime);
        var key = HashToken(token);

        if (!_sessions.TryAdd(key, new AuthenticatedSession(userId, companyId, expiresAtUtc)))
        {
            throw new InvalidOperationException("Unable to allocate an authentication session.");
        }

        return new IssuedSession(token, expiresAtUtc);
    }

    public bool TryGet(string accessToken, DateTime nowUtc, out AuthenticatedSession? session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        var key = HashToken(accessToken);
        if (!_sessions.TryGetValue(key, out session))
        {
            return false;
        }

        if (session.ExpiresAtUtc <= nowUtc)
        {
            _sessions.TryRemove(key, out _);
            session = null;
            return false;
        }

        return true;
    }

    public bool Revoke(string accessToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);
        return _sessions.TryRemove(HashToken(accessToken), out _);
    }

    private static string HashToken(string accessToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accessToken)));

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
