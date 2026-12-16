using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Tests;

public sealed class FxRealizationTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    [Fact]
    public void PartialReceivableSettlementReleasesProportionalCarryingAmountAndRecognizesGain()
    {
        var evaluation = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
            [
                Settlement("RCPT-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12))
            ]);

        Assert.True(evaluation.IsValid);
        var result = Assert.IsType<FxRealizationResult>(evaluation.Result);
        var leg = Assert.Single(result.Settlements);

        Assert.Equal(new CurrencyAmount("JOD", 28.000m), leg.CarryingBaseAmountReleased);
        Assert.Equal(new CurrencyAmount("JOD", 28.800m), leg.SettlementBaseAmount);
        Assert.Equal(new CurrencyAmount("JOD", 0.800m), leg.RealizedGainLossBaseAmount);
        Assert.Equal(FxGainLossKind.Gain, leg.GainLossKind);
        Assert.Equal(new CurrencyAmount("USD", 60.00m), result.RemainingTransactionAmount);
        Assert.Equal(new CurrencyAmount("JOD", 42.000m), result.RemainingBaseCarryingAmount);
        Assert.False(result.IsFullySettled);
    }

    [Fact]
    public void MultiPaymentReceivableSettlementUsesResidualCarryingAmountOnFinalLeg()
    {
        var evaluation = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.70901m),
            [
                Settlement("RCPT-1", 33.33m, 0.720m, new DateOnly(2026, 12, 12)),
                Settlement("RCPT-2", 33.33m, 0.700m, new DateOnly(2026, 12, 13)),
                Settlement("RCPT-3", 33.34m, 0.710m, new DateOnly(2026, 12, 14))
            ]);

        Assert.True(evaluation.IsValid);
        var result = Assert.IsType<FxRealizationResult>(evaluation.Result);

        Assert.True(result.IsFullySettled);
        Assert.Equal(0m, result.RemainingTransactionAmount.Amount);
        Assert.Equal(0m, result.RemainingBaseCarryingAmount.Amount);
        Assert.Equal(
            new CurrencyAmount("JOD", 23.639m),
            result.Settlements[2].CarryingBaseAmountReleased);
        Assert.Equal(
            70.901m,
            result.Settlements.Sum(item => item.CarryingBaseAmountReleased.Amount));
        Assert.Equal(
            result.TotalSettlementBaseAmount.Amount - 70.901m,
            result.TotalRealizedGainLossBaseAmount.Amount);
    }

    [Fact]
    public void PayableUsesOppositeGainLossDirectionForSameSettlementEconomics()
    {
        var receivable = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
            [
                Settlement("SET-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12))
            ]);
        var payable = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Payable, 100.00m, 0.700m),
            [
                Settlement("SET-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12))
            ]);

        Assert.True(receivable.IsValid);
        Assert.True(payable.IsValid);
        Assert.Equal(0.800m, receivable.Result!.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(-0.800m, payable.Result!.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(FxGainLossKind.Gain, receivable.Result.Settlements[0].GainLossKind);
        Assert.Equal(FxGainLossKind.Loss, payable.Result.Settlements[0].GainLossKind);
    }

    [Fact]
    public void OverSettlementIsRejectedWithoutProducingPartialResult()
    {
        var evaluation = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
            [
                Settlement("RCPT-1", 60.00m, 0.710m, new DateOnly(2026, 12, 12)),
                Settlement("RCPT-2", 40.01m, 0.720m, new DateOnly(2026, 12, 13))
            ]);

        Assert.False(evaluation.IsValid);
        Assert.Null(evaluation.Result);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains("cannot exceed", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DuplicateSettlementIdentityIsRejected()
    {
        var evaluation = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
            [
                Settlement("RCPT-1", 20.00m, 0.710m, new DateOnly(2026, 12, 12)),
                Settlement(" RCPT-1 ", 20.00m, 0.720m, new DateOnly(2026, 12, 13))
            ]);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains("duplicated", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SettlementRateCannotBeFutureDatedBeyondSettlement()
    {
        var evaluation = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
            [
                new FxSettlementLeg(
                    "RCPT-1",
                    new DateOnly(2026, 12, 12),
                    new CurrencyAmount("USD", 20.00m),
                    Quote(0.710m, new DateOnly(2026, 12, 13)))
            ]);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains(
                "cannot be after the settlement date",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RecognitionCarryingAmountMustMatchGovernedOriginalConversion()
    {
        var exposure = new FxExposurePosition(
            FxExposureKind.Receivable,
            new CurrencyAmount("USD", 100.00m),
            new CurrencyAmount("JOD", 70.001m),
            Usd,
            Jod,
            Quote(0.700m, new DateOnly(2026, 12, 11)));

        var evaluation = FxRealizationMath.Evaluate(
            exposure,
            [
                Settlement("RCPT-1", 10.00m, 0.710m, new DateOnly(2026, 12, 12))
            ]);

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains(
                "must equal the governed base amount",
                StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void GeneratedMultiPaymentRealizationPreservesCarryingAndSettlementIdentity()
    {
        var random = new Random(0x24F003);

        for (var index = 0; index < 256; index++)
        {
            var firstCents = random.Next(1, 9_998);
            var secondCents = random.Next(1, 9_999 - firstCents);
            var thirdCents = 10_000 - firstCents - secondCents;
            var settlements = new[]
            {
                Settlement(
                    $"GEN-{index}-1",
                    firstCents / 100m,
                    random.Next(600_000, 800_001) / 1_000_000m,
                    new DateOnly(2026, 12, 12)),
                Settlement(
                    $"GEN-{index}-2",
                    secondCents / 100m,
                    random.Next(600_000, 800_001) / 1_000_000m,
                    new DateOnly(2026, 12, 13)),
                Settlement(
                    $"GEN-{index}-3",
                    thirdCents / 100m,
                    random.Next(600_000, 800_001) / 1_000_000m,
                    new DateOnly(2026, 12, 14))
            };

            var evaluation = FxRealizationMath.Evaluate(
                Exposure(FxExposureKind.Receivable, 100.00m, 0.70901m),
                settlements);

            Assert.True(evaluation.IsValid);
            var result = Assert.IsType<FxRealizationResult>(evaluation.Result);
            Assert.True(result.IsFullySettled);
            Assert.Equal(
                70.901m,
                result.Settlements.Sum(item => item.CarryingBaseAmountReleased.Amount));
            Assert.Equal(
                settlements.Select(item => item.SettlementId),
                result.Settlements.Select(item => item.SettlementId));
            Assert.Equal(
                result.TotalSettlementBaseAmount.Amount - 70.901m,
                result.TotalRealizedGainLossBaseAmount.Amount);
        }
    }

    [Fact]
    public void GeneratedReceivableAndPayableRealizationRemainExactOpposites()
    {
        var random = new Random(0x24F004);

        for (var index = 0; index < 256; index++)
        {
            var settlementAmount = random.Next(1, 10_001) / 100m;
            var settlementRate = random.Next(600_000, 800_001) / 1_000_000m;
            var leg = Settlement(
                $"OPP-{index}",
                settlementAmount,
                settlementRate,
                new DateOnly(2026, 12, 12));

            var receivable = FxRealizationMath.Evaluate(
                Exposure(FxExposureKind.Receivable, 100.00m, 0.700m),
                [leg]);
            var payable = FxRealizationMath.Evaluate(
                Exposure(FxExposureKind.Payable, 100.00m, 0.700m),
                [leg]);

            Assert.True(receivable.IsValid);
            Assert.True(payable.IsValid);
            Assert.Equal(
                receivable.Result!.TotalRealizedGainLossBaseAmount.Amount,
                -payable.Result!.TotalRealizedGainLossBaseAmount.Amount);
        }
    }

    private static FxExposurePosition Exposure(
        FxExposureKind kind,
        decimal transactionAmount,
        decimal recognitionRate)
    {
        var recognitionQuote = Quote(
            recognitionRate,
            new DateOnly(2026, 12, 11));
        var conversion = CurrencyMath.ConvertToBase(
            new CurrencyAmount("USD", transactionAmount),
            Usd,
            Jod,
            recognitionQuote);

        Assert.True(conversion.IsValid);

        return new FxExposurePosition(
            kind,
            new CurrencyAmount("USD", transactionAmount),
            conversion.Result!.BaseAmount,
            Usd,
            Jod,
            recognitionQuote);
    }

    private static FxSettlementLeg Settlement(
        string id,
        decimal transactionAmount,
        decimal rate,
        DateOnly date) =>
        new(
            id,
            date,
            new CurrencyAmount("USD", transactionAmount),
            Quote(rate, date));

    private static ExchangeRateQuote Quote(decimal rate, DateOnly date) =>
        new(
            "USD",
            "JOD",
            rate,
            date,
            "CBJ-DAILY",
            $"CBJ-{date:yyyy-MM-dd}");
}
