using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Tests;

public sealed class FxRevaluationTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    [Fact]
    public void ReceivableIncreaseCreatesGainWhilePayableIncreaseCreatesLoss()
    {
        var quote = Quote(0.720m);

        var receivable = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            quote,
            [Exposure(1, FxExposureKind.Receivable, 100.00m, 70.000m)]);
        var payable = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            quote,
            [Exposure(2, FxExposureKind.Payable, 100.00m, 70.000m)]);

        Assert.True(receivable.IsValid);
        Assert.True(payable.IsValid);
        Assert.Equal(2.000m, receivable.Result!.Lines[0].SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, receivable.Result.Lines[0].GainLossKind);
        Assert.Equal(-2.000m, payable.Result!.Lines[0].SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, payable.Result.Lines[0].GainLossKind);
    }

    [Fact]
    public void MixedExposureRunPreservesGrossGainAndLossInsteadOfUnsafeNetting()
    {
        var evaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [
                Exposure(1, FxExposureKind.Receivable, 100.00m, 70.000m),
                Exposure(2, FxExposureKind.Payable, 50.00m, 34.000m)
            ]);

        Assert.True(evaluation.IsValid);
        var result = Assert.IsType<FxRevaluationResult>(evaluation.Result);

        Assert.Equal(2.000m, result.GrossGainBaseAmount.Amount);
        Assert.Equal(2.000m, result.GrossLossBaseAmount.Amount);
        Assert.Equal(4.000m, result.BalancedJournalTotal);
        Assert.True(result.HasFinancialEffect);
    }

    [Fact]
    public void UnchangedRateProducesExplicitNoEffectResult()
    {
        var evaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.700m),
            [Exposure(1, FxExposureKind.Receivable, 100.00m, 70.000m)]);

        Assert.True(evaluation.IsValid);
        Assert.False(evaluation.Result!.HasFinancialEffect);
        Assert.Equal(0m, evaluation.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(0m, evaluation.Result.GrossLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.None, evaluation.Result.Lines[0].GainLossKind);
    }

    [Fact]
    public void FutureDatedRateIsRejected()
    {
        var evaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            new ExchangeRateQuote(
                "USD",
                "JOD",
                0.720m,
                new DateOnly(2027, 1, 1),
                "CBJ-DAILY",
                "CBJ-2027-01-01"),
            [Exposure(1, FxExposureKind.Receivable, 100.00m, 70.000m)]);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains("effective after", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DuplicateSourceFactIsRejected()
    {
        var evaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [
                Exposure(1, FxExposureKind.Receivable, 50.00m, 35.000m),
                Exposure(1, FxExposureKind.Receivable, 50.00m, 35.000m)
            ]);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains("duplicated", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GeneratedReceivableAndPayableRevaluationsRemainExactOpposites()
    {
        var random = new Random(0x24F004A);

        for (var index = 0; index < 256; index++)
        {
            var amount = random.Next(1, 100_001) / 100m;
            var carryingRate = random.Next(600_000, 800_001) / 1_000_000m;
            var currentRate = random.Next(600_000, 800_001) / 1_000_000m;
            var carrying = CurrencyRules.RoundMonetary(amount * carryingRate, Jod.Scale);

            var receivable = FxRevaluationMath.Evaluate(
                new DateOnly(2026, 12, 31),
                Usd,
                Jod,
                Quote(currentRate),
                [Exposure(index + 1, FxExposureKind.Receivable, amount, carrying)]);
            var payable = FxRevaluationMath.Evaluate(
                new DateOnly(2026, 12, 31),
                Usd,
                Jod,
                Quote(currentRate),
                [Exposure(index + 10_000, FxExposureKind.Payable, amount, carrying)]);

            Assert.True(receivable.IsValid);
            Assert.True(payable.IsValid);
            Assert.Equal(
                receivable.Result!.Lines[0].SignedGainLossBaseAmount.Amount,
                -payable.Result!.Lines[0].SignedGainLossBaseAmount.Amount);
        }
    }

    [Fact]
    public void GeneratedRunsAlwaysPreserveBaseCurrencyScaleAndGrossClassification()
    {
        var random = new Random(0x24F004B);

        for (var index = 0; index < 256; index++)
        {
            var amount = random.Next(1, 100_001) / 100m;
            var carrying = CurrencyRules.RoundMonetary(
                amount * (random.Next(600_000, 800_001) / 1_000_000m),
                Jod.Scale);
            var kind = index % 2 == 0
                ? FxExposureKind.Receivable
                : FxExposureKind.Payable;

            var evaluation = FxRevaluationMath.Evaluate(
                new DateOnly(2026, 12, 31),
                Usd,
                Jod,
                Quote(random.Next(600_000, 800_001) / 1_000_000m),
                [Exposure(index + 1, kind, amount, carrying)]);

            Assert.True(evaluation.IsValid);
            var result = Assert.IsType<FxRevaluationResult>(evaluation.Result);
            Assert.True(CurrencyRules.HasScale(result.Lines[0].RevaluedBaseAmount.Amount, Jod.Scale));
            Assert.True(CurrencyRules.HasScale(result.Lines[0].SignedGainLossBaseAmount.Amount, Jod.Scale));
            Assert.True(result.GrossGainBaseAmount.Amount == 0m || result.GrossLossBaseAmount.Amount == 0m);
        }
    }

    [Fact]
    public void MonetaryCashOrBankExposureComputesGainAndLossAsMonetaryAsset()
    {
        var gainEvaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [Exposure(101, FxExposureKind.MonetaryCashOrBank, 100.00m, 70.000m)]);

        Assert.True(gainEvaluation.IsValid);
        var gainResult = Assert.IsType<FxRevaluationResult>(gainEvaluation.Result);
        Assert.Equal(72.000m, gainResult.Lines[0].RevaluedBaseAmount.Amount);
        Assert.Equal(2.000m, gainResult.Lines[0].SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, gainResult.Lines[0].GainLossKind);
        Assert.Equal(2.000m, gainResult.GrossGainBaseAmount.Amount);
        Assert.Equal(0m, gainResult.GrossLossBaseAmount.Amount);

        var lossEvaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.680m),
            [Exposure(102, FxExposureKind.MonetaryCashOrBank, 100.00m, 70.000m)]);

        Assert.True(lossEvaluation.IsValid);
        var lossResult = Assert.IsType<FxRevaluationResult>(lossEvaluation.Result);
        Assert.Equal(68.000m, lossResult.Lines[0].RevaluedBaseAmount.Amount);
        Assert.Equal(-2.000m, lossResult.Lines[0].SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, lossResult.Lines[0].GainLossKind);
        Assert.Equal(0m, lossResult.GrossGainBaseAmount.Amount);
        Assert.Equal(2.000m, lossResult.GrossLossBaseAmount.Amount);
    }

    private static FxRevaluationExposure Exposure(
        long sourceId,
        FxExposureKind kind,
        decimal transactionAmount,
        decimal carryingAmount) =>
        new(
            sourceId,
            kind,
            new CurrencyAmount("USD", transactionAmount),
            new CurrencyAmount("JOD", carryingAmount));

    private static ExchangeRateQuote Quote(decimal rate) =>
        new(
            "USD",
            "JOD",
            rate,
            new DateOnly(2026, 12, 31),
            "CBJ-DAILY",
            "CBJ-2026-12-31");
}
