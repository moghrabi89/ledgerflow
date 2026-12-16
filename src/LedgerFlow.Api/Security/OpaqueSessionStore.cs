using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace LedgerFlow.Api.Security;

public sealed record IssuedSession(string AccessToken, DateTime ExpiresAtUtc);

public sealed record AuthenticatedSession(long UserId, long CompanyId, DateTime ExpiresAtUtc);

public interface IOpaqueSessionStore
{
    IssuedSession Create(long userId, long companyId, DateTime nowUtc);

    bool TryGet(string accessToken, DateTime nowUtc, out AuthenticatedSession? session);

    bool Revoke(string accessToken);

    int RevokeAllForUser(long userId);
}

public sealed class OpaqueSessionStore(SecurityRuntimeOptions options) : IOpaqueSessionStore
{
    private const int EvictionCountThreshold = 256;
    private static readonly long EvictionIntervalTicks = TimeSpan.FromMinutes(5).Ticks;

    private readonly ConcurrentDictionary<string, AuthenticatedSession> _sessions = new(StringComparer.Ordinal);
    private readonly TimeSpan _sessionLifetime = options.SessionLifetime;
    private long _lastEvictionUtcTicks;

    public IssuedSession Create(long userId, long companyId, DateTime nowUtc)
    {
        MaybeEvictExpired(nowUtc);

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

    public int RevokeAllForUser(long userId)
    {
        var revokedCount = 0;
        foreach (var entry in _sessions)
        {
            if (entry.Value.UserId == userId &&
                _sessions.TryRemove(entry.Key, out _))
            {
                revokedCount++;
            }
        }

        return revokedCount;
    }

    public int EvictExpired(DateTime nowUtc)
    {
        var evictedCount = 0;
        foreach (var entry in _sessions)
        {
            if (entry.Value.ExpiresAtUtc <= nowUtc &&
                _sessions.TryRemove(entry.Key, out _))
            {
                evictedCount++;
            }
        }

        Interlocked.Exchange(ref _lastEvictionUtcTicks, nowUtc.Ticks);
        return evictedCount;
    }

    private void MaybeEvictExpired(DateTime nowUtc)
    {
        if (_sessions.IsEmpty)
        {
            return;
        }

        var lastTicks = Interlocked.Read(ref _lastEvictionUtcTicks);
        var intervalElapsed = nowUtc.Ticks - lastTicks >= EvictionIntervalTicks;
        if (_sessions.Count < EvictionCountThreshold && !intervalElapsed)
        {
            return;
        }

        if (Interlocked.CompareExchange(
                ref _lastEvictionUtcTicks,
                nowUtc.Ticks,
                lastTicks) == lastTicks)
        {
            EvictExpired(nowUtc);
        }
    }

    private static string HashToken(string accessToken) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(accessToken)));

    private static string Base64UrlEncode(byte[] value) =>
        Convert.ToBase64String(value)
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
}
