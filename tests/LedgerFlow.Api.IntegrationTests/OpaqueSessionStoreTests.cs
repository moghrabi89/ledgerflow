using LedgerFlow.Api.Security;
using Microsoft.Extensions.Configuration;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OpaqueSessionStoreTests
{
    [Fact]
    public void SessionExpiresAfterIdleTimeoutAndIsRemoved()
    {
        var options = new SecurityRuntimeOptions(
            SessionLifetime: TimeSpan.FromMinutes(30),
            MaxFailedAccessAttempts: 5,
            LockoutDuration: TimeSpan.FromMinutes(15),
            LoginRateLimitPermitLimit: 30,
            LoginRateLimitWindow: TimeSpan.FromMinutes(1),
            IdleTimeout: TimeSpan.FromMinutes(15));
        var store = new OpaqueSessionStore(options);
        var startUtc = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        var issued = store.Create(userId: 42, companyId: 1, startUtc);

        Assert.True(store.TryGet(issued.AccessToken, startUtc.AddMinutes(14), out var activeSession));
        Assert.NotNull(activeSession);
        Assert.Equal(42, activeSession.UserId);

        // Idle for 15 minutes since the access at +14m -> expires at +29m.
        Assert.False(store.TryGet(issued.AccessToken, startUtc.AddMinutes(29), out var expiredSession));
        Assert.Null(expiredSession);

        // Verify the expired session was removed even if checked at an earlier timestamp.
        Assert.False(store.TryGet(issued.AccessToken, startUtc.AddMinutes(15), out _));
    }

    [Fact]
    public void ValidAccessRefreshesLastActivityUntilAbsoluteLifetimeExpires()
    {
        var options = new SecurityRuntimeOptions(
            SessionLifetime: TimeSpan.FromMinutes(30),
            MaxFailedAccessAttempts: 5,
            LockoutDuration: TimeSpan.FromMinutes(15),
            LoginRateLimitPermitLimit: 30,
            LoginRateLimitWindow: TimeSpan.FromMinutes(1),
            IdleTimeout: TimeSpan.FromMinutes(10));
        var store = new OpaqueSessionStore(options);
        var startUtc = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);

        var issued = store.Create(userId: 7, companyId: 2, startUtc);

        // Sliding refreshes every 9 minutes keep the session alive past the initial 10m idle window.
        Assert.True(store.TryGet(issued.AccessToken, startUtc.AddMinutes(9), out _));
        Assert.True(store.TryGet(issued.AccessToken, startUtc.AddMinutes(18), out _));
        Assert.True(store.TryGet(issued.AccessToken, startUtc.AddMinutes(27), out _));

        // Absolute lifetime of 30 minutes still terminates the session at +30m.
        Assert.False(store.TryGet(issued.AccessToken, startUtc.AddMinutes(30), out var expiredSession));
        Assert.Null(expiredSession);
    }

    [Fact]
    public void SecurityRuntimeOptionsClampsIdleTimeoutAndBoundsBySessionLifetime()
    {
        var defaultConfig = new ConfigurationBuilder().Build();
        var defaults = SecurityRuntimeOptions.FromConfiguration(defaultConfig);
        Assert.Equal(TimeSpan.FromMinutes(15), defaults.IdleTimeout);

        var boundedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:SessionLifetimeMinutes"] = "10",
                ["Security:IdleTimeoutMinutes"] = "45"
            })
            .Build();
        var bounded = SecurityRuntimeOptions.FromConfiguration(boundedConfig);
        Assert.Equal(TimeSpan.FromMinutes(10), bounded.IdleTimeout);

        var clampedLowConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Security:SessionLifetimeMinutes"] = "30",
                ["Security:IdleTimeoutMinutes"] = "0"
            })
            .Build();
        var clampedLow = SecurityRuntimeOptions.FromConfiguration(clampedLowConfig);
        Assert.Equal(TimeSpan.FromMinutes(1), clampedLow.IdleTimeout);
    }

    [Fact]
    public void LoginUsernameRateLimiterLimitsBurstPerUsernameIndependently()
    {
        var options = new SecurityRuntimeOptions(
            SessionLifetime: TimeSpan.FromMinutes(30),
            MaxFailedAccessAttempts: 5,
            LockoutDuration: TimeSpan.FromMinutes(15),
            LoginRateLimitPermitLimit: 30,
            LoginRateLimitWindow: TimeSpan.FromMinutes(1),
            IdleTimeout: TimeSpan.FromMinutes(15),
            LoginUsernameRateLimitPermitLimit: 3);

        using var limiter = new LoginUsernameRateLimiter(options);

        Assert.True(limiter.TryAcquire("alice", "COMP1", out _));
        Assert.True(limiter.TryAcquire("ALICE", "comp1", out _));
        Assert.True(limiter.TryAcquire("alice", "COMP1", out _));
        Assert.False(limiter.TryAcquire("alice", "COMP1", out _));

        // Different username is unaffected.
        Assert.True(limiter.TryAcquire("bob", "COMP1", out _));
    }
}
