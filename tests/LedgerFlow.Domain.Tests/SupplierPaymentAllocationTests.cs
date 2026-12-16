using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class SupplierPaymentAllocationTests
{
    private static readonly PayableOpenItem[] Open =
    [
        new(1, "PI-001", new DateOnly(2026, 11, 10), "JOD", 100.000m),
        new(2, "PI-002", new DateOnly(2026, 11, 20), "JOD", 50.000m),
        new(3, "PI-003", new DateOnly(2026, 11, 5), "USD", 70.00m)
    ];

    [Fact]
    public void PartialPaymentAllocatesWithinOpenAmountAndLeavesNoAdvance()
    {
        var result = SupplierPaymentAllocator.Validate(
            "JOD",
            3,
            60.000m,
            [new PaymentAllocationLine(1, 60.000m)],
            Open);

        Assert.True(result.IsValid);
        Assert.Equal(60.000m, result.AllocatedAmount);
        Assert.Equal(0m, result.UnappliedAmount);
    }

    [Fact]
    public void UnallocatedRemainderBecomesTheSupplierAdvance()
    {
        var result = SupplierPaymentAllocator.Validate(
            "JOD",
            3,
            200.000m,
            [new PaymentAllocationLine(1, 100.000m), new PaymentAllocationLine(2, 50.000m)],
            Open);

        Assert.True(result.IsValid);
        Assert.Equal(150.000m, result.AllocatedAmount);
        Assert.Equal(50.000m, result.UnappliedAmount);
    }

    [Fact]
    public void ValidationRejectsOverAllocationDuplicatesUnknownAndForeignCurrencyDocuments()
    {
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 500m, [new PaymentAllocationLine(1, 100.001m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 500m, [new PaymentAllocationLine(1, 10m), new PaymentAllocationLine(1, 10m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 500m, [new PaymentAllocationLine(99, 10m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 500m, [new PaymentAllocationLine(3, 10m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 100m, [new PaymentAllocationLine(1, 100m), new PaymentAllocationLine(2, 1m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 100m, [new PaymentAllocationLine(1, 0m)], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 100m, [new PaymentAllocationLine(1, 1.0001m)], Open).IsValid);
    }

    [Fact]
    public void PaymentAmountMustBePositiveAtTheCurrencyScale()
    {
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 0m, [], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("JOD", 3, 1.0001m, [], Open).IsValid);
        Assert.False(SupplierPaymentAllocator.Validate("jod", 3, 1m, [], Open).IsValid);
        Assert.True(SupplierPaymentAllocator.Validate("USD", 2, 1.25m, [], Open).IsValid);
    }

    [Fact]
    public void AutoAllocationPaysTheEarliestDueFirstAndKeepsTheRemainderAsAdvance()
    {
        var result = SupplierPaymentAllocator.AutoAllocate("JOD", 3, 120.000m, Open);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.Lines.Count);
        Assert.Equal(1, result.Lines[0].DocumentId);
        Assert.Equal(100.000m, result.Lines[0].Amount);
        Assert.Equal(2, result.Lines[1].DocumentId);
        Assert.Equal(20.000m, result.Lines[1].Amount);
        Assert.Equal(120.000m, result.AllocatedAmount);
        Assert.Equal(0m, result.UnappliedAmount);

        var surplus = SupplierPaymentAllocator.AutoAllocate("JOD", 3, 400.000m, Open);
        Assert.Equal(150.000m, surplus.AllocatedAmount);
        Assert.Equal(250.000m, surplus.UnappliedAmount);
    }

    [Fact]
    public void AutoAllocationBreaksDueDateTiesByDocumentNumberThenId()
    {
        PayableOpenItem[] tied =
        [
            new(5, "B", new DateOnly(2026, 11, 1), "JOD", 10m),
            new(4, "A", new DateOnly(2026, 11, 1), "JOD", 10m)
        ];

        var result = SupplierPaymentAllocator.AutoAllocate("JOD", 3, 10m, tied);

        Assert.Single(result.Lines);
        Assert.Equal(4, result.Lines[0].DocumentId);
    }

    [Fact]
    public void AutoAllocationOnlyUsesPositiveOpenItemsInThePaymentCurrency()
    {
        PayableOpenItem[] items =
        [
            new(1, "DN-1", new DateOnly(2026, 10, 1), "JOD", -20m),
            new(2, "PI-1", new DateOnly(2026, 10, 2), "USD", 30m),
            new(3, "PI-2", new DateOnly(2026, 10, 3), "JOD", 5m)
        ];

        var result = SupplierPaymentAllocator.AutoAllocate("JOD", 3, 50m, items);

        Assert.Single(result.Lines);
        Assert.Equal(3, result.Lines[0].DocumentId);
        Assert.Equal(45m, result.UnappliedAmount);
    }
}
