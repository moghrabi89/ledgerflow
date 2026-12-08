using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Vouchers;

namespace LedgerFlow.Domain.Tests;

public sealed class FinancialInvariantPropertyTests
{
    private const int GeneratedCaseCount = 512;

    [Fact]
    public void GeneratedBalancedJournalsPreserveDebitCreditEqualityAndJodScale()
    {
        var random = new Random(0x17A11CE);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var debitLineCount = random.Next(1, 7);
            var lines = new List<JournalLineDefinition>();
            decimal debitTotal = 0m;

            for (var lineIndex = 0; lineIndex < debitLineCount; lineIndex++)
            {
                var amount = NextJodAmount(random);
                debitTotal += amount;
                lines.Add(Line(lineIndex + 1, debit: amount));
            }

            lines.Add(Line(lines.Count + 1, credit: debitTotal));
            var draft = Draft(lines);

            var errors = JournalRules.ValidateForPosting(draft);
            var totals = JournalRules.CalculateTotals(draft.Lines);

            Assert.Empty(errors);
            Assert.True(totals.IsBalanced);
            Assert.Equal(debitTotal, totals.Debit);
            Assert.Equal(debitTotal, totals.Credit);
            Assert.All(
                draft.Lines,
                line =>
                {
                    Assert.Equal(line.Debit, decimal.Round(line.Debit, 3, MidpointRounding.ToEven));
                    Assert.Equal(line.Credit, decimal.Round(line.Credit, 3, MidpointRounding.ToEven));
                });
        }
    }

    [Fact]
    public void GeneratedUnbalancedJournalsAreAlwaysRejected()
    {
        var random = new Random(0x17BAD);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var amount = NextJodAmount(random);
            var draft = Draft(
            [
                Line(1, debit: amount),
                Line(2, credit: amount + 0.001m)
            ]);

            var errors = JournalRules.ValidateForPosting(draft);

            Assert.Contains(
                errors,
                error => error.Contains("unbalanced", StringComparison.OrdinalIgnoreCase));
        }
    }

    [Fact]
    public void GeneratedVoucherAllocationsPreserveExactJodTotals()
    {
        var random = new Random(0x17A110C);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var lineCount = random.Next(1, 9);
            var lines = new VoucherLineDefinition[lineCount];
            decimal expected = 0m;

            for (var lineIndex = 0; lineIndex < lineCount; lineIndex++)
            {
                var amount = NextJodAmount(random);
                expected += amount;
                lines[lineIndex] = new VoucherLineDefinition(
                    lineIndex + 1,
                    200 + lineIndex,
                    null,
                    amount,
                    null,
                    null);
            }

            var receipt = Receipt(lines);
            var payment = Payment(lines);

            Assert.Empty(ReceiptVoucherRules.Validate(receipt));
            Assert.Empty(PaymentVoucherRules.Validate(payment));
            Assert.Equal(expected, ReceiptVoucherRules.CalculateAmount(lines));
            Assert.Equal(expected, PaymentVoucherRules.CalculateAmount(lines));
            Assert.True(ReceiptVoucherRules.HasJodBusinessPrecision(expected));
            Assert.True(PaymentVoucherRules.HasJodBusinessPrecision(expected));
        }
    }

    [Fact]
    public void GeneratedFourthDecimalVoucherAmountsAreAlwaysRejected()
    {
        var random = new Random(0x17DEC1);

        for (var caseIndex = 0; caseIndex < GeneratedCaseCount; caseIndex++)
        {
            var valid = NextJodAmount(random);
            var invalid = valid + 0.0001m;
            var lines = new[]
            {
                new VoucherLineDefinition(1, 210, null, invalid, null, null)
            };

            Assert.Contains(
                ReceiptVoucherRules.Validate(Receipt(lines)),
                error => error.Contains("three decimal", StringComparison.Ordinal));
            Assert.Contains(
                PaymentVoucherRules.Validate(Payment(lines)),
                error => error.Contains("three decimal", StringComparison.Ordinal));
        }
    }

    private static decimal NextJodAmount(Random random) =>
        random.Next(1, 5_000_001) / 1000m;

    private static JournalDraftDefinition Draft(IReadOnlyList<JournalLineDefinition> lines) =>
        new(
            JournalType.General,
            new DateOnly(2026, 12, 8),
            new DateOnly(2026, 12, 8),
            "PROPERTY",
            "Generated financial invariant",
            lines);

    private static JournalLineDefinition Line(
        int lineNo,
        decimal debit = 0m,
        decimal credit = 0m) =>
        new(
            lineNo,
            100 + lineNo,
            null,
            debit,
            credit,
            null,
            null);

    private static ReceiptVoucherDraftDefinition Receipt(
        IReadOnlyList<VoucherLineDefinition> lines) =>
        new(
            new DateOnly(2026, 12, 8),
            new DateOnly(2026, 12, 8),
            110,
            null,
            "Generated Receipt",
            "PROPERTY",
            PaymentMethod.BankTransfer,
            "Generated receipt invariant",
            lines);

    private static PaymentVoucherDraftDefinition Payment(
        IReadOnlyList<VoucherLineDefinition> lines) =>
        new(
            new DateOnly(2026, 12, 8),
            new DateOnly(2026, 12, 8),
            110,
            null,
            "Generated Payment",
            "PROPERTY",
            PaymentMethod.BankTransfer,
            "Generated payment invariant",
            lines);
}
