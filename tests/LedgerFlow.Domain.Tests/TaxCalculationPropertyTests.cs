using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxCalculationPropertyTests
{
    private const int GeneratedCaseCount = 512;

    private static readonly CurrencyDefinition Jod = new("JOD", 3);

    private static readonly TaxCodeDefinition GeneratedInput = new(
        "IN-GEN",
        TaxFlowDirection.Input,
        TaxTreatment.Standard,
        TaxSupplyLocation.Domestic);

    [Fact]
    public void GeneratedTaxLinesPreserveNetPlusTaxEqualsGrossAndRecoverableSplit()
    {
        var random = new Random(0x7A71);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var version = new TaxRateVersion(
                GeneratedInput.Code,
                1,
                new DateOnly(2026, 1, 1),
                null,
                NextPercent(random, allowZero: false),
                NextPercent(random, allowZero: true),
                TaxRuleVersionStatus.Active,
                "Synthetic generated authority",
                null);
            var basis = random.Next(2) == 0 ? TaxPricingBasis.Exclusive : TaxPricingBasis.Inclusive;
            var amount = NextJodAmount(random);

            var evaluation = TaxCalculator.Calculate(new TaxCalculationRequest(
                GeneratedInput,
                [version],
                Jod,
                basis,
                amount,
                new DateOnly(2026, 3, 1),
                TaxAdjustmentKind.Original,
                null));

            Assert.True(evaluation.IsValid, string.Join(Environment.NewLine, evaluation.Errors));
            var line = evaluation.Result!;

            Assert.Equal(line.GrossAmount, line.NetAmount + line.TaxAmount);
            Assert.Equal(amount, basis == TaxPricingBasis.Exclusive ? line.NetAmount : line.GrossAmount);
            Assert.True(line.TaxAmount >= 0m);
            Assert.True(line.NetAmount >= 0m);
            Assert.Equal(line.TaxAmount, line.RecoverableTaxAmount + line.NonRecoverableTaxAmount);
            Assert.True(line.RecoverableTaxAmount >= 0m);
            Assert.True(line.NonRecoverableTaxAmount >= 0m);
            Assert.True(CurrencyRules.HasScale(line.TaxAmount, Jod.Scale));
            Assert.True(CurrencyRules.HasScale(line.NetAmount, Jod.Scale));
            Assert.True(CurrencyRules.HasScale(line.RecoverableTaxAmount, Jod.Scale));

            var unroundedTax = line.NetAmount * version.RatePercent / TaxRules.PercentBase;
            var tolerance = (0.0005m * (1m + (version.RatePercent / TaxRules.PercentBase))) + 0.0000001m;
            Assert.True(
                Math.Abs(line.TaxAmount - unroundedTax) <= tolerance,
                $"Tax {line.TaxAmount} drifted from the governed rate result {unroundedTax}.");
        }
    }

    [Fact]
    public void GeneratedCreditAdjustmentsExactlyOpposeTheirOriginalEffect()
    {
        var random = new Random(0x7AC0);
        var history = new[]
        {
            new TaxRateVersion(GeneratedInput.Code, 1, new DateOnly(2026, 1, 1), new DateOnly(2026, 6, 30), 10m, 100m, TaxRuleVersionStatus.Active, "Synthetic generated authority", null),
            new TaxRateVersion(GeneratedInput.Code, 2, new DateOnly(2026, 7, 1), null, 16m, 50m, TaxRuleVersionStatus.Active, "Synthetic generated authority", null)
        };

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var basis = random.Next(2) == 0 ? TaxPricingBasis.Exclusive : TaxPricingBasis.Inclusive;
            var amount = NextJodAmount(random);
            var originalDate = new DateOnly(2026, 1, 1).AddDays(random.Next(0, 365));
            var adjustmentDate = originalDate.AddDays(random.Next(0, 120));

            var original = TaxCalculator.Calculate(new TaxCalculationRequest(
                GeneratedInput, history, Jod, basis, amount, originalDate, TaxAdjustmentKind.Original, null));
            var credit = TaxCalculator.Calculate(new TaxCalculationRequest(
                GeneratedInput, history, Jod, basis, amount, adjustmentDate, TaxAdjustmentKind.Credit, originalDate));

            Assert.True(original.IsValid, string.Join(Environment.NewLine, original.Errors));
            Assert.True(credit.IsValid, string.Join(Environment.NewLine, credit.Errors));

            var summary = TaxCalculator.Summarize([original.Result!, credit.Result!]);

            var total = Assert.Single(summary);
            Assert.Equal(original.Result!.RateVersion, credit.Result!.RateVersion);
            Assert.Equal(0m, total.SignedNetAmount);
            Assert.Equal(0m, total.SignedTaxAmount);
            Assert.Equal(0m, total.SignedRecoverableTaxAmount);
            Assert.Equal(0m, total.SignedNonRecoverableTaxAmount);
        }
    }

    private static decimal NextJodAmount(Random random) =>
        random.Next(1, 100_000_000) / 1000m;

    private static decimal NextPercent(Random random, bool allowZero) =>
        random.Next(allowZero ? 0 : 1, 1_000_001) / 10_000m;
}
