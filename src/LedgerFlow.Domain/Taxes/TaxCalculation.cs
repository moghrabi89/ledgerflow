using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Taxes;

public sealed record TaxCalculationRequest(
    TaxCodeDefinition TaxCode,
    IReadOnlyList<TaxRateVersion> RateVersions,
    CurrencyDefinition Currency,
    TaxPricingBasis PricingBasis,
    decimal Amount,
    DateOnly TaxPointDate,
    TaxAdjustmentKind AdjustmentKind,
    DateOnly? OriginalTaxPointDate);

public sealed record TaxLineResult(
    string TaxCode,
    int RateVersion,
    decimal RatePercent,
    decimal RecoverablePercent,
    TaxTreatment Treatment,
    TaxFlowDirection Direction,
    TaxSupplyLocation SupplyLocation,
    TaxPricingBasis PricingBasis,
    TaxAdjustmentKind AdjustmentKind,
    DateOnly TaxPointDate,
    DateOnly RateDate,
    string CurrencyCode,
    decimal NetAmount,
    decimal TaxAmount,
    decimal GrossAmount,
    decimal RecoverableTaxAmount,
    decimal NonRecoverableTaxAmount,
    bool IsReportable)
{
    public int EffectSign => AdjustmentKind == TaxAdjustmentKind.Credit ? -1 : 1;

    public decimal SignedNetAmount => NetAmount * EffectSign;

    public decimal SignedTaxAmount => TaxAmount * EffectSign;

    public decimal SignedGrossAmount => GrossAmount * EffectSign;

    public decimal SignedRecoverableTaxAmount => RecoverableTaxAmount * EffectSign;

    public decimal SignedNonRecoverableTaxAmount => NonRecoverableTaxAmount * EffectSign;
}

public sealed record TaxCalculationEvaluation(
    TaxLineResult? Result,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Result is not null && Errors.Count == 0;
}

public sealed record TaxCodeTotal(
    string TaxCode,
    int RateVersion,
    string CurrencyCode,
    decimal SignedNetAmount,
    decimal SignedTaxAmount,
    decimal SignedRecoverableTaxAmount,
    decimal SignedNonRecoverableTaxAmount);

public static class TaxCalculator
{
    public static TaxCalculationEvaluation Calculate(TaxCalculationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TaxCode);
        ArgumentNullException.ThrowIfNull(request.RateVersions);
        ArgumentNullException.ThrowIfNull(request.Currency);

        var errors = ValidateRequest(request);
        if (errors.Count > 0)
        {
            return new TaxCalculationEvaluation(null, errors);
        }

        var rateDate = request.AdjustmentKind == TaxAdjustmentKind.Original
            ? request.TaxPointDate
            : request.OriginalTaxPointDate ?? request.TaxPointDate;

        var resolution = TaxRules.Resolve(request.TaxCode, request.RateVersions, rateDate);
        if (!resolution.IsResolved)
        {
            return new TaxCalculationEvaluation(null, resolution.Errors);
        }

        var version = resolution.Version!;
        var code = request.TaxCode;
        var scale = request.Currency.Scale;

        decimal netAmount;
        decimal taxAmount;
        decimal grossAmount;
        decimal recoverableTax;

        try
        {
            var rate = TaxRules.BearsTax(code.Treatment) ? version.RatePercent : 0m;

            if (request.PricingBasis == TaxPricingBasis.Exclusive)
            {
                netAmount = request.Amount;
                taxAmount = CurrencyRules.RoundMonetary(netAmount * rate / TaxRules.PercentBase, scale);
                grossAmount = netAmount + taxAmount;
            }
            else
            {
                grossAmount = request.Amount;
                taxAmount = CurrencyRules.RoundMonetary(grossAmount * rate / (TaxRules.PercentBase + rate), scale);
                netAmount = grossAmount - taxAmount;
            }

            recoverableTax = code.Direction == TaxFlowDirection.Input
                ? CurrencyRules.RoundMonetary(taxAmount * version.RecoverablePercent / TaxRules.PercentBase, scale)
                : 0m;
        }
        catch (OverflowException)
        {
            return new TaxCalculationEvaluation(
                null,
                ["Tax calculation exceeds the supported decimal range."]);
        }

        return new TaxCalculationEvaluation(
            new TaxLineResult(
                version.TaxCode,
                version.Version,
                version.RatePercent,
                version.RecoverablePercent,
                code.Treatment,
                code.Direction,
                code.SupplyLocation,
                request.PricingBasis,
                request.AdjustmentKind,
                request.TaxPointDate,
                rateDate,
                request.Currency.Code,
                netAmount,
                taxAmount,
                grossAmount,
                recoverableTax,
                taxAmount - recoverableTax,
                TaxRules.IsReportable(code.Treatment)),
            []);
    }

    public static IReadOnlyList<TaxCodeTotal> Summarize(IEnumerable<TaxLineResult> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        return lines
            .GroupBy(line => (line.TaxCode, line.RateVersion, line.CurrencyCode))
            .OrderBy(group => group.Key.TaxCode, StringComparer.Ordinal)
            .ThenBy(group => group.Key.RateVersion)
            .ThenBy(group => group.Key.CurrencyCode, StringComparer.Ordinal)
            .Select(group => new TaxCodeTotal(
                group.Key.TaxCode,
                group.Key.RateVersion,
                group.Key.CurrencyCode,
                group.Sum(line => line.SignedNetAmount),
                group.Sum(line => line.SignedTaxAmount),
                group.Sum(line => line.SignedRecoverableTaxAmount),
                group.Sum(line => line.SignedNonRecoverableTaxAmount)))
            .ToArray();
    }

    public static IReadOnlyList<string> ValidateRequest(TaxCalculationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.TaxCode);
        ArgumentNullException.ThrowIfNull(request.Currency);

        var errors = new List<string>();

        errors.AddRange(
            CurrencyRules.Validate(request.Currency)
                .Select(error => $"Tax currency: {error}"));

        if (!Enum.IsDefined(request.PricingBasis))
        {
            errors.Add("Tax pricing basis is not supported.");
        }

        if (!Enum.IsDefined(request.AdjustmentKind))
        {
            errors.Add("Tax adjustment kind is not supported.");
        }

        if (request.Amount <= 0m)
        {
            errors.Add("Taxable amount must be greater than zero; credit adjustments carry their sign through the adjustment kind.");
        }
        else if (request.Currency.Scale <= CurrencyRules.MaximumCurrencyScale &&
            !CurrencyRules.HasScale(request.Amount, request.Currency.Scale))
        {
            errors.Add("Taxable amount must not exceed the currency business precision.");
        }

        if (request.TaxPointDate == default)
        {
            errors.Add("Tax point date is required.");
        }

        if (request.AdjustmentKind == TaxAdjustmentKind.Original)
        {
            if (request.OriginalTaxPointDate is not null)
            {
                errors.Add("An original tax calculation must not reference an earlier original tax point date.");
            }
        }
        else if (request.OriginalTaxPointDate is not { } originalDate || originalDate == default)
        {
            errors.Add("Credit and debit tax adjustments must reference the original tax point date.");
        }
        else if (originalDate > request.TaxPointDate)
        {
            errors.Add("The original tax point date must not follow the adjustment tax point date.");
        }

        return errors;
    }
}
