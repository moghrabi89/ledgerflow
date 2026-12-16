using System.Xml.Linq;

namespace LedgerFlow.Architecture.Tests;

public sealed class ArchitectureBoundaryTests
{
    private static readonly DirectoryInfo RepositoryRoot = FindRepositoryRoot();

    [Fact]
    public void SolutionContainsTheControlledProjects()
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
    public void DomainHasNoProductionProjectDependencies()
    {
        var references = ProjectReferences("src/LedgerFlow.Domain/LedgerFlow.Domain.csproj");

        Assert.Empty(references);
    }

    [Fact]
    public void ApplicationDoesNotDependOnInfrastructureApiOrDesktop()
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
    public void DesktopDoesNotDependOnInfrastructure()
    {
        var references = ProjectReferences("src/LedgerFlow.Desktop/LedgerFlow.Desktop.csproj");

        Assert.DoesNotContain(references, reference => reference.Contains("Infrastructure", StringComparison.Ordinal));
    }

    [Fact]
    public void ApiSourceDoesNotReachForLedgerFlowDbContext()
    {
        var apiDirectory = PathAt("src/LedgerFlow.Api");
        foreach (var file in EnumerateSourceFiles(apiDirectory))
        {
            var source = File.ReadAllText(file);
            Assert.DoesNotContain("LedgerFlowDbContext", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void ApiSourceOutsideCompositionRootDoesNotReferenceInfrastructure()
    {
        var apiDirectory = PathAt("src/LedgerFlow.Api");
        foreach (var file in EnumerateSourceFiles(apiDirectory))
        {
            var relativePath = Path.GetRelativePath(apiDirectory, file)
                .Replace(Path.DirectorySeparatorChar, '/');

            if (string.Equals(relativePath, "Program.cs", StringComparison.OrdinalIgnoreCase) ||
                relativePath.StartsWith("Configuration/", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var source = File.ReadAllText(file);
            Assert.DoesNotContain("LedgerFlow.Infrastructure", source, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void DomainSourceDoesNotReferencePersistenceWebOrWpfFrameworks()
    {
        var domainDirectory = PathAt("src/LedgerFlow.Domain");
        var forbiddenTokens = new[]
        {
            "EntityFrameworkCore",
            "SqlClient",
            "AspNetCore",
            "System.Windows"
        };

        foreach (var file in EnumerateSourceFiles(domainDirectory))
        {
            var source = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void DesktopSourceDoesNotReferenceInfrastructureOrDatabaseFrameworks()
    {
        var desktopDirectory = PathAt("src/LedgerFlow.Desktop");
        var forbiddenTokens = new[]
        {
            "LedgerFlow.Infrastructure",
            "EntityFrameworkCore",
            "SqlClient"
        };

        foreach (var file in EnumerateSourceFiles(desktopDirectory))
        {
            var source = File.ReadAllText(file);
            foreach (var token in forbiddenTokens)
            {
                Assert.DoesNotContain(token, source, StringComparison.Ordinal);
            }
        }
    }

    [Fact]
    public void EfSqlProviderIsReferencedOnlyByInfrastructure()
    {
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
                Assert.Equal("LedgerFlow.Infrastructure", Path.GetFileNameWithoutExtension(projectPath));
            }
        }
    }

    [Fact]
    public void ProductionProjectReferencesMatchApprovedModuleGraph()
    {
        var expected = new Dictionary<string, string[]>
        {
            ["LedgerFlow.Domain"] = [],
            ["LedgerFlow.Contracts"] = [],
            ["LedgerFlow.Application"] = ["LedgerFlow.Contracts", "LedgerFlow.Domain"],
            ["LedgerFlow.Infrastructure"] =
                ["LedgerFlow.Application", "LedgerFlow.Contracts", "LedgerFlow.Domain"],
            ["LedgerFlow.Reporting"] =
                ["LedgerFlow.Application", "LedgerFlow.Contracts", "LedgerFlow.Domain"],
            ["LedgerFlow.Api"] =
                ["LedgerFlow.Application", "LedgerFlow.Contracts", "LedgerFlow.Infrastructure", "LedgerFlow.Reporting"],
            ["LedgerFlow.Desktop"] =
                ["LedgerFlow.Application", "LedgerFlow.Contracts"]
        };

        foreach (var (project, allowedReferences) in expected)
        {
            var actualReferences = ProjectReferences($"src/{project}/{project}.csproj")
                .Select(reference => Path.GetFileNameWithoutExtension(reference))
                .Order(StringComparer.Ordinal)
                .ToArray();

            Assert.Equal(
                allowedReferences.Order(StringComparer.Ordinal).ToArray(),
                actualReferences);
        }
    }

    [Fact]
    public void ProductionProjectsMatchApprovedDotNet11RuntimeMatrix()
    {
        foreach (var projectPath in Directory.EnumerateFiles(
                     PathAt("src"),
                     "*.csproj",
                     SearchOption.AllDirectories))
        {
            var projectName = Path.GetFileNameWithoutExtension(projectPath);
            var document = XDocument.Load(projectPath);
            var targetFramework = document
                .Descendants("TargetFramework")
                .Single()
                .Value;

            var expectedFramework = projectName == "LedgerFlow.Desktop"
                ? "net11.0-windows"
                : "net11.0";

            Assert.Equal(expectedFramework, targetFramework);
        }

        var desktop = XDocument.Load(PathAt("src/LedgerFlow.Desktop/LedgerFlow.Desktop.csproj"));
        Assert.Equal(
            "true",
            desktop.Descendants("UseWPF").Single().Value,
            ignoreCase: true);

        var api = XDocument.Load(PathAt("src/LedgerFlow.Api/LedgerFlow.Api.csproj"));
        Assert.Contains(
            api.Descendants("PackageReference"),
            reference => string.Equals(
                reference.Attribute("Include")?.Value,
                "Microsoft.Extensions.Hosting.WindowsServices",
                StringComparison.Ordinal));

        var globalJson = File.ReadAllText(PathAt("global.json"));
        Assert.Contains("\"version\": \"11.0.100\"", globalJson, StringComparison.Ordinal);
        Assert.Contains("\"rollForward\": \"disable\"", globalJson, StringComparison.Ordinal);
        Assert.Contains("\"allowPrerelease\": false", globalJson, StringComparison.Ordinal);
    }

    private static IEnumerable<string> EnumerateSourceFiles(string rootDirectory) =>
        Directory.EnumerateFiles(rootDirectory, "*.cs", SearchOption.AllDirectories)
            .Where(file =>
            {
                var relative = Path.GetRelativePath(rootDirectory, file)
                    .Replace(Path.DirectorySeparatorChar, '/');
                return !relative.StartsWith("obj/", StringComparison.OrdinalIgnoreCase) &&
                       !relative.StartsWith("bin/", StringComparison.OrdinalIgnoreCase) &&
                       !relative.Contains("/obj/", StringComparison.OrdinalIgnoreCase) &&
                       !relative.Contains("/bin/", StringComparison.OrdinalIgnoreCase);
            });

    private static string[] ProjectReferences(string relativeProject)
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
