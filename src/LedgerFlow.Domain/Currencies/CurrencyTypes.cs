namespace LedgerFlow.Domain.Currencies;

public sealed record CurrencyDefinition(
    string Code,
    byte Scale);

public sealed record CurrencyAmount(
    string CurrencyCode,
    decimal Amount);

public sealed record ExchangeRateQuote(
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly EffectiveDate,
    string Source,
    string? SourceReference);

public sealed record CurrencyConversionResult(
    CurrencyAmount TransactionAmount,
    CurrencyAmount BaseAmount,
    ExchangeRateQuote Quote);

public sealed record CurrencyConversionEvaluation(
    CurrencyConversionResult? Result,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Result is not null && Errors.Count == 0;
}

public sealed record ExchangeRateInversionEvaluation(
    ExchangeRateQuote? Quote,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Quote is not null && Errors.Count == 0;
}

public static class CurrencyRules
{
    public const int MaximumCurrencyScale = 6;
    public const int ExchangeRateScale = 12;
    public const MidpointRounding MonetaryRounding = MidpointRounding.ToEven;
    public const string JordanBaseCurrencyCode = "JOD";
    public const byte JordanBaseCurrencyScale = 3;

    public static IReadOnlyList<string> Validate(CurrencyDefinition currency)
    {
        ArgumentNullException.ThrowIfNull(currency);

        var errors = new List<string>();

        if (!IsCanonicalCurrencyCode(currency.Code))
        {
            errors.Add("Currency code must contain exactly three uppercase ASCII letters.");
        }

        if (currency.Scale > MaximumCurrencyScale)
        {
            errors.Add($"Currency scale must be between 0 and {MaximumCurrencyScale}.");
        }

        if (currency.Code == JordanBaseCurrencyCode &&
            currency.Scale != JordanBaseCurrencyScale)
        {
            errors.Add("JOD must retain three-decimal business precision.");
        }

        return errors;
    }

    public static IReadOnlyList<string> Validate(ExchangeRateQuote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);

        var errors = new List<string>();

        if (!IsCanonicalCurrencyCode(quote.TransactionCurrencyCode))
        {
            errors.Add("Transaction currency code must contain exactly three uppercase ASCII letters.");
        }

        if (!IsCanonicalCurrencyCode(quote.BaseCurrencyCode))
        {
            errors.Add("Base currency code must contain exactly three uppercase ASCII letters.");
        }

        if (quote.TransactionCurrencyCode == quote.BaseCurrencyCode)
        {
            errors.Add("An exchange-rate quote must contain two distinct currencies.");
        }

        if (quote.Rate <= 0m)
        {
            errors.Add("Exchange rate must be greater than zero.");
        }
        else if (!HasScale(quote.Rate, ExchangeRateScale))
        {
            errors.Add($"Exchange rate must not exceed {ExchangeRateScale} decimal places.");
        }

        if (quote.EffectiveDate == default)
        {
            errors.Add("Exchange-rate effective date is required.");
        }

        if (string.IsNullOrWhiteSpace(quote.Source))
        {
            errors.Add("Exchange-rate source/provenance is required.");
        }
        else if (quote.Source.Trim().Length > 100)
        {
            errors.Add("Exchange-rate source/provenance must not exceed 100 characters.");
        }

        if (quote.SourceReference?.Trim().Length > 200)
        {
            errors.Add("Exchange-rate source reference must not exceed 200 characters.");
        }

        return errors;
    }

    public static string NormalizeCurrencyCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("Currency code is required.", nameof(code));
        }

        return code.Trim().ToUpperInvariant();
    }

    public static bool IsCanonicalCurrencyCode(string? code) =>
        code is { Length: 3 } &&
        code.All(static character => character is >= 'A' and <= 'Z');

    public static bool HasScale(decimal value, int scale)
    {
        if (scale is < 0 or > 28)
        {
            return false;
        }

        return value == decimal.Round(value, scale, MonetaryRounding);
    }

    public static decimal RoundMonetary(decimal value, byte scale)
    {
        if (scale > MaximumCurrencyScale)
        {
            throw new ArgumentOutOfRangeException(
                nameof(scale),
                scale,
                $"Currency scale must not exceed {MaximumCurrencyScale}.");
        }

        return decimal.Round(value, scale, MonetaryRounding);
    }
}

public static class CurrencyMath
{
    public static CurrencyConversionEvaluation ConvertToBase(
        CurrencyAmount transactionAmount,
        CurrencyDefinition transactionCurrency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote quote)
    {
        ArgumentNullException.ThrowIfNull(transactionAmount);
        ArgumentNullException.ThrowIfNull(transactionCurrency);
        ArgumentNullException.ThrowIfNull(baseCurrency);
        ArgumentNullException.ThrowIfNull(quote);

        var errors = ValidateConversion(
            transactionAmount,
            transactionCurrency,
            baseCurrency,
            quote);

        if (errors.Count > 0)
        {
            return new CurrencyConversionEvaluation(null, errors);
        }

        decimal baseAmount;
        try
        {
            baseAmount = CurrencyRules.RoundMonetary(
                transactionAmount.Amount * quote.Rate,
                baseCurrency.Scale);
        }
        catch (OverflowException)
        {
            return new CurrencyConversionEvaluation(
                null,
                ["Currency conversion exceeds the supported decimal range."]);
        }

        return new CurrencyConversionEvaluation(
            new CurrencyConversionResult(
                transactionAmount,
                new CurrencyAmount(baseCurrency.Code, baseAmount),
                quote),
            []);
    }

    public static ExchangeRateInversionEvaluation Invert(ExchangeRateQuote quote)
    {
        ArgumentNullException.ThrowIfNull(quote);

        var errors = CurrencyRules.Validate(quote);
        if (errors.Count > 0)
        {
            return new ExchangeRateInversionEvaluation(null, errors);
        }

        var invertedRate = decimal.Round(
            1m / quote.Rate,
            CurrencyRules.ExchangeRateScale,
            CurrencyRules.MonetaryRounding);

        if (invertedRate <= 0m)
        {
            return new ExchangeRateInversionEvaluation(
                null,
                ["Inverted exchange rate rounds to zero at the governed exchange-rate precision."]);
        }

        return new ExchangeRateInversionEvaluation(
            new ExchangeRateQuote(
                quote.BaseCurrencyCode,
                quote.TransactionCurrencyCode,
                invertedRate,
                quote.EffectiveDate,
                quote.Source,
                quote.SourceReference),
            []);
    }

    public static IReadOnlyList<string> ValidateConversion(
        CurrencyAmount transactionAmount,
        CurrencyDefinition transactionCurrency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote quote)
    {
        ArgumentNullException.ThrowIfNull(transactionAmount);
        ArgumentNullException.ThrowIfNull(transactionCurrency);
        ArgumentNullException.ThrowIfNull(baseCurrency);
        ArgumentNullException.ThrowIfNull(quote);

        var errors = new List<string>();

        errors.AddRange(
            CurrencyRules.Validate(transactionCurrency)
                .Select(error => $"Transaction currency: {error}"));
        errors.AddRange(
            CurrencyRules.Validate(baseCurrency)
                .Select(error => $"Base currency: {error}"));
        errors.AddRange(CurrencyRules.Validate(quote));

        if (!CurrencyRules.IsCanonicalCurrencyCode(transactionAmount.CurrencyCode))
        {
            errors.Add("Transaction amount currency code must be canonical.");
        }
        else if (transactionAmount.CurrencyCode != transactionCurrency.Code)
        {
            errors.Add("Transaction amount currency must match the transaction currency definition.");
        }

        if (!CurrencyRules.HasScale(transactionAmount.Amount, transactionCurrency.Scale))
        {
            errors.Add(
                $"Transaction amount must not exceed {transactionCurrency.Scale} decimal places.");
        }

        if (quote.TransactionCurrencyCode != transactionCurrency.Code)
        {
            errors.Add("Exchange-rate transaction currency does not match the transaction currency.");
        }

        if (quote.BaseCurrencyCode != baseCurrency.Code)
        {
            errors.Add("Exchange-rate base currency does not match the base currency.");
        }

        return errors;
    }
}
