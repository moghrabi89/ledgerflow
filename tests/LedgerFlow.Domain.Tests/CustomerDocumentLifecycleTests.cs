using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Domain.Tests;

public sealed class CustomerDocumentLifecycleTests
{
    [Theory]
    [InlineData(CustomerDocumentStatus.Draft, true, false)]
    [InlineData(CustomerDocumentStatus.Posted, false, true)]
    [InlineData(CustomerDocumentStatus.Reversed, false, false)]
    public void PostingAndReversalRespectStatusTransitions(
        CustomerDocumentStatus status,
        bool canPost,
        bool canReverse)
    {
        Assert.Equal(canPost, CustomerDocumentLifecycle.CanPost(status));
        Assert.Equal(canReverse, CustomerDocumentLifecycle.CanReverse(status));
    }

    [Theory]
    [InlineData(CustomerDocumentKind.Invoice, 10, 10)]
    [InlineData(CustomerDocumentKind.SupplementaryInvoice, 2.5, 2.5)]
    [InlineData(CustomerDocumentKind.DebitNote, 3, 3)]
    [InlineData(CustomerDocumentKind.CreditNote, 4, -4)]
    [InlineData(CustomerDocumentKind.SalesReturn, 1.25, -1.25)]
    public void InvoicedQuantityDeltaSignsChargesPositiveAndCreditsNegative(
        CustomerDocumentKind kind,
        decimal quantity,
        decimal expectedDelta) =>
        Assert.Equal(expectedDelta, CustomerDocumentLifecycle.InvoicedQuantityDelta(kind, quantity));

    [Fact]
    public void InvoicedQuantityDeltaRejectsNonPositiveQuantityAndUnknownKind()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CustomerDocumentLifecycle.InvoicedQuantityDelta(CustomerDocumentKind.Invoice, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CustomerDocumentLifecycle.InvoicedQuantityDelta(CustomerDocumentKind.CreditNote, -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            CustomerDocumentLifecycle.InvoicedQuantityDelta((CustomerDocumentKind)99, 1m));
    }

    [Theory]
    [InlineData(CustomerDocumentKind.Invoice, false, false)]
    [InlineData(CustomerDocumentKind.SupplementaryInvoice, true, true)]
    [InlineData(CustomerDocumentKind.CreditNote, true, true)]
    [InlineData(CustomerDocumentKind.SalesReturn, true, true)]
    [InlineData(CustomerDocumentKind.DebitNote, true, true)]
    public void AdjustmentDocumentsRequireOriginalInvoice(
        CustomerDocumentKind kind,
        bool isAdjustment,
        bool requiresOriginal)
    {
        Assert.Equal(isAdjustment, CustomerDocumentLifecycle.IsAdjustment(kind));
        Assert.Equal(requiresOriginal, CustomerDocumentLifecycle.RequiresOriginalInvoice(kind));
    }
}
