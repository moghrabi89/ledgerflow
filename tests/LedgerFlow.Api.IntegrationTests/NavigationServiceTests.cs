using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class NavigationServiceTests
{
    [Fact]
    public void NullDestinationIsRejectedWithoutChangingCurrentDestination()
    {
        var service = new NavigationService();

        Assert.Throws<ArgumentNullException>(() => service.NavigateTo(null!));
        Assert.Equal("Home", service.CurrentDestination);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void BlankDestinationIsRejectedWithoutChangingCurrentDestination(string destination)
    {
        var service = new NavigationService();

        Assert.Throws<ArgumentException>(() => service.NavigateTo(destination));
        Assert.Equal("Home", service.CurrentDestination);
    }

    [Fact]
    public void UnknownDestinationIsRejectedWithoutChangingCurrentDestination()
    {
        var service = new NavigationService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.NavigateTo("UnsupportedModule"));
        Assert.Equal("Home", service.CurrentDestination);
    }

    [Theory]
    [InlineData("ChartOfAccounts")]
    [InlineData("Parties")]
    [InlineData("FiscalPeriods")]
    [InlineData("Audit")]
    [InlineData("CompanySettings")]
    [InlineData("Journals")]
    [InlineData("Receipts")]
    [InlineData("Payments")]
    public void KnownDestinationUpdatesNavigationState(string destination)
    {
        var service = new NavigationService();

        service.NavigateTo(destination);

        Assert.Equal(destination, service.CurrentDestination);
    }
}
