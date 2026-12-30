namespace LedgerFlow.Domain.Currencies;

public enum FxRevaluationRunStatus : byte
{
    NoEffect = 0,
    Posted = 1,
    Reversed = 2
}

public sealed record FxRevaluationExposure(
    long SourceJournalLineCurrencyFactId,
    FxExposureKind Kind,
    CurrencyAmount OpenTransactionAmount,
    CurrencyAmount BaseCarryingAmount,
    bool? IsCreditBalance = null)
{
    public bool EffectiveIsCreditBalance =>
        IsCreditBalance ?? Kind == FxExposureKind.Payable;
}

public sealed record FxRevaluationLineResult(
    long SourceJournalLineCurrencyFactId,
    FxExposureKind Kind,
    CurrencyAmount OpenTransactionAmount,
    CurrencyAmount PriorBaseCarryingAmount,
    CurrencyAmount RevaluedBaseAmount,
    CurrencyAmount SignedGainLossBaseAmount,
    FxGainLossKind GainLossKind,
    bool IsCreditBalance = false);

public sealed record FxRevaluationResult(
    ExchangeRateQuote Quote,
    IReadOnlyList<FxRevaluationLineResult> Lines,
    CurrencyAmount GrossGainBaseAmount,
    CurrencyAmount GrossLossBaseAmount)
{
    public bool HasFinancialEffect =>
        GrossGainBaseAmount.Amount > 0m ||
        GrossLossBaseAmount.Amount > 0m;

    public decimal BalancedJournalTotal =>
        GrossGainBaseAmount.Amount + GrossLossBaseAmount.Amount;
}

public sealed record FxRevaluationEvaluation(
    FxRevaluationResult? Result,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Result is not null && Errors.Count == 0;
}

public static class FxRevaluationMath
{
    public static FxRevaluationEvaluation Evaluate(
        DateOnly revaluationDate,
        CurrencyDefinition transactionCurrency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote quote,
        IReadOnlyList<FxRevaluationExposure> exposures)
    {
        ArgumentNullException.ThrowIfNull(transactionCurrency);
        ArgumentNullException.ThrowIfNull(baseCurrency);
        ArgumentNullException.ThrowIfNull(quote);
        ArgumentNullException.ThrowIfNull(exposures);

        var errors = Validate(
            revaluationDate,
            transactionCurrency,
            baseCurrency,
            quote,
            exposures);
        if (errors.Count > 0)
        {
            return new FxRevaluationEvaluation(null, errors);
        }

        var lines = new List<FxRevaluationLineResult>(exposures.Count);
        var grossGain = 0m;
        var grossLoss = 0m;

        try
        {
            foreach (var exposure in exposures.OrderBy(item => item.SourceJournalLineCurrencyFactId))
            {
                var conversion = CurrencyMath.ConvertToBase(
                    exposure.OpenTransactionAmount,
                    transactionCurrency,
                    baseCurrency,
                    quote);
                if (!conversion.IsValid)
                {
                    return new FxRevaluationEvaluation(
                        null,
                        conversion.Errors
                            .Select(error =>
                                $"Exposure {exposure.SourceJournalLineCurrencyFactId}: {error}")
                            .ToArray());
                }

                var revaluedBase = conversion.Result!.BaseAmount.Amount;
                var isCreditBalance = exposure.EffectiveIsCreditBalance;
                var signedGainLoss = isCreditBalance
                    ? exposure.BaseCarryingAmount.Amount - revaluedBase
                    : revaluedBase - exposure.BaseCarryingAmount.Amount;
                signedGainLoss = CurrencyRules.RoundMonetary(
                    signedGainLoss,
                    baseCurrency.Scale);

                if (signedGainLoss > 0m)
                {
                    grossGain = CurrencyRules.RoundMonetary(
                        grossGain + signedGainLoss,
                        baseCurrency.Scale);
                }
                else if (signedGainLoss < 0m)
                {
                    grossLoss = CurrencyRules.RoundMonetary(
                        grossLoss + Math.Abs(signedGainLoss),
                        baseCurrency.Scale);
                }

                lines.Add(
                    new FxRevaluationLineResult(
                        exposure.SourceJournalLineCurrencyFactId,
                        exposure.Kind,
                        exposure.OpenTransactionAmount,
                        exposure.BaseCarryingAmount,
                        conversion.Result.BaseAmount,
                        new CurrencyAmount(baseCurrency.Code, signedGainLoss),
                        GainLossKind(signedGainLoss),
                        isCreditBalance));
            }
        }
        catch (OverflowException)
        {
            return new FxRevaluationEvaluation(
                null,
                ["FX revaluation exceeds the supported decimal range."]);
        }

        return new FxRevaluationEvaluation(
            new FxRevaluationResult(
                quote,
                lines,
                new CurrencyAmount(baseCurrency.Code, grossGain),
                new CurrencyAmount(baseCurrency.Code, grossLoss)),
            []);
    }

    public static IReadOnlyList<string> Validate(
        DateOnly revaluationDate,
        CurrencyDefinition transactionCurrency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote quote,
        IReadOnlyList<FxRevaluationExposure> exposures)
    {
        var errors = new List<string>();

        if (revaluationDate == default)
        {
            errors.Add("FX revaluation date is required.");
        }

        errors.AddRange(
            CurrencyRules.Validate(transactionCurrency)
                .Select(error => $"Transaction currency: {error}"));
        errors.AddRange(
            CurrencyRules.Validate(baseCurrency)
                .Select(error => $"Base currency: {error}"));
        errors.AddRange(CurrencyRules.Validate(quote));

        if (quote.TransactionCurrencyCode != transactionCurrency.Code)
        {
            errors.Add("FX revaluation quote transaction currency does not match the exposure currency.");
        }

        if (quote.BaseCurrencyCode != baseCurrency.Code)
        {
            errors.Add("FX revaluation quote base currency does not match the company base currency.");
        }

        if (quote.EffectiveDate > revaluationDate)
        {
            errors.Add("FX revaluation cannot use an exchange rate effective after the revaluation date.");
        }

        if (exposures.Count == 0)
        {
            errors.Add("At least one open FX exposure is required for revaluation.");
            return errors;
        }

        var sourceIds = new HashSet<long>();
        foreach (var exposure in exposures)
        {
            if (exposure.SourceJournalLineCurrencyFactId <= 0)
            {
                errors.Add("FX revaluation exposure source identity must be greater than zero.");
            }
            else if (!sourceIds.Add(exposure.SourceJournalLineCurrencyFactId))
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} is duplicated.");
            }

            if (!Enum.IsDefined(exposure.Kind))
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} kind is invalid.");
            }

            if (exposure.OpenTransactionAmount.CurrencyCode != transactionCurrency.Code)
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} transaction currency does not match the run currency.");
            }

            if (exposure.OpenTransactionAmount.Amount <= 0m)
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} open transaction amount must be greater than zero.");
            }
            else if (!CurrencyRules.HasScale(
                         exposure.OpenTransactionAmount.Amount,
                         transactionCurrency.Scale))
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} transaction amount exceeds governed currency precision.");
            }

            if (exposure.BaseCarryingAmount.CurrencyCode != baseCurrency.Code)
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} carrying currency does not match the base currency.");
            }

            if (exposure.BaseCarryingAmount.Amount <= 0m)
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} carrying amount must be greater than zero.");
            }
            else if (!CurrencyRules.HasScale(
                         exposure.BaseCarryingAmount.Amount,
                         baseCurrency.Scale))
            {
                errors.Add(
                    $"FX revaluation exposure {exposure.SourceJournalLineCurrencyFactId} carrying amount exceeds governed base-currency precision.");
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
