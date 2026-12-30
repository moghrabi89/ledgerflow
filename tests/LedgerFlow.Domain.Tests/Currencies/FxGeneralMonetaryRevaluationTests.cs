using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Tests.Currencies;

public sealed class FxGeneralMonetaryRevaluationTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    [Fact]
    public void GeneralMonetaryAssetPositionFollowsDebitNormalGainAndLossSigns()
    {
        // Foreign-currency loan receivable (debit-normal monetary asset): USD 1,000 carried at 700.000 JOD (0.700)
        // Rate rises to 0.720 -> revalued 720.000 JOD -> +20.000 JOD Unrealized FX Gain
        var gainEval = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [
                new FxRevaluationExposure(
                    1001,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 1_000.00m),
                    new CurrencyAmount("JOD", 700.000m),
                    IsCreditBalance: false)
            ]);

        Assert.True(gainEval.IsValid);
        var gainLine = gainEval.Result!.Lines[0];
        Assert.Equal(FxExposureKind.GeneralMonetary, gainLine.Kind);
        Assert.False(gainLine.IsCreditBalance);
        Assert.Equal(720.000m, gainLine.RevaluedBaseAmount.Amount);
        Assert.Equal(20.000m, gainLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, gainLine.GainLossKind);
        Assert.Equal(20.000m, gainEval.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(0m, gainEval.Result.GrossLossBaseAmount.Amount);

        // Rate falls to 0.680 -> revalued 680.000 JOD -> -20.000 JOD Unrealized FX Loss
        var lossEval = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.680m),
            [
                new FxRevaluationExposure(
                    1002,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 1_000.00m),
                    new CurrencyAmount("JOD", 700.000m),
                    IsCreditBalance: false)
            ]);

        Assert.True(lossEval.IsValid);
        var lossLine = lossEval.Result!.Lines[0];
        Assert.False(lossLine.IsCreditBalance);
        Assert.Equal(680.000m, lossLine.RevaluedBaseAmount.Amount);
        Assert.Equal(-20.000m, lossLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, lossLine.GainLossKind);
        Assert.Equal(0m, lossEval.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(20.000m, lossEval.Result.GrossLossBaseAmount.Amount);
    }

    [Fact]
    public void GeneralMonetaryLiabilityPositionCreatesLossWhenRateRisesAndGainWhenRateFalls()
    {
        // Foreign-currency loan payable / accrued expense (credit-normal monetary liability): USD 1,000 carried at 700.000 JOD
        // Rate rises to 0.720 -> liability grows to 720.000 JOD -> -20.000 JOD Unrealized FX Loss
        var lossEval = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [
                new FxRevaluationExposure(
                    2001,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 1_000.00m),
                    new CurrencyAmount("JOD", 700.000m),
                    IsCreditBalance: true)
            ]);

        Assert.True(lossEval.IsValid);
        var lossLine = lossEval.Result!.Lines[0];
        Assert.Equal(FxExposureKind.GeneralMonetary, lossLine.Kind);
        Assert.True(lossLine.IsCreditBalance);
        Assert.Equal(720.000m, lossLine.RevaluedBaseAmount.Amount);
        Assert.Equal(-20.000m, lossLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, lossLine.GainLossKind);
        Assert.Equal(0m, lossEval.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(20.000m, lossEval.Result.GrossLossBaseAmount.Amount);

        // Rate falls to 0.680 -> liability shrinks to 680.000 JOD -> +20.000 JOD Unrealized FX Gain
        var gainEval = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.680m),
            [
                new FxRevaluationExposure(
                    2002,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 1_000.00m),
                    new CurrencyAmount("JOD", 700.000m),
                    IsCreditBalance: true)
            ]);

        Assert.True(gainEval.IsValid);
        var gainLine = gainEval.Result!.Lines[0];
        Assert.True(gainLine.IsCreditBalance);
        Assert.Equal(680.000m, gainLine.RevaluedBaseAmount.Amount);
        Assert.Equal(20.000m, gainLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, gainLine.GainLossKind);
        Assert.Equal(20.000m, gainEval.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(0m, gainEval.Result.GrossLossBaseAmount.Amount);
    }

    [Fact]
    public void OverdrawnForeignBankAccountEvaluatesAsCreditBalanceLiability()
    {
        // Overdrawn USD bank account (MonetaryCashOrBank with credit balance): USD 500 overdraft carried at 350.000 JOD (0.700)
        // Rate rises to 0.740 -> overdraft liability grows to 370.000 JOD -> -20.000 JOD Unrealized FX Loss
        var rateUp = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.740m),
            [
                new FxRevaluationExposure(
                    3001,
                    FxExposureKind.MonetaryCashOrBank,
                    new CurrencyAmount("USD", 500.00m),
                    new CurrencyAmount("JOD", 350.000m),
                    IsCreditBalance: true)
            ]);

        Assert.True(rateUp.IsValid);
        var lossLine = rateUp.Result!.Lines[0];
        Assert.Equal(FxExposureKind.MonetaryCashOrBank, lossLine.Kind);
        Assert.True(lossLine.IsCreditBalance);
        Assert.Equal(370.000m, lossLine.RevaluedBaseAmount.Amount);
        Assert.Equal(-20.000m, lossLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, lossLine.GainLossKind);
        Assert.Equal(20.000m, rateUp.Result.GrossLossBaseAmount.Amount);
        Assert.Equal(0m, rateUp.Result.GrossGainBaseAmount.Amount);

        // Rate falls to 0.660 -> overdraft liability shrinks to 330.000 JOD -> +20.000 JOD Unrealized FX Gain
        var rateDown = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.660m),
            [
                new FxRevaluationExposure(
                    3002,
                    FxExposureKind.MonetaryCashOrBank,
                    new CurrencyAmount("USD", 500.00m),
                    new CurrencyAmount("JOD", 350.000m),
                    IsCreditBalance: true)
            ]);

        Assert.True(rateDown.IsValid);
        var gainLine = rateDown.Result!.Lines[0];
        Assert.True(gainLine.IsCreditBalance);
        Assert.Equal(330.000m, gainLine.RevaluedBaseAmount.Amount);
        Assert.Equal(20.000m, gainLine.SignedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, gainLine.GainLossKind);
        Assert.Equal(20.000m, rateDown.Result.GrossGainBaseAmount.Amount);
        Assert.Equal(0m, rateDown.Result.GrossLossBaseAmount.Amount);
    }

    [Fact]
    public void MixedGeneralMonetaryAndOverdrawnBankRunPreservesGrossGainAndLoss()
    {
        var evaluation = FxRevaluationMath.Evaluate(
            new DateOnly(2026, 12, 31),
            Usd,
            Jod,
            Quote(0.720m),
            [
                // Debit-normal FX loan receivable: 100 USD @ 0.700 -> 0.720 => +2.000 Gain
                new FxRevaluationExposure(
                    4001,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 100.00m),
                    new CurrencyAmount("JOD", 70.000m),
                    IsCreditBalance: false),
                // Credit-normal FX loan payable: 150 USD @ 0.700 -> 0.720 => -3.000 Loss
                new FxRevaluationExposure(
                    4002,
                    FxExposureKind.GeneralMonetary,
                    new CurrencyAmount("USD", 150.00m),
                    new CurrencyAmount("JOD", 105.000m),
                    IsCreditBalance: true),
                // Overdrawn FX bank account: 50 USD @ 0.700 -> 0.720 => -1.000 Loss
                new FxRevaluationExposure(
                    4003,
                    FxExposureKind.MonetaryCashOrBank,
                    new CurrencyAmount("USD", 50.00m),
                    new CurrencyAmount("JOD", 35.000m),
                    IsCreditBalance: true)
            ]);

        Assert.True(evaluation.IsValid);
        var result = Assert.IsType<FxRevaluationResult>(evaluation.Result);
        Assert.Equal(2.000m, result.GrossGainBaseAmount.Amount);
        Assert.Equal(4.000m, result.GrossLossBaseAmount.Amount);
        Assert.Equal(6.000m, result.BalancedJournalTotal);
        Assert.True(result.HasFinancialEffect);
    }

    [Fact]
    public void RealizationSupportsGeneralMonetaryAssetAndLiabilityPositions()
    {
        var recognitionQuote = new ExchangeRateQuote(
            "USD",
            "JOD",
            0.700m,
            new DateOnly(2026, 11, 1),
            "CBJ-DAILY",
            "CBJ-2026-11-01");
        var settlementQuote = new ExchangeRateQuote(
            "USD",
            "JOD",
            0.720m,
            new DateOnly(2026, 12, 1),
            "CBJ-DAILY",
            "CBJ-2026-12-01");

        var assetPosition = new FxExposurePosition(
            FxExposureKind.GeneralMonetary,
            new CurrencyAmount("USD", 100.00m),
            new CurrencyAmount("JOD", 70.000m),
            Usd,
            Jod,
            recognitionQuote,
            IsCreditBalance: false);

        var liabilityPosition = new FxExposurePosition(
            FxExposureKind.GeneralMonetary,
            new CurrencyAmount("USD", 100.00m),
            new CurrencyAmount("JOD", 70.000m),
            Usd,
            Jod,
            recognitionQuote,
            IsCreditBalance: true);

        var leg = new FxSettlementLeg(
            "SET-GM-1",
            new DateOnly(2026, 12, 1),
            new CurrencyAmount("USD", 100.00m),
            settlementQuote);

        var assetResult = FxRealizationMath.Evaluate(assetPosition, [leg]);
        var liabilityResult = FxRealizationMath.Evaluate(liabilityPosition, [leg]);

        Assert.True(assetResult.IsValid);
        Assert.True(liabilityResult.IsValid);
        Assert.Equal(2.000m, assetResult.Result!.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, assetResult.Result.Settlements[0].GainLossKind);
        Assert.Equal(-2.000m, liabilityResult.Result!.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Loss, liabilityResult.Result.Settlements[0].GainLossKind);
    }

    private static ExchangeRateQuote Quote(decimal rate) =>
        new(
            "USD",
            "JOD",
            rate,
            new DateOnly(2026, 12, 31),
            "CBJ-DAILY",
            "CBJ-2026-12-31");
}
