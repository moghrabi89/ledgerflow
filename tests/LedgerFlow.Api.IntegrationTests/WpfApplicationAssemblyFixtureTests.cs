using System.Windows;
using System.Windows.Controls;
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

    [Fact]
    public void DesktopThemeControlTemplatesApplyWithoutResourceErrors()
    {
        Assert.NotNull(WpfApplication.Current);

        WpfApplication.Current.Dispatcher.Invoke(() =>
        {
            var app = WpfApplication.Current;
            Control[] controls =
            [
                new Button(),
                new Button { Style = (Style)app.FindResource("PrimaryButtonStyle") },
                new Button { Style = (Style)app.FindResource("FinancialCommitButtonStyle") },
                new Button { Style = (Style)app.FindResource("DangerButtonStyle") },
                new Button { Style = (Style)app.FindResource("GhostIconButtonStyle") },
                new TextBox(),
                new ComboBox(),
                new DatePicker(),
                new CheckBox(),
                new DataGrid(),
                new TreeView(),
                new Expander(),
                new TabControl { Style = (Style)app.FindResource("UnderlineSubTabStyle") },
                new RadioButton { Style = (Style)app.FindResource("SidebarNavRadioButtonStyle") },
                new ProgressBar { Style = (Style)app.FindResource("IsBusyProgressBarStyle") }
            ];

            foreach (var control in controls)
            {
                control.ApplyTemplate();
                control.Measure(new Size(400, 100));
            }
        });
    }
}
