using LedgerFlow.Contracts;

namespace LedgerFlow.Application.Tests;

public sealed class ServerCompatibilityTests
{
    private const string SchemaVersion = "20261206102910_InitialLedgerSchema";
    private const string DesktopVersion = "0.1.0";

    [Fact]
    public void EvaluateAcceptsMatchingApiDesktopAndSchema()
    {
        var server = Compatible("1.0");

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.True(result.IsCompatible);
    }

    [Fact]
    public void EvaluateRejectsIncompatibleMajorVersion()
    {
        var server = Compatible("2.0");

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("mismatch", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsDesktopOlderThanServerMinimum()
    {
        var server = Compatible("1.0") with { MinimumDesktopVersion = "0.2.0" };

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("upgrade required", result.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("minimum supported", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateAcceptsDesktopNewerThanServerMinimum()
    {
        var server = Compatible("1.0") with { MinimumDesktopVersion = "0.1.0" };

        var result = ServerCompatibility.Evaluate(1, "0.2.0", server);

        Assert.True(result.IsCompatible);
    }

    [Theory]
    [InlineData("not-a-version", "0.1.0")]
    [InlineData("0.1.0", "not-a-version")]
    public void EvaluateRejectsInvalidDesktopCompatibilityVersions(
        string desktopVersion,
        string minimumDesktopVersion)
    {
        var server = Compatible("1.0") with
        {
            MinimumDesktopVersion = minimumDesktopVersion
        };

        var result = ServerCompatibility.Evaluate(1, desktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("version", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsInvalidServerApplicationVersion()
    {
        var server = Compatible("1.0") with { ServerVersion = "invalid" };

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("application version", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsDifferentProduct()
    {
        var server = Compatible("1.0") with { Product = "OtherProduct" };

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
    }

    [Fact]
    public void EvaluateRejectsSchemaMismatch()
    {
        var server = Compatible("1.0") with
        {
            AppliedSchemaVersion = "older",
            SchemaCompatible = false
        };

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("schema mismatch", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsMaintenanceMode()
    {
        var server = Compatible("1.0") with { MaintenanceMode = true };

        var result = ServerCompatibility.Evaluate(1, DesktopVersion, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("maintenance", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    private static SystemVersionResponse Compatible(string apiVersion) =>
        new(
            "LedgerFlow",
            apiVersion,
            "0.1.0",
            "0.1.0",
            SchemaVersion,
            SchemaVersion,
            true,
            false);
}
