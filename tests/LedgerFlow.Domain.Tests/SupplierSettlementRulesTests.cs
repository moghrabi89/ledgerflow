using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierSettlementRulesTests
{
    private static readonly DateOnly Due = new(2026, 12, 31);

    [Theory]
    [InlineData(0, PayablesAgingBucket.NotDue)]
    [InlineData(-5, PayablesAgingBucket.NotDue)]
    [InlineData(1, PayablesAgingBucket.Overdue1To30)]
    [InlineData(30, PayablesAgingBucket.Overdue1To30)]
    [InlineData(31, PayablesAgingBucket.Overdue31To60)]
    [InlineData(60, PayablesAgingBucket.Overdue31To60)]
    [InlineData(61, PayablesAgingBucket.Overdue61To90)]
    [InlineData(90, PayablesAgingBucket.Overdue61To90)]
    [InlineData(91, PayablesAgingBucket.OverdueOver90)]
    public void AgingBucketsFollowDaysPastDue(int daysPastDue, PayablesAgingBucket expected) =>
        Assert.Equal(expected, SupplierSettlementRules.Bucket(Due, Due.AddDays(daysPastDue)));

    [Fact]
    public void AgingTotalsSumOpenItemsPerBucket()
    {
        var totals = SupplierSettlementRules.Age(
            [
                new PayablesOpenItem(1, 1, Due, 10m),
                new PayablesOpenItem(1, 2, Due.AddDays(-20), 20m),
                new PayablesOpenItem(1, 3, Due.AddDays(-45), 30m),
                new PayablesOpenItem(1, 4, Due.AddDays(-75), 40m),
                new PayablesOpenItem(1, 5, Due.AddDays(-120), 50m)
            ],
            Due);

        Assert.Equal(new PayablesAgingTotals(10m, 20m, 30m, 40m, 50m), totals);
        Assert.Equal(150m, totals.Total);
    }

    [Fact]
    public void OpenAmountIsGrossLessActiveAllocations()
    {
        Assert.Equal(16m, SupplierSettlementRules.OpenAmount(116m, 100m));
        Assert.Equal(0m, SupplierSettlementRules.OpenAmount(116m, 116m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierSettlementRules.OpenAmount(0m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierSettlementRules.OpenAmount(10m, 11m));
        Assert.Throws<ArgumentOutOfRangeException>(() => SupplierSettlementRules.OpenAmount(10m, -1m));
    }

    [Fact]
    public void AllocationWithinOpenAndAvailableAmountsIsAccepted()
    {
        Assert.Empty(SupplierSettlementRules.ValidateAllocation(Request(16m, 16m, 16m)));
    }

    [Fact]
    public void AllocationRejectsOverSettlementPrecisionAndDates()
    {
        Assert.Contains(SupplierSettlementRules.ValidateAllocation(Request(17m, 16m, 100m)), error => error.Contains("open amount", StringComparison.Ordinal));
        Assert.Contains(SupplierSettlementRules.ValidateAllocation(Request(17m, 100m, 16m)), error => error.Contains("unallocated amount", StringComparison.Ordinal));
        Assert.Contains(SupplierSettlementRules.ValidateAllocation(Request(1.0005m, 100m, 100m)), error => error.Contains("decimal places", StringComparison.Ordinal));
        Assert.Contains(SupplierSettlementRules.ValidateAllocation(Request(0m, 100m, 100m)), error => error.Contains("greater than zero", StringComparison.Ordinal));
        Assert.Contains(
            SupplierSettlementRules.ValidateAllocation(Request(1m, 100m, 100m) with { AllocationDate = new DateOnly(2026, 12, 1) }),
            error => error.Contains("must not precede", StringComparison.Ordinal));
        Assert.Contains(
            SupplierSettlementRules.ValidateAllocation(Request(1m, 100m, 100m) with { AllocationDate = default }),
            error => error.Contains("date is required", StringComparison.Ordinal));
    }

    [Fact]
    public void OnlyInvoicesAndSupplementaryInvoicesAreSettlementTargets()
    {
        Assert.True(SupplierSettlementRules.IsSettlementTarget(SupplierDocumentKind.Invoice));
        Assert.True(SupplierSettlementRules.IsSettlementTarget(SupplierDocumentKind.SupplementaryInvoice));
        Assert.False(SupplierSettlementRules.IsSettlementTarget(SupplierDocumentKind.CreditNote));
    }

    private static SupplierAllocationRequest Request(decimal amount, decimal open, decimal available) =>
        new(amount, open, available, new DateOnly(2026, 12, 12), new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 10), 3);
}
