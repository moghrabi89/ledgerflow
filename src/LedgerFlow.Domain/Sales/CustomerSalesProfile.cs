using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Domain.Sales;

public enum CustomerOrigin : byte
{
    Local = 1,
    International = 2
}

public enum CustomerCreditPolicy : byte
{
    Advisory = 1,
    EnforceBlock = 2
}

public sealed record CustomerSalesProfile(
    PartyType PartyType,
    CustomerOrigin Origin,
    string DefaultCurrencyCode,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    CustomerCreditPolicy CreditPolicy);

public sealed record CreditLimitEvaluation(
    decimal CurrentExposure,
    decimal DocumentAmount,
    decimal ProjectedExposure,
    decimal? CreditLimit,
    CustomerCreditPolicy Policy,
    bool IsExceeded,
    bool IsBlocked,
    decimal ExcessAmount);

public static class CustomerSalesProfileRules
{
    public const int MaximumPaymentTermsDays = 365;

    public static bool IsCustomerRole(PartyType partyType) =>
        partyType is PartyType.Customer or PartyType.Both;

    public static bool IsValidPaymentTerms(int netPaymentTermsDays) =>
        netPaymentTermsDays >= 0 && netPaymentTermsDays <= MaximumPaymentTermsDays;

    public static IReadOnlyList<string> Validate(CustomerSalesProfile profile, byte currencyScale)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var errors = new List<string>();

        if (!IsCustomerRole(profile.PartyType))
        {
            errors.Add("A sales profile requires a Customer or Both Party.");
        }

        if (!Enum.IsDefined(profile.Origin))
        {
            errors.Add("Customer origin is invalid.");
        }

        if (!CurrencyRules.IsCanonicalCurrencyCode(profile.DefaultCurrencyCode))
        {
            errors.Add("Default currency code must contain exactly three uppercase ASCII letters.");
        }

        if (!IsValidPaymentTerms(profile.NetPaymentTermsDays))
        {
            errors.Add($"Payment terms must be between 0 and {MaximumPaymentTermsDays} days.");
        }

        if (profile.CreditLimit is { } limit &&
            (limit < 0m || currencyScale > CurrencyRules.MaximumCurrencyScale || !CurrencyRules.HasScale(limit, currencyScale)))
        {
            errors.Add("Credit limit must not be negative and must respect the currency precision.");
        }

        if (!Enum.IsDefined(profile.CreditPolicy))
        {
            errors.Add("Customer credit policy is invalid.");
        }

        return errors;
    }

    public static DateOnly DueDate(
        DateOnly invoiceDate,
        int netPaymentTermsDays,
        CustomerDocumentSettlement settlement = CustomerDocumentSettlement.Credit)
    {
        if (!Enum.IsDefined(settlement))
        {
            throw new ArgumentOutOfRangeException(
                nameof(settlement),
                settlement,
                "Customer document settlement is not supported.");
        }

        if (!IsValidPaymentTerms(netPaymentTermsDays))
        {
            throw new ArgumentOutOfRangeException(
                nameof(netPaymentTermsDays),
                netPaymentTermsDays,
                $"Payment terms must be between 0 and {MaximumPaymentTermsDays} days.");
        }

        return settlement == CustomerDocumentSettlement.Cash
            ? invoiceDate
            : invoiceDate.AddDays(netPaymentTermsDays);
    }

    public static CreditLimitEvaluation EvaluateCreditLimit(
        decimal currentExposure,
        decimal documentAmount,
        decimal? creditLimit,
        CustomerCreditPolicy policy,
        int currencyScale)
    {
        if (!Enum.IsDefined(policy))
        {
            throw new ArgumentOutOfRangeException(
                nameof(policy),
                policy,
                "Customer credit policy is not supported.");
        }

        if (currencyScale is < 0 or > CurrencyRules.MaximumCurrencyScale)
        {
            throw new ArgumentOutOfRangeException(
                nameof(currencyScale),
                currencyScale,
                $"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (documentAmount < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(documentAmount),
                documentAmount,
                "Document amount must not be negative.");
        }

        if (creditLimit is < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(creditLimit),
                creditLimit,
                "Credit limit must not be negative.");
        }

        var scale = (byte)currencyScale;
        var roundedExposure = CurrencyRules.RoundMonetary(currentExposure, scale);
        var roundedDocumentAmount = CurrencyRules.RoundMonetary(documentAmount, scale);
        var projectedExposure = CurrencyRules.RoundMonetary(roundedExposure + roundedDocumentAmount, scale);

        if (creditLimit is not { } limit)
        {
            return new CreditLimitEvaluation(
                roundedExposure,
                roundedDocumentAmount,
                projectedExposure,
                null,
                policy,
                false,
                false,
                0m);
        }

        var roundedLimit = CurrencyRules.RoundMonetary(limit, scale);
        var isExceeded = projectedExposure > roundedLimit;
        var isBlocked = isExceeded && policy == CustomerCreditPolicy.EnforceBlock;
        var excessAmount = isExceeded ? projectedExposure - roundedLimit : 0m;

        return new CreditLimitEvaluation(
            roundedExposure,
            roundedDocumentAmount,
            projectedExposure,
            roundedLimit,
            policy,
            isExceeded,
            isBlocked,
            excessAmount);
    }
}
