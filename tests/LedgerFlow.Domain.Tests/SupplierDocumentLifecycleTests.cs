using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierDocumentLifecycleTests
{
    [Fact]
    public void InvoicesIncreaseAndCreditNotesDecreaseTheInvoicedQuantity()
    {
        Assert.Equal(6m, SupplierDocumentLifecycle.InvoicedQuantityDelta(SupplierDocumentKind.Invoice, 6m));
        Assert.Equal(2m, SupplierDocumentLifecycle.InvoicedQuantityDelta(SupplierDocumentKind.SupplementaryInvoice, 2m));
        Assert.Equal(-2m, SupplierDocumentLifecycle.InvoicedQuantityDelta(SupplierDocumentKind.CreditNote, 2m));
    }

    [Fact]
    public void MatchedQuantityMustBePositive()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierDocumentLifecycle.InvoicedQuantityDelta(SupplierDocumentKind.Invoice, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierDocumentLifecycle.InvoicedQuantityDelta((SupplierDocumentKind)9, 1m));
    }

    [Fact]
    public void OnlyDraftsPostAndOnlyPostedDocumentsReverse()
    {
        Assert.True(SupplierDocumentLifecycle.CanPost(SupplierDocumentStatus.Draft));
        Assert.False(SupplierDocumentLifecycle.CanPost(SupplierDocumentStatus.Posted));
        Assert.False(SupplierDocumentLifecycle.CanPost(SupplierDocumentStatus.Reversed));
        Assert.True(SupplierDocumentLifecycle.CanReverse(SupplierDocumentStatus.Posted));
        Assert.False(SupplierDocumentLifecycle.CanReverse(SupplierDocumentStatus.Draft));
        Assert.False(SupplierDocumentLifecycle.CanReverse(SupplierDocumentStatus.Reversed));
    }
}
