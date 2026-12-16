using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PurchaseMatchingTests
{
    private static readonly PurchaseMatchTolerance Tolerance = new(5m, 10m, 2m);
    private static readonly PurchaseMatchTolerance Strict = new(0m, 0m, 0m);

    private static InvoiceLineMatchRequest Request(
        PurchaseMatchingMode mode,
        decimal received,
        decimal alreadyInvoiced,
        decimal invoicing,
        decimal invoicePrice = 10m,
        decimal ordered = 100m) =>
        new(mode, ordered, received, alreadyInvoiced, invoicing, 10m, invoicePrice);

    [Fact]
    public void ToleranceAcceptsZeroToHundredWithFourDecimals()
    {
        Assert.Empty(PurchaseMatching.Validate(Tolerance));
        Assert.Empty(PurchaseMatching.Validate(new PurchaseMatchTolerance(100m, 100m, 100m)));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(-0.0001m, 0m, 0m)));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(0m, 100.0001m, 0m)));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(0m, 0m, 1.00001m)));
    }

    [Fact]
    public void OverReceiptBoundaryIsAcceptedAndTheNextUnitIsRejected()
    {
        var atBoundary = PurchaseMatching.EvaluateReceipt(100m, 0m, 105m, Tolerance);
        var above = PurchaseMatching.EvaluateReceipt(100m, 0m, 105.0001m, Tolerance);

        Assert.True(atBoundary.IsAccepted);
        Assert.Equal(105m, atBoundary.MaximumAcceptableQuantity);
        Assert.Equal(105m, atBoundary.ReceivedAfterQuantity);
        Assert.False(above.IsAccepted);
    }

    [Fact]
    public void PartialReceiptsAccumulateAgainstTheTolerance()
    {
        Assert.True(PurchaseMatching.EvaluateReceipt(100m, 60m, 45m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 60m, 45.0001m, Tolerance).IsAccepted);
        Assert.True(PurchaseMatching.EvaluateReceipt(100m, 40m, 60m, Strict).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 40m, 60.0001m, Strict).IsAccepted);
    }

    [Fact]
    public void ReceiptRejectsInvalidQuantities()
    {
        Assert.False(PurchaseMatching.EvaluateReceipt(0m, 0m, 1m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, -1m, 1m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 0m, 0m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 0m, 1.00001m, Tolerance).IsAccepted);
    }

    [Fact]
    public void FulfilmentHonoursUnderAndOverReceiptBoundaries()
    {
        Assert.Equal(PurchaseLineFulfilmentStatus.Open, PurchaseMatching.ClassifyFulfilment(100m, 0m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.PartiallyReceived, PurchaseMatching.ClassifyFulfilment(100m, 89.9999m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.Received, PurchaseMatching.ClassifyFulfilment(100m, 90m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.Received, PurchaseMatching.ClassifyFulfilment(100m, 105m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.OverReceived, PurchaseMatching.ClassifyFulfilment(100m, 105.0001m, Tolerance));
    }

    [Fact]
    public void ThreeWayMatchLimitsInvoicedQuantityToReceivedQuantity()
    {
        var partial = PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 80m, 30m, 50m), Tolerance);
        var exceeds = PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 80m, 30m, 50.0001m), Tolerance);

        Assert.True(partial.IsMatched);
        Assert.Equal(80m, partial.InvoicedAfterQuantity);
        Assert.Equal(80m, partial.QuantityLimit);
        Assert.False(exceeds.IsMatched);
    }

    [Fact]
    public void TwoWayMatchLimitsInvoicedQuantityToOrderedQuantityPlusTolerance()
    {
        var withinOrder = PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.TwoWay, 0m, 0m, 105m), Tolerance);
        var aboveOrder = PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.TwoWay, 0m, 0m, 105.0001m), Tolerance);

        Assert.True(withinOrder.IsMatched);
        Assert.Equal(105m, withinOrder.QuantityLimit);
        Assert.False(aboveOrder.IsMatched);
    }

    [Fact]
    public void PriceVarianceIsSymmetricAndBounded()
    {
        Assert.True(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 10m, 10.2m), Tolerance).IsMatched);
        Assert.True(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 10m, 9.8m), Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 10m, 10.200001m), Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 10m, 9.799999m), Tolerance).IsMatched);
        Assert.Equal(-0.2m, PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 10m, 9.8m), Tolerance).UnitPriceVariance);
    }

    [Fact]
    public void OrderLineMatchingRequiresAnOrderMatchingModeAndValidInputs()
    {
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.NotRequired, 10m, 0m, 1m), Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, -1m, 0m, 1m), Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 0m), Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoiceLine(Request(PurchaseMatchingMode.ThreeWay, 10m, 0m, 1m, 1.0000001m), Tolerance).IsMatched);
    }
}
