using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests.Taxes;

public sealed class WithholdingAndCorporateTaxEngineTests
{
    [Fact]
    public void ValidateWithholdingRuleAcceptsValidRuleWithOpenOrClosedInterval()
    {
        var openEnded = new WithholdingTaxRuleInput(
            Code: "WHT-SVC-01",
            NameEn: "Professional Services Withholding",
            NameAr: "ضريبة الاقتطاع للخدمات المهنية",
            RatePercent: 5m,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            AuthorityReference: "JO-ISTD-TAX-LAWS-SYNTHETIC");

        var singleDay = openEnded with { EffectiveTo = new DateOnly(2026, 1, 1) };

        Assert.Empty(WithholdingAndCorporateTaxEngine.ValidateWithholdingRule(openEnded));
        Assert.Empty(WithholdingAndCorporateTaxEngine.ValidateWithholdingRule(singleDay));
    }

    [Fact]
    public void ValidateWithholdingRuleRejectsMissingFieldsInvalidRateAndInvertedDates()
    {
        var invalid = new WithholdingTaxRuleInput(
            Code: " ",
            NameEn: "",
            NameAr: "   ",
            RatePercent: 0m,
            EffectiveFrom: new DateOnly(2026, 6, 1),
            EffectiveTo: new DateOnly(2026, 5, 31),
            AuthorityReference: "");

        var errors = WithholdingAndCorporateTaxEngine.ValidateWithholdingRule(invalid);

        Assert.Contains(errors, error => error.Contains("code", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("English name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Arabic name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("authority reference", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("effective-to", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ValidateWithholdingRuleRejectsRateAboveOneHundredAndDefaultEffectiveFrom()
    {
        var invalid = new WithholdingTaxRuleInput(
            Code: "WHT-OVER",
            NameEn: "Over Limit",
            NameAr: "تجاوز الحد",
            RatePercent: 100.01m,
            EffectiveFrom: default,
            EffectiveTo: null,
            AuthorityReference: "JO-ISTD-TAX-LAWS-SYNTHETIC");

        var errors = WithholdingAndCorporateTaxEngine.ValidateWithholdingRule(invalid);

        Assert.Contains(errors, error => error.Contains("rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("effective-from", StringComparison.OrdinalIgnoreCase));
    }

    public static TheoryData<decimal, decimal, byte, decimal, decimal> ValidWithholdingCases => new()
    {
        { 1000.000m, 5.0m, 3, 50.000m, 950.000m },
        { 100.005m, 5.0m, 3, 5.000m, 95.005m },
        { 100.010m, 5.0m, 3, 5.000m, 95.010m },
        { 100.030m, 5.0m, 3, 5.002m, 95.028m },
        { 333.333m, 7.5m, 3, 25.000m, 308.333m },
        { 250.00m, 10.0m, 2, 25.00m, 225.00m },
        { 100.000m, 100.0m, 3, 100.000m, 0.000m }
    };

    [Theory]
    [MemberData(nameof(ValidWithholdingCases))]
    public void CalculateWithholdingRoundsToCurrencyScaleAndPreservesExactGrossInvariant(
        decimal grossAmount,
        decimal ratePercent,
        byte currencyScale,
        decimal expectedWithheld,
        decimal expectedNetPayable)
    {
        var result = WithholdingAndCorporateTaxEngine.CalculateWithholding(
            grossAmount,
            ratePercent,
            currencyScale);

        Assert.Equal(grossAmount, result.GrossAmount);
        Assert.Equal(ratePercent, result.RatePercent);
        Assert.Equal(expectedWithheld, result.WithheldAmount);
        Assert.Equal(expectedNetPayable, result.NetPayableAmount);
        Assert.Equal(result.GrossAmount, result.WithheldAmount + result.NetPayableAmount);
    }

    [Fact]
    public void CalculateWithholdingUsesMidpointToEvenRoundingForJodThreeDecimals()
    {
        // 1.005 * 10% = 0.1005 -> midpoint rounds to even 0.100
        var evenDown = WithholdingAndCorporateTaxEngine.CalculateWithholding(1.005m, 10m, 3);
        Assert.Equal(0.100m, evenDown.WithheldAmount);
        Assert.Equal(0.905m, evenDown.NetPayableAmount);
        Assert.Equal(1.005m, evenDown.WithheldAmount + evenDown.NetPayableAmount);

        // 1.015 * 10% = 0.1015 -> midpoint rounds to even 0.102
        var evenUp = WithholdingAndCorporateTaxEngine.CalculateWithholding(1.015m, 10m, 3);
        Assert.Equal(0.102m, evenUp.WithheldAmount);
        Assert.Equal(0.913m, evenUp.NetPayableAmount);
        Assert.Equal(1.015m, evenUp.WithheldAmount + evenUp.NetPayableAmount);
    }

    public static TheoryData<decimal, decimal, byte> InvalidWithholdingCases => new()
    {
        { 0m, 5m, 3 },
        { -100m, 5m, 3 },
        { 100m, 0m, 3 },
        { 100m, -5m, 3 },
        { 100m, 100.01m, 3 },
        { 100m, 5m, 7 }
    };

    [Theory]
    [MemberData(nameof(InvalidWithholdingCases))]
    public void CalculateWithholdingRejectsInvalidInputs(
        decimal grossAmount,
        decimal ratePercent,
        byte currencyScale)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateWithholding(grossAmount, ratePercent, currencyScale));
    }

    [Fact]
    public void ValidateCorporateTaxRuleAcceptsValidRuleIncludingZeroRates()
    {
        var rule = new CorporateTaxRuleInput(
            Code: "CIT-GEN-01",
            SectorName: "General Commercial",
            TaxRatePercent: 20m,
            NationalContributionRatePercent: 1m,
            LossCarryforwardLimitYears: 5,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            AuthorityReference: "JO-ISTD-TAX-LAWS-SYNTHETIC");

        var exemptSector = rule with
        {
            Code = "CIT-EXM-01",
            TaxRatePercent = 0m,
            NationalContributionRatePercent = 0m,
            LossCarryforwardLimitYears = 0,
            EffectiveTo = new DateOnly(2026, 12, 31)
        };

        Assert.Empty(WithholdingAndCorporateTaxEngine.ValidateCorporateTaxRule(rule));
        Assert.Empty(WithholdingAndCorporateTaxEngine.ValidateCorporateTaxRule(exemptSector));
    }

    [Fact]
    public void ValidateCorporateTaxRuleRejectsMissingFieldsOutOfRangeRatesNegativeCarryforwardAndInvertedDates()
    {
        var invalid = new CorporateTaxRuleInput(
            Code: "",
            SectorName: " ",
            TaxRatePercent: -1m,
            NationalContributionRatePercent: 101m,
            LossCarryforwardLimitYears: -1,
            EffectiveFrom: new DateOnly(2026, 6, 1),
            EffectiveTo: new DateOnly(2026, 5, 1),
            AuthorityReference: " ");

        var errors = WithholdingAndCorporateTaxEngine.ValidateCorporateTaxRule(invalid);

        Assert.Contains(errors, error => error.Contains("code", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("sector", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("authority reference", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("Corporate tax rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("National contribution rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("carryforward", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, error => error.Contains("effective-to", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void CalculateCorporateTaxComputesTaxableIncomeProvisionNationalContributionAndNetPayable()
    {
        var request = new CorporateTaxAssessmentRequest(
            AccountingProfitBeforeTax: 120_000.000m,
            NonDeductibleExpenses: 15_000.000m,
            TaxExemptIncome: 5_000.000m,
            PriorLossCarryforwardApplied: 10_000.000m,
            AdvanceTaxPayments: 12_000.000m,
            WithholdingTaxCredits: 3_500.000m,
            TaxRatePercent: 20m,
            NationalContributionRatePercent: 1m,
            CurrencyScale: CurrencyRules.JordanBaseCurrencyScale);

        var result = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(request);

        // TaxableIncome = 120,000 + 15,000 - 5,000 - 10,000 = 120,000
        Assert.Equal(120_000.000m, result.TaxableIncome);
        Assert.Equal(24_000.000m, result.CorporateTaxAmount);
        Assert.Equal(1_200.000m, result.NationalContributionAmount);
        Assert.Equal(25_200.000m, result.TotalTaxProvision);
        Assert.Equal(9_700.000m, result.NetTaxPayable);
    }

    [Fact]
    public void CalculateCorporateTaxRoundsTaxAndNationalContributionIndependentlyAtJodScale()
    {
        var request = new CorporateTaxAssessmentRequest(
            AccountingProfitBeforeTax: 1_000.333m,
            NonDeductibleExpenses: 0m,
            TaxExemptIncome: 0m,
            PriorLossCarryforwardApplied: 0m,
            AdvanceTaxPayments: 0m,
            WithholdingTaxCredits: 0m,
            TaxRatePercent: 14m,
            NationalContributionRatePercent: 1m,
            CurrencyScale: CurrencyRules.JordanBaseCurrencyScale);

        var result = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(request);

        // 1000.333 * 14% = 140.04662 -> 140.047
        // 1000.333 * 1%  = 10.00333  -> 10.003
        Assert.Equal(1_000.333m, result.TaxableIncome);
        Assert.Equal(140.047m, result.CorporateTaxAmount);
        Assert.Equal(10.003m, result.NationalContributionAmount);
        Assert.Equal(150.050m, result.TotalTaxProvision);
        Assert.Equal(150.050m, result.NetTaxPayable);
    }

    [Fact]
    public void CalculateCorporateTaxLossYearProducesZeroTaxProvisionAndCreditsBecomeNegativeNetPayable()
    {
        var request = new CorporateTaxAssessmentRequest(
            AccountingProfitBeforeTax: -50_000.000m,
            NonDeductibleExpenses: 5_000.000m,
            TaxExemptIncome: 0m,
            PriorLossCarryforwardApplied: 0m,
            AdvanceTaxPayments: 2_000.000m,
            WithholdingTaxCredits: 750.000m,
            TaxRatePercent: 20m,
            NationalContributionRatePercent: 1m,
            CurrencyScale: CurrencyRules.JordanBaseCurrencyScale);

        var result = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(request);

        Assert.Equal(0m, result.TaxableIncome);
        Assert.Equal(0m, result.CorporateTaxAmount);
        Assert.Equal(0m, result.NationalContributionAmount);
        Assert.Equal(0m, result.TotalTaxProvision);
        Assert.Equal(-2_750.000m, result.NetTaxPayable);
    }

    [Fact]
    public void CalculateCorporateTaxLossCarryforwardExceedingProfitFloorsTaxableIncomeAtZero()
    {
        var request = new CorporateTaxAssessmentRequest(
            AccountingProfitBeforeTax: 25_000.000m,
            NonDeductibleExpenses: 2_000.000m,
            TaxExemptIncome: 1_000.000m,
            PriorLossCarryforwardApplied: 40_000.000m,
            AdvanceTaxPayments: 0m,
            WithholdingTaxCredits: 0m,
            TaxRatePercent: 20m,
            NationalContributionRatePercent: 1m,
            CurrencyScale: CurrencyRules.JordanBaseCurrencyScale);

        var result = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(request);

        Assert.Equal(0m, result.TaxableIncome);
        Assert.Equal(0m, result.CorporateTaxAmount);
        Assert.Equal(0m, result.NationalContributionAmount);
        Assert.Equal(0m, result.TotalTaxProvision);
        Assert.Equal(0m, result.NetTaxPayable);
    }

    [Fact]
    public void CalculateCorporateTaxRejectsNullAndInvalidNumericInputs()
    {
        Assert.Throws<ArgumentNullException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(null!));

        var valid = new CorporateTaxAssessmentRequest(
            AccountingProfitBeforeTax: 10_000m,
            NonDeductibleExpenses: 0m,
            TaxExemptIncome: 0m,
            PriorLossCarryforwardApplied: 0m,
            AdvanceTaxPayments: 0m,
            WithholdingTaxCredits: 0m,
            TaxRatePercent: 20m,
            NationalContributionRatePercent: 1m,
            CurrencyScale: 3);

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { NonDeductibleExpenses = -1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { TaxExemptIncome = -1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { PriorLossCarryforwardApplied = -1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { AdvanceTaxPayments = -1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { WithholdingTaxCredits = -1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { TaxRatePercent = -0.1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { TaxRatePercent = 100.1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { NationalContributionRatePercent = -0.1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { NationalContributionRatePercent = 100.1m }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            WithholdingAndCorporateTaxEngine.CalculateCorporateTax(valid with { CurrencyScale = 7 }));
    }

    [Fact]
    public void LifecycleStatusEnumsHaveGovernedByteValues()
    {
        Assert.Equal((byte)1, (byte)WithholdingTaxTransactionStatus.Posted);
        Assert.Equal((byte)2, (byte)WithholdingTaxTransactionStatus.Reversed);
        Assert.Equal((byte)3, (byte)WithholdingTaxTransactionStatus.Remitted);

        Assert.Equal((byte)1, (byte)CorporateTaxProvisionStatus.Draft);
        Assert.Equal((byte)2, (byte)CorporateTaxProvisionStatus.Posted);
        Assert.Equal((byte)3, (byte)CorporateTaxProvisionStatus.Reversed);
        Assert.Equal((byte)4, (byte)CorporateTaxProvisionStatus.Filed);
    }
}
