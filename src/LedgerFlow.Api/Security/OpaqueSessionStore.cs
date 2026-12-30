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

    private readonly ConcurrentDictionary<string, SessionEntry> _sessions = new(StringComparer.Ordinal);
    private readonly TimeSpan _sessionLifetime = options.SessionLifetime;
    private readonly TimeSpan _idleTimeout = options.IdleTimeout;
    private long _lastEvictionUtcTicks;

    public IssuedSession Create(long userId, long companyId, DateTime nowUtc)
    {
        MaybeEvictExpired(nowUtc);

        var token = Base64UrlEncode(RandomNumberGenerator.GetBytes(32));
        var expiresAtUtc = nowUtc.Add(_sessionLifetime);
        var key = HashToken(token);
        var entry = new SessionEntry(
            new AuthenticatedSession(userId, companyId, expiresAtUtc),
            nowUtc.Ticks);

        if (!_sessions.TryAdd(key, entry))
        {
            throw new InvalidOperationException("Unable to allocate an authentication session.");
        }

        return new IssuedSession(token, expiresAtUtc);
    }

    public bool TryGet(string accessToken, DateTime nowUtc, out AuthenticatedSession? session)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accessToken);

        var key = HashToken(accessToken);
        if (!_sessions.TryGetValue(key, out var entry))
        {
            session = null;
            return false;
        }

        if (IsExpired(entry, nowUtc))
        {
            _sessions.TryRemove(key, out _);
            session = null;
            return false;
        }

        entry.Touch(nowUtc.Ticks);
        session = entry.Session;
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
            if (entry.Value.Session.UserId == userId &&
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
            if (IsExpired(entry.Value, nowUtc) &&
                _sessions.TryRemove(entry.Key, out _))
            {
                evictedCount++;
            }
        }

        Interlocked.Exchange(ref _lastEvictionUtcTicks, nowUtc.Ticks);
        return evictedCount;
    }

    private bool IsExpired(SessionEntry entry, DateTime nowUtc)
    {
        if (entry.Session.ExpiresAtUtc <= nowUtc)
        {
            return true;
        }

        var lastActivityTicks = entry.LastActivityUtcTicks;
        return nowUtc.Ticks - lastActivityTicks >= _idleTimeout.Ticks;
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

    private sealed class SessionEntry(AuthenticatedSession session, long initialActivityUtcTicks)
    {
        private long _lastActivityUtcTicks = initialActivityUtcTicks;

        public AuthenticatedSession Session { get; } = session;

        public long LastActivityUtcTicks => Interlocked.Read(ref _lastActivityUtcTicks);

        public void Touch(long nowUtcTicks)
        {
            while (true)
            {
                var current = Interlocked.Read(ref _lastActivityUtcTicks);
                if (nowUtcTicks <= current)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref _lastActivityUtcTicks, nowUtcTicks, current) == current)
                {
                    return;
                }
            }
        }
    }
}
