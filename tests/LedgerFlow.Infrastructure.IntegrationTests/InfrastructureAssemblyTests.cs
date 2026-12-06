using LedgerFlow.Infrastructure;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class InfrastructureAssemblyTests
{
    [Fact]
    public void InfrastructureAssemblyIsLoadable()
    {
        Assert.Equal("LedgerFlow.Infrastructure", typeof(InfrastructureAssemblyMarker).Assembly.GetName().Name);
    }
}
