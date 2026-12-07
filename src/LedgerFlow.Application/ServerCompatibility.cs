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

        if (string.IsNullOrWhiteSpace(server.ExpectedSchemaVersion) ||
            string.IsNullOrWhiteSpace(server.AppliedSchemaVersion))
        {
            return new ServerCompatibilityResult(
                false,
                "Database schema compatibility evidence is incomplete.");
        }

        if (!server.SchemaCompatible)
        {
            return new ServerCompatibilityResult(
                false,
                $"Database schema mismatch. Expected {server.ExpectedSchemaVersion}, applied {server.AppliedSchemaVersion}.");
        }

        if (server.MaintenanceMode)
        {
            return new ServerCompatibilityResult(
                false,
                "Server maintenance mode is active.");
        }

        return new ServerCompatibilityResult(true, "Server API and database schema are compatible.");
    }
}
