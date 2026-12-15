using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxReconciliationTests
{
    private const long Receivable = 100;
    private const long Payable = 110;
    private const long Revenue = 200;
    private const long Expense = 400;
    private const long OutputTaxAccount = 300;
    private const long InputTaxAccount = 500;

    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly long[] TaxAccounts = [OutputTaxAccount, InputTaxAccount];
    private static readonly TaxCodeDefinition StandardOutput = new("OUT-STD", TaxFlowDirection.Output, TaxTreatment.Standard, TaxSupplyLocation.Domestic);
    private static readonly TaxCodeDefinition StandardInput = new("IN-STD", TaxFlowDirection.Input, TaxTreatment.Standard, TaxSupplyLocation.Domestic);

    [Theory]
    [InlineData(TaxFlowDirection.Output, 16.000, 0.000, -16.000)]
    [InlineData(TaxFlowDirection.Output, -4.000, 0.000, 4.000)]
    [InlineData(TaxFlowDirection.Input, 8.000, 6.000, 6.000)]
    [InlineData(TaxFlowDirection.Input, -8.000, -6.000, -6.000)]
    public void ExpectedLedgerEffectFollowsTheTaxControlAccountSide(
        TaxFlowDirection direction,
        double signedTax,
        double signedRecoverable,
        double expected) =>
        Assert.Equal(
            (decimal)expected,
            TaxReconciliation.ExpectedNetDebit(direction, (decimal)signedTax, (decimal)signedRecoverable));

    [Fact]
    public void ReconciliationReportsEveryTaxAccountAndFailsOnAnyDifference()
    {
        var balanced = TaxReconciliation.Reconcile(
            From,
            To,
            TaxAccounts,
            [
                new TaxLedgerExpectation(OutputTaxAccount, TaxFlowDirection.Output, 16.000m, 0m),
                new TaxLedgerExpectation(InputTaxAccount, TaxFlowDirection.Input, 8.000m, 6.000m)
            ],
            [
                new TaxAccountActivity(OutputTaxAccount, 0m, 16.000m),
                new TaxAccountActivity(InputTaxAccount, 6.000m, 0m)
            ]);

        Assert.True(balanced.IsBalanced);
        Assert.Equal([OutputTaxAccount, InputTaxAccount], balanced.Lines.Select(line => line.AccountId).ToArray());
        Assert.Equal(-16.000m, balanced.Lines[0].ExpectedNetDebit);
        Assert.Equal(-16.000m, balanced.Lines[0].LedgerNetDebit);

        var manualPosting = TaxReconciliation.Reconcile(
            From,
            To,
            TaxAccounts,
            [new TaxLedgerExpectation(OutputTaxAccount, TaxFlowDirection.Output, 16.000m, 0m)],
            [
                new TaxAccountActivity(OutputTaxAccount, 0m, 16.000m),
                new TaxAccountActivity(OutputTaxAccount, 5.000m, 0m)
            ]);

        Assert.False(manualPosting.IsBalanced);
        var output = manualPosting.Lines.Single(line => line.AccountId == OutputTaxAccount);
        Assert.Equal(5.000m, output.Difference);
        Assert.False(output.IsBalanced);
        Assert.True(manualPosting.Lines.Single(line => line.AccountId == InputTaxAccount).IsBalanced);

        var untrackedAccount = TaxReconciliation.Reconcile(From, To, [], [new TaxLedgerExpectation(999, TaxFlowDirection.Input, 1m, 1m)], []);
        Assert.False(untrackedAccount.IsBalanced);
        Assert.Equal(-1m, Assert.Single(untrackedAccount.Lines).Difference);

        Assert.True(TaxReconciliation.Reconcile(From, To, TaxAccounts, [], []).IsBalanced);
        Assert.Throws<ArgumentException>(() => TaxReconciliation.Reconcile(To, From, TaxAccounts, [], []));
    }

    [Fact]
    public void GeneratedComposedDocumentsAndReversalsAlwaysReconcileToTheLedger()
    {
        var random = new Random(0x7A3C);

        for (var caseIndex = 0; caseIndex < 200; caseIndex++)
        {
            var expectations = new List<TaxLedgerExpectation>();
            var activity = new List<TaxAccountActivity>();

            for (var documentIndex = 0; documentIndex < random.Next(1, 6); documentIndex++)
            {
                var isOutput = random.Next(2) == 0;
                var kind = (TaxAdjustmentKind)random.Next(1, 4);
                var rate = random.Next(1, 17);
                var recoverable = isOutput ? 0 : random.Next(0, 101);
                var code = isOutput ? StandardOutput : StandardInput;
                var versions = new[]
                {
                    new TaxRateVersion(code.Code, 1, new DateOnly(2026, 1, 1), null, rate, recoverable, TaxRuleVersionStatus.Active, "SYNTHETIC", null)
                };
                var lines = Enumerable.Range(1, random.Next(1, 5))
                    .Select(lineNo => new TaxDocumentLineDefinition(
                        lineNo,
                        isOutput ? Revenue : Expense,
                        code,
                        versions,
                        isOutput ? OutputTaxAccount : InputTaxAccount,
                        random.Next(1, 500_000) / 1000m,
                        null))
                    .ToArray();
                var evaluation = TaxDocumentComposer.Compose(new TaxDocumentDefinition(
                    code.Direction,
                    kind,
                    random.Next(2) == 0 ? TaxPricingBasis.Exclusive : TaxPricingBasis.Inclusive,
                    new DateOnly(2026, 12, 10),
                    kind == TaxAdjustmentKind.Original ? null : new DateOnly(2026, 12, 1),
                    Jod,
                    isOutput ? Receivable : Payable,
                    7,
                    lines));
                Assert.True(evaluation.IsValid, string.Join(Environment.NewLine, evaluation.Errors));
                var composition = evaluation.Composition!;
                var reverse = random.Next(3) == 0;

                foreach (var isReversal in reverse ? new[] { false, true } : [false])
                {
                    activity.AddRange(composition.JournalLines.Select(line => isReversal
                        ? new TaxAccountActivity(line.AccountId, line.Credit, line.Debit)
                        : new TaxAccountActivity(line.AccountId, line.Debit, line.Credit)));
                    expectations.AddRange(composition.TaxFacts.Select(fact =>
                    {
                        var sign = TaxSubledger.EffectSign(fact.Result.AdjustmentKind, isReversal);
                        return new TaxLedgerExpectation(
                            isOutput ? OutputTaxAccount : InputTaxAccount,
                            fact.Result.Direction,
                            sign * fact.Result.TaxAmount,
                            sign * fact.Result.RecoverableTaxAmount);
                    }));
                }
            }

            var taxActivity = activity
                .Where(item => TaxAccounts.Contains(item.AccountId))
                .ToArray();
            var reconciliation = TaxReconciliation.Reconcile(From, To, TaxAccounts, expectations, taxActivity);
            Assert.True(
                reconciliation.IsBalanced,
                string.Join("; ", reconciliation.Lines.Select(line => $"{line.AccountId}:{line.Difference}")));

            var tampered = TaxReconciliation.Reconcile(
                From,
                To,
                TaxAccounts,
                expectations,
                [.. taxActivity, new TaxAccountActivity(OutputTaxAccount, 0.001m, 0m)]);
            Assert.False(tampered.IsBalanced);
        }
    }
}
