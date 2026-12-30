using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Inventory;

public enum InventoryNrvAdjustmentKind : byte
{
    WriteDown = 1,
    Reversal = 2
}

public sealed record InventoryNrvAssessmentRequest(
    decimal QuantityOnHand,
    decimal HistoricalUnitCost,
    decimal PriorCumulativeWriteDown,
    decimal EstimatedSellingPricePerUnit,
    decimal EstimatedCompletionCostPerUnit,
    decimal EstimatedSellingCostPerUnit,
    int CurrencyScale);

public sealed record InventoryNrvAssessmentResult(
    decimal QuantityOnHand,
    decimal HistoricalUnitCost,
    decimal HistoricalCostTotal,
    decimal PriorCumulativeWriteDown,
    decimal CurrentCarryingAmount,
    decimal NetRealizableValuePerUnit,
    decimal TotalNrv,
    decimal TargetCarryingAmount,
    InventoryNrvAdjustmentKind? Kind,
    decimal AdjustmentAmount,
    decimal NewCumulativeWriteDown)
{
    public bool RequiresPosting => AdjustmentAmount > 0m && Kind.HasValue;
}

public static class InventoryNrvEngine
{
    public const string InvalidNrvInputErrorCode = "INV_INVALID_NRV_INPUT";

    public static InventoryNrvAssessmentResult Evaluate(InventoryNrvAssessmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var scale = ValidateCurrencyScale(request.CurrencyScale);

        if (request.QuantityOnHand <= 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Quantity on hand must be greater than zero.");
        }

        if (request.HistoricalUnitCost < 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Historical unit cost must be non-negative.");
        }

        if (request.PriorCumulativeWriteDown < 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Prior cumulative write-down must be non-negative.");
        }

        if (request.EstimatedSellingPricePerUnit < 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Estimated selling price per unit must be non-negative.");
        }

        if (request.EstimatedCompletionCostPerUnit < 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Estimated completion cost per unit must be non-negative.");
        }

        if (request.EstimatedSellingCostPerUnit < 0m)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Estimated selling cost per unit must be non-negative.");
        }

        decimal historicalCostTotal;
        decimal netRealizableValuePerUnit;
        decimal totalNrv;

        try
        {
            historicalCostTotal = CurrencyRules.RoundMonetary(
                request.QuantityOnHand * request.HistoricalUnitCost,
                scale);

            netRealizableValuePerUnit = Math.Max(
                0m,
                request.EstimatedSellingPricePerUnit
                - request.EstimatedCompletionCostPerUnit
                - request.EstimatedSellingCostPerUnit);

            totalNrv = CurrencyRules.RoundMonetary(
                request.QuantityOnHand * netRealizableValuePerUnit,
                scale);
        }
        catch (OverflowException ex)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                "Inventory NRV calculation exceeds the supported decimal range.",
                ex);
        }

        if (request.PriorCumulativeWriteDown > historicalCostTotal)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                $"Prior cumulative write-down ({request.PriorCumulativeWriteDown}) cannot exceed historical cost total ({historicalCostTotal}).");
        }

        var priorCumulativeWriteDown = CurrencyRules.RoundMonetary(request.PriorCumulativeWriteDown, scale);
        var currentCarryingAmount = CurrencyRules.RoundMonetary(
            historicalCostTotal - priorCumulativeWriteDown,
            scale);

        // IAS 2.9 & IAS 2.33: Carrying amount is the lower of cost and NRV; reversals never exceed original historical cost.
        var targetCarryingAmount = Math.Min(historicalCostTotal, totalNrv);

        InventoryNrvAdjustmentKind? kind;
        decimal adjustmentAmount;
        decimal newCumulativeWriteDown;

        if (targetCarryingAmount < currentCarryingAmount)
        {
            kind = InventoryNrvAdjustmentKind.WriteDown;
            adjustmentAmount = CurrencyRules.RoundMonetary(
                currentCarryingAmount - targetCarryingAmount,
                scale);
            newCumulativeWriteDown = CurrencyRules.RoundMonetary(
                priorCumulativeWriteDown + adjustmentAmount,
                scale);
        }
        else if (targetCarryingAmount > currentCarryingAmount)
        {
            kind = InventoryNrvAdjustmentKind.Reversal;
            adjustmentAmount = CurrencyRules.RoundMonetary(
                targetCarryingAmount - currentCarryingAmount,
                scale);
            newCumulativeWriteDown = CurrencyRules.RoundMonetary(
                priorCumulativeWriteDown - adjustmentAmount,
                scale);
        }
        else
        {
            kind = null;
            adjustmentAmount = 0m;
            newCumulativeWriteDown = priorCumulativeWriteDown;
        }

        return new InventoryNrvAssessmentResult(
            request.QuantityOnHand,
            request.HistoricalUnitCost,
            historicalCostTotal,
            priorCumulativeWriteDown,
            currentCarryingAmount,
            netRealizableValuePerUnit,
            totalNrv,
            targetCarryingAmount,
            kind,
            adjustmentAmount,
            newCumulativeWriteDown);
    }

    private static byte ValidateCurrencyScale(int currencyScale)
    {
        if (currencyScale is < 0 or > CurrencyRules.MaximumCurrencyScale)
        {
            throw new InventoryDomainException(
                InvalidNrvInputErrorCode,
                $"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        return (byte)currencyScale;
    }
}
