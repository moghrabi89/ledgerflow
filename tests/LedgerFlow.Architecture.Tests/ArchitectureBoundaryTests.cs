using System.Xml.Linq;

namespace LedgerFlow.Architecture.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly DirectoryInfo RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void Solution_ContainsTheControlledWalkingSkeletonProjects()
    {
        var solution = File.ReadAllText(Path.Combine(RepositoryRoot.FullName, "LedgerFlow.sln"));
        var expected = new[]
        {
            "LedgerFlow.Domain",
            "LedgerFlow.Application",
            "LedgerFlow.Contracts",
            "LedgerFlow.Infrastructure",
            "LedgerFlow.Reporting",
            "LedgerFlow.Api",
            "LedgerFlow.Desktop",
            "LedgerFlow.Domain.Tests",
            "LedgerFlow.Application.Tests",
            "LedgerFlow.Infrastructure.IntegrationTests",
            "LedgerFlow.Api.IntegrationTests",
            "LedgerFlow.Accounting.AcceptanceTests",
            "LedgerFlow.Architecture.Tests"
        };

        foreach (var project in expected)
        {
            Assert.Contains($" = \"{project}\"", solution, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Domain_HasNoProductionProjectDependencies()
    {
        var references = ProjectReferences("src/LedgerFlow.Domain/LedgerFlow.Domain.csproj");

        Assert.Empty(references);
    }

    [Fact]
    public void Application_DoesNotDependOnInfrastructureApiOrDesktop()
    {
        var references = ProjectReferences("src/LedgerFlow.Application/LedgerFlow.Application.csproj");

        Assert.DoesNotContain(references, reference => reference.Contains("Infrastructure", StringComparison.Ordinal));
        Assert.DoesNotContain(references, reference => reference.Contains("Api", StringComparison.Ordinal));
        Assert.DoesNotContain(references, reference => reference.Contains("Desktop", StringComparison.Ordinal));

        var project = File.ReadAllText(PathAt("src/LedgerFlow.Application/LedgerFlow.Application.csproj"));
        Assert.DoesNotContain("EntityFrameworkCore", project, StringComparison.Ordinal);
        Assert.DoesNotContain("<UseWPF>true</UseWPF>", project, StringComparison.Ordinal);
    }

    [Fact]
    public void Desktop_DoesNotDependOnInfrastructure()
    {
        var references = ProjectReferences("src/LedgerFlow.Desktop/LedgerFlow.Desktop.csproj");

        Assert.DoesNotContain(references, reference => reference.Contains("Infrastructure", StringComparison.Ordinal));
    }

    [Fact]
    public void ApiSource_DoesNotReachForLedgerFlowDbContext()
    {
        var apiDirectory = PathAt("src/LedgerFlow.Api");
        var sourceFiles = Directory.EnumerateFiles(apiDirectory, "*.cs", SearchOption.AllDirectories);

        foreach (var file in sourceFiles)
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("LedgerFlowDbContext", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void EfSqlProvider_CannotBeReferencedByForbiddenProductionProjects()
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal)
        {
            "LedgerFlow.Infrastructure",
            "LedgerFlow.Api"
        };

        foreach (var projectPath in Directory.EnumerateFiles(PathAt("src"), "*.csproj", SearchOption.AllDirectories))
        {
            var document = XDocument.Load(projectPath);
            var usesSqlProvider = document
                .Descendants("PackageReference")
                .Any(element =>
                    string.Equals(
                        element.Attribute("Include")?.Value,
                        "Microsoft.EntityFrameworkCore.SqlServer",
                        StringComparison.Ordinal));

            if (usesSqlProvider)
            {
                Assert.Contains(Path.GetFileNameWithoutExtension(projectPath), allowed);
            }
        }
    }

    private static IReadOnlyList<string> ProjectReferences(string relativeProject)
    {
        var document = XDocument.Load(PathAt(relativeProject));

        return document
            .Descendants("ProjectReference")
            .Select(element => element.Attribute("Include")?.Value)
            .Where(value => value is not null)
            .Select(value => value!)
            .ToArray();
    }

    private static string PathAt(string relativePath) =>
        Path.Combine(
            RepositoryRoot.FullName,
            relativePath.Replace('/', Path.DirectorySeparatorChar));

    private static DirectoryInfo FindRepositoryRoot()
    {
        DirectoryInfo? current = new(AppContext.BaseDirectory);

        while (current is not null)
        {
            if (File.Exists(Path.Combine(current.FullName, "LedgerFlow.sln")))
            {
                return current;
            }

            current = current.Parent;
        }

        throw new InvalidOperationException("Could not locate LedgerFlow.sln from the test output directory.");
    }
}
