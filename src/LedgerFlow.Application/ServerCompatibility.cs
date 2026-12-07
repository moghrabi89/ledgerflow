using LedgerFlow.Contracts;

namespace LedgerFlow.Application;

public sealed record ServerCompatibilityResult(bool IsCompatible, string Message);

public static class ServerCompatibility
{
    public static ServerCompatibilityResult Evaluate(
        int expectedApiMajor,
        string desktopVersion,
        SystemVersionResponse server)
    {
        ArgumentNullException.ThrowIfNull(desktopVersion);
        ArgumentNullException.ThrowIfNull(server);

        if (!string.Equals(server.Product, "LedgerFlow", StringComparison.Ordinal))
        {
            return new ServerCompatibilityResult(false, "The connected server is not LedgerFlow.");
        }

        if (!Version.TryParse(server.ApiVersion, out var apiVersion))
        {
            return new ServerCompatibilityResult(false, "The server reported an invalid API version.");
        }

        if (apiVersion.Major != expectedApiMajor)
        {
            return new ServerCompatibilityResult(
                false,
                $"API major version mismatch. Expected {expectedApiMajor}, received {apiVersion.Major}.");
        }

        if (!Version.TryParse(server.ServerVersion, out _))
        {
            return new ServerCompatibilityResult(
                false,
                "The server reported an invalid application version.");
        }

        if (!Version.TryParse(desktopVersion, out var currentDesktopVersion))
        {
            return new ServerCompatibilityResult(
                false,
                "The Desktop application version is invalid.");
        }

        if (!Version.TryParse(server.MinimumDesktopVersion, out var minimumDesktopVersion))
        {
            return new ServerCompatibilityResult(
                false,
                "The server reported an invalid minimum Desktop version.");
        }

        if (currentDesktopVersion < minimumDesktopVersion)
        {
            return new ServerCompatibilityResult(
                false,
                $"Desktop upgrade required. Current {currentDesktopVersion}, minimum supported {minimumDesktopVersion}.");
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

        return new ServerCompatibilityResult(
            true,
            "Desktop, server API and database schema are compatible.");
    }
}
