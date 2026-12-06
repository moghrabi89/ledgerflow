using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Domain.Tests;

public sealed class ReceiptVoucherRulesTests
{
    [Fact]
    public void ValidMultiLineReceiptCalculatesExactJodAmount()
    {
        var definition = Definition(
            new VoucherLineDefinition(1, 120, 500, 700.000m, "Customer settlement", null),
            new VoucherLineDefinition(2, 410, null, 300.000m, "Other income", null));

        Assert.Empty(ReceiptVoucherRules.Validate(definition));
        Assert.Equal(1000.000m, ReceiptVoucherRules.CalculateAmount(definition.Lines));
    }

    [Fact]
    public void ReceiptRejectsDuplicateLineNumbersAndMoreThanThreeDecimals()
    {
        var definition = Definition(
            new VoucherLineDefinition(1, 120, 500, 10.0001m, null, null),
            new VoucherLineDefinition(1, 410, null, 5.000m, null, null));

        var errors = ReceiptVoucherRules.Validate(definition);

        Assert.Contains(errors, error => error.Contains("duplicated", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("three decimal", StringComparison.Ordinal));
    }

    [Fact]
    public void ReceiptRequiresAtLeastOneAllocationLine()
    {
        var definition = Definition();

        Assert.Contains(
            ReceiptVoucherRules.Validate(definition),
            error => error.Contains("At least one", StringComparison.Ordinal));
    }

    private static ReceiptVoucherDraftDefinition Definition(
        params VoucherLineDefinition[] lines) =>
        new(
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            110,
            500,
            "Al Noor Trading",
            "TRX-1",
            PaymentMethod.BankTransfer,
            "Customer receipt",
            lines);
}
