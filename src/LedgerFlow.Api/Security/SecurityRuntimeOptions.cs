namespace LedgerFlow.Api.Security;

public sealed record SecurityRuntimeOptions(
    TimeSpan SessionLifetime,
    int MaxFailedAccessAttempts,
    TimeSpan LockoutDuration,
    int LoginRateLimitPermitLimit,
    TimeSpan LoginRateLimitWindow)
{
    public static SecurityRuntimeOptions FromConfiguration(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var sessionMinutes = Math.Clamp(
            configuration.GetValue("Security:SessionLifetimeMinutes", 30),
            5,
            480);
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

        return new SecurityRuntimeOptions(
            TimeSpan.FromMinutes(sessionMinutes),
            maxFailedAttempts,
            TimeSpan.FromMinutes(lockoutMinutes),
            loginRateLimitPermitLimit,
            TimeSpan.FromSeconds(loginRateLimitWindowSeconds));
    }
}
