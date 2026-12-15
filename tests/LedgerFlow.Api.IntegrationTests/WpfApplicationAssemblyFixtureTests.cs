using LedgerFlow.Desktop.Services;
using WpfApplication = System.Windows.Application;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class WpfApplicationAssemblyFixtureTests
{
    [Fact]
    public void WpfApplicationIsStartedByAnAssemblyLevelFixture()
    {
        var registrations = typeof(WpfApplicationAssemblyFixture).Assembly
            .GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType == typeof(AssemblyFixtureAttribute))
            .Select(attribute => attribute.ConstructorArguments.Single().Value)
            .ToArray();

        Assert.Contains(typeof(WpfApplicationAssemblyFixture), registrations);
    }

    [Fact]
    public void DesktopLocalizationLoadsWithoutPerTestWpfStartup()
    {
        Assert.NotNull(WpfApplication.Current);

        var localization = new LocalizationService(
            LocalizationService.DefaultCultureName);

        Assert.Equal(
            LocalizationService.DefaultCultureName,
            localization.CurrentCultureName);
    }
}
