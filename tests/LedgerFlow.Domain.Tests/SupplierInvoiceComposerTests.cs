using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierInvoiceComposerTests
{
    private const long Payable = 600;
    private const long Cash = 900;
    private const long Expense = 400;
    private const long InputTax = 500;
    private const long Supplier = 7;

    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly DateOnly InvoiceDate = new(2026, 12, 1);
    private static readonly TaxCodeDefinition StandardInput = new("IN-STD", TaxFlowDirection.Input, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxCodeDefinition StandardOutput = new("OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxRateVersion[] InputHalfRecoverable = [TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 50m, code: "IN-STD")];

    private static SupplierInvoiceDefinition Invoice(
        decimal amount = 100.000m,
        SupplierDocumentKind kind = SupplierDocumentKind.Invoice,
        PurchaseSettlementTerms settlement = PurchaseSettlementTerms.Credit,
        DateOnly? originalDate = null,
        PartyType partyType = PartyType.Supplier,
        string number = "INV-1",
        int netDays = 30) =>
        new(
            1,
            Supplier,
            partyType,
            kind,
            settlement,
            number,
            kind == SupplierDocumentKind.Invoice ? InvoiceDate : InvoiceDate.AddDays(9),
            originalDate,
            netDays,
            settlement == PurchaseSettlementTerms.Credit ? Payable : Cash,
            TaxPricingBasis.Exclusive,
            Jod,
            [new TaxDocumentLineDefinition(1, Expense, StandardInput, InputHalfRecoverable, InputTax, amount, "Office supplies")]);

    [Fact]
    public void CreditInvoiceCreditsThePayableControlWithTheSupplierPartyThroughTheSharedTaxComposer()
    {
        var evaluation = SupplierInvoiceComposer.Compose(Invoice());

        Assert.True(evaluation.IsValid);
        var composition = evaluation.Composition!;
        Assert.Collection(
            composition.Posting.JournalLines,
            payable =>
            {
                Assert.Equal(TaxJournalLineRole.Counterparty, payable.Role);
                Assert.Equal(Payable, payable.AccountId);
                Assert.Equal((long?)Supplier, payable.PartyId);
                Assert.Equal(116.000m, payable.Credit);
                Assert.Equal(0m, payable.Debit);
            },
            expense =>
            {
                Assert.Equal(Expense, expense.AccountId);
                Assert.Equal(108.000m, expense.Debit);
            },
            tax =>
            {
                Assert.Equal(InputTax, tax.AccountId);
                Assert.Equal(8.000m, tax.Debit);
            });
        Assert.Equal(116.000m, composition.Posting.TotalDebit);
        Assert.Equal(116.000m, composition.Posting.TotalCredit);
        Assert.Equal(new DateOnly(2026, 12, 31), composition.DueDate);
        Assert.Equal("INV1", composition.Identity.NormalizedNumber);
        Assert.Equal(
            SupplierInvoiceIdentityRules.Fingerprint(1, Supplier, "INV-1", InvoiceDate, "JOD", 116.000m),
            composition.Identity.Fingerprint);
    }

    [Fact]
    public void CashPurchaseCreditsCashWithoutAPayablePartyAndIsDueImmediately()
    {
        var composition = SupplierInvoiceComposer.Compose(Invoice(settlement: PurchaseSettlementTerms.Cash)).Composition!;

        var counterparty = composition.Posting.JournalLines[0];
        Assert.Equal(Cash, counterparty.AccountId);
        Assert.Null(counterparty.PartyId);
        Assert.Equal(116.000m, counterparty.Credit);
        Assert.Equal(InvoiceDate, composition.DueDate);
    }

    [Fact]
    public void CreditNoteReversesEveryPostingSideAtTheOriginalRate()
    {
        var evaluation = SupplierInvoiceComposer.Compose(Invoice(
            amount: 50.000m,
            kind: SupplierDocumentKind.CreditNote,
            originalDate: InvoiceDate,
            number: "CN-1"));

        Assert.True(evaluation.IsValid);
        var lines = evaluation.Composition!.Posting.JournalLines;
        Assert.Equal(58.000m, lines[0].Debit);
        Assert.Equal((long?)Supplier, lines[0].PartyId);
        Assert.Equal(54.000m, lines[1].Credit);
        Assert.Equal(4.000m, lines[2].Credit);
    }

    [Fact]
    public void SupplementaryInvoiceIncreasesThePayable()
    {
        var evaluation = SupplierInvoiceComposer.Compose(Invoice(
            amount: 10.000m,
            kind: SupplierDocumentKind.SupplementaryInvoice,
            originalDate: InvoiceDate,
            number: "INV-1A"));

        Assert.True(evaluation.IsValid);
        Assert.Equal(11.600m, evaluation.Composition!.Posting.JournalLines[0].Credit);
    }

    [Fact]
    public void CompositionFailsClosedOnRoleNumberTermsSettlementAndTaxErrors()
    {
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(partyType: PartyType.Customer)).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(number: " -/ ")).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(netDays: 366)).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(
            kind: SupplierDocumentKind.CreditNote,
            settlement: PurchaseSettlementTerms.Cash,
            originalDate: InvoiceDate)).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(kind: SupplierDocumentKind.CreditNote)).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice(originalDate: InvoiceDate)).IsValid);
        Assert.False(SupplierInvoiceComposer.Compose(Invoice() with { SettlementAccountId = 0 }).IsValid);

        var outputLine = Invoice() with
        {
            Lines = [new TaxDocumentLineDefinition(1, Expense, StandardOutput, InputHalfRecoverable, InputTax, 1m, null)]
        };
        Assert.False(SupplierInvoiceComposer.Compose(outputLine).IsValid);
    }

    [Fact]
    public void DocumentKindsMapToTaxAdjustmentKinds()
    {
        Assert.Equal(TaxAdjustmentKind.Original, SupplierInvoiceComposer.AdjustmentKind(SupplierDocumentKind.Invoice));
        Assert.Equal(TaxAdjustmentKind.Debit, SupplierInvoiceComposer.AdjustmentKind(SupplierDocumentKind.SupplementaryInvoice));
        Assert.Equal(TaxAdjustmentKind.Credit, SupplierInvoiceComposer.AdjustmentKind(SupplierDocumentKind.CreditNote));
    }
}
