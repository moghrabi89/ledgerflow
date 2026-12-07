using LedgerFlow.Contracts;

namespace LedgerFlow.Application.Tests;

public sealed class ServerCompatibilityTests
{
    private const string SchemaVersion = "20261206102910_InitialLedgerSchema";

    [Fact]
    public void EvaluateAcceptsMatchingMajorVersionAndSchema()
    {
        var server = Compatible("1.0");

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.True(result.IsCompatible);
    }

    [Fact]
    public void EvaluateRejectsIncompatibleMajorVersion()
    {
        var server = Compatible("2.0");

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("mismatch", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsDifferentProduct()
    {
        var server = Compatible("1.0") with { Product = "OtherProduct" };

        var result = ServerCompatibility.Evaluate(1, server);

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

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("schema mismatch", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void EvaluateRejectsMaintenanceMode()
    {
        var server = Compatible("1.0") with { MaintenanceMode = true };

        var result = ServerCompatibility.Evaluate(1, server);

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
