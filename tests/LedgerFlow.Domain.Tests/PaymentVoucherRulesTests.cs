using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Domain.Tests;

public sealed class PaymentVoucherRulesTests
{
    [Fact]
    public void ValidSupplierAndDirectExpenseAllocationsCalculateExactJodAmount()
    {
        var definition = Definition(
            new VoucherLineDefinition(1, 310, 501, 750.000m, "Supplier settlement", null),
            new VoucherLineDefinition(2, 510, null, 125.375m, "Direct expense", null));

        Assert.Empty(PaymentVoucherRules.Validate(definition));
        Assert.Equal(875.375m, PaymentVoucherRules.CalculateAmount(definition.Lines));
    }

    [Fact]
    public void PaymentRejectsDuplicateLineNumbersAndMoreThanThreeDecimals()
    {
        var definition = Definition(
            new VoucherLineDefinition(1, 310, 501, 10.0001m, null, null),
            new VoucherLineDefinition(1, 510, null, 5.000m, null, null));

        var errors = PaymentVoucherRules.Validate(definition);

        Assert.Contains(errors, error => error.Contains("duplicated", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("three decimal", StringComparison.Ordinal));
    }

    [Fact]
    public void PaymentRequiresAtLeastOneAllocationLine()
    {
        var definition = Definition();

        Assert.Contains(
            PaymentVoucherRules.Validate(definition),
            error => error.Contains("At least one", StringComparison.Ordinal));
    }

    private static PaymentVoucherDraftDefinition Definition(
        params VoucherLineDefinition[] lines) =>
        new(
            new DateOnly(2026, 12, 7),
            new DateOnly(2026, 12, 7),
            110,
            501,
            "Supplier A",
            "PAY-1",
            PaymentMethod.BankTransfer,
            "Supplier payment",
            lines);
}
