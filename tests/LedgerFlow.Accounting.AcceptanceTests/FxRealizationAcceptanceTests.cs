using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Accounting.AcceptanceTests;

public sealed class FxRealizationAcceptanceTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    [Fact]
    public void PartialAndMultipleReceivableSettlementsReconcileCarryingAmountToRealizedGain()
    {
        var recognitionQuote = Quote(0.700m, new DateOnly(2026, 12, 11));
        var exposure = new FxExposurePosition(
            FxExposureKind.Receivable,
            new CurrencyAmount("USD", 100.00m),
            new CurrencyAmount("JOD", 70.000m),
            Usd,
            Jod,
            recognitionQuote);

        var evaluation = FxRealizationMath.Evaluate(
            exposure,
            [
                Settlement("RCPT-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12)),
                Settlement("RCPT-2", 35.00m, 0.690m, new DateOnly(2026, 12, 13)),
                Settlement("RCPT-3", 25.00m, 0.710m, new DateOnly(2026, 12, 14))
            ]);

        Assert.True(evaluation.IsValid);
        var result = Assert.IsType<FxRealizationResult>(evaluation.Result);

        Assert.True(result.IsFullySettled);
        Assert.Equal(70.000m, result.Settlements.Sum(item => item.CarryingBaseAmountReleased.Amount));
        Assert.Equal(70.700m, result.TotalSettlementBaseAmount.Amount);
        Assert.Equal(0.700m, result.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(
            result.TotalSettlementBaseAmount.Amount,
            70.000m + result.TotalRealizedGainLossBaseAmount.Amount);
    }

    [Fact]
    public void SameSettlementEconomicsProduceOppositePayableGainLoss()
    {
        var receivable = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Receivable),
            [
                Settlement("SET-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12))
            ]);
        var payable = FxRealizationMath.Evaluate(
            Exposure(FxExposureKind.Payable),
            [
                Settlement("SET-1", 40.00m, 0.720m, new DateOnly(2026, 12, 12))
            ]);

        Assert.True(receivable.IsValid);
        Assert.True(payable.IsValid);
        Assert.Equal(0.800m, receivable.Result!.TotalRealizedGainLossBaseAmount.Amount);
        Assert.Equal(-0.800m, payable.Result!.TotalRealizedGainLossBaseAmount.Amount);
    }

    private static FxExposurePosition Exposure(FxExposureKind kind) =>
        new(
            kind,
            new CurrencyAmount("USD", 100.00m),
            new CurrencyAmount("JOD", 70.000m),
            Usd,
            Jod,
            Quote(0.700m, new DateOnly(2026, 12, 11)));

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
