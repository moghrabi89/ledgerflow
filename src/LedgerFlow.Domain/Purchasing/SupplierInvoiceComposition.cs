using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Purchasing;

public enum SupplierDocumentKind : byte
{
    Invoice = 1,
    SupplementaryInvoice = 2,
    CreditNote = 3
}

public enum PurchaseSettlementTerms : byte
{
    Credit = 1,
    Cash = 2
}

public sealed record SupplierInvoiceDefinition(
    long CompanyId,
    long SupplierPartyId,
    PartyType SupplierPartyType,
    SupplierDocumentKind Kind,
    PurchaseSettlementTerms Settlement,
    string SupplierInvoiceNumber,
    DateOnly InvoiceDate,
    DateOnly? OriginalInvoiceDate,
    int PaymentTermsNetDays,
    long SettlementAccountId,
    TaxPricingBasis PricingBasis,
    CurrencyDefinition Currency,
    IReadOnlyList<TaxDocumentLineDefinition> Lines);

public sealed record SupplierInvoiceComposition(
    TaxDocumentComposition Posting,
    DateOnly DueDate,
    SupplierInvoiceIdentity Identity);

public sealed record SupplierInvoiceEvaluation(
    SupplierInvoiceComposition? Composition,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Composition is not null && Errors.Count == 0;
}

public static class SupplierInvoiceComposer
{
    public static TaxAdjustmentKind AdjustmentKind(SupplierDocumentKind kind) => kind switch
    {
        SupplierDocumentKind.Invoice => TaxAdjustmentKind.Original,
        SupplierDocumentKind.SupplementaryInvoice => TaxAdjustmentKind.Debit,
        SupplierDocumentKind.CreditNote => TaxAdjustmentKind.Credit,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Supplier document kind is not supported.")
    };

    public static SupplierInvoiceEvaluation Compose(SupplierInvoiceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Currency);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();

        if (definition.CompanyId <= 0)
        {
            errors.Add("Company is required.");
        }

        if (definition.SupplierPartyId <= 0)
        {
            errors.Add("A supplier Party is required.");
        }

        if (!SupplierPurchasingRules.IsSupplierRole(definition.SupplierPartyType))
        {
            errors.Add("The Party must be a Supplier or Both to issue a supplier document.");
        }

        if (!Enum.IsDefined(definition.Kind))
        {
            errors.Add("Supplier document kind is invalid.");
        }

        if (!Enum.IsDefined(definition.Settlement))
        {
            errors.Add("Purchase settlement terms are invalid.");
        }

        if (definition.Kind == SupplierDocumentKind.CreditNote && definition.Settlement == PurchaseSettlementTerms.Cash)
        {
            errors.Add("A supplier credit note reduces the payable and cannot use cash settlement terms.");
        }

        var number = definition.SupplierInvoiceNumber?.Trim() ?? string.Empty;
        if (number.Length > SupplierInvoiceIdentityRules.MaximumNumberLength ||
            SupplierInvoiceIdentityRules.NormalizeNumber(number).Length == 0)
        {
            errors.Add($"Supplier invoice number is required, contains letters or digits and does not exceed {SupplierInvoiceIdentityRules.MaximumNumberLength} characters.");
        }

        if (definition.InvoiceDate == default)
        {
            errors.Add("Invoice date is required.");
        }

        if (!SupplierPurchasingRules.IsValidPaymentTerms(definition.PaymentTermsNetDays))
        {
            errors.Add($"Payment terms must be between 0 and {SupplierPurchasingRules.MaximumPaymentTermsDays} days.");
        }

        if (definition.SettlementAccountId <= 0)
        {
            errors.Add("A payable control account (credit) or cash/bank account (cash) is required.");
        }

        if (errors.Count > 0)
        {
            return new SupplierInvoiceEvaluation(null, errors);
        }

        var counterpartyPartyId = definition.Settlement == PurchaseSettlementTerms.Credit
            ? definition.SupplierPartyId
            : (long?)null;

        var tax = TaxDocumentComposer.Compose(new TaxDocumentDefinition(
            TaxFlowDirection.Input,
            AdjustmentKind(definition.Kind),
            definition.PricingBasis,
            definition.InvoiceDate,
            definition.OriginalInvoiceDate,
            definition.Currency,
            definition.SettlementAccountId,
            counterpartyPartyId,
            definition.Lines));

        if (!tax.IsValid)
        {
            return new SupplierInvoiceEvaluation(null, tax.Errors);
        }

        var composition = tax.Composition!;
        var dueDate = definition.Settlement == PurchaseSettlementTerms.Cash
            ? definition.InvoiceDate
            : SupplierPurchasingRules.DueDate(definition.InvoiceDate, definition.PaymentTermsNetDays);

        var identity = new SupplierInvoiceIdentity(
            definition.SupplierPartyId,
            SupplierInvoiceIdentityRules.NormalizeNumber(number),
            SupplierInvoiceIdentityRules.Fingerprint(
                definition.CompanyId,
                definition.SupplierPartyId,
                number,
                definition.InvoiceDate,
                definition.Currency.Code,
                composition.GrossAmount));

        return new SupplierInvoiceEvaluation(
            new SupplierInvoiceComposition(composition, dueDate, identity),
            []);
    }
}
