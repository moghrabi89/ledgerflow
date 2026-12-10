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


    [Theory]
    [InlineData("en-US")]
    [InlineData("ar-JO")]
    public void NumberAndDatePresentationRoundTripsWithoutChangingCanonicalValues(string cultureName)
    {
        var service = new LocalizationService(cultureName);
        const decimal amount = 1234567.891m;
        var date = new DateOnly(2026, 12, 10);

        var amountText = service.FormatNumber(amount);
        var dateText = service.FormatDate(date);

        Assert.True(service.TryParseNumber(amountText, out var parsedAmount));
        Assert.True(service.TryParseDate(dateText, out var parsedDate));
        Assert.Equal(amount, parsedAmount);
        Assert.Equal(date, parsedDate);

        var separator = service.Culture.NumberFormat.NumberDecimalSeparator;
        var separatorIndex = amountText.LastIndexOf(separator, StringComparison.Ordinal);
        Assert.True(separatorIndex >= 0);
        Assert.Equal(3, amountText[(separatorIndex + separator.Length)..].Length);
    }

    [Fact]
    public void ArabicNumberParserAcceptsArabicIndicDigits()
    {
        var service = new LocalizationService("ar-JO");
        var separator = service.Culture.NumberFormat.NumberDecimalSeparator;

        Assert.True(
            service.TryParseNumber($"١٢٣{separator}٤٥٦", out var parsed));
        Assert.Equal(123.456m, parsed);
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
