using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Sales;

public sealed record CustomerInvoiceDefinition(
    long CompanyId,
    long CustomerPartyId,
    PartyType CustomerPartyType,
    CustomerDocumentKind Kind,
    CustomerDocumentSettlement Settlement,
    string DocumentNumber,
    DateOnly DocumentDate,
    DateOnly? OriginalInvoiceDate,
    int NetPaymentTermsDays,
    long SettlementAccountId,
    TaxPricingBasis PricingBasis,
    CurrencyDefinition Currency,
    IReadOnlyList<TaxDocumentLineDefinition> Lines);

public sealed record CustomerInvoiceComposition(
    TaxDocumentComposition Posting,
    DateOnly DueDate,
    CustomerDocumentIdentity Identity);

public sealed record CustomerInvoiceEvaluation(
    CustomerInvoiceComposition? Composition,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Composition is not null && Errors.Count == 0;
}

public static class CustomerInvoiceComposer
{
    public const string CashCreditNoteForbiddenCode = "CUSTOMER_DOCUMENT_CASH_CREDIT_NOTE_FORBIDDEN";

    public static TaxAdjustmentKind AdjustmentKind(CustomerDocumentKind kind) => kind switch
    {
        CustomerDocumentKind.Invoice => TaxAdjustmentKind.Original,
        CustomerDocumentKind.SupplementaryInvoice => TaxAdjustmentKind.Debit,
        CustomerDocumentKind.DebitNote => TaxAdjustmentKind.Debit,
        CustomerDocumentKind.CreditNote => TaxAdjustmentKind.Credit,
        CustomerDocumentKind.SalesReturn => TaxAdjustmentKind.Credit,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Customer document kind is not supported.")
    };

    public static CustomerInvoiceEvaluation Compose(CustomerInvoiceDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Currency);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();

        if (definition.CompanyId <= 0)
        {
            errors.Add("Company is required.");
        }

        if (definition.CustomerPartyId <= 0)
        {
            errors.Add("A customer Party is required.");
        }

        if (!CustomerSalesProfileRules.IsCustomerRole(definition.CustomerPartyType))
        {
            errors.Add("The Party must be a Customer or Both to issue a customer document.");
        }

        if (!Enum.IsDefined(definition.Kind))
        {
            errors.Add("Customer document kind is invalid.");
        }

        if (!Enum.IsDefined(definition.Settlement))
        {
            errors.Add("Customer document settlement terms are invalid.");
        }

        if (definition.Kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn &&
            definition.Settlement == CustomerDocumentSettlement.Cash)
        {
            errors.Add(
                $"{CashCreditNoteForbiddenCode}: A customer credit note or sales return reduces the receivable and cannot use cash settlement terms.");
        }

        var number = definition.DocumentNumber?.Trim() ?? string.Empty;
        if (number.Length > CustomerDocumentIdentityRules.MaximumNumberLength ||
            CustomerDocumentIdentityRules.NormalizeNumber(number).Length == 0)
        {
            errors.Add(
                $"Customer document number is required and must not exceed {CustomerDocumentIdentityRules.MaximumNumberLength} characters.");
        }

        if (definition.DocumentDate == default)
        {
            errors.Add("Document date is required.");
        }

        if (!CustomerSalesProfileRules.IsValidPaymentTerms(definition.NetPaymentTermsDays))
        {
            errors.Add($"Payment terms must be between 0 and {CustomerSalesProfileRules.MaximumPaymentTermsDays} days.");
        }

        if (definition.SettlementAccountId <= 0)
        {
            errors.Add("A receivable control account (credit) or cash/bank account (cash) is required.");
        }

        if (errors.Count > 0)
        {
            return new CustomerInvoiceEvaluation(null, errors);
        }

        var counterpartyPartyId = definition.Settlement == CustomerDocumentSettlement.Credit
            ? definition.CustomerPartyId
            : (long?)null;

        var tax = TaxDocumentComposer.Compose(new TaxDocumentDefinition(
            TaxFlowDirection.Output,
            AdjustmentKind(definition.Kind),
            definition.PricingBasis,
            definition.DocumentDate,
            definition.OriginalInvoiceDate,
            definition.Currency,
            definition.SettlementAccountId,
            counterpartyPartyId,
            definition.Lines));

        if (!tax.IsValid)
        {
            return new CustomerInvoiceEvaluation(null, tax.Errors);
        }

        var composition = tax.Composition!;
        var dueDate = CustomerSalesProfileRules.DueDate(
            definition.DocumentDate,
            definition.NetPaymentTermsDays,
            definition.Settlement);

        var identity = new CustomerDocumentIdentity(
            definition.CustomerPartyId,
            definition.Kind,
            CustomerDocumentIdentityRules.NormalizeNumber(number),
            CustomerDocumentIdentityRules.Fingerprint(
                definition.CompanyId,
                definition.CustomerPartyId,
                definition.Kind,
                number,
                definition.DocumentDate,
                definition.Currency.Code,
                composition.GrossAmount));

        return new CustomerInvoiceEvaluation(
            new CustomerInvoiceComposition(composition, dueDate, identity),
            []);
    }
}
