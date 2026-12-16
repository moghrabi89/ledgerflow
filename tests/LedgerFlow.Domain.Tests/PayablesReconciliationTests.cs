using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PayablesReconciliationTests
{
    [Fact]
    public void ExactAgreementAcrossSubledgerAgingAndLedgerIsReconciled()
    {
        var result = PayablesReconciliation.Reconcile(205m, 205m, 205m);

        Assert.True(result.IsExact);
        Assert.Equal(0m, result.SubledgerToLedgerDifference);
        Assert.Equal(0m, result.AgingToSubledgerDifference);
    }

    [Fact]
    public void AnyDifferenceEvenOneThousandthIsReportedWithItsSign()
    {
        var ledgerShort = PayablesReconciliation.Reconcile(205.001m, 205.001m, 205m);
        var agingShort = PayablesReconciliation.Reconcile(205m, 204.999m, 205m);

        Assert.False(ledgerShort.IsExact);
        Assert.Equal(0.001m, ledgerShort.SubledgerToLedgerDifference);
        Assert.False(agingShort.IsExact);
        Assert.Equal(-0.001m, agingShort.AgingToSubledgerDifference);
    }
}
