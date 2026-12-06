namespace LedgerFlow.Api.Security;

public sealed record SecurityRuntimeOptions(
    TimeSpan SessionLifetime,
    int MaxFailedAccessAttempts,
    TimeSpan LockoutDuration)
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

        return new SecurityRuntimeOptions(
            TimeSpan.FromMinutes(sessionMinutes),
            maxFailedAttempts,
            TimeSpan.FromMinutes(lockoutMinutes));
    }
}
