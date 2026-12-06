using LedgerFlow.Contracts;

namespace LedgerFlow.Application;

public sealed record ServerCompatibilityResult(bool IsCompatible, string Message);

public static class ServerCompatibility
{
    public static ServerCompatibilityResult Evaluate(int expectedApiMajor, SystemVersionResponse server)
    {
        ArgumentNullException.ThrowIfNull(server);

        if (!string.Equals(server.Product, "LedgerFlow", StringComparison.Ordinal))
        {
            return new ServerCompatibilityResult(false, "The connected server is not LedgerFlow.");
        }

        if (!Version.TryParse(server.ApiVersion, out var version))
        {
            return new ServerCompatibilityResult(false, "The server reported an invalid API version.");
        }

        if (version.Major != expectedApiMajor)
        {
            return new ServerCompatibilityResult(
                false,
                $"API major version mismatch. Expected {expectedApiMajor}, received {version.Major}.");
        }

        return new ServerCompatibilityResult(true, "Server API is compatible.");
    }
}
