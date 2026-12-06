using LedgerFlow.Contracts;

namespace LedgerFlow.Accounting.AcceptanceTests;

public sealed class AcceptanceHarnessTests
{
    [Fact]
    public void ProductIdentity_IsLedgerFlow()
    {
        var response = new SystemVersionResponse("LedgerFlow", "1.0", "0.1.0", "0.1.0");

        Assert.Equal("LedgerFlow", response.Product);
        Assert.Equal("1.0", response.ApiVersion);
    }
}
