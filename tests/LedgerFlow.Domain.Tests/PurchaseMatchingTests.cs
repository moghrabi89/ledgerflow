using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PurchaseMatchingTests
{
    private static readonly PurchaseMatchTolerance Tolerance = new(5m, 10m, 2m);
    private static readonly PurchaseMatchTolerance Strict = new(0m, 0m, 0m);

    [Fact]
    public void ToleranceRejectsNegativeOverHundredAndOverPreciseValues()
    {
        Assert.Empty(PurchaseMatching.Validate(Tolerance));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(-0.0001m, 0m, 0m)));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(0m, 100.0001m, 0m)));
        Assert.Single(PurchaseMatching.Validate(new PurchaseMatchTolerance(0m, 0m, 1.00001m)));
        Assert.Empty(PurchaseMatching.Validate(new PurchaseMatchTolerance(100m, 100m, 100m)));
    }

    [Fact]
    public void ReceiptAtTheOverReceiptBoundaryIsAcceptedAndOneUnitAboveIsRejected()
    {
        var atBoundary = PurchaseMatching.EvaluateReceipt(100m, 0m, 105m, Tolerance);
        var above = PurchaseMatching.EvaluateReceipt(100m, 0m, 105.0001m, Tolerance);

        Assert.True(atBoundary.IsAccepted);
        Assert.Equal(105m, atBoundary.MaximumAcceptableQuantity);
        Assert.Equal(105m, atBoundary.ReceivedAfterQuantity);
        Assert.False(above.IsAccepted);
    }

    [Fact]
    public void ReceiptAccumulatesPriorReceiptsAgainstTheTolerance()
    {
        Assert.True(PurchaseMatching.EvaluateReceipt(100m, 60m, 45m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 60m, 45.0001m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 0m, 100.0001m, Strict).IsAccepted);
        Assert.True(PurchaseMatching.EvaluateReceipt(100m, 40m, 60m, Strict).IsAccepted);
    }

    [Fact]
    public void ReceiptRejectsNonPositiveAndOverPreciseQuantities()
    {
        Assert.False(PurchaseMatching.EvaluateReceipt(0m, 0m, 1m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, -1m, 1m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 0m, 0m, Tolerance).IsAccepted);
        Assert.False(PurchaseMatching.EvaluateReceipt(100m, 0m, 1.00001m, Tolerance).IsAccepted);
    }

    [Fact]
    public void FulfilmentStatusFollowsTheUnderAndOverReceiptBoundaries()
    {
        Assert.Equal(PurchaseLineFulfilmentStatus.Open, PurchaseMatching.ClassifyFulfilment(100m, 0m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.PartiallyReceived, PurchaseMatching.ClassifyFulfilment(100m, 50m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.PartiallyReceived, PurchaseMatching.ClassifyFulfilment(100m, 89.9999m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.Received, PurchaseMatching.ClassifyFulfilment(100m, 90m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.Received, PurchaseMatching.ClassifyFulfilment(100m, 105m, Tolerance));
        Assert.Equal(PurchaseLineFulfilmentStatus.OverReceived, PurchaseMatching.ClassifyFulfilment(100m, 105.0001m, Tolerance));
    }

    [Fact]
    public void PartialInvoicesMatchUpToTheReceivedQuantityOnly()
    {
        var partial = PurchaseMatching.EvaluateInvoice(80m, 30m, 50m, 10m, 10m, Tolerance);
        var exceeds = PurchaseMatching.EvaluateInvoice(80m, 30m, 50.0001m, 10m, 10m, Tolerance);
        var firstPartial = PurchaseMatching.EvaluateInvoice(80m, 0m, 30m, 10m, 10m, Tolerance);

        Assert.True(partial.IsMatched);
        Assert.Equal(80m, partial.InvoicedAfterQuantity);
        Assert.False(exceeds.IsMatched);
        Assert.True(firstPartial.IsMatched);
        Assert.Equal(30m, firstPartial.InvoicedAfterQuantity);
    }

    [Fact]
    public void PriceVarianceIsBoundedBySymmetricTolerance()
    {
        var withinHigh = PurchaseMatching.EvaluateInvoice(10m, 0m, 10m, 10m, 10.2m, Tolerance);
        var withinLow = PurchaseMatching.EvaluateInvoice(10m, 0m, 10m, 10m, 9.8m, Tolerance);
        var aboveHigh = PurchaseMatching.EvaluateInvoice(10m, 0m, 10m, 10m, 10.200001m, Tolerance);
        var belowLow = PurchaseMatching.EvaluateInvoice(10m, 0m, 10m, 10m, 9.799999m, Tolerance);

        Assert.True(withinHigh.IsMatched);
        Assert.Equal(0.2m, withinHigh.UnitPriceVariance);
        Assert.True(withinLow.IsMatched);
        Assert.Equal(-0.2m, withinLow.UnitPriceVariance);
        Assert.False(aboveHigh.IsMatched);
        Assert.False(belowLow.IsMatched);
    }

    [Fact]
    public void InvoiceRejectsInvalidInputsWithoutThrowing()
    {
        Assert.False(PurchaseMatching.EvaluateInvoice(-1m, 0m, 1m, 1m, 1m, Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoice(1m, -1m, 1m, 1m, 1m, Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoice(1m, 0m, 0m, 1m, 1m, Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoice(1m, 0m, 1m, -1m, 1m, Tolerance).IsMatched);
        Assert.False(PurchaseMatching.EvaluateInvoice(1m, 0m, 1m, 1m, 1.0000001m, Tolerance).IsMatched);
    }
}
