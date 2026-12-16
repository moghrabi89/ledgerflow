using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierPurchasingRulesTests
{
    private static readonly PurchaseMatchTolerance Tolerance = new(5m, 10m, 2m);

    private static SupplierPurchasingProfile Profile(
        PartyType partyType = PartyType.Supplier,
        string currency = "JOD",
        int netDays = 30,
        decimal? creditLimit = 5000.000m) =>
        new(partyType, SupplierOrigin.Local, currency, netDays, creditLimit, PurchaseMatchingMode.ThreeWay, Tolerance);

    [Fact]
    public void SupplierAndDualRolePartiesMayHoldAPurchasingProfile()
    {
        Assert.Empty(SupplierPurchasingRules.Validate(Profile(PartyType.Supplier), 3));
        Assert.Empty(SupplierPurchasingRules.Validate(Profile(PartyType.Both), 3));
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(PartyType.Customer), 3));
    }

    [Fact]
    public void ProfileRejectsInvalidCurrencyTermsCreditLimitAndTolerance()
    {
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(currency: "jod"), 3));
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(netDays: -1), 3));
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(netDays: 366), 3));
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(creditLimit: -1m), 3));
        Assert.NotEmpty(SupplierPurchasingRules.Validate(Profile(creditLimit: 1.0001m), 3));
        Assert.Empty(SupplierPurchasingRules.Validate(Profile(creditLimit: null), 3));
        Assert.Empty(SupplierPurchasingRules.Validate(Profile(netDays: 365), 3));

        var badTolerance = Profile() with { Tolerance = new PurchaseMatchTolerance(101m, 0m, 0m) };
        Assert.NotEmpty(SupplierPurchasingRules.Validate(badTolerance, 3));
    }

    [Fact]
    public void DueDateAddsTheNetTermsToTheInvoiceDate()
    {
        var invoiceDate = new DateOnly(2026, 12, 1);

        Assert.Equal(invoiceDate, SupplierPurchasingRules.DueDate(invoiceDate, 0));
        Assert.Equal(new DateOnly(2026, 12, 31), SupplierPurchasingRules.DueDate(invoiceDate, 30));
        Assert.Equal(new DateOnly(2027, 1, 30), SupplierPurchasingRules.DueDate(invoiceDate, 60));
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierPurchasingRules.DueDate(invoiceDate, 366));
    }
}
