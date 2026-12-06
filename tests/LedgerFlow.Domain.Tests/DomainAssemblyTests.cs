using LedgerFlow.Domain;

namespace LedgerFlow.Domain.Tests;

public sealed class DomainAssemblyTests
{
    [Fact]
    public void DomainAssembly_DoesNotReferenceInfrastructureFrameworks()
    {
        var references = typeof(DomainAssemblyMarker).Assembly
            .GetReferencedAssemblies()
            .Select(reference => reference.Name)
            .Where(name => name is not null)
            .ToArray();

        Assert.DoesNotContain("Microsoft.EntityFrameworkCore", references);
        Assert.DoesNotContain("PresentationFramework", references);
        Assert.DoesNotContain("Microsoft.AspNetCore", references);
    }
}
