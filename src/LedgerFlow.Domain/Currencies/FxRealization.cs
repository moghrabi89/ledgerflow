namespace LedgerFlow.Domain.Currencies;

public enum FxExposureKind : byte
{
    Receivable = 1,
    Payable = 2,
    MonetaryCashOrBank = 3,
    GeneralMonetary = 4
}

public enum FxGainLossKind : byte
{
    None = 0,
    Gain = 1,
    Loss = 2
}

public sealed record FxExposurePosition(
    FxExposureKind Kind,
    CurrencyAmount TransactionAmount,
    CurrencyAmount BaseCarryingAmount,
    CurrencyDefinition TransactionCurrency,
    CurrencyDefinition BaseCurrency,
    ExchangeRateQuote RecognitionQuote,
    bool? IsCreditBalance = null)
{
    public bool EffectiveIsCreditBalance =>
        IsCreditBalance ?? Kind == FxExposureKind.Payable;
}

public sealed record FxSettlementLeg(
    string SettlementId,
    DateOnly SettlementDate,
    CurrencyAmount TransactionAmount,
    ExchangeRateQuote SettlementQuote);

public sealed record FxRealizationLegResult(
    string SettlementId,
    DateOnly SettlementDate,
    CurrencyAmount TransactionAmount,
    CurrencyAmount CarryingBaseAmountReleased,
    CurrencyAmount SettlementBaseAmount,
    CurrencyAmount RealizedGainLossBaseAmount,
    FxGainLossKind GainLossKind,
    ExchangeRateQuote SettlementQuote,
    CurrencyAmount RemainingTransactionAmount,
    CurrencyAmount RemainingBaseCarryingAmount);

public sealed record FxRealizationResult(
    FxExposurePosition Exposure,
    IReadOnlyList<FxRealizationLegResult> Settlements,
    CurrencyAmount TotalSettlementBaseAmount,
    CurrencyAmount TotalRealizedGainLossBaseAmount,
    CurrencyAmount RemainingTransactionAmount,
    CurrencyAmount RemainingBaseCarryingAmount)
{
    public bool IsFullySettled =>
        RemainingTransactionAmount.Amount == 0m &&
        RemainingBaseCarryingAmount.Amount == 0m;
}

public sealed record FxRealizationEvaluation(
    FxRealizationResult? Result,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Result is not null && Errors.Count == 0;
}

public static class FxRealizationMath
{
    public static FxRealizationEvaluation Evaluate(
        FxExposurePosition exposure,
        IReadOnlyList<FxSettlementLeg> settlements)
    {
        ArgumentNullException.ThrowIfNull(exposure);
        ArgumentNullException.ThrowIfNull(settlements);

        var errors = Validate(exposure, settlements);
        if (errors.Count > 0)
        {
            return new FxRealizationEvaluation(null, errors);
        }

        var settlementResults = new List<FxRealizationLegResult>(settlements.Count);
        var remainingTransactionAmount = exposure.TransactionAmount.Amount;
        var remainingBaseCarrying = exposure.BaseCarryingAmount.Amount;
        var totalSettlementBase = 0m;
        var totalRealizedGainLoss = 0m;

        try
        {
            foreach (var settlement in settlements)
            {
                var settlementAmount = settlement.TransactionAmount.Amount;
                var carryingBaseReleased = settlementAmount == remainingTransactionAmount
                    ? remainingBaseCarrying
                    : CurrencyRules.RoundMonetary(
                        exposure.BaseCarryingAmount.Amount *
                        settlementAmount /
                        exposure.TransactionAmount.Amount,
                        exposure.BaseCurrency.Scale);

                var conversion = CurrencyMath.ConvertToBase(
                    settlement.TransactionAmount,
                    exposure.TransactionCurrency,
                    exposure.BaseCurrency,
                    settlement.SettlementQuote);

                if (!conversion.IsValid)
                {
                    return new FxRealizationEvaluation(
                        null,
                        conversion.Errors
                            .Select(error => $"Settlement {settlement.SettlementId.Trim()}: {error}")
                            .ToArray());
                }

                var settlementBase = conversion.Result!.BaseAmount.Amount;
                var realizedGainLoss = exposure.EffectiveIsCreditBalance
                    ? carryingBaseReleased - settlementBase
                    : settlementBase - carryingBaseReleased;
                realizedGainLoss = CurrencyRules.RoundMonetary(
                    realizedGainLoss,
                    exposure.BaseCurrency.Scale);

                remainingTransactionAmount = CurrencyRules.RoundMonetary(
                    remainingTransactionAmount - settlementAmount,
                    exposure.TransactionCurrency.Scale);
                remainingBaseCarrying = CurrencyRules.RoundMonetary(
                    remainingBaseCarrying - carryingBaseReleased,
                    exposure.BaseCurrency.Scale);
                totalSettlementBase = CurrencyRules.RoundMonetary(
                    totalSettlementBase + settlementBase,
                    exposure.BaseCurrency.Scale);
                totalRealizedGainLoss = CurrencyRules.RoundMonetary(
                    totalRealizedGainLoss + realizedGainLoss,
                    exposure.BaseCurrency.Scale);

                settlementResults.Add(
                    new FxRealizationLegResult(
                        settlement.SettlementId.Trim(),
                        settlement.SettlementDate,
                        settlement.TransactionAmount,
                        new CurrencyAmount(
                            exposure.BaseCurrency.Code,
                            carryingBaseReleased),
                        conversion.Result.BaseAmount,
                        new CurrencyAmount(
                            exposure.BaseCurrency.Code,
                            realizedGainLoss),
                        GainLossKind(realizedGainLoss),
                        settlement.SettlementQuote,
                        new CurrencyAmount(
                            exposure.TransactionCurrency.Code,
                            remainingTransactionAmount),
                        new CurrencyAmount(
                            exposure.BaseCurrency.Code,
                            remainingBaseCarrying)));
            }
        }
        catch (OverflowException)
        {
            return new FxRealizationEvaluation(
                null,
                ["FX realization exceeds the supported decimal range."]);
        }

        return new FxRealizationEvaluation(
            new FxRealizationResult(
                exposure,
                settlementResults,
                new CurrencyAmount(exposure.BaseCurrency.Code, totalSettlementBase),
                new CurrencyAmount(exposure.BaseCurrency.Code, totalRealizedGainLoss),
                new CurrencyAmount(
                    exposure.TransactionCurrency.Code,
                    remainingTransactionAmount),
                new CurrencyAmount(
                    exposure.BaseCurrency.Code,
                    remainingBaseCarrying)),
            []);
    }

    public static IReadOnlyList<string> Validate(
        FxExposurePosition exposure,
        IReadOnlyList<FxSettlementLeg> settlements)
    {
        ArgumentNullException.ThrowIfNull(exposure);
        ArgumentNullException.ThrowIfNull(settlements);

        var errors = new List<string>();

        if (!Enum.IsDefined(exposure.Kind))
        {
            errors.Add("FX exposure kind is invalid.");
        }

        var recognition = CurrencyMath.ConvertToBase(
            exposure.TransactionAmount,
            exposure.TransactionCurrency,
            exposure.BaseCurrency,
            exposure.RecognitionQuote);
        if (!recognition.IsValid)
        {
            errors.AddRange(
                recognition.Errors.Select(error => $"Recognition: {error}"));
        }

        if (exposure.TransactionAmount.Amount <= 0m)
        {
            errors.Add("FX exposure transaction amount must be greater than zero.");
        }

        if (exposure.BaseCarryingAmount.CurrencyCode != exposure.BaseCurrency.Code)
        {
            errors.Add("FX exposure carrying amount currency must match the base currency.");
        }

        if (exposure.BaseCarryingAmount.Amount <= 0m)
        {
            errors.Add("FX exposure carrying amount must be greater than zero.");
        }
        else if (!CurrencyRules.HasScale(
                     exposure.BaseCarryingAmount.Amount,
                     exposure.BaseCurrency.Scale))
        {
            errors.Add(
                $"FX exposure carrying amount must not exceed {exposure.BaseCurrency.Scale} decimal places.");
        }

        if (recognition.IsValid &&
            recognition.Result!.BaseAmount.Amount != exposure.BaseCarryingAmount.Amount)
        {
            errors.Add(
                "FX exposure carrying amount must equal the governed base amount produced by the recognition quote.");
        }

        if (settlements.Count == 0)
        {
            errors.Add("At least one FX settlement leg is required.");
            return errors;
        }

        var settlementIds = new HashSet<string>(StringComparer.Ordinal);
        DateOnly? previousSettlementDate = null;
        var cumulativeTransactionAmount = 0m;

        foreach (var settlement in settlements)
        {
            var settlementId = settlement.SettlementId?.Trim() ?? string.Empty;
            if (settlementId.Length == 0)
            {
                errors.Add("FX settlement identity is required.");
            }
            else
            {
                if (settlementId.Length > 100)
                {
                    errors.Add("FX settlement identity must not exceed 100 characters.");
                }

                if (!settlementIds.Add(settlementId))
                {
                    errors.Add($"FX settlement identity {settlementId} is duplicated.");
                }
            }

            if (settlement.SettlementDate == default)
            {
                errors.Add($"Settlement {settlementId}: settlement date is required.");
            }
            else
            {
                if (settlement.SettlementDate < exposure.RecognitionQuote.EffectiveDate)
                {
                    errors.Add(
                        $"Settlement {settlementId}: settlement date cannot precede the recognition-rate date.");
                }

                if (previousSettlementDate is { } previous &&
                    settlement.SettlementDate < previous)
                {
                    errors.Add("FX settlement legs must be supplied in chronological order.");
                }

                previousSettlementDate = settlement.SettlementDate;
            }

            if (settlement.SettlementQuote.EffectiveDate > settlement.SettlementDate)
            {
                errors.Add(
                    $"Settlement {settlementId}: exchange-rate effective date cannot be after the settlement date.");
            }

            var conversion = CurrencyMath.ConvertToBase(
                settlement.TransactionAmount,
                exposure.TransactionCurrency,
                exposure.BaseCurrency,
                settlement.SettlementQuote);
            if (!conversion.IsValid)
            {
                errors.AddRange(
                    conversion.Errors.Select(error => $"Settlement {settlementId}: {error}"));
            }

            if (settlement.TransactionAmount.Amount <= 0m)
            {
                errors.Add(
                    $"Settlement {settlementId}: transaction amount must be greater than zero.");
            }

            try
            {
                cumulativeTransactionAmount += settlement.TransactionAmount.Amount;
            }
            catch (OverflowException)
            {
                errors.Add("FX settlement total exceeds the supported decimal range.");
                continue;
            }

            if (cumulativeTransactionAmount > exposure.TransactionAmount.Amount)
            {
                errors.Add("FX settlements cannot exceed the original transaction-currency exposure.");
            }
        }

        return errors;
    }

    private static FxGainLossKind GainLossKind(decimal signedGainLoss) =>
        signedGainLoss switch
        {
            > 0m => FxGainLossKind.Gain,
            < 0m => FxGainLossKind.Loss,
            _ => FxGainLossKind.None
        };
}
