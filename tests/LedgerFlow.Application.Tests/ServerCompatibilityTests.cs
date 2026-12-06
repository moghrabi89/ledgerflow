using LedgerFlow.Contracts;

namespace LedgerFlow.Application.Tests;

public sealed class ServerCompatibilityTests
{
    [Fact]
    public void Evaluate_AcceptsMatchingMajorVersion()
    {
        var server = new SystemVersionResponse("LedgerFlow", "1.0", "0.1.0", "0.1.0");

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.True(result.IsCompatible);
    }

    [Fact]
    public void Evaluate_RejectsIncompatibleMajorVersion()
    {
        var server = new SystemVersionResponse("LedgerFlow", "2.0", "0.1.0", "0.1.0");

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.False(result.IsCompatible);
        Assert.Contains("mismatch", result.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Evaluate_RejectsDifferentProduct()
    {
        var server = new SystemVersionResponse("OtherProduct", "1.0", "0.1.0", "0.1.0");

        var result = ServerCompatibility.Evaluate(1, server);

        Assert.False(result.IsCompatible);
    }
}
