using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Domain.Tests;

public sealed class CustomerSettlementRulesTests
{
    private static readonly DateOnly Due = new(2026, 12, 31);

    private static CustomerAllocationRequest Request(
        decimal amount,
        decimal open,
        decimal available,
        CustomerSettlementSourceKind sourceKind = CustomerSettlementSourceKind.ReceiptVoucher,
        long targetCustomerPartyId = 42,
        long sourceCustomerPartyId = 42) =>
        new(
            targetCustomerPartyId,
            sourceCustomerPartyId,
            sourceKind,
            amount,
            open,
            available,
            new DateOnly(2026, 12, 12),
            new DateOnly(2026, 12, 5),
            new DateOnly(2026, 12, 10),
            3);

    [Theory]
    [InlineData(-5, ReceivablesAgingBucket.NotDue)]
    [InlineData(0, ReceivablesAgingBucket.NotDue)]
    [InlineData(1, ReceivablesAgingBucket.Days1To30)]
    [InlineData(30, ReceivablesAgingBucket.Days1To30)]
    [InlineData(31, ReceivablesAgingBucket.Days31To60)]
    [InlineData(60, ReceivablesAgingBucket.Days31To60)]
    [InlineData(61, ReceivablesAgingBucket.Days61To90)]
    [InlineData(90, ReceivablesAgingBucket.Days61To90)]
    [InlineData(91, ReceivablesAgingBucket.Over90)]
    public void AgingBucketsFollowExactOverdueDayBoundaries(int daysPastDue, ReceivablesAgingBucket expected)
    {
        var asOf = Due.AddDays(daysPastDue);
        Assert.Equal(daysPastDue, CustomerSettlementRules.OverdueDays(Due, asOf));
        Assert.Equal(expected, CustomerSettlementRules.Bucket(Due, asOf));
    }

    [Fact]
    public void AgingTotalsSumOpenItemsAndReconcileAgainstGeneralLedgerControlBalance()
    {
        var totals = CustomerSettlementRules.Age(
            [
                new ReceivablesOpenItem(42, 1, Due, 10.000m),
                new ReceivablesOpenItem(42, 2, Due.AddDays(-30), 20.000m),
                new ReceivablesOpenItem(42, 3, Due.AddDays(-31), 30.000m),
                new ReceivablesOpenItem(42, 4, Due.AddDays(-90), 40.000m),
                new ReceivablesOpenItem(42, 5, Due.AddDays(-91), 50.000m)
            ],
            Due);

        Assert.Equal(new ReceivablesAgingTotals(10.000m, 20.000m, 30.000m, 40.000m, 50.000m), totals);
        Assert.Equal(150.000m, totals.Total);

        var balanced = CustomerSettlementRules.Reconcile(totals, 150.000m);
        Assert.True(balanced.IsReconciled);
        Assert.Equal(0m, balanced.Difference);

        var outOfBalance = CustomerSettlementRules.Reconcile(totals, 149.999m);
        Assert.False(outOfBalance.IsReconciled);
        Assert.Equal(0.001m, outOfBalance.Difference);
    }

    [Fact]
    public void OpenAmountIsGrossLessActiveAllocations()
    {
        Assert.Equal(16.000m, CustomerSettlementRules.OpenAmount(116.000m, 100.000m));
        Assert.Equal(0m, CustomerSettlementRules.OpenAmount(116.000m, 116.000m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerSettlementRules.OpenAmount(0m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerSettlementRules.OpenAmount(10m, 10.001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => CustomerSettlementRules.OpenAmount(10m, -0.001m));
    }

    [Theory]
    [InlineData(CustomerSettlementSourceKind.ReceiptVoucher)]
    [InlineData(CustomerSettlementSourceKind.CreditNote)]
    [InlineData(CustomerSettlementSourceKind.SalesReturn)]
    [InlineData(CustomerSettlementSourceKind.CustomerAdvance)]
    public void PartialAndFullAllocationsFromAllValidSourcesAreAccepted(CustomerSettlementSourceKind sourceKind)
    {
        Assert.Empty(CustomerSettlementRules.ValidateAllocation(Request(50.000m, 116.000m, 100.000m, sourceKind)));
        Assert.Empty(CustomerSettlementRules.ValidateAllocation(Request(116.000m, 116.000m, 116.000m, sourceKind)));
    }

    [Fact]
    public void AllocationRejectsCustomerMismatchOverSettlementPrecisionAndDates()
    {
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(10m, 100m, 100m, targetCustomerPartyId: 42, sourceCustomerPartyId: 43)),
            error => error.Contains("same customer", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(17m, 16m, 100m)),
            error => error.Contains("open amount", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(17m, 100m, 16m)),
            error => error.Contains("unallocated amount", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(1.0005m, 100m, 100m)),
            error => error.Contains("decimal places", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(0m, 100m, 100m)),
            error => error.Contains("greater than zero", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(1m, 100m, 100m) with { AllocationDate = new DateOnly(2026, 12, 9) }),
            error => error.Contains("must not precede", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(1m, 100m, 100m) with { AllocationDate = default }),
            error => error.Contains("date is required", StringComparison.Ordinal));
        Assert.Contains(
            CustomerSettlementRules.ValidateAllocation(Request(1m, 100m, 100m, sourceKind: (CustomerSettlementSourceKind)99)),
            error => error.Contains("source kind", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyChargeDocumentsAreSettlementTargets()
    {
        Assert.True(CustomerSettlementRules.IsSettlementTarget(CustomerDocumentKind.Invoice));
        Assert.True(CustomerSettlementRules.IsSettlementTarget(CustomerDocumentKind.SupplementaryInvoice));
        Assert.True(CustomerSettlementRules.IsSettlementTarget(CustomerDocumentKind.DebitNote));
        Assert.False(CustomerSettlementRules.IsSettlementTarget(CustomerDocumentKind.CreditNote));
        Assert.False(CustomerSettlementRules.IsSettlementTarget(CustomerDocumentKind.SalesReturn));
    }
}
