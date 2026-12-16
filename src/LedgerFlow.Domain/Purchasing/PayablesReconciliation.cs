namespace LedgerFlow.Domain.Purchasing;

public sealed record PayablesReconciliationResult(
    decimal SubledgerBalance,
    decimal AgingTotal,
    decimal LedgerControlBalance,
    decimal SubledgerToLedgerDifference,
    decimal AgingToSubledgerDifference)
{
    public bool IsExact =>
        SubledgerToLedgerDifference == 0m &&
        AgingToSubledgerDifference == 0m;
}

public static class PayablesReconciliation
{
    public static PayablesReconciliationResult Reconcile(
        decimal subledgerBalance,
        decimal agingTotal,
        decimal ledgerControlBalance) =>
        new(
            subledgerBalance,
            agingTotal,
            ledgerControlBalance,
            subledgerBalance - ledgerControlBalance,
            agingTotal - subledgerBalance);
}
