using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Inventory;

public sealed record WacReceiptResult(
    decimal ReceiptGoodsCostBase,
    decimal LandedCostBase,
    decimal TotalReceiptCostBase,
    decimal QuantityOnHand,
    decimal TotalCostValue,
    decimal AverageUnitCost);

public sealed record WacIssueResult(
    decimal IssuedQuantity,
    decimal IssueTotalCostBase,
    decimal EffectiveUnitCostBase,
    decimal QuantityOnHand,
    decimal TotalCostValue,
    decimal AverageUnitCost,
    bool AppliedLastUnitAbsorption);

public sealed record FifoLayerInput(
    Guid LayerId,
    DateTimeOffset ReceivedAtUtc,
    decimal RemainingQuantity,
    decimal RemainingValueBase);

public sealed record FifoLayerConsumption(
    Guid LayerId,
    decimal ConsumedQuantity,
    decimal ConsumedValueBase,
    decimal EffectiveUnitCostBase,
    bool LayerDepleted);

public sealed record FifoConsumptionResult(
    IReadOnlyList<FifoLayerConsumption> Consumptions,
    decimal TotalConsumedQuantity,
    decimal TotalCogsBase,
    decimal UncoveredShortfallQuantity,
    IReadOnlyList<FifoLayerInput> RemainingLayers);

public sealed record PhysicalCountVarianceResult(
    decimal SystemQuantity,
    decimal CountedQuantity,
    decimal VarianceQuantity,
    StockMovementType? AdjustmentMovementType,
    decimal SignedVarianceValueBase,
    decimal AbsoluteVarianceValueBase,
    decimal NewQuantityOnHand,
    decimal NewTotalCostValue,
    decimal NewAverageUnitCost,
    bool AppliedLastUnitAbsorption);

public sealed record PurchaseReturnResult(
    decimal ReturnedQuantity,
    decimal VendorCreditBase,
    decimal InventoryCreditBase,
    decimal PriceVarianceBase,
    decimal NewQuantityOnHand,
    decimal NewTotalCostValue,
    decimal NewAverageUnitCost,
    bool AppliedLastUnitAbsorption);

public sealed record SalesReturnResult(
    decimal ReturnedQuantity,
    decimal RestoredInventoryValueBase,
    decimal CogsReversalBase,
    decimal NewQuantityOnHand,
    decimal NewTotalCostValue,
    decimal NewAverageUnitCost);

public sealed record InventoryGlReconciliationProof(
    decimal TotalSubledgerValuation,
    decimal GlInventoryControlBalance,
    decimal Difference,
    bool IsReconciled);

public static class InventoryCostingEngine
{
    public const string NegativeStockBlockedErrorCode = "INV_NEGATIVE_STOCK_BLOCKED";
    public const string ReturnExceedsOnHandErrorCode = "INV_RETURN_EXCEEDS_ON_HAND";
    public const string InvalidCostingInputErrorCode = "INV_INVALID_COSTING_INPUT";
    public const string InvalidCurrencyConversionErrorCode = "INV_INVALID_CURRENCY_CONVERSION";

    public const int AverageUnitCostScale = 6;

    private static readonly DateOnly SyntheticQuoteDate = new(2000, 1, 1);

    public static WacReceiptResult ApplyReceipt(
        decimal currentQty,
        decimal currentTotalValue,
        decimal receiptQtyBaseUom,
        decimal unitCostInTxCurrency,
        decimal exchangeRate,
        decimal landedCostBase,
        int baseCurrencyScale)
    {
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (receiptQtyBaseUom <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Receipt quantity must be greater than zero.");
        }

        if (unitCostInTxCurrency < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Receipt unit cost must be non-negative.");
        }

        if (exchangeRate <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Exchange rate must be greater than zero.");
        }

        if (landedCostBase < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Landed cost must be non-negative.");
        }

        decimal receiptGoodsCostBase;
        try
        {
            var txTotal = decimal.Round(
                receiptQtyBaseUom * unitCostInTxCurrency,
                CurrencyRules.MaximumCurrencyScale,
                CurrencyRules.MonetaryRounding);

            if (exchangeRate == 1m)
            {
                receiptGoodsCostBase = CurrencyRules.RoundMonetary(txTotal, scale);
            }
            else
            {
                var txCurrency = new CurrencyDefinition("TXN", CurrencyRules.MaximumCurrencyScale);
                var baseCurrency = new CurrencyDefinition("BAS", scale);
                var quote = new ExchangeRateQuote(
                    txCurrency.Code,
                    baseCurrency.Code,
                    exchangeRate,
                    SyntheticQuoteDate,
                    "INVENTORY_RECEIPT",
                    null);

                var conversion = CurrencyMath.ConvertToBase(
                    new CurrencyAmount(txCurrency.Code, txTotal),
                    txCurrency,
                    baseCurrency,
                    quote);

                if (!conversion.IsValid || conversion.Result is null)
                {
                    throw new InventoryDomainException(
                        InvalidCurrencyConversionErrorCode,
                        string.Join(" ", conversion.Errors));
                }

                receiptGoodsCostBase = conversion.Result.BaseAmount.Amount;
            }
        }
        catch (OverflowException ex)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Receipt cost calculation exceeds the supported decimal range.",
                ex);
        }

        var normalizedLandedCostBase = CurrencyRules.RoundMonetary(landedCostBase, scale);
        var totalReceiptCostBase = CurrencyRules.RoundMonetary(
            receiptGoodsCostBase + normalizedLandedCostBase,
            scale);

        var newQty = currentQty + receiptQtyBaseUom;
        var newTotalValue = CurrencyRules.RoundMonetary(
            currentTotalValue + totalReceiptCostBase,
            scale);
        var newAverageUnitCost = ComputeAverageUnitCost(newQty, newTotalValue);

        return new WacReceiptResult(
            receiptGoodsCostBase,
            normalizedLandedCostBase,
            totalReceiptCostBase,
            newQty,
            newTotalValue,
            newAverageUnitCost);
    }

    public static WacIssueResult ApplyIssue(
        decimal currentQty,
        decimal currentTotalValue,
        decimal issueQtyBaseUom,
        bool allowNegativeStock,
        int baseCurrencyScale)
    {
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (issueQtyBaseUom <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Issue quantity must be greater than zero.");
        }

        if (issueQtyBaseUom > currentQty && !allowNegativeStock)
        {
            throw new InventoryDomainException(
                NegativeStockBlockedErrorCode,
                $"Cannot issue {issueQtyBaseUom} units when only {currentQty} units are on hand and negative stock is disallowed.");
        }

        if (issueQtyBaseUom == currentQty)
        {
            var absorbedCost = CurrencyRules.RoundMonetary(currentTotalValue, scale);
            var effectiveUnitCost = decimal.Round(
                absorbedCost / issueQtyBaseUom,
                AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);

            return new WacIssueResult(
                issueQtyBaseUom,
                absorbedCost,
                effectiveUnitCost,
                QuantityOnHand: 0m,
                TotalCostValue: 0m,
                AverageUnitCost: 0m,
                AppliedLastUnitAbsorption: true);
        }

        var currentUnitCost = currentQty != 0m ? currentTotalValue / currentQty : 0m;
        var issueTotalCost = CurrencyRules.RoundMonetary(
            issueQtyBaseUom * currentUnitCost,
            scale);
        var effectiveIssueUnitCost = decimal.Round(
            issueTotalCost / issueQtyBaseUom,
            AverageUnitCostScale,
            CurrencyRules.MonetaryRounding);

        var newQty = currentQty - issueQtyBaseUom;
        var newTotalValue = CurrencyRules.RoundMonetary(
            currentTotalValue - issueTotalCost,
            scale);
        var newAverageUnitCost = ComputeAverageUnitCost(newQty, newTotalValue);

        return new WacIssueResult(
            issueQtyBaseUom,
            issueTotalCost,
            effectiveIssueUnitCost,
            newQty,
            newTotalValue,
            newAverageUnitCost,
            AppliedLastUnitAbsorption: false);
    }

    public static FifoConsumptionResult ConsumeFifoLayers(
        IReadOnlyList<FifoLayerInput> orderedLayers,
        decimal issueQtyBaseUom,
        bool allowNegativeStock,
        int baseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(orderedLayers);
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (issueQtyBaseUom <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "FIFO issue quantity must be greater than zero.");
        }

        foreach (var layer in orderedLayers)
        {
            ArgumentNullException.ThrowIfNull(layer);

            if (layer.LayerId == Guid.Empty)
            {
                throw new InventoryDomainException(
                    InvalidCostingInputErrorCode,
                    "FIFO layer ID must not be empty.");
            }

            if (layer.RemainingQuantity < 0m)
            {
                throw new InventoryDomainException(
                    InvalidCostingInputErrorCode,
                    $"FIFO layer '{layer.LayerId}' remaining quantity must be non-negative.");
            }

            if (layer.RemainingValueBase < 0m)
            {
                throw new InventoryDomainException(
                    InvalidCostingInputErrorCode,
                    $"FIFO layer '{layer.LayerId}' remaining value must be non-negative.");
            }
        }

        var activeLayers = orderedLayers
            .Where(static layer => layer.RemainingQuantity > 0m)
            .OrderBy(static layer => layer.ReceivedAtUtc)
            .ThenBy(static layer => layer.LayerId)
            .ToArray();

        var totalAvailable = activeLayers.Sum(static layer => layer.RemainingQuantity);
        if (issueQtyBaseUom > totalAvailable && !allowNegativeStock)
        {
            throw new InventoryDomainException(
                NegativeStockBlockedErrorCode,
                $"Cannot consume {issueQtyBaseUom} FIFO units when only {totalAvailable} units are available and negative stock is disallowed.");
        }

        var consumptions = new List<FifoLayerConsumption>();
        var remainingLayers = new List<FifoLayerInput>();
        var remainingToIssue = issueQtyBaseUom;
        var totalCogsBase = 0m;
        var totalConsumedQty = 0m;

        foreach (var layer in activeLayers)
        {
            if (remainingToIssue <= 0m)
            {
                remainingLayers.Add(layer);
                continue;
            }

            if (remainingToIssue >= layer.RemainingQuantity)
            {
                var consumedQty = layer.RemainingQuantity;
                var consumedValue = CurrencyRules.RoundMonetary(layer.RemainingValueBase, scale);
                var unitCost = decimal.Round(
                    consumedValue / consumedQty,
                    AverageUnitCostScale,
                    CurrencyRules.MonetaryRounding);

                consumptions.Add(new FifoLayerConsumption(
                    layer.LayerId,
                    consumedQty,
                    consumedValue,
                    unitCost,
                    LayerDepleted: true));

                totalConsumedQty += consumedQty;
                totalCogsBase = CurrencyRules.RoundMonetary(totalCogsBase + consumedValue, scale);
                remainingToIssue -= consumedQty;
            }
            else
            {
                var consumedQty = remainingToIssue;
                var consumedValue = CurrencyRules.RoundMonetary(
                    consumedQty * (layer.RemainingValueBase / layer.RemainingQuantity),
                    scale);
                var unitCost = decimal.Round(
                    consumedValue / consumedQty,
                    AverageUnitCostScale,
                    CurrencyRules.MonetaryRounding);

                var newRemQty = layer.RemainingQuantity - consumedQty;
                var newRemVal = CurrencyRules.RoundMonetary(layer.RemainingValueBase - consumedValue, scale);

                consumptions.Add(new FifoLayerConsumption(
                    layer.LayerId,
                    consumedQty,
                    consumedValue,
                    unitCost,
                    LayerDepleted: false));

                remainingLayers.Add(layer with
                {
                    RemainingQuantity = newRemQty,
                    RemainingValueBase = newRemVal
                });

                totalConsumedQty += consumedQty;
                totalCogsBase = CurrencyRules.RoundMonetary(totalCogsBase + consumedValue, scale);
                remainingToIssue = 0m;
            }
        }

        return new FifoConsumptionResult(
            consumptions,
            totalConsumedQty,
            totalCogsBase,
            UncoveredShortfallQuantity: remainingToIssue,
            remainingLayers);
    }

    public static PhysicalCountVarianceResult EvaluateCountVariance(
        decimal systemQty,
        decimal countedQty,
        decimal currentTotalValue,
        int baseCurrencyScale,
        decimal fallbackUnitCostBase = 0m)
    {
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (systemQty < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "System quantity must be non-negative.");
        }

        if (countedQty < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Counted quantity must be non-negative.");
        }

        if (currentTotalValue < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Current total value must be non-negative.");
        }

        if (fallbackUnitCostBase < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Fallback unit cost must be non-negative.");
        }

        var normalizedCurrentValue = CurrencyRules.RoundMonetary(currentTotalValue, scale);
        var varianceQty = countedQty - systemQty;

        if (varianceQty == 0m)
        {
            return new PhysicalCountVarianceResult(
                systemQty,
                countedQty,
                VarianceQuantity: 0m,
                AdjustmentMovementType: null,
                SignedVarianceValueBase: 0m,
                AbsoluteVarianceValueBase: 0m,
                NewQuantityOnHand: systemQty,
                NewTotalCostValue: normalizedCurrentValue,
                NewAverageUnitCost: ComputeAverageUnitCost(systemQty, normalizedCurrentValue),
                AppliedLastUnitAbsorption: false);
        }

        if (varianceQty > 0m)
        {
            var unitCost = systemQty > 0m
                ? normalizedCurrentValue / systemQty
                : fallbackUnitCostBase;

            var surplusValue = CurrencyRules.RoundMonetary(varianceQty * unitCost, scale);
            var newTotalValue = CurrencyRules.RoundMonetary(normalizedCurrentValue + surplusValue, scale);

            return new PhysicalCountVarianceResult(
                systemQty,
                countedQty,
                varianceQty,
                StockMovementType.AdjustmentIncrease,
                SignedVarianceValueBase: surplusValue,
                AbsoluteVarianceValueBase: surplusValue,
                NewQuantityOnHand: countedQty,
                NewTotalCostValue: newTotalValue,
                NewAverageUnitCost: ComputeAverageUnitCost(countedQty, newTotalValue),
                AppliedLastUnitAbsorption: false);
        }

        var shortageQty = -varianceQty;
        var issue = ApplyIssue(
            systemQty,
            normalizedCurrentValue,
            shortageQty,
            allowNegativeStock: false,
            scale);

        return new PhysicalCountVarianceResult(
            systemQty,
            countedQty,
            varianceQty,
            StockMovementType.AdjustmentDecrease,
            SignedVarianceValueBase: -issue.IssueTotalCostBase,
            AbsoluteVarianceValueBase: issue.IssueTotalCostBase,
            NewQuantityOnHand: issue.QuantityOnHand,
            NewTotalCostValue: issue.TotalCostValue,
            NewAverageUnitCost: issue.AverageUnitCost,
            AppliedLastUnitAbsorption: issue.AppliedLastUnitAbsorption);
    }

    public static PurchaseReturnResult EvaluatePurchaseReturn(
        decimal currentQty,
        decimal currentTotalValue,
        decimal returnQty,
        decimal originalReceiptUnitCostBase,
        int baseCurrencyScale)
    {
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (currentQty < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Current quantity must be non-negative.");
        }

        if (currentTotalValue < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Current total value must be non-negative.");
        }

        if (returnQty <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Purchase return quantity must be greater than zero.");
        }

        if (originalReceiptUnitCostBase < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Original receipt unit cost must be non-negative.");
        }

        if (returnQty > currentQty)
        {
            throw new InventoryDomainException(
                ReturnExceedsOnHandErrorCode,
                $"Cannot return {returnQty} units to vendor when only {currentQty} units are on hand.");
        }

        var vendorCreditBase = CurrencyRules.RoundMonetary(returnQty * originalReceiptUnitCostBase, scale);
        var issue = ApplyIssue(
            currentQty,
            currentTotalValue,
            returnQty,
            allowNegativeStock: false,
            scale);

        var inventoryCreditBase = issue.IssueTotalCostBase;
        var priceVarianceBase = CurrencyRules.RoundMonetary(vendorCreditBase - inventoryCreditBase, scale);

        return new PurchaseReturnResult(
            returnQty,
            vendorCreditBase,
            inventoryCreditBase,
            priceVarianceBase,
            issue.QuantityOnHand,
            issue.TotalCostValue,
            issue.AverageUnitCost,
            issue.AppliedLastUnitAbsorption);
    }

    public static SalesReturnResult EvaluateSalesReturn(
        decimal currentQty,
        decimal currentTotalValue,
        decimal returnQty,
        decimal originalIssueUnitCostBase,
        int baseCurrencyScale)
    {
        var scale = ValidateBaseCurrencyScale(baseCurrencyScale);

        if (currentQty < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Current quantity must be non-negative.");
        }

        if (currentTotalValue < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Current total value must be non-negative.");
        }

        if (returnQty <= 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Sales return quantity must be greater than zero.");
        }

        if (originalIssueUnitCostBase < 0m)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                "Original issue unit cost must be non-negative.");
        }

        var restoredValueBase = CurrencyRules.RoundMonetary(returnQty * originalIssueUnitCostBase, scale);
        var newQty = currentQty + returnQty;
        var newTotalValue = CurrencyRules.RoundMonetary(currentTotalValue + restoredValueBase, scale);
        var newAverageUnitCost = ComputeAverageUnitCost(newQty, newTotalValue);

        return new SalesReturnResult(
            returnQty,
            restoredValueBase,
            CogsReversalBase: restoredValueBase,
            newQty,
            newTotalValue,
            newAverageUnitCost);
    }

    public static InventoryGlReconciliationProof EvaluateGlReconciliation(
        decimal totalSubledgerValuation,
        decimal glInventoryControlBalance)
    {
        var difference = totalSubledgerValuation - glInventoryControlBalance;

        return new InventoryGlReconciliationProof(
            totalSubledgerValuation,
            glInventoryControlBalance,
            difference,
            IsReconciled: difference == 0m);
    }

    private static byte ValidateBaseCurrencyScale(int baseCurrencyScale)
    {
        if (baseCurrencyScale is < 0 or > CurrencyRules.MaximumCurrencyScale)
        {
            throw new InventoryDomainException(
                InvalidCostingInputErrorCode,
                $"Base currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        return (byte)baseCurrencyScale;
    }

    private static decimal ComputeAverageUnitCost(decimal quantity, decimal totalValue) =>
        quantity != 0m
            ? decimal.Round(totalValue / quantity, AverageUnitCostScale, CurrencyRules.MonetaryRounding)
            : 0m;
}
