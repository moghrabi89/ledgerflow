using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Taxes;

public enum WithholdingTaxTransactionStatus : byte
{
    Posted = 1,
    Reversed = 2,
    Remitted = 3
}

public enum CorporateTaxProvisionStatus : byte
{
    Draft = 1,
    Posted = 2,
    Reversed = 3,
    Filed = 4
}

public sealed record WithholdingTaxRuleInput(
    string Code,
    string NameEn,
    string NameAr,
    decimal RatePercent,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference);

public sealed record WithholdingTaxCalculationResult(
    decimal GrossAmount,
    decimal RatePercent,
    decimal WithheldAmount,
    decimal NetPayableAmount);

public sealed record CorporateTaxRuleInput(
    string Code,
    string SectorName,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    int LossCarryforwardLimitYears,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    string AuthorityReference);

public sealed record CorporateTaxAssessmentRequest(
    decimal AccountingProfitBeforeTax,
    decimal NonDeductibleExpenses,
    decimal TaxExemptIncome,
    decimal PriorLossCarryforwardApplied,
    decimal AdvanceTaxPayments,
    decimal WithholdingTaxCredits,
    decimal TaxRatePercent,
    decimal NationalContributionRatePercent,
    byte CurrencyScale);

public sealed record CorporateTaxAssessmentResult(
    decimal TaxableIncome,
    decimal CorporateTaxAmount,
    decimal NationalContributionAmount,
    decimal TotalTaxProvision,
    decimal NetTaxPayable);

public static class WithholdingAndCorporateTaxEngine
{
    private const decimal PercentBase = 100m;

    public static IReadOnlyList<string> ValidateWithholdingRule(WithholdingTaxRuleInput rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(rule.Code))
        {
            errors.Add("Withholding tax rule code is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.NameEn))
        {
            errors.Add("Withholding tax rule English name is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.NameAr))
        {
            errors.Add("Withholding tax rule Arabic name is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.AuthorityReference))
        {
            errors.Add("Withholding tax authority reference is required.");
        }

        if (rule.RatePercent <= 0m || rule.RatePercent > PercentBase)
        {
            errors.Add("Withholding tax rate must be greater than 0 and not exceed 100 percent.");
        }

        if (rule.EffectiveFrom == default)
        {
            errors.Add("Withholding tax rule effective-from date is required.");
        }
        else if (rule.EffectiveTo is { } effectiveTo && effectiveTo < rule.EffectiveFrom)
        {
            errors.Add("Withholding tax rule effective-to date must not precede its effective-from date.");
        }

        return errors;
    }

    public static WithholdingTaxCalculationResult CalculateWithholding(
        decimal grossAmount,
        decimal ratePercent,
        byte currencyScale)
    {
        if (grossAmount <= 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(grossAmount),
                grossAmount,
                "Gross amount must be greater than zero.");
        }

        if (ratePercent <= 0m || ratePercent > PercentBase)
        {
            throw new ArgumentOutOfRangeException(
                nameof(ratePercent),
                ratePercent,
                "Withholding tax rate must be greater than 0 and not exceed 100 percent.");
        }

        if (currencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currencyScale),
                currencyScale,
                $"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        var withheldAmount = CurrencyRules.RoundMonetary(
            grossAmount * ratePercent / PercentBase,
            currencyScale);
        var netPayableAmount = grossAmount - withheldAmount;

        return new WithholdingTaxCalculationResult(
            grossAmount,
            ratePercent,
            withheldAmount,
            netPayableAmount);
    }

    public static IReadOnlyList<string> ValidateCorporateTaxRule(CorporateTaxRuleInput rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(rule.Code))
        {
            errors.Add("Corporate tax rule code is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.SectorName))
        {
            errors.Add("Corporate tax sector name is required.");
        }

        if (string.IsNullOrWhiteSpace(rule.AuthorityReference))
        {
            errors.Add("Corporate tax authority reference is required.");
        }

        if (rule.TaxRatePercent < 0m || rule.TaxRatePercent > PercentBase)
        {
            errors.Add("Corporate tax rate must be between 0 and 100 percent.");
        }

        if (rule.NationalContributionRatePercent < 0m || rule.NationalContributionRatePercent > PercentBase)
        {
            errors.Add("National contribution rate must be between 0 and 100 percent.");
        }

        if (rule.LossCarryforwardLimitYears < 0)
        {
            errors.Add("Loss carryforward limit years must be zero or greater.");
        }

        if (rule.EffectiveFrom == default)
        {
            errors.Add("Corporate tax rule effective-from date is required.");
        }
        else if (rule.EffectiveTo is { } effectiveTo && effectiveTo < rule.EffectiveFrom)
        {
            errors.Add("Corporate tax rule effective-to date must not precede its effective-from date.");
        }

        return errors;
    }

    public static CorporateTaxAssessmentResult CalculateCorporateTax(
        CorporateTaxAssessmentRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.NonDeductibleExpenses < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.NonDeductibleExpenses,
                "Non-deductible expenses cannot be negative.");
        }

        if (request.TaxExemptIncome < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.TaxExemptIncome,
                "Tax-exempt income cannot be negative.");
        }

        if (request.PriorLossCarryforwardApplied < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.PriorLossCarryforwardApplied,
                "Prior loss carryforward applied cannot be negative.");
        }

        if (request.AdvanceTaxPayments < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.AdvanceTaxPayments,
                "Advance tax payments cannot be negative.");
        }

        if (request.WithholdingTaxCredits < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.WithholdingTaxCredits,
                "Withholding tax credits cannot be negative.");
        }

        if (request.TaxRatePercent < 0m || request.TaxRatePercent > PercentBase)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.TaxRatePercent,
                "Corporate tax rate must be between 0 and 100 percent.");
        }

        if (request.NationalContributionRatePercent < 0m || request.NationalContributionRatePercent > PercentBase)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.NationalContributionRatePercent,
                "National contribution rate must be between 0 and 100 percent.");
        }

        if (request.CurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.CurrencyScale,
                $"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        var taxableIncome = Math.Max(
            0m,
            request.AccountingProfitBeforeTax
            + request.NonDeductibleExpenses
            - request.TaxExemptIncome
            - request.PriorLossCarryforwardApplied);

        var corporateTaxAmount = CurrencyRules.RoundMonetary(
            taxableIncome * request.TaxRatePercent / PercentBase,
            request.CurrencyScale);

        var nationalContributionAmount = CurrencyRules.RoundMonetary(
            taxableIncome * request.NationalContributionRatePercent / PercentBase,
            request.CurrencyScale);

        var totalTaxProvision = corporateTaxAmount + nationalContributionAmount;
        var netTaxPayable = totalTaxProvision - request.AdvanceTaxPayments - request.WithholdingTaxCredits;

        return new CorporateTaxAssessmentResult(
            taxableIncome,
            corporateTaxAmount,
            nationalContributionAmount,
            totalTaxProvision,
            netTaxPayable);
    }
}
