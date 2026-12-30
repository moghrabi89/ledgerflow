using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Domain.Tests.Inventory;

public sealed class InventoryNrvEngineTests
{
    private const int JodScale = 3;

    [Fact]
    public void EvaluateRecordsWriteDownWhenNrvFallsBelowHistoricalCost()
    {
        // 100 units @ 10.000 JOD = 1,000.000 JOD historical cost
        // Selling price 9.500 - completion 1.000 - selling cost 0.500 = 8.000 NRV/unit -> 800.000 JOD total NRV
        // Write-down = 200.000 JOD
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 100m,
            HistoricalUnitCost: 10.000m,
            PriorCumulativeWriteDown: 0m,
            EstimatedSellingPricePerUnit: 9.500m,
            EstimatedCompletionCostPerUnit: 1.000m,
            EstimatedSellingCostPerUnit: 0.500m,
            CurrencyScale: JodScale));

        Assert.Equal(1_000.000m, result.HistoricalCostTotal);
        Assert.Equal(1_000.000m, result.CurrentCarryingAmount);
        Assert.Equal(8.000m, result.NetRealizableValuePerUnit);
        Assert.Equal(800.000m, result.TotalNrv);
        Assert.Equal(800.000m, result.TargetCarryingAmount);
        Assert.Equal(InventoryNrvAdjustmentKind.WriteDown, result.Kind);
        Assert.Equal(200.000m, result.AdjustmentAmount);
        Assert.Equal(200.000m, result.NewCumulativeWriteDown);
        Assert.True(result.RequiresPosting);
    }

    [Fact]
    public void EvaluateProducesNoOpWhenNrvIsGreaterThanOrEqualToHistoricalCostAndNoPriorWriteDown()
    {
        var aboveCost = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 50m,
            HistoricalUnitCost: 12.000m,
            PriorCumulativeWriteDown: 0m,
            EstimatedSellingPricePerUnit: 18.000m,
            EstimatedCompletionCostPerUnit: 1.500m,
            EstimatedSellingCostPerUnit: 0.500m,
            CurrencyScale: JodScale));

        Assert.Equal(600.000m, aboveCost.HistoricalCostTotal);
        Assert.Equal(600.000m, aboveCost.CurrentCarryingAmount);
        Assert.Equal(16.000m, aboveCost.NetRealizableValuePerUnit);
        Assert.Equal(800.000m, aboveCost.TotalNrv);
        Assert.Equal(600.000m, aboveCost.TargetCarryingAmount);
        Assert.Null(aboveCost.Kind);
        Assert.Equal(0m, aboveCost.AdjustmentAmount);
        Assert.Equal(0m, aboveCost.NewCumulativeWriteDown);
        Assert.False(aboveCost.RequiresPosting);

        var equalCost = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 50m,
            HistoricalUnitCost: 12.000m,
            PriorCumulativeWriteDown: 0m,
            EstimatedSellingPricePerUnit: 13.000m,
            EstimatedCompletionCostPerUnit: 0.500m,
            EstimatedSellingCostPerUnit: 0.500m,
            CurrencyScale: JodScale));

        Assert.Equal(600.000m, equalCost.TotalNrv);
        Assert.Equal(600.000m, equalCost.TargetCarryingAmount);
        Assert.Null(equalCost.Kind);
        Assert.Equal(0m, equalCost.AdjustmentAmount);
        Assert.False(equalCost.RequiresPosting);
    }

    [Fact]
    public void EvaluateRecordsAdditionalWriteDownWhenNrvDeclinesFurther()
    {
        // Historical cost 1,000.000, prior write-down 200.000 -> carrying 800.000
        // New NRV drops to 6.500/unit -> total NRV 650.000 -> additional write-down 150.000, cumulative 350.000
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 100m,
            HistoricalUnitCost: 10.000m,
            PriorCumulativeWriteDown: 200.000m,
            EstimatedSellingPricePerUnit: 7.000m,
            EstimatedCompletionCostPerUnit: 0.250m,
            EstimatedSellingCostPerUnit: 0.250m,
            CurrencyScale: JodScale));

        Assert.Equal(800.000m, result.CurrentCarryingAmount);
        Assert.Equal(650.000m, result.TargetCarryingAmount);
        Assert.Equal(InventoryNrvAdjustmentKind.WriteDown, result.Kind);
        Assert.Equal(150.000m, result.AdjustmentAmount);
        Assert.Equal(350.000m, result.NewCumulativeWriteDown);
        Assert.True(result.RequiresPosting);
    }

    [Fact]
    public void EvaluateRecordsPartialIas233ReversalWhenNrvPartiallyRecovers()
    {
        // Historical cost 1,000.000, prior write-down 300.000 -> carrying 700.000
        // NRV recovers to 8.750/unit -> total NRV 875.000 -> reversal 175.000, remaining write-down 125.000
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 100m,
            HistoricalUnitCost: 10.000m,
            PriorCumulativeWriteDown: 300.000m,
            EstimatedSellingPricePerUnit: 9.250m,
            EstimatedCompletionCostPerUnit: 0.200m,
            EstimatedSellingCostPerUnit: 0.300m,
            CurrencyScale: JodScale));

        Assert.Equal(1_000.000m, result.HistoricalCostTotal);
        Assert.Equal(700.000m, result.CurrentCarryingAmount);
        Assert.Equal(875.000m, result.TotalNrv);
        Assert.Equal(875.000m, result.TargetCarryingAmount);
        Assert.Equal(InventoryNrvAdjustmentKind.Reversal, result.Kind);
        Assert.Equal(175.000m, result.AdjustmentAmount);
        Assert.Equal(125.000m, result.NewCumulativeWriteDown);
        Assert.True(result.RequiresPosting);
    }

    [Fact]
    public void EvaluateCapsIas233ReversalAtOriginalHistoricalCost()
    {
        // Historical cost 1,000.000, prior write-down 300.000 -> carrying 700.000
        // NRV recovers to 15.000/unit -> total NRV 1,500.000 (> historical cost 1,000.000)
        // Per IAS 2.33, target carrying amount is strictly capped at 1,000.000 -> reversal capped at 300.000
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 100m,
            HistoricalUnitCost: 10.000m,
            PriorCumulativeWriteDown: 300.000m,
            EstimatedSellingPricePerUnit: 16.000m,
            EstimatedCompletionCostPerUnit: 0.500m,
            EstimatedSellingCostPerUnit: 0.500m,
            CurrencyScale: JodScale));

        Assert.Equal(1_000.000m, result.HistoricalCostTotal);
        Assert.Equal(700.000m, result.CurrentCarryingAmount);
        Assert.Equal(1_500.000m, result.TotalNrv);
        Assert.Equal(1_000.000m, result.TargetCarryingAmount);
        Assert.Equal(InventoryNrvAdjustmentKind.Reversal, result.Kind);
        Assert.Equal(300.000m, result.AdjustmentAmount);
        Assert.Equal(0.000m, result.NewCumulativeWriteDown);
        Assert.True(result.RequiresPosting);
    }

    [Fact]
    public void EvaluateFloorsNetRealizableValueAtZeroWhenCostsExceedSellingPrice()
    {
        // Selling price 2.000 - completion 1.500 - selling cost 1.250 = -0.750 -> floored to 0.000
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 40m,
            HistoricalUnitCost: 5.000m,
            PriorCumulativeWriteDown: 50.000m,
            EstimatedSellingPricePerUnit: 2.000m,
            EstimatedCompletionCostPerUnit: 1.500m,
            EstimatedSellingCostPerUnit: 1.250m,
            CurrencyScale: JodScale));

        Assert.Equal(200.000m, result.HistoricalCostTotal);
        Assert.Equal(150.000m, result.CurrentCarryingAmount);
        Assert.Equal(0m, result.NetRealizableValuePerUnit);
        Assert.Equal(0.000m, result.TotalNrv);
        Assert.Equal(0.000m, result.TargetCarryingAmount);
        Assert.Equal(InventoryNrvAdjustmentKind.WriteDown, result.Kind);
        Assert.Equal(150.000m, result.AdjustmentAmount);
        Assert.Equal(200.000m, result.NewCumulativeWriteDown);
        Assert.True(result.RequiresPosting);
    }

    [Fact]
    public void EvaluateAppliesBankersRoundingAtConfiguredCurrencyScale()
    {
        // 3 units @ 3.3335 = 10.0005 -> rounds ToEven at scale 3 to 10.000
        // NRV/unit = 2.6665 -> 3 * 2.6665 = 7.9995 -> rounds ToEven at scale 3 to 8.000
        var result = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            QuantityOnHand: 3m,
            HistoricalUnitCost: 3.3335m,
            PriorCumulativeWriteDown: 0m,
            EstimatedSellingPricePerUnit: 3.0000m,
            EstimatedCompletionCostPerUnit: 0.2000m,
            EstimatedSellingCostPerUnit: 0.1335m,
            CurrencyScale: JodScale));

        Assert.Equal(10.000m, result.HistoricalCostTotal);
        Assert.Equal(8.000m, result.TotalNrv);
        Assert.Equal(2.000m, result.AdjustmentAmount);
    }

    [Theory]
    [InlineData(0, 10, 0, 10, 0, 0, 3)]
    [InlineData(-5, 10, 0, 10, 0, 0, 3)]
    [InlineData(10, -1, 0, 10, 0, 0, 3)]
    [InlineData(10, 10, -0.001, 10, 0, 0, 3)]
    [InlineData(10, 10, 0, -1, 0, 0, 3)]
    [InlineData(10, 10, 0, 10, -1, 0, 3)]
    [InlineData(10, 10, 0, 10, 0, -1, 3)]
    [InlineData(10, 10, 100.001, 10, 0, 0, 3)]
    [InlineData(10, 10, 0, 10, 0, 0, -1)]
    [InlineData(10, 10, 0, 10, 0, 0, 7)]
    public void EvaluateRejectsInvalidInputsWithInventoryDomainException(
        decimal qty,
        decimal unitCost,
        decimal priorWriteDown,
        decimal sellingPrice,
        decimal completionCost,
        decimal sellingCost,
        int scale)
    {
        var request = new InventoryNrvAssessmentRequest(
            qty,
            unitCost,
            priorWriteDown,
            sellingPrice,
            completionCost,
            sellingCost,
            scale);

        var ex = Assert.Throws<InventoryDomainException>(() => InventoryNrvEngine.Evaluate(request));
        Assert.Equal(InventoryNrvEngine.InvalidNrvInputErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void EvaluateThrowsArgumentNullExceptionWhenRequestIsNull()
    {
        Assert.Throws<ArgumentNullException>(() => InventoryNrvEngine.Evaluate(null!));
    }
}
