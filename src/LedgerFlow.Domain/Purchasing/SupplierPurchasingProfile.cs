using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;

namespace LedgerFlow.Domain.Purchasing;

public enum SupplierOrigin : byte
{
    Local = 1,
    International = 2
}

public enum PurchaseMatchingMode : byte
{
    NotRequired = 1,
    TwoWay = 2,
    ThreeWay = 3
}

public sealed record SupplierPurchasingProfile(
    PartyType PartyType,
    SupplierOrigin Origin,
    string DefaultCurrencyCode,
    int PaymentTermsNetDays,
    decimal? CreditLimit,
    PurchaseMatchingMode DefaultMatchingMode,
    PurchaseMatchTolerance Tolerance);

public static class SupplierPurchasingRules
{
    public const int MaximumPaymentTermsDays = 365;

    public static bool IsSupplierRole(PartyType partyType) =>
        partyType is PartyType.Supplier or PartyType.Both;

    public static IReadOnlyList<string> Validate(SupplierPurchasingProfile profile, byte currencyScale)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(profile.Tolerance);

        var errors = new List<string>();

        if (!IsSupplierRole(profile.PartyType))
        {
            errors.Add("A purchasing profile requires a Supplier or Both Party.");
        }

        if (!Enum.IsDefined(profile.Origin))
        {
            errors.Add("Supplier origin is invalid.");
        }

        if (!CurrencyRules.IsCanonicalCurrencyCode(profile.DefaultCurrencyCode))
        {
            errors.Add("Default currency code must contain exactly three uppercase ASCII letters.");
        }

        if (!IsValidPaymentTerms(profile.PaymentTermsNetDays))
        {
            errors.Add($"Payment terms must be between 0 and {MaximumPaymentTermsDays} days.");
        }

        if (profile.CreditLimit is { } limit &&
            (limit < 0m || currencyScale > CurrencyRules.MaximumCurrencyScale || !CurrencyRules.HasScale(limit, currencyScale)))
        {
            errors.Add("Credit limit must not be negative and must respect the currency precision.");
        }

        if (!Enum.IsDefined(profile.DefaultMatchingMode))
        {
            errors.Add("Default matching mode is invalid.");
        }

        errors.AddRange(PurchaseMatching.Validate(profile.Tolerance));
        return errors;
    }

    public static bool IsValidPaymentTerms(int netDays) =>
        netDays >= 0 && netDays <= MaximumPaymentTermsDays;

    public static DateOnly DueDate(DateOnly invoiceDate, int paymentTermsNetDays)
    {
        if (!IsValidPaymentTerms(paymentTermsNetDays))
        {
            throw new ArgumentOutOfRangeException(
                nameof(paymentTermsNetDays),
                paymentTermsNetDays,
                $"Payment terms must be between 0 and {MaximumPaymentTermsDays} days.");
        }

        return invoiceDate.AddDays(paymentTermsNetDays);
    }
}
