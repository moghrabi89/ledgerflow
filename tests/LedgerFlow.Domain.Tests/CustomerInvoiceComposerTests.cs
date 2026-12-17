using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class CustomerInvoiceComposerTests
{
    private const long Receivable = 1200;
    private const long Cash = 1010;
    private const long Revenue = 4100;
    private const long OutputTax = 2200;
    private const long Customer = 42;

    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly DateOnly DocumentDate = new(2026, 12, 1);
    private static readonly TaxCodeDefinition StandardOutput = new("OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxCodeDefinition StandardInput = new("IN-STD", TaxFlowDirection.Input, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxRateVersion[] OutputStandardRate = [TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 0m, code: "OUT-STD")];
    private static readonly TaxRateVersion[] InputStandardRate = [TaxRulesTests.Version(1, 2026, 1, 1, null, 16m, recoverable: 100m, code: "IN-STD")];

    private static CustomerInvoiceDefinition Document(
        decimal amount = 100.000m,
        CustomerDocumentKind kind = CustomerDocumentKind.Invoice,
        CustomerDocumentSettlement settlement = CustomerDocumentSettlement.Credit,
        DateOnly? originalDate = null,
        PartyType partyType = PartyType.Customer,
        string number = "SI-2026-0001",
        int netDays = 30) =>
        new(
            1,
            Customer,
            partyType,
            kind,
            settlement,
            number,
            kind == CustomerDocumentKind.Invoice ? DocumentDate : DocumentDate.AddDays(5),
            originalDate,
            netDays,
            settlement == CustomerDocumentSettlement.Credit ? Receivable : Cash,
            TaxPricingBasis.Exclusive,
            Jod,
            [new TaxDocumentLineDefinition(1, Revenue, StandardOutput, OutputStandardRate, OutputTax, amount, "Software license")]);

    [Fact]
    public void CreditInvoiceDebitsReceivableControlWithCustomerPartyThroughSharedTaxComposer()
    {
        var evaluation = CustomerInvoiceComposer.Compose(Document());

        Assert.True(evaluation.IsValid);
        var composition = evaluation.Composition!;
        Assert.Collection(
            composition.Posting.JournalLines,
            receivable =>
            {
                Assert.Equal(TaxJournalLineRole.Counterparty, receivable.Role);
                Assert.Equal(Receivable, receivable.AccountId);
                Assert.Equal((long?)Customer, receivable.PartyId);
                Assert.Equal(116.000m, receivable.Debit);
                Assert.Equal(0m, receivable.Credit);
            },
            revenue =>
            {
                Assert.Equal(TaxJournalLineRole.Base, revenue.Role);
                Assert.Equal(Revenue, revenue.AccountId);
                Assert.Equal(0m, revenue.Debit);
                Assert.Equal(100.000m, revenue.Credit);
            },
            tax =>
            {
                Assert.Equal(TaxJournalLineRole.Tax, tax.Role);
                Assert.Equal(OutputTax, tax.AccountId);
                Assert.Equal(0m, tax.Debit);
                Assert.Equal(16.000m, tax.Credit);
            });

        Assert.Equal(116.000m, composition.Posting.TotalDebit);
        Assert.Equal(116.000m, composition.Posting.TotalCredit);
        Assert.Equal(new DateOnly(2026, 12, 31), composition.DueDate);
        Assert.Equal("SI-2026-0001", composition.Identity.NormalizedNumber);
        Assert.Equal(
            CustomerDocumentIdentityRules.Fingerprint(1, Customer, CustomerDocumentKind.Invoice, "SI-2026-0001", DocumentDate, "JOD", 116.000m),
            composition.Identity.Fingerprint);
    }

    [Fact]
    public void CashSaleDebitsCashWithoutCustomerPartyAndIsDueImmediately()
    {
        var evaluation = CustomerInvoiceComposer.Compose(Document(settlement: CustomerDocumentSettlement.Cash));

        Assert.True(evaluation.IsValid);
        var composition = evaluation.Composition!;
        var counterparty = composition.Posting.JournalLines[0];
        Assert.Equal(Cash, counterparty.AccountId);
        Assert.Null(counterparty.PartyId);
        Assert.Equal(116.000m, counterparty.Debit);
        Assert.Equal(0m, counterparty.Credit);
        Assert.Equal(DocumentDate, composition.DueDate);
        Assert.Equal(composition.Posting.TotalDebit, composition.Posting.TotalCredit);
    }

    [Theory]
    [InlineData(CustomerDocumentKind.SupplementaryInvoice, "SI-2026-0001A")]
    [InlineData(CustomerDocumentKind.DebitNote, "DN-2026-0001")]
    public void SupplementaryInvoiceAndDebitNoteIncreaseReceivable(CustomerDocumentKind kind, string number)
    {
        var evaluation = CustomerInvoiceComposer.Compose(Document(
            amount: 25.000m,
            kind: kind,
            originalDate: DocumentDate,
            number: number));

        Assert.True(evaluation.IsValid);
        var posting = evaluation.Composition!.Posting;
        Assert.Equal(29.000m, posting.JournalLines[0].Debit);
        Assert.Equal((long?)Customer, posting.JournalLines[0].PartyId);
        Assert.Equal(25.000m, posting.JournalLines[1].Credit);
        Assert.Equal(4.000m, posting.JournalLines[2].Credit);
        Assert.Equal(posting.TotalDebit, posting.TotalCredit);
    }

    [Theory]
    [InlineData(CustomerDocumentKind.CreditNote, "CN-2026-0001")]
    [InlineData(CustomerDocumentKind.SalesReturn, "SR-2026-0001")]
    public void CreditNoteAndSalesReturnReverseReceivableRevenueAndOutputTax(CustomerDocumentKind kind, string number)
    {
        var evaluation = CustomerInvoiceComposer.Compose(Document(
            amount: 50.000m,
            kind: kind,
            originalDate: DocumentDate,
            number: number));

        Assert.True(evaluation.IsValid);
        var posting = evaluation.Composition!.Posting;
        Assert.Equal(58.000m, posting.JournalLines[0].Credit);
        Assert.Equal((long?)Customer, posting.JournalLines[0].PartyId);
        Assert.Equal(50.000m, posting.JournalLines[1].Debit);
        Assert.Equal(8.000m, posting.JournalLines[2].Debit);
        Assert.Equal(posting.TotalDebit, posting.TotalCredit);
    }

    [Theory]
    [InlineData(CustomerDocumentKind.CreditNote)]
    [InlineData(CustomerDocumentKind.SalesReturn)]
    public void CashCreditNoteAndCashSalesReturnAreRejectedWithGovernanceCode(CustomerDocumentKind kind)
    {
        var evaluation = CustomerInvoiceComposer.Compose(Document(
            kind: kind,
            settlement: CustomerDocumentSettlement.Cash,
            originalDate: DocumentDate));

        Assert.False(evaluation.IsValid);
        Assert.Contains(
            evaluation.Errors,
            error => error.Contains(CustomerInvoiceComposer.CashCreditNoteForbiddenCode, StringComparison.Ordinal));
    }

    [Fact]
    public void CompositionFailsClosedOnRoleNumberTermsDirectionAndOriginalDateErrors()
    {
        Assert.False(CustomerInvoiceComposer.Compose(Document(partyType: PartyType.Supplier)).IsValid);
        Assert.False(CustomerInvoiceComposer.Compose(Document(number: "   ")).IsValid);
        Assert.False(CustomerInvoiceComposer.Compose(Document(netDays: 366)).IsValid);
        Assert.False(CustomerInvoiceComposer.Compose(Document(kind: CustomerDocumentKind.CreditNote)).IsValid);
        Assert.False(CustomerInvoiceComposer.Compose(Document(originalDate: DocumentDate)).IsValid);
        Assert.False(CustomerInvoiceComposer.Compose(Document() with { SettlementAccountId = 0 }).IsValid);

        var inputLine = Document() with
        {
            Lines = [new TaxDocumentLineDefinition(1, Revenue, StandardInput, InputStandardRate, OutputTax, 100m, null)]
        };
        Assert.False(CustomerInvoiceComposer.Compose(inputLine).IsValid);
    }

    [Fact]
    public void DocumentKindsMapToTaxAdjustmentKinds()
    {
        Assert.Equal(TaxAdjustmentKind.Original, CustomerInvoiceComposer.AdjustmentKind(CustomerDocumentKind.Invoice));
        Assert.Equal(TaxAdjustmentKind.Debit, CustomerInvoiceComposer.AdjustmentKind(CustomerDocumentKind.SupplementaryInvoice));
        Assert.Equal(TaxAdjustmentKind.Debit, CustomerInvoiceComposer.AdjustmentKind(CustomerDocumentKind.DebitNote));
        Assert.Equal(TaxAdjustmentKind.Credit, CustomerInvoiceComposer.AdjustmentKind(CustomerDocumentKind.CreditNote));
        Assert.Equal(TaxAdjustmentKind.Credit, CustomerInvoiceComposer.AdjustmentKind(CustomerDocumentKind.SalesReturn));
    }
}
