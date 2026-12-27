using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.FixedAssets;

public enum AssetDisposalLegRole : byte
{
    ProceedsReceivableOrCash = 1,
    AccumulatedDepreciationDerecognition = 2,
    DisposalLoss = 3,
    AssetCostDerecognition = 4,
    DisposalGain = 5
}

public sealed record AssetDisposalJournalLeg(
    AssetDisposalLegRole Role,
    bool IsDebit,
    decimal AmountBase);

public sealed record AssetDisposalCalculationInput(
    FixedAssetStatus AssetStatus,
    AssetDisposalKind DisposalKind,
    DateOnly InServiceDate,
    DateOnly DisposalDate,
    decimal AcquisitionCostBase,
    decimal AccumulatedDepreciationBase,
    decimal ProceedsBase,
    byte BaseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale);

public sealed record AssetDisposalCalculationResult(
    AssetDisposalKind DisposalKind,
    decimal AcquisitionCostBase,
    decimal AccumulatedDepreciationBase,
    decimal NetBookValueBase,
    decimal ProceedsBase,
    decimal GainOrLossBase,
    decimal DisposalGainBase,
    decimal DisposalLossBase,
    IReadOnlyList<AssetDisposalJournalLeg> Legs,
    decimal TotalDebitBase,
    decimal TotalCreditBase);

public sealed record AssetImpairmentCalculationInput(
    FixedAssetStatus AssetStatus,
    decimal AcquisitionCostBase,
    decimal AccumulatedDepreciationBase,
    decimal SalvageValueBase,
    decimal ImpairmentAmountBase,
    byte BaseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale);

public sealed record AssetImpairmentCalculationResult(
    decimal ImpairmentAmountBase,
    decimal PreviousAccumulatedDepreciationBase,
    decimal NewAccumulatedDepreciationBase,
    decimal PreviousNetBookValueBase,
    decimal NewNetBookValueBase,
    bool BecomesFullyDepreciated);

public sealed record FixedAssetGlReconciliationProof(
    decimal SubledgerTotalCost,
    decimal SubledgerTotalAccumulatedDepreciation,
    decimal SubledgerTotalNetBookValue,
    decimal GlAssetCostBalance,
    decimal GlAccumulatedDepreciationBalance,
    decimal GlNetBookValueBalance,
    decimal CostDifference,
    decimal AccumulatedDepreciationDifference,
    decimal NetBookValueDifference,
    bool IsReconciled);

public static class AssetDisposalAndImpairmentCalculator
{
    public const string InvalidDisposalInputErrorCode = "FA_INVALID_DISPOSAL_INPUT";
    public const string InvalidImpairmentInputErrorCode = "FA_INVALID_IMPAIRMENT_INPUT";
    public const string ImpairmentExceedsRecoverableHeadroomErrorCode = "FA_IMPAIRMENT_EXCEEDS_RECOVERABLE_HEADROOM";
    public const string InvalidReconciliationInputErrorCode = "FA_INVALID_RECONCILIATION_INPUT";

    public static AssetDisposalCalculationResult CalculateDisposal(
        AssetDisposalCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        ValidateDisposalInput(input);

        var acquisitionCost = CurrencyRules.RoundMonetary(input.AcquisitionCostBase, input.BaseCurrencyScale);
        var accumulatedDepreciation = CurrencyRules.RoundMonetary(input.AccumulatedDepreciationBase, input.BaseCurrencyScale);
        var proceeds = CurrencyRules.RoundMonetary(input.ProceedsBase, input.BaseCurrencyScale);

        var netBookValue = acquisitionCost - accumulatedDepreciation;
        var gainOrLoss = proceeds - netBookValue;
        var disposalGain = gainOrLoss > 0m ? gainOrLoss : 0m;
        var disposalLoss = gainOrLoss < 0m ? -gainOrLoss : 0m;

        var legs = new List<AssetDisposalJournalLeg>(4);

        if (proceeds > 0m)
        {
            legs.Add(new AssetDisposalJournalLeg(
                AssetDisposalLegRole.ProceedsReceivableOrCash,
                IsDebit: true,
                AmountBase: proceeds));
        }

        if (accumulatedDepreciation > 0m)
        {
            legs.Add(new AssetDisposalJournalLeg(
                AssetDisposalLegRole.AccumulatedDepreciationDerecognition,
                IsDebit: true,
                AmountBase: accumulatedDepreciation));
        }

        if (disposalLoss > 0m)
        {
            legs.Add(new AssetDisposalJournalLeg(
                AssetDisposalLegRole.DisposalLoss,
                IsDebit: true,
                AmountBase: disposalLoss));
        }

        legs.Add(new AssetDisposalJournalLeg(
            AssetDisposalLegRole.AssetCostDerecognition,
            IsDebit: false,
            AmountBase: acquisitionCost));

        if (disposalGain > 0m)
        {
            legs.Add(new AssetDisposalJournalLeg(
                AssetDisposalLegRole.DisposalGain,
                IsDebit: false,
                AmountBase: disposalGain));
        }

        var totalDebit = legs.Where(static l => l.IsDebit).Sum(static l => l.AmountBase);
        var totalCredit = legs.Where(static l => !l.IsDebit).Sum(static l => l.AmountBase);

        if (totalDebit != totalCredit || totalDebit < acquisitionCost || totalDebit <= 0m)
        {
            throw new FixedAssetDomainException(
                InvalidDisposalInputErrorCode,
                "Disposal accounting entry legs failed balance invariant verification.");
        }

        return new AssetDisposalCalculationResult(
            DisposalKind: input.DisposalKind,
            AcquisitionCostBase: acquisitionCost,
            AccumulatedDepreciationBase: accumulatedDepreciation,
            NetBookValueBase: netBookValue,
            ProceedsBase: proceeds,
            GainOrLossBase: gainOrLoss,
            DisposalGainBase: disposalGain,
            DisposalLossBase: disposalLoss,
            Legs: legs,
            TotalDebitBase: totalDebit,
            TotalCreditBase: totalCredit);
    }

    public static AssetImpairmentCalculationResult CalculateImpairment(
        AssetImpairmentCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        ValidateImpairmentInput(input);

        var acquisitionCost = CurrencyRules.RoundMonetary(input.AcquisitionCostBase, input.BaseCurrencyScale);
        var accumulatedDepreciation = CurrencyRules.RoundMonetary(input.AccumulatedDepreciationBase, input.BaseCurrencyScale);
        var salvageValue = CurrencyRules.RoundMonetary(input.SalvageValueBase, input.BaseCurrencyScale);
        var impairmentAmount = CurrencyRules.RoundMonetary(input.ImpairmentAmountBase, input.BaseCurrencyScale);

        var previousNetBookValue = acquisitionCost - accumulatedDepreciation;
        var recoverableHeadroom = previousNetBookValue - salvageValue;

        if (impairmentAmount > recoverableHeadroom)
        {
            throw new FixedAssetDomainException(
                ImpairmentExceedsRecoverableHeadroomErrorCode,
                $"Impairment amount ({impairmentAmount}) exceeds recoverable headroom above salvage value ({recoverableHeadroom}).");
        }

        var newAccumulatedDepreciation = accumulatedDepreciation + impairmentAmount;
        var newNetBookValue = acquisitionCost - newAccumulatedDepreciation;
        var becomesFullyDepreciated = newNetBookValue == salvageValue;

        return new AssetImpairmentCalculationResult(
            ImpairmentAmountBase: impairmentAmount,
            PreviousAccumulatedDepreciationBase: accumulatedDepreciation,
            NewAccumulatedDepreciationBase: newAccumulatedDepreciation,
            PreviousNetBookValueBase: previousNetBookValue,
            NewNetBookValueBase: newNetBookValue,
            BecomesFullyDepreciated: becomesFullyDepreciated);
    }

    public static FixedAssetGlReconciliationProof EvaluateGlReconciliation(
        decimal subledgerTotalCost,
        decimal subledgerTotalAccumulatedDepreciation,
        decimal glAssetCostBalance,
        decimal glAccumulatedDepreciationBalance,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        if (baseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new FixedAssetDomainException(
                InvalidReconciliationInputErrorCode,
                $"Base currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        var roundedSubledgerCost = CurrencyRules.RoundMonetary(subledgerTotalCost, baseCurrencyScale);
        var roundedSubledgerAccumDep = CurrencyRules.RoundMonetary(subledgerTotalAccumulatedDepreciation, baseCurrencyScale);
        var roundedGlCost = CurrencyRules.RoundMonetary(glAssetCostBalance, baseCurrencyScale);
        var roundedGlAccumDep = CurrencyRules.RoundMonetary(glAccumulatedDepreciationBalance, baseCurrencyScale);

        var subledgerNbv = roundedSubledgerCost - roundedSubledgerAccumDep;
        var glNbv = roundedGlCost - roundedGlAccumDep;

        var costDifference = roundedSubledgerCost - roundedGlCost;
        var accumDepDifference = roundedSubledgerAccumDep - roundedGlAccumDep;
        var nbvDifference = subledgerNbv - glNbv;

        var isReconciled =
            costDifference == 0m &&
            accumDepDifference == 0m &&
            nbvDifference == 0m;

        return new FixedAssetGlReconciliationProof(
            SubledgerTotalCost: roundedSubledgerCost,
            SubledgerTotalAccumulatedDepreciation: roundedSubledgerAccumDep,
            SubledgerTotalNetBookValue: subledgerNbv,
            GlAssetCostBalance: roundedGlCost,
            GlAccumulatedDepreciationBalance: roundedGlAccumDep,
            GlNetBookValueBalance: glNbv,
            CostDifference: costDifference,
            AccumulatedDepreciationDifference: accumDepDifference,
            NetBookValueDifference: nbvDifference,
            IsReconciled: isReconciled);
    }

    private static void ValidateDisposalInput(AssetDisposalCalculationInput input)
    {
        var errors = new List<string>();

        if (input.AssetStatus is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            errors.Add("Only active or fully depreciated assets can be disposed.");
        }

        if (!Enum.IsDefined(input.DisposalKind))
        {
            errors.Add($"Asset disposal kind '{input.DisposalKind}' is not supported.");
        }

        if (input.InServiceDate == default)
        {
            errors.Add("In-service date is required.");
        }

        if (input.DisposalDate == default)
        {
            errors.Add("Disposal date is required.");
        }

        if (input.InServiceDate != default &&
            input.DisposalDate != default &&
            input.DisposalDate < input.InServiceDate)
        {
            errors.Add("Disposal date must be on or after the in-service date.");
        }

        if (input.AcquisitionCostBase <= 0m)
        {
            errors.Add("Acquisition cost in base currency must be greater than zero.");
        }

        if (input.AccumulatedDepreciationBase < 0m)
        {
            errors.Add("Accumulated depreciation in base currency must be non-negative.");
        }
        else if (input.AcquisitionCostBase > 0m && input.AccumulatedDepreciationBase > input.AcquisitionCostBase)
        {
            errors.Add("Accumulated depreciation must not exceed acquisition cost.");
        }

        if (input.ProceedsBase < 0m)
        {
            errors.Add("Disposal proceeds in base currency must be non-negative.");
        }

        if (input.BaseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Base currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidDisposalInputErrorCode,
                string.Join(" ", errors));
        }
    }

    private static void ValidateImpairmentInput(AssetImpairmentCalculationInput input)
    {
        var errors = new List<string>();

        if (input.AssetStatus is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            errors.Add("Only active or fully depreciated assets can be impaired.");
        }

        if (input.AcquisitionCostBase <= 0m)
        {
            errors.Add("Acquisition cost in base currency must be greater than zero.");
        }

        if (input.AccumulatedDepreciationBase < 0m)
        {
            errors.Add("Accumulated depreciation in base currency must be non-negative.");
        }
        else if (input.AcquisitionCostBase > 0m && input.AccumulatedDepreciationBase > input.AcquisitionCostBase)
        {
            errors.Add("Accumulated depreciation must not exceed acquisition cost.");
        }

        if (input.SalvageValueBase < 0m)
        {
            errors.Add("Salvage value in base currency must be non-negative.");
        }
        else if (input.AcquisitionCostBase > 0m && input.SalvageValueBase > input.AcquisitionCostBase)
        {
            errors.Add("Salvage value in base currency must not exceed acquisition cost.");
        }

        if (input.ImpairmentAmountBase <= 0m)
        {
            errors.Add("Impairment amount in base currency must be greater than zero.");
        }

        if (input.BaseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Base currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidImpairmentInputErrorCode,
                string.Join(" ", errors));
        }
    }
}
