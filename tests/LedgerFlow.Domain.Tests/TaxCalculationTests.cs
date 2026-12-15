using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxCalculationTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);

    private static readonly TaxCodeDefinition StandardOutput = new(
        "OUT-STD",
        TaxFlowDirection.Output,
        TaxTreatment.Standard,
        TaxSupplyLocation.Domestic);

    private static readonly TaxCodeDefinition StandardInput = new(
        "IN-STD",
        TaxFlowDirection.Input,
        TaxTreatment.Standard,
        TaxSupplyLocation.Import);

    private static readonly TaxRateVersion[] OutputSixteen =
    [
        TaxRulesTests.Version(1, 2026, 1, 1, null, 16m)
    ];

    private static readonly TaxRateVersion[] OutputHistory =
    [
        TaxRulesTests.Version(1, 2026, 1, 1, new DateOnly(2026, 6, 30), 10m),
        TaxRulesTests.Version(2, 2026, 7, 1, null, 16m)
    ];

    [Fact]
    public void ExclusivePricingAddsRoundedTaxToNet()
    {
        var result = Calculate(StandardOutput, OutputSixteen, TaxPricingBasis.Exclusive, 100.000m);

        Assert.Equal(100.000m, result.NetAmount);
        Assert.Equal(16.000m, result.TaxAmount);
        Assert.Equal(116.000m, result.GrossAmount);
        Assert.Equal(1, result.RateVersion);
        Assert.Equal("JOD", result.CurrencyCode);
    }

    [Fact]
    public void InclusivePricingExtractsTaxFromGrossWithoutResidual()
    {
        var exact = Calculate(StandardOutput, OutputSixteen, TaxPricingBasis.Inclusive, 116.000m);
        var rounded = Calculate(StandardOutput, OutputSixteen, TaxPricingBasis.Inclusive, 10.000m);

        Assert.Equal(100.000m, exact.NetAmount);
        Assert.Equal(16.000m, exact.TaxAmount);
        Assert.Equal(1.379m, rounded.TaxAmount);
        Assert.Equal(8.621m, rounded.NetAmount);
        Assert.Equal(10.000m, rounded.NetAmount + rounded.TaxAmount);
    }

    [Fact]
    public void TaxRoundsAtTheCurrencyScaleUsingTheGovernedMidpointRule()
    {
        var versions = new[] { TaxRulesTests.Version(1, 2026, 1, 1, null, 10m) };

        var jod = Calculate(StandardOutput, versions, TaxPricingBasis.Exclusive, 0.025m);
        var usd = Calculate(
            StandardOutput,
            OutputSixteen,
            TaxPricingBasis.Inclusive,
            10.00m,
            currency: Usd);

        Assert.Equal(0.002m, jod.TaxAmount);
        Assert.Equal(1.38m, usd.TaxAmount);
        Assert.Equal(8.62m, usd.NetAmount);
    }

    [Fact]
    public void InputTaxSplitsRecoverableAndNonRecoverableWithoutResidual()
    {
        var versions = new[]
        {
            TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 33.3333m, code: "IN-STD")
        };

        var result = Calculate(StandardInput, versions, TaxPricingBasis.Inclusive, 10.000m);

        Assert.Equal(1.379m, result.TaxAmount);
        Assert.Equal(0.460m, result.RecoverableTaxAmount);
        Assert.Equal(0.919m, result.NonRecoverableTaxAmount);
        Assert.Equal(TaxSupplyLocation.Import, result.SupplyLocation);
    }

    [Fact]
    public void FullyRecoverableInputTaxIsEntirelyRecoverable()
    {
        var versions = new[]
        {
            TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 100m, code: "IN-STD")
        };

        var result = Calculate(StandardInput, versions, TaxPricingBasis.Exclusive, 100.000m);

        Assert.Equal(16.000m, result.RecoverableTaxAmount);
        Assert.Equal(0m, result.NonRecoverableTaxAmount);
    }

    [Fact]
    public void OutputTaxIsNeverRecoverable()
    {
        var result = Calculate(StandardOutput, OutputSixteen, TaxPricingBasis.Exclusive, 100.000m);

        Assert.Equal(0m, result.RecoverableTaxAmount);
        Assert.Equal(16.000m, result.NonRecoverableTaxAmount);
    }

    [Fact]
    public void ZeroRatedAndExemptProduceNoTaxButRemainReportable()
    {
        var zeroRated = new TaxCodeDefinition("OUT-ZERO", TaxFlowDirection.Output, TaxTreatment.ZeroRated, TaxSupplyLocation.Export);
        var exempt = new TaxCodeDefinition("OUT-EXM", TaxFlowDirection.Output, TaxTreatment.Exempt, TaxSupplyLocation.Domestic);

        var zeroResult = Calculate(zeroRated, [TaxRulesTests.Version(1, 2026, 1, 1, null, 0m, code: "OUT-ZERO")], TaxPricingBasis.Exclusive, 50.000m);
        var exemptResult = Calculate(exempt, [TaxRulesTests.Version(1, 2026, 1, 1, null, 0m, code: "OUT-EXM")], TaxPricingBasis.Inclusive, 50.000m);

        Assert.Equal(0m, zeroResult.TaxAmount);
        Assert.Equal(50.000m, zeroResult.GrossAmount);
        Assert.True(zeroResult.IsReportable);
        Assert.Equal(0m, exemptResult.TaxAmount);
        Assert.Equal(50.000m, exemptResult.NetAmount);
        Assert.True(exemptResult.IsReportable);
    }

    [Fact]
    public void OutOfScopeIsCalculatedButNotReportable()
    {
        var outOfScope = new TaxCodeDefinition("OUT-NA", TaxFlowDirection.Output, TaxTreatment.OutOfScope, TaxSupplyLocation.Domestic);

        var result = Calculate(outOfScope, [TaxRulesTests.Version(1, 2026, 1, 1, null, 0m, code: "OUT-NA")], TaxPricingBasis.Exclusive, 20.000m);

        Assert.Equal(0m, result.TaxAmount);
        Assert.False(result.IsReportable);
    }

    [Fact]
    public void SpecialTreatmentUsesItsConfiguredRate()
    {
        var special = new TaxCodeDefinition("OUT-SPC", TaxFlowDirection.Output, TaxTreatment.Special, TaxSupplyLocation.Domestic);

        var result = Calculate(special, [TaxRulesTests.Version(1, 2026, 1, 1, null, 4m, code: "OUT-SPC")], TaxPricingBasis.Exclusive, 25.000m);

        Assert.Equal(1.000m, result.TaxAmount);
    }

    [Fact]
    public void OriginalCalculationUsesTheVersionEffectiveOnItsTaxPoint()
    {
        var before = Calculate(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 50.000m, date: new DateOnly(2026, 6, 30));
        var after = Calculate(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 50.000m, date: new DateOnly(2026, 7, 1));

        Assert.Equal(5.000m, before.TaxAmount);
        Assert.Equal(1, before.RateVersion);
        Assert.Equal(8.000m, after.TaxAmount);
        Assert.Equal(2, after.RateVersion);
    }

    [Fact]
    public void CreditAdjustmentReproducesTheOriginalRateVersionWithOppositeSign()
    {
        var credit = Calculate(
            StandardOutput,
            OutputHistory,
            TaxPricingBasis.Exclusive,
            50.000m,
            date: new DateOnly(2026, 7, 15),
            kind: TaxAdjustmentKind.Credit,
            originalDate: new DateOnly(2026, 6, 20));

        Assert.Equal(1, credit.RateVersion);
        Assert.Equal(new DateOnly(2026, 6, 20), credit.RateDate);
        Assert.Equal(new DateOnly(2026, 7, 15), credit.TaxPointDate);
        Assert.Equal(5.000m, credit.TaxAmount);
        Assert.Equal(-5.000m, credit.SignedTaxAmount);
        Assert.Equal(-50.000m, credit.SignedNetAmount);
        Assert.Equal(-55.000m, credit.SignedGrossAmount);
    }

    [Fact]
    public void DebitAdjustmentReproducesTheOriginalRateVersionWithPositiveSign()
    {
        var debit = Calculate(
            StandardOutput,
            OutputHistory,
            TaxPricingBasis.Exclusive,
            10.000m,
            date: new DateOnly(2026, 8, 1),
            kind: TaxAdjustmentKind.Debit,
            originalDate: new DateOnly(2026, 5, 1));

        Assert.Equal(1, debit.RateVersion);
        Assert.Equal(1.000m, debit.SignedTaxAmount);
    }

    [Fact]
    public void AdjustmentDateRulesFailClosed()
    {
        var missingOriginal = Evaluate(Request(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 10.000m, new DateOnly(2026, 8, 1), TaxAdjustmentKind.Credit, null));
        var futureOriginal = Evaluate(Request(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 10.000m, new DateOnly(2026, 8, 1), TaxAdjustmentKind.Credit, new DateOnly(2026, 8, 2)));
        var originalWithReference = Evaluate(Request(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 10.000m, new DateOnly(2026, 8, 1), TaxAdjustmentKind.Original, new DateOnly(2026, 7, 1)));

        Assert.Contains(missingOriginal.Errors, error => error.Contains("must reference the original", StringComparison.Ordinal));
        Assert.Contains(futureOriginal.Errors, error => error.Contains("must not follow", StringComparison.Ordinal));
        Assert.Contains(originalWithReference.Errors, error => error.Contains("must not reference", StringComparison.Ordinal));
    }

    [Fact]
    public void AmountMustBePositiveAndWithinCurrencyPrecision()
    {
        var zero = Evaluate(Request(StandardOutput, OutputSixteen, TaxPricingBasis.Exclusive, 0m, new DateOnly(2026, 2, 1), TaxAdjustmentKind.Original, null));
        var tooPrecise = Evaluate(Request(StandardOutput, OutputSixteen, TaxPricingBasis.Exclusive, 1.2345m, new DateOnly(2026, 2, 1), TaxAdjustmentKind.Original, null));

        Assert.Contains(zero.Errors, error => error.Contains("greater than zero", StringComparison.Ordinal));
        Assert.Contains(tooPrecise.Errors, error => error.Contains("business precision", StringComparison.Ordinal));
    }

    [Fact]
    public void MissingEffectiveRateFailsClosed()
    {
        var evaluation = Evaluate(Request(StandardOutput, OutputSixteen, TaxPricingBasis.Exclusive, 10.000m, new DateOnly(2025, 12, 31), TaxAdjustmentKind.Original, null));

        Assert.False(evaluation.IsValid);
        Assert.Null(evaluation.Result);
        Assert.Contains(evaluation.Errors, error => error.Contains("No active tax rate version", StringComparison.Ordinal));
    }

    [Fact]
    public void SummaryAggregatesLineRoundedAmountsByCodeAndVersion()
    {
        var lines = new[]
        {
            Calculate(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 10.000m, date: new DateOnly(2026, 7, 2)),
            Calculate(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 20.000m, date: new DateOnly(2026, 7, 3)),
            Calculate(StandardOutput, OutputHistory, TaxPricingBasis.Exclusive, 30.000m, date: new DateOnly(2026, 6, 3)),
            Calculate(
                StandardOutput,
                OutputHistory,
                TaxPricingBasis.Exclusive,
                30.000m,
                date: new DateOnly(2026, 7, 4),
                kind: TaxAdjustmentKind.Credit,
                originalDate: new DateOnly(2026, 6, 3))
        };

        var totals = TaxCalculator.Summarize(lines);

        Assert.Collection(
            totals,
            versionOne =>
            {
                Assert.Equal(1, versionOne.RateVersion);
                Assert.Equal(0m, versionOne.SignedNetAmount);
                Assert.Equal(0m, versionOne.SignedTaxAmount);
            },
            versionTwo =>
            {
                Assert.Equal(2, versionTwo.RateVersion);
                Assert.Equal(30.000m, versionTwo.SignedNetAmount);
                Assert.Equal(4.800m, versionTwo.SignedTaxAmount);
            });
    }

    private static TaxLineResult Calculate(
        TaxCodeDefinition code,
        IReadOnlyList<TaxRateVersion> versions,
        TaxPricingBasis basis,
        decimal amount,
        CurrencyDefinition? currency = null,
        DateOnly? date = null,
        TaxAdjustmentKind kind = TaxAdjustmentKind.Original,
        DateOnly? originalDate = null)
    {
        var evaluation = Evaluate(Request(
            code,
            versions,
            basis,
            amount,
            date ?? new DateOnly(2026, 9, 1),
            kind,
            originalDate,
            currency));

        Assert.True(evaluation.IsValid, string.Join(Environment.NewLine, evaluation.Errors));
        return evaluation.Result!;
    }

    private static TaxCalculationEvaluation Evaluate(TaxCalculationRequest request) =>
        TaxCalculator.Calculate(request);

    private static TaxCalculationRequest Request(
        TaxCodeDefinition code,
        IReadOnlyList<TaxRateVersion> versions,
        TaxPricingBasis basis,
        decimal amount,
        DateOnly date,
        TaxAdjustmentKind kind,
        DateOnly? originalDate,
        CurrencyDefinition? currency = null) =>
        new(code, versions, currency ?? Jod, basis, amount, date, kind, originalDate);
}
