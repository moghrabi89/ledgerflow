namespace LedgerFlow.Api.Security;

internal static partial class AuthenticationLog
{
    [LoggerMessage(
        EventId = 1001,
        Level = LogLevel.Warning,
        Message = "Authentication failed for an unknown or ambiguous local user identity.")]
    public static partial void UnknownOrAmbiguousIdentity(ILogger logger);

    [LoggerMessage(
        EventId = 1002,
        Level = LogLevel.Warning,
        Message = "Authentication failed for user id {UserId}.")]
    public static partial void Failed(ILogger logger, long userId);

    [LoggerMessage(
        EventId = 1003,
        Level = LogLevel.Warning,
        Message = "Authentication blocked for disabled user id {UserId}.")]
    public static partial void Disabled(ILogger logger, long userId);

    [LoggerMessage(
        EventId = 1004,
        Level = LogLevel.Information,
        Message = "Authentication succeeded for user id {UserId}.")]
    public static partial void Succeeded(ILogger logger, long userId);
}
