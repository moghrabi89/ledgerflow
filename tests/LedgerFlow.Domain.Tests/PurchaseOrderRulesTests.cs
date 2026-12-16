using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PurchaseOrderRulesTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly DateOnly OrderDate = new(2026, 12, 1);

    private static PurchaseOrderDefinition Order(params PurchaseOrderLineDefinition[] lines) =>
        new(7, OrderDate, OrderDate.AddDays(10), Jod, lines);

    private static PurchaseOrderLineDefinition Line(int lineNo, decimal quantity = 3m, decimal unitPrice = 1.2345m) =>
        new(lineNo, "Printer toner", 400, quantity, unitPrice, "IN-STD");

    [Fact]
    public void LineAmountRoundsAtTheCurrencyScaleAndTotalSumsRoundedLines()
    {
        Assert.Equal(3.704m, PurchaseOrderRules.LineAmount(3m, 1.2345m, 3));
        Assert.Equal(7.408m, PurchaseOrderRules.Total(Order(Line(1), Line(2))));
    }

    [Fact]
    public void ValidOrderPasses()
    {
        Assert.Empty(PurchaseOrderRules.Validate(Order(Line(1), Line(2))));
    }

    [Fact]
    public void OrderRejectsMissingSupplierDatesLinesAndInvalidLines()
    {
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1)) with { SupplierPartyId = 0 }));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1)) with { ExpectedDate = OrderDate.AddDays(-1) }));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order()));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1), Line(1))));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1, quantity: 0m))));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1, unitPrice: -1m))));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1) with { Description = " " })));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1) with { AccountId = 0 })));
        Assert.NotEmpty(PurchaseOrderRules.Validate(Order(Line(1)) with { Currency = new CurrencyDefinition("JOD", 2) }));
    }
}
