namespace LedgerFlow.Domain.Taxes;

public sealed record TaxLedgerExpectation(
    long TaxAccountId,
    TaxFlowDirection Direction,
    decimal SignedTaxAmount,
    decimal SignedRecoverableTaxAmount);

public sealed record TaxAccountActivity(
    long AccountId,
    decimal Debit,
    decimal Credit);

public sealed record TaxReconciliationLine(
    long AccountId,
    decimal ExpectedNetDebit,
    decimal LedgerNetDebit,
    decimal Difference,
    bool IsBalanced);

public sealed record TaxReconciliationResult(
    DateOnly FromDate,
    DateOnly ToDate,
    IReadOnlyList<TaxReconciliationLine> Lines,
    bool IsBalanced);

public static class TaxReconciliation
{
    public static decimal ExpectedNetDebit(
        TaxFlowDirection direction,
        decimal signedTaxAmount,
        decimal signedRecoverableTaxAmount) =>
        direction == TaxFlowDirection.Output
            ? -signedTaxAmount
            : signedRecoverableTaxAmount;

    public static TaxReconciliationResult Reconcile(
        DateOnly fromDate,
        DateOnly toDate,
        IReadOnlyList<long> taxAccountIds,
        IReadOnlyList<TaxLedgerExpectation> expectations,
        IReadOnlyList<TaxAccountActivity> ledgerActivity)
    {
        ArgumentNullException.ThrowIfNull(taxAccountIds);
        ArgumentNullException.ThrowIfNull(expectations);
        ArgumentNullException.ThrowIfNull(ledgerActivity);

        if (toDate < fromDate)
        {
            throw new ArgumentException("The tax reconciliation range end must not precede its start.", nameof(toDate));
        }

        var expected = expectations
            .GroupBy(item => item.TaxAccountId)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(item => ExpectedNetDebit(item.Direction, item.SignedTaxAmount, item.SignedRecoverableTaxAmount)));
        var ledger = ledgerActivity
            .GroupBy(item => item.AccountId)
            .ToDictionary(
                group => group.Key,
                group => group.Sum(item => item.Debit - item.Credit));

        var lines = taxAccountIds
            .Concat(expected.Keys)
            .Concat(ledger.Keys)
            .Distinct()
            .Order()
            .Select(accountId =>
            {
                var expectedNetDebit = expected.GetValueOrDefault(accountId);
                var ledgerNetDebit = ledger.GetValueOrDefault(accountId);
                var difference = ledgerNetDebit - expectedNetDebit;
                return new TaxReconciliationLine(
                    accountId,
                    expectedNetDebit,
                    ledgerNetDebit,
                    difference,
                    difference == 0m);
            })
            .ToArray();

        return new TaxReconciliationResult(
            fromDate,
            toDate,
            lines,
            lines.All(line => line.IsBalanced));
    }
}
