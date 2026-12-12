using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Tests;

public sealed class CurrencyRulesTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    [Fact]
    public void JodDefinitionRequiresThreeDecimalBusinessPrecision()
    {
        Assert.Empty(CurrencyRules.Validate(Jod));

        var errors = CurrencyRules.Validate(new CurrencyDefinition("JOD", 2));

        Assert.Contains(
            errors,
            error => error.Contains("three-decimal", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData("usd")]
    [InlineData(" US")]
    [InlineData("U1D")]
    [InlineData("دول")]
    public void CurrencyCodeMustBeCanonicalUppercaseAscii(string code)
    {
        var errors = CurrencyRules.Validate(new CurrencyDefinition(code, 2));

        Assert.Contains(
            errors,
            error => error.Contains("uppercase ASCII", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CurrencyCodeNormalizationIsExplicitAndInvariant()
    {
        Assert.Equal("USD", CurrencyRules.NormalizeCurrencyCode(" usd "));
        Assert.Equal("JOD", CurrencyRules.NormalizeCurrencyCode("jod"));
    }

    [Fact]
    public void ExchangeRateRequiresDistinctPairPositiveRateAndProvenance()
    {
        var quote = new ExchangeRateQuote(
            "USD",
            "USD",
            0m,
            default,
            " ",
            new string('R', 201));

        var errors = CurrencyRules.Validate(quote);

        Assert.Contains(errors, error => error.Contains("distinct", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("greater than zero", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("effective date", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("provenance", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("reference", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ConversionPreservesOriginalAmountRateAndProvenance()
    {
        var quote = Quote(0.709m);
        var transactionAmount = new CurrencyAmount("USD", 100.00m);

        var evaluation = CurrencyMath.ConvertToBase(
            transactionAmount,
            Usd,
            Jod,
            quote);

        Assert.True(evaluation.IsValid);
        Assert.Empty(evaluation.Errors);
        Assert.NotNull(evaluation.Result);
        Assert.Equal(transactionAmount, evaluation.Result!.TransactionAmount);
        Assert.Equal(new CurrencyAmount("JOD", 70.900m), evaluation.Result.BaseAmount);
        Assert.Equal(quote, evaluation.Result.Quote);
    }

    [Fact]
    public void ConversionUsesCentralizedToEvenRounding()
    {
        AssertConversionRounding(0.7085m, 0.708m);
        AssertConversionRounding(0.7095m, 0.710m);
    }

    private static void AssertConversionRounding(
        decimal rate,
        decimal expectedJod)
    {
        var evaluation = CurrencyMath.ConvertToBase(
            new CurrencyAmount("USD", 1.00m),
            Usd,
            Jod,
            Quote(rate));

        Assert.True(evaluation.IsValid);
        Assert.Equal(expectedJod, evaluation.Result!.BaseAmount.Amount);
    }

    [Fact]
    public void RateInversionUsesGovernedTwelveDecimalPrecisionAndPreservesProvenance()
    {
        var original = Quote(0.709m);

        var evaluation = CurrencyMath.Invert(original);

        Assert.True(evaluation.IsValid);
        Assert.Empty(evaluation.Errors);
        Assert.NotNull(evaluation.Quote);
        Assert.Equal("JOD", evaluation.Quote!.TransactionCurrencyCode);
        Assert.Equal("USD", evaluation.Quote.BaseCurrencyCode);
        Assert.Equal(1.410437235543m, evaluation.Quote.Rate);
        Assert.Equal(original.EffectiveDate, evaluation.Quote.EffectiveDate);
        Assert.Equal(original.Source, evaluation.Quote.Source);
        Assert.Equal(original.SourceReference, evaluation.Quote.SourceReference);
    }

    [Fact]
    public void ConversionRejectsAmountBeyondTransactionCurrencyPrecision()
    {
        var evaluation = CurrencyMath.ConvertToBase(
            new CurrencyAmount("USD", 1.001m),
            Usd,
            Jod,
            Quote(0.709m));

        Assert.False(evaluation.IsValid);
        Assert.Null(evaluation.Result);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains("2 decimal places", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ConversionRejectsQuotePairMismatch()
    {
        var quote = new ExchangeRateQuote(
            "EUR",
            "JOD",
            0.800m,
            new DateOnly(2026, 12, 11),
            "CBJ-DAILY",
            "CBJ-2026-12-11");

        var evaluation = CurrencyMath.ConvertToBase(
            new CurrencyAmount("USD", 10.00m),
            Usd,
            Jod,
            quote);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains(
                "transaction currency does not match",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GeneratedConversionsAlwaysPreserveTransactionValueAndJodScale()
    {
        var random = new Random(0x24F00D);

        for (var index = 0; index < 512; index++)
        {
            var amount = random.Next(1, 10_000_001) / 100m;
            var rate = random.Next(1, 2_000_001) / 1_000_000m;
            var transactionAmount = new CurrencyAmount("USD", amount);

            var evaluation = CurrencyMath.ConvertToBase(
                transactionAmount,
                Usd,
                Jod,
                Quote(rate));

            Assert.True(evaluation.IsValid);
            Assert.Equal(transactionAmount, evaluation.Result!.TransactionAmount);
            Assert.True(CurrencyRules.HasScale(evaluation.Result.BaseAmount.Amount, 3));
        }
    }

    private static ExchangeRateQuote Quote(decimal rate) =>
        new(
            "USD",
            "JOD",
            rate,
            new DateOnly(2026, 12, 11),
            "CBJ-DAILY",
            "CBJ-2026-12-11");
}
