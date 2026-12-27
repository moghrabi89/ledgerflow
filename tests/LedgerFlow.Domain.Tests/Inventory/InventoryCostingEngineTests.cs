using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Domain.Tests.Inventory;

public sealed class InventoryCostingEngineTests
{
    private const int JodScale = 3;

    [Fact]
    public void WacApplyReceiptConvertsForeignCurrencyAddsLandedCostAndComputesSixDecimalAverage()
    {
        // Existing stock: 10 units @ 50.000 JOD total (5.000000 JOD/unit)
        // New receipt: 20 units @ 10.00 USD, FX 0.709 JOD/USD (= 141.800 JOD) + 8.200 JOD landed cost = 150.000 JOD
        // Resulting pool: 30 units @ 200.000 JOD -> 6.666667 JOD/unit
        var result = InventoryCostingEngine.ApplyReceipt(
            currentQty: 10m,
            currentTotalValue: 50.000m,
            receiptQtyBaseUom: 20m,
            unitCostInTxCurrency: 10.00m,
            exchangeRate: 0.709m,
            landedCostBase: 8.200m,
            baseCurrencyScale: JodScale);

        Assert.Equal(141.800m, result.ReceiptGoodsCostBase);
        Assert.Equal(8.200m, result.LandedCostBase);
        Assert.Equal(150.000m, result.TotalReceiptCostBase);
        Assert.Equal(30m, result.QuantityOnHand);
        Assert.Equal(200.000m, result.TotalCostValue);
        Assert.Equal(6.666667m, result.AverageUnitCost);
    }

    [Fact]
    public void WacApplyIssueAppliesLastUnitResidualAbsorptionLeavingZeroFilsOnZeroQuantity()
    {
        // 3 units for 10.000 JOD issued 1 unit at a time:
        // Issue 1: Round(10.000 / 3, 3, ToEven) = 3.333 -> rem qty 2, rem val 6.667
        // Issue 2: Round(6.667 / 2, 3, ToEven)  = 3.334 -> rem qty 1, rem val 3.333
        // Issue 3: last unit absorbs remaining  = 3.333 -> rem qty 0, rem val 0.000
        // Sum of COGS = 10.000 JOD with zero residual fils.
        var issue1 = InventoryCostingEngine.ApplyIssue(3m, 10.000m, 1m, allowNegativeStock: false, JodScale);
        Assert.Equal(3.333m, issue1.IssueTotalCostBase);
        Assert.Equal(2m, issue1.QuantityOnHand);
        Assert.Equal(6.667m, issue1.TotalCostValue);
        Assert.False(issue1.AppliedLastUnitAbsorption);

        var issue2 = InventoryCostingEngine.ApplyIssue(
            issue1.QuantityOnHand,
            issue1.TotalCostValue,
            1m,
            allowNegativeStock: false,
            JodScale);
        Assert.Equal(3.334m, issue2.IssueTotalCostBase);
        Assert.Equal(1m, issue2.QuantityOnHand);
        Assert.Equal(3.333m, issue2.TotalCostValue);
        Assert.False(issue2.AppliedLastUnitAbsorption);

        var issue3 = InventoryCostingEngine.ApplyIssue(
            issue2.QuantityOnHand,
            issue2.TotalCostValue,
            1m,
            allowNegativeStock: false,
            JodScale);
        Assert.Equal(3.333m, issue3.IssueTotalCostBase);
        Assert.Equal(0m, issue3.QuantityOnHand);
        Assert.Equal(0.000m, issue3.TotalCostValue);
        Assert.Equal(0m, issue3.AverageUnitCost);
        Assert.True(issue3.AppliedLastUnitAbsorption);

        Assert.Equal(10.000m, issue1.IssueTotalCostBase + issue2.IssueTotalCostBase + issue3.IssueTotalCostBase);
    }

    [Fact]
    public void WacLastUnitResidualAbsorptionCapturesTrailingSingleFilsOnFourUnitPool()
    {
        // 4 units for 10.001 JOD: 2.500 + 2.500 + 2.500 + 2.501 = 10.001 JOD
        var qty = 4m;
        var val = 10.001m;
        var issuedCosts = new List<decimal>();

        for (var i = 0; i < 4; i++)
        {
            var res = InventoryCostingEngine.ApplyIssue(qty, val, 1m, allowNegativeStock: false, JodScale);
            issuedCosts.Add(res.IssueTotalCostBase);
            qty = res.QuantityOnHand;
            val = res.TotalCostValue;

            if (i == 3)
            {
                Assert.True(res.AppliedLastUnitAbsorption);
            }
        }

        Assert.Equal([2.500m, 2.500m, 2.500m, 2.501m], issuedCosts);
        Assert.Equal(0m, qty);
        Assert.Equal(0.000m, val);
        Assert.Equal(10.001m, issuedCosts.Sum());
    }

    [Fact]
    public void WacApplyIssueBlocksNegativeStockByDefaultAndAllowsWhenExplicitlyEnabled()
    {
        var blocked = Assert.Throws<InventoryDomainException>(() =>
            InventoryCostingEngine.ApplyIssue(5m, 50.000m, 6m, allowNegativeStock: false, JodScale));
        Assert.Equal(InventoryCostingEngine.NegativeStockBlockedErrorCode, blocked.ErrorCode);

        var allowed = InventoryCostingEngine.ApplyIssue(5m, 50.000m, 6m, allowNegativeStock: true, JodScale);
        Assert.Equal(60.000m, allowed.IssueTotalCostBase);
        Assert.Equal(-1m, allowed.QuantityOnHand);
        Assert.Equal(-10.000m, allowed.TotalCostValue);
    }

    [Fact]
    public void FifoConsumesOldestLayersDeterministicallyAndAbsorbsExactDepletedLayerValue()
    {
        var t1 = new DateTimeOffset(2026, 1, 10, 8, 0, 0, TimeSpan.Zero);
        var t2 = new DateTimeOffset(2026, 1, 15, 8, 0, 0, TimeSpan.Zero);

        var layerOldA = new Guid("00000000-0000-0000-0000-000000000001");
        var layerOldB = new Guid("00000000-0000-0000-0000-000000000002");
        var layerNew = new Guid("00000000-0000-0000-0000-000000000003");

        // Deliberately pass out of order to prove deterministic sorting by (ReceivedAtUtc, LayerId)
        var layers = new[]
        {
            new FifoLayerInput(layerNew, t2, RemainingQuantity: 5m, RemainingValueBase: 60.000m),
            new FifoLayerInput(layerOldB, t1, RemainingQuantity: 4m, RemainingValueBase: 44.000m),
            new FifoLayerInput(layerOldA, t1, RemainingQuantity: 3m, RemainingValueBase: 10.000m)
        };

        // Issue 6 units: depletes layerOldA (3 units, exact 10.000) + consumes 3 of 4 from layerOldB (33.000)
        var result = InventoryCostingEngine.ConsumeFifoLayers(
            layers,
            issueQtyBaseUom: 6m,
            allowNegativeStock: false,
            baseCurrencyScale: JodScale);

        Assert.Equal(6m, result.TotalConsumedQuantity);
        Assert.Equal(43.000m, result.TotalCogsBase);
        Assert.Equal(0m, result.UncoveredShortfallQuantity);
        Assert.Equal(2, result.Consumptions.Count);

        Assert.Equal(layerOldA, result.Consumptions[0].LayerId);
        Assert.Equal(3m, result.Consumptions[0].ConsumedQuantity);
        Assert.Equal(10.000m, result.Consumptions[0].ConsumedValueBase);
        Assert.True(result.Consumptions[0].LayerDepleted);

        Assert.Equal(layerOldB, result.Consumptions[1].LayerId);
        Assert.Equal(3m, result.Consumptions[1].ConsumedQuantity);
        Assert.Equal(33.000m, result.Consumptions[1].ConsumedValueBase);
        Assert.False(result.Consumptions[1].LayerDepleted);

        Assert.Equal(2, result.RemainingLayers.Count);
        Assert.Equal(layerOldB, result.RemainingLayers[0].LayerId);
        Assert.Equal(1m, result.RemainingLayers[0].RemainingQuantity);
        Assert.Equal(11.000m, result.RemainingLayers[0].RemainingValueBase);
        Assert.Equal(layerNew, result.RemainingLayers[1].LayerId);
        Assert.Equal(5m, result.RemainingLayers[1].RemainingQuantity);
        Assert.Equal(60.000m, result.RemainingLayers[1].RemainingValueBase);
    }

    [Fact]
    public void FifoBlocksShortfallWhenNegativeStockDisallowed()
    {
        var layers = new[]
        {
            new FifoLayerInput(Guid.NewGuid(), DateTimeOffset.UtcNow, RemainingQuantity: 2m, RemainingValueBase: 20.000m)
        };

        var ex = Assert.Throws<InventoryDomainException>(() =>
            InventoryCostingEngine.ConsumeFifoLayers(layers, 3m, allowNegativeStock: false, JodScale));
        Assert.Equal(InventoryCostingEngine.NegativeStockBlockedErrorCode, ex.ErrorCode);

        var allowed = InventoryCostingEngine.ConsumeFifoLayers(layers, 3m, allowNegativeStock: true, JodScale);
        Assert.Equal(2m, allowed.TotalConsumedQuantity);
        Assert.Equal(20.000m, allowed.TotalCogsBase);
        Assert.Equal(1m, allowed.UncoveredShortfallQuantity);
        Assert.Empty(allowed.RemainingLayers);
    }

    [Fact]
    public void PhysicalCountVarianceHandlesNoChangeSurplusPartialShortageAndFullAbsorptionShortage()
    {
        var noVariance = InventoryCostingEngine.EvaluateCountVariance(10m, 10m, 100.000m, JodScale);
        Assert.Equal(0m, noVariance.VarianceQuantity);
        Assert.Null(noVariance.AdjustmentMovementType);
        Assert.Equal(0.000m, noVariance.SignedVarianceValueBase);
        Assert.Equal(100.000m, noVariance.NewTotalCostValue);

        var surplus = InventoryCostingEngine.EvaluateCountVariance(10m, 12m, 100.000m, JodScale);
        Assert.Equal(2m, surplus.VarianceQuantity);
        Assert.Equal(StockMovementType.AdjustmentIncrease, surplus.AdjustmentMovementType);
        Assert.Equal(20.000m, surplus.SignedVarianceValueBase);
        Assert.Equal(12m, surplus.NewQuantityOnHand);
        Assert.Equal(120.000m, surplus.NewTotalCostValue);

        var fullShortage = InventoryCostingEngine.EvaluateCountVariance(3m, 0m, 10.000m, JodScale);
        Assert.Equal(-3m, fullShortage.VarianceQuantity);
        Assert.Equal(StockMovementType.AdjustmentDecrease, fullShortage.AdjustmentMovementType);
        Assert.Equal(-10.000m, fullShortage.SignedVarianceValueBase);
        Assert.Equal(10.000m, fullShortage.AbsoluteVarianceValueBase);
        Assert.Equal(0m, fullShortage.NewQuantityOnHand);
        Assert.Equal(0.000m, fullShortage.NewTotalCostValue);
        Assert.True(fullShortage.AppliedLastUnitAbsorption);
    }

    [Fact]
    public void PurchaseReturnEnforcesOnHandLimitAndComputesInventoryCreditAndPriceVariance()
    {
        // On hand: 10 units @ 110.000 JOD (WAC 11.000 JOD/unit)
        // Returning 4 units that were originally bought at 10.000 JOD/unit:
        // Vendor credit = 40.000 JOD, Inventory credit = 44.000 JOD, Price variance = -4.000 JOD
        var result = InventoryCostingEngine.EvaluatePurchaseReturn(
            currentQty: 10m,
            currentTotalValue: 110.000m,
            returnQty: 4m,
            originalReceiptUnitCostBase: 10.000m,
            baseCurrencyScale: JodScale);

        Assert.Equal(40.000m, result.VendorCreditBase);
        Assert.Equal(44.000m, result.InventoryCreditBase);
        Assert.Equal(-4.000m, result.PriceVarianceBase);
        Assert.Equal(result.VendorCreditBase, result.InventoryCreditBase + result.PriceVarianceBase);
        Assert.Equal(6m, result.NewQuantityOnHand);
        Assert.Equal(66.000m, result.NewTotalCostValue);
        Assert.False(result.AppliedLastUnitAbsorption);

        var exceeds = Assert.Throws<InventoryDomainException>(() =>
            InventoryCostingEngine.EvaluatePurchaseReturn(10m, 110.000m, 11m, 10.000m, JodScale));
        Assert.Equal(InventoryCostingEngine.ReturnExceedsOnHandErrorCode, exceeds.ErrorCode);
    }

    [Fact]
    public void SalesReturnRestoresStockAtOriginalCogsUnitCostAndUpdatesWacCleanly()
    {
        // Current stock: 5 units @ 60.000 JOD (WAC 12.000)
        // Customer returns 3 units that had been issued at COGS 10.000 JOD/unit -> restores 30.000 JOD
        // New stock: 8 units @ 90.000 JOD -> WAC 11.250000
        var result = InventoryCostingEngine.EvaluateSalesReturn(
            currentQty: 5m,
            currentTotalValue: 60.000m,
            returnQty: 3m,
            originalIssueUnitCostBase: 10.000m,
            baseCurrencyScale: JodScale);

        Assert.Equal(3m, result.ReturnedQuantity);
        Assert.Equal(30.000m, result.RestoredInventoryValueBase);
        Assert.Equal(30.000m, result.CogsReversalBase);
        Assert.Equal(8m, result.NewQuantityOnHand);
        Assert.Equal(90.000m, result.NewTotalCostValue);
        Assert.Equal(11.250000m, result.NewAverageUnitCost);
    }

    [Fact]
    public void GlReconciliationProofVerifiesExactZeroDifference()
    {
        var reconciled = InventoryCostingEngine.EvaluateGlReconciliation(
            totalSubledgerValuation: 12_450.750m,
            glInventoryControlBalance: 12_450.750m);
        Assert.True(reconciled.IsReconciled);
        Assert.Equal(0m, reconciled.Difference);

        var unreconciled = InventoryCostingEngine.EvaluateGlReconciliation(
            totalSubledgerValuation: 12_450.750m,
            glInventoryControlBalance: 12_450.749m);
        Assert.False(unreconciled.IsReconciled);
        Assert.Equal(0.001m, unreconciled.Difference);
    }
}
