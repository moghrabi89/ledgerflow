namespace LedgerFlow.Api.Security;

public sealed record SecurityRuntimeOptions(
    TimeSpan SessionLifetime,
    int MaxFailedAccessAttempts,
    TimeSpan LockoutDuration,
    int LoginRateLimitPermitLimit,
    TimeSpan LoginRateLimitWindow,
    TimeSpan IdleTimeout,
    int LoginUsernameRateLimitPermitLimit = 15)
{
    public static SecurityRuntimeOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var sessionMinutes = Math.Clamp(
            configuration.GetValue("Security:SessionLifetimeMinutes", 30),
            5,
            480);
        var idleTimeoutMinutes = Math.Min(
            Math.Clamp(
                configuration.GetValue("Security:IdleTimeoutMinutes", 15),
                1,
                480),
            sessionMinutes);
        var maxFailedAttempts = Math.Clamp(
            configuration.GetValue("Security:MaxFailedAccessAttempts", 5),
            3,
            20);
        var lockoutMinutes = Math.Clamp(
            configuration.GetValue("Security:LockoutMinutes", 15),
            1,
            1440);
        var loginRateLimitPermitLimit = Math.Clamp(
            configuration.GetValue("Security:LoginRateLimitPermitLimit", 30),
            5,
            600);
        var loginRateLimitWindowSeconds = Math.Clamp(
            configuration.GetValue("Security:LoginRateLimitWindowSeconds", 60),
            10,
            600);
        var loginUsernameRateLimitPermitLimit = Math.Clamp(
            configuration.GetValue("Security:LoginUsernameRateLimitPermitLimit", 15),
            3,
            600);

        return new SecurityRuntimeOptions(
            TimeSpan.FromMinutes(sessionMinutes),
            maxFailedAttempts,
            TimeSpan.FromMinutes(lockoutMinutes),
            loginRateLimitPermitLimit,
            TimeSpan.FromSeconds(loginRateLimitWindowSeconds),
            TimeSpan.FromMinutes(idleTimeoutMinutes),
            loginUsernameRateLimitPermitLimit);
    }
}
