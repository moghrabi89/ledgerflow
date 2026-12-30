using System.Threading.RateLimiting;

namespace LedgerFlow.Api.Security;

public interface ILoginUsernameRateLimiter : IDisposable
{
    bool TryAcquire(string username, string? companyCode, out TimeSpan? retryAfter);
}

public sealed class LoginUsernameRateLimiter : ILoginUsernameRateLimiter
{
    private readonly PartitionedRateLimiter<string> _limiter;

    public LoginUsernameRateLimiter(SecurityRuntimeOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);

        _limiter = PartitionedRateLimiter.Create<string, string>(
            partitionKey => RateLimitPartition.GetFixedWindowLimiter(
                partitionKey,
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = options.LoginUsernameRateLimitPermitLimit,
                    Window = options.LoginRateLimitWindow,
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
    }

    public bool TryAcquire(string username, string? companyCode, out TimeSpan? retryAfter)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);

        var key = string.Concat(
            (companyCode ?? string.Empty).Trim().ToUpperInvariant(),
            "|",
            username.Trim().ToUpperInvariant());

        using var lease = _limiter.AcquireAsync(key, permitCount: 1).AsTask().GetAwaiter().GetResult();
        if (lease.IsAcquired)
        {
            retryAfter = null;
            return true;
        }

        retryAfter = lease.TryGetMetadata(MetadataName.RetryAfter, out var retry)
            ? retry
            : null;
        return false;
    }

    public void Dispose() => _limiter.Dispose();
}
