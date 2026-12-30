using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.FixedAssets;

public sealed record AssetRevaluationRequest(
    decimal CurrentCarryingAmount,
    decimal FairValue,
    decimal ExistingRevaluationSurplus,
    decimal PriorRevaluationLossInPnl,
    byte CurrencyScale = CurrencyRules.JordanBaseCurrencyScale);

public sealed record AssetRevaluationResult(
    decimal NewCarryingAmount,
    decimal NewRevaluationSurplus,
    decimal NewPriorRevaluationLossInPnl,
    decimal OciDelta,
    decimal PnlDelta,
    bool IsBalanced,
    decimal OciSurplusIncrease = 0m,
    decimal OciSurplusDecrease = 0m,
    decimal ProfitOrLossGain = 0m,
    decimal ProfitOrLossLoss = 0m);

public sealed record AssetImpairmentReversalRequest(
    decimal CurrentCarryingAmount,
    decimal RecoverableAmount,
    decimal CumulativeImpairmentBalance,
    decimal UndepreciatedHistoricalCarryingCeiling,
    byte CurrencyScale = CurrencyRules.JordanBaseCurrencyScale);

public sealed record AssetImpairmentReversalResult(
    decimal ReversalAmount,
    decimal NewCarryingAmount,
    decimal RemainingImpairmentBalance);

public static class AssetRevaluationCalculator
{
    public const string InvalidRevaluationInputErrorCode = "FA_INVALID_REVALUATION_INPUT";
    public const string InvalidImpairmentReversalInputErrorCode = "FA_INVALID_IMPAIRMENT_REVERSAL_INPUT";

    public static AssetRevaluationResult CalculateRevaluation(AssetRevaluationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidateRevaluationRequest(request);

        var scale = request.CurrencyScale;
        var currentCarryingAmount = CurrencyRules.RoundMonetary(request.CurrentCarryingAmount, scale);
        var fairValue = CurrencyRules.RoundMonetary(request.FairValue, scale);
        var existingSurplus = CurrencyRules.RoundMonetary(request.ExistingRevaluationSurplus, scale);
        var priorLossInPnl = CurrencyRules.RoundMonetary(request.PriorRevaluationLossInPnl, scale);

        if (fairValue == currentCarryingAmount)
        {
            throw new FixedAssetDomainException(
                InvalidRevaluationInputErrorCode,
                "Fair value must differ from the current carrying amount at the governed currency precision.");
        }

        decimal ociSurplusIncrease = 0m;
        decimal ociSurplusDecrease = 0m;
        decimal profitOrLossGain = 0m;
        decimal profitOrLossLoss = 0m;
        decimal newRevaluationSurplus;
        decimal newPriorLossInPnl;
        decimal ociDelta;
        decimal pnlDelta;

        if (fairValue > currentCarryingAmount)
        {
            // IAS 16.39: Reverse prior P&L revaluation decrease first; excess goes to OCI Revaluation Surplus.
            var totalIncrease = CurrencyRules.RoundMonetary(fairValue - currentCarryingAmount, scale);
            profitOrLossGain = CurrencyRules.RoundMonetary(Math.Min(totalIncrease, priorLossInPnl), scale);
            ociSurplusIncrease = CurrencyRules.RoundMonetary(totalIncrease - profitOrLossGain, scale);

            newRevaluationSurplus = CurrencyRules.RoundMonetary(existingSurplus + ociSurplusIncrease, scale);
            newPriorLossInPnl = CurrencyRules.RoundMonetary(priorLossInPnl - profitOrLossGain, scale);
            ociDelta = ociSurplusIncrease;
            pnlDelta = profitOrLossGain;
        }
        else
        {
            // IAS 16.40: Reduce existing OCI Revaluation Surplus first; excess is recognized as a P&L loss.
            var totalDecrease = CurrencyRules.RoundMonetary(currentCarryingAmount - fairValue, scale);
            ociSurplusDecrease = CurrencyRules.RoundMonetary(Math.Min(totalDecrease, existingSurplus), scale);
            profitOrLossLoss = CurrencyRules.RoundMonetary(totalDecrease - ociSurplusDecrease, scale);

            newRevaluationSurplus = CurrencyRules.RoundMonetary(existingSurplus - ociSurplusDecrease, scale);
            newPriorLossInPnl = CurrencyRules.RoundMonetary(priorLossInPnl + profitOrLossLoss, scale);
            ociDelta = CurrencyRules.RoundMonetary(-ociSurplusDecrease, scale);
            pnlDelta = CurrencyRules.RoundMonetary(-profitOrLossLoss, scale);
        }

        var expectedTotalDelta = CurrencyRules.RoundMonetary(fairValue - currentCarryingAmount, scale);
        var isBalanced = CurrencyRules.RoundMonetary(ociDelta + pnlDelta, scale) == expectedTotalDelta;

        return new AssetRevaluationResult(
            NewCarryingAmount: fairValue,
            NewRevaluationSurplus: newRevaluationSurplus,
            NewPriorRevaluationLossInPnl: newPriorLossInPnl,
            OciDelta: ociDelta,
            PnlDelta: pnlDelta,
            IsBalanced: isBalanced,
            OciSurplusIncrease: ociSurplusIncrease,
            OciSurplusDecrease: ociSurplusDecrease,
            ProfitOrLossGain: profitOrLossGain,
            ProfitOrLossLoss: profitOrLossLoss);
    }

    public static AssetImpairmentReversalResult CalculateImpairmentReversal(
        AssetImpairmentReversalRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidateImpairmentReversalRequest(request);

        var scale = request.CurrencyScale;
        var currentCarryingAmount = CurrencyRules.RoundMonetary(request.CurrentCarryingAmount, scale);
        var recoverableAmount = CurrencyRules.RoundMonetary(request.RecoverableAmount, scale);
        var cumulativeImpairment = CurrencyRules.RoundMonetary(request.CumulativeImpairmentBalance, scale);
        var historicalCeiling = CurrencyRules.RoundMonetary(request.UndepreciatedHistoricalCarryingCeiling, scale);

        if (cumulativeImpairment <= 0m)
        {
            throw new FixedAssetDomainException(
                InvalidImpairmentReversalInputErrorCode,
                "Cumulative impairment balance must be greater than zero at the governed currency precision.");
        }

        if (recoverableAmount <= currentCarryingAmount)
        {
            throw new FixedAssetDomainException(
                InvalidImpairmentReversalInputErrorCode,
                "Recoverable amount must be greater than current carrying amount at the governed currency precision.");
        }

        if (historicalCeiling < currentCarryingAmount)
        {
            throw new FixedAssetDomainException(
                InvalidImpairmentReversalInputErrorCode,
                "Undepreciated historical carrying ceiling must be greater than or equal to current carrying amount.");
        }

        // IAS 36.114-117: Carrying amount after reversal cannot exceed what it would have been
        // (net of depreciation) had no impairment loss been recognized in prior years.
        var targetCarryingAmount = Math.Min(recoverableAmount, historicalCeiling);
        var maximumIncrease = CurrencyRules.RoundMonetary(targetCarryingAmount - currentCarryingAmount, scale);
        var reversalAmount = CurrencyRules.RoundMonetary(Math.Min(maximumIncrease, cumulativeImpairment), scale);
        var newCarryingAmount = CurrencyRules.RoundMonetary(currentCarryingAmount + reversalAmount, scale);
        var remainingImpairmentBalance = CurrencyRules.RoundMonetary(cumulativeImpairment - reversalAmount, scale);

        return new AssetImpairmentReversalResult(
            ReversalAmount: reversalAmount,
            NewCarryingAmount: newCarryingAmount,
            RemainingImpairmentBalance: remainingImpairmentBalance);
    }

    private static void ValidateRevaluationRequest(AssetRevaluationRequest request)
    {
        var errors = new List<string>();

        if (request.CurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (request.CurrentCarryingAmount < 0m)
        {
            errors.Add("Current carrying amount must be non-negative.");
        }

        if (request.FairValue < 0m)
        {
            errors.Add("Fair value must be non-negative.");
        }

        if (request.ExistingRevaluationSurplus < 0m)
        {
            errors.Add("Existing revaluation surplus must be non-negative.");
        }

        if (request.PriorRevaluationLossInPnl < 0m)
        {
            errors.Add("Prior revaluation loss in P&L must be non-negative.");
        }

        if (request.FairValue == request.CurrentCarryingAmount)
        {
            errors.Add("Fair value must differ from current carrying amount.");
        }

        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidRevaluationInputErrorCode,
                string.Join(" ", errors));
        }
    }

    private static void ValidateImpairmentReversalRequest(AssetImpairmentReversalRequest request)
    {
        var errors = new List<string>();

        if (request.CurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (request.CurrentCarryingAmount < 0m)
        {
            errors.Add("Current carrying amount must be non-negative.");
        }

        if (request.CumulativeImpairmentBalance <= 0m)
        {
            errors.Add("Cumulative impairment balance must be greater than zero.");
        }

        if (request.RecoverableAmount <= request.CurrentCarryingAmount)
        {
            errors.Add("Recoverable amount must be greater than current carrying amount.");
        }

        if (request.UndepreciatedHistoricalCarryingCeiling < request.CurrentCarryingAmount)
        {
            errors.Add("Undepreciated historical carrying ceiling must be greater than or equal to current carrying amount.");
        }

        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidImpairmentReversalInputErrorCode,
                string.Join(" ", errors));
        }
    }
}
