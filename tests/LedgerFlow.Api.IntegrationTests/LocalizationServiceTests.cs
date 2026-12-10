using System.Windows;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class LocalizationServiceTests
{
    [Fact]
    public void SupportedCulturesMapToGovernedResourcesAndDirection()
    {
        var service = new LocalizationService("en-us");

        Assert.Equal("en-US", service.CurrentCultureName);
        Assert.Equal(FlowDirection.LeftToRight, service.FlowDirection);
        Assert.EndsWith(
            "Strings.en-US.xaml",
            service.ResourceDictionaryPath,
            StringComparison.Ordinal);

        service.SetCulture("AR-jo");

        Assert.Equal("ar-JO", service.CurrentCultureName);
        Assert.Equal(FlowDirection.RightToLeft, service.FlowDirection);
        Assert.EndsWith(
            "Strings.ar-JO.xaml",
            service.ResourceDictionaryPath,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ResourceLookupAndFormattingSwitchWithCulture()
    {
        var service = new LocalizationService("en-US");

        Assert.Equal("Save", service.GetString("UiSave"));
        Assert.Equal("Loaded 2 account(s).", service.Format("AccountsLoaded", 2));

        service.SetCulture("ar-JO");

        Assert.Equal("حفظ", service.GetString("UiSave"));
        Assert.Equal("تم تحميل 2 حسابًا.", service.Format("AccountsLoaded", 2));
    }

    [Fact]
    public void MissingResourceFailsClosed()
    {
        var service = new LocalizationService("en-US");

        var exception = Assert.Throws<InvalidOperationException>(
            () => service.GetString("ResourceThatDoesNotExist"));

        Assert.Contains(
            "ResourceThatDoesNotExist",
            exception.Message,
            StringComparison.Ordinal);
    }

    [Fact]
    public void UnsupportedCultureIsRejectedWithoutChangingCurrentCulture()
    {
        var service = new LocalizationService("en-US");

        var exception = Assert.Throws<ArgumentException>(
            () => service.SetCulture("fr-FR"));

        Assert.Equal("cultureName", exception.ParamName);
        Assert.Equal("en-US", service.CurrentCultureName);
    }

    [Fact]
    public void CultureChangeRaisesOnceAndSameCultureIsIdempotent()
    {
        var service = new LocalizationService("en-US");
        var notifications = 0;
        service.CultureChanged += (_, _) => notifications++;

        service.SetCulture("en-US");
        service.SetCulture("ar-JO");
        service.SetCulture("AR-jo");

        Assert.Equal(1, notifications);
    }
}
