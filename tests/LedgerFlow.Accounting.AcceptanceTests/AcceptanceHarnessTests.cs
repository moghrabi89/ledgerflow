using LedgerFlow.Contracts;

namespace LedgerFlow.Accounting.AcceptanceTests;

public sealed class AcceptanceHarnessTests
{
    [Fact]
    public void ProductIdentityIsLedgerFlow()
    {
        const string schemaVersion = "20261206102910_InitialLedgerSchema";
        var response = new SystemVersionResponse(
            "LedgerFlow",
            "1.0",
            "0.1.0",
            "0.1.0",
            schemaVersion,
            schemaVersion,
            true,
            false);

        Assert.Equal("LedgerFlow", response.Product);
        Assert.Equal("1.0", response.ApiVersion);
        Assert.True(response.SchemaCompatible);
    }
}
