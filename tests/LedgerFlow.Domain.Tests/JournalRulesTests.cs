using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Domain.Tests;

public sealed class JournalRulesTests
{
    [Fact]
    public void DraftMayBeUnbalancedWhileLineSidesRemainValid()
    {
        var draft = Draft(
            Line(1, debit: 100.000m),
            Line(2, credit: 80.000m));

        var errors = JournalRules.ValidateDraft(draft);

        Assert.Empty(errors);
        Assert.False(JournalRules.CalculateTotals(draft.Lines).IsBalanced);
    }

    [Fact]
    public void PostingRejectsTooFewLinesAndUnbalancedTotals()
    {
        var draft = Draft(Line(1, debit: 100.000m));

        var errors = JournalRules.ValidateForPosting(draft);

        Assert.Contains(
            errors,
            error => error.Contains("at least two lines", StringComparison.Ordinal));
        Assert.Contains(
            errors,
            error => error.Contains("unbalanced", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(10.000, 5.000)]
    [InlineData(0.000, 0.000)]
    [InlineData(-1.000, 0.000)]
    public void DraftRejectsInvalidDebitCreditSide(decimal debit, decimal credit)
    {
        var errors = JournalRules.ValidateDraft(
            Draft(Line(1, debit: debit, credit: credit)));

        Assert.Contains(
            errors,
            error => error.Contains("positive debit or credit", StringComparison.OrdinalIgnoreCase) ||
                     error.Contains("negative debit or credit", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void DraftRejectsAmountsBeyondJodThreeDecimalScale()
    {
        var errors = JournalRules.ValidateDraft(
            Draft(
                Line(1, debit: 1.2345m),
                Line(2, credit: 1.2345m)));

        Assert.Contains(
            errors,
            error => error.Contains("3 decimal places", StringComparison.Ordinal));
    }

    [Fact]
    public void BalancedMultiLineJournalPassesPostingRules()
    {
        var draft = Draft(
            Line(1, debit: 700.000m),
            Line(2, debit: 300.000m),
            Line(3, credit: 1000.000m));

        var errors = JournalRules.ValidateForPosting(draft);
        var totals = JournalRules.CalculateTotals(draft.Lines);

        Assert.Empty(errors);
        Assert.Equal(1000.000m, totals.Debit);
        Assert.Equal(1000.000m, totals.Credit);
        Assert.True(totals.IsBalanced);
    }

    private static JournalDraftDefinition Draft(params JournalLineDefinition[] lines) =>
        new(
            JournalType.General,
            new DateOnly(2026, 12, 6),
            new DateOnly(2026, 12, 6),
            "REF-1",
            "Manual journal",
            lines);

    private static JournalLineDefinition Line(
        int lineNo,
        decimal debit = 0,
        decimal credit = 0) =>
        new(
            lineNo,
            lineNo + 100,
            null,
            debit,
            credit,
            null,
            null);
}
