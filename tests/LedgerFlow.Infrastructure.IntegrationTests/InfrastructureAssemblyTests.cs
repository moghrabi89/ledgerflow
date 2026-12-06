using LedgerFlow.Infrastructure;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class InfrastructureAssemblyTests
{
    [Fact]
    public void InfrastructureAssembly_IsLoadable()
    {
        Assert.Equal("LedgerFlow.Infrastructure", typeof(InfrastructureAssemblyMarker).Assembly.GetName().Name);
    }
}
