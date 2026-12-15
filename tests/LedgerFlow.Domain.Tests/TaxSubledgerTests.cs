using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxSubledgerTests
{
    private static readonly DateOnly From = new(2026, 12, 1);
    private static readonly DateOnly To = new(2026, 12, 31);

    [Theory]
    [InlineData(TaxAdjustmentKind.Original, false, 1)]
    [InlineData(TaxAdjustmentKind.Debit, false, 1)]
    [InlineData(TaxAdjustmentKind.Credit, false, -1)]
    [InlineData(TaxAdjustmentKind.Original, true, -1)]
    [InlineData(TaxAdjustmentKind.Debit, true, -1)]
    [InlineData(TaxAdjustmentKind.Credit, true, 1)]
    public void EffectSignFollowsAdjustmentKindAndReversal(TaxAdjustmentKind kind, bool isReversal, int expected) =>
        Assert.Equal(expected, TaxSubledger.EffectSign(kind, isReversal));

    [Fact]
    public void SummaryNetsCreditsAndReversalsAndSeparatesRecoverability()
    {
        var summary = TaxSubledger.Build(
            From,
            To,
            [
                Entry(1, 10, new DateOnly(2026, 12, 10), "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Original, false, 100.000m, 16.000m, 0m, 0m),
                Entry(2, 11, new DateOnly(2026, 12, 11), "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Credit, false, 25.000m, 4.000m, 0m, 0m),
                Entry(3, 12, new DateOnly(2026, 12, 12), "IN-STD", TaxFlowDirection.Input, TaxAdjustmentKind.Original, false, 50.000m, 8.000m, 6.000m, 2.000m),
                Entry(4, 13, new DateOnly(2026, 12, 20), "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Original, true, 100.000m, 16.000m, 0m, 0m),
                Entry(5, 14, new DateOnly(2026, 12, 21), "OUT-ZERO", TaxFlowDirection.Output, TaxAdjustmentKind.Original, false, 70.000m, 0m, 0m, 0m, TaxTreatment.ZeroRated)
            ]);

        Assert.Equal("JOD", summary.CurrencyCode);
        Assert.Equal(5, summary.Lines.Count);
        Assert.Equal(-4.000m, summary.OutputTax);
        Assert.Equal(6.000m, summary.RecoverableInputTax);
        Assert.Equal(2.000m, summary.NonRecoverableInputTax);
        Assert.Equal(-10.000m, summary.NetTaxPayable);

        var standard = Assert.Single(summary.CodeTotals, total => total.TaxCode == "OUT-STD");
        Assert.Equal(3, standard.EntryCount);
        Assert.Equal(-25.000m, standard.NetAmount);
        Assert.Equal(-4.000m, standard.TaxAmount);

        var zeroRated = Assert.Single(summary.CodeTotals, total => total.TaxCode == "OUT-ZERO");
        Assert.Equal(TaxTreatment.ZeroRated, zeroRated.Treatment);
        Assert.Equal(70.000m, zeroRated.NetAmount);

        Assert.Equal([TaxFlowDirection.Output, TaxFlowDirection.Output, TaxFlowDirection.Input], summary.CodeTotals.Select(total => total.Direction).ToArray());
        Assert.Equal([1L, 2L, 3L, 4L, 5L], summary.Lines.Select(line => line.Entry.TaxFactId).ToArray());
        Assert.Equal(-16.000m, summary.Lines.Single(line => line.Entry.TaxFactId == 4).SignedTaxAmount);
    }

    [Fact]
    public void EmptyRangeProducesZeroTotalsAndInvalidInputFailsClosed()
    {
        var empty = TaxSubledger.Build(From, To, []);
        Assert.Null(empty.CurrencyCode);
        Assert.Empty(empty.Lines);
        Assert.Equal(0m, empty.NetTaxPayable);

        Assert.Throws<ArgumentException>(() => TaxSubledger.Build(To, From, []));
        Assert.Throws<ArgumentException>(() => TaxSubledger.Build(
            From,
            To,
            [Entry(1, 10, new DateOnly(2027, 1, 1), "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Original, false, 1m, 0.160m, 0m, 0m)]));
        Assert.Throws<ArgumentException>(() => TaxSubledger.Build(
            From,
            To,
            [
                Entry(1, 10, From, "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Original, false, 1m, 0.160m, 0m, 0m),
                Entry(2, 11, From, "OUT-STD", TaxFlowDirection.Output, TaxAdjustmentKind.Original, false, 1m, 0.160m, 0m, 0m) with { CurrencyCode = "USD" }
            ]));
    }

    [Fact]
    public void GeneratedReversalsAlwaysNeutralizeTheirOriginalEffect()
    {
        var random = new Random(0x5B1D);

        for (var caseIndex = 0; caseIndex < 256; caseIndex++)
        {
            var originals = Enumerable.Range(1, random.Next(1, 12))
                .Select(index =>
                {
                    var net = random.Next(1, 1_000_000) / 1000m;
                    var tax = Math.Round(net * random.Next(0, 17) / 100m, 3, MidpointRounding.ToEven);
                    var recoverable = Math.Round(tax * random.Next(0, 101) / 100m, 3, MidpointRounding.ToEven);
                    return Entry(
                        index,
                        index,
                        From.AddDays(random.Next(0, 31)),
                        random.Next(2) == 0 ? "OUT-GEN" : "IN-GEN",
                        random.Next(2) == 0 ? TaxFlowDirection.Output : TaxFlowDirection.Input,
                        (TaxAdjustmentKind)random.Next(1, 4),
                        false,
                        net,
                        tax,
                        recoverable,
                        tax - recoverable);
                })
                .ToArray();
            var reversed = originals
                .Where(_ => random.Next(2) == 0)
                .ToArray();
            var reversals = reversed
                .Select(entry => entry with { TaxFactId = entry.TaxFactId + 1000, JournalEntryId = entry.JournalEntryId + 1000, IsReversal = true })
                .ToArray();

            var withReversals = TaxSubledger.Build(From, To, [.. originals, .. reversals]);
            var remaining = TaxSubledger.Build(From, To, [.. originals.Except(reversed)]);

            Assert.Equal(remaining.OutputTax, withReversals.OutputTax);
            Assert.Equal(remaining.RecoverableInputTax, withReversals.RecoverableInputTax);
            Assert.Equal(remaining.NonRecoverableInputTax, withReversals.NonRecoverableInputTax);
            Assert.Equal(remaining.NetTaxPayable, withReversals.NetTaxPayable);
            Assert.Equal(withReversals.OutputTax - withReversals.RecoverableInputTax, withReversals.NetTaxPayable);
            Assert.Equal(
                withReversals.Lines.Sum(line => line.SignedTaxAmount),
                withReversals.CodeTotals.Sum(total => total.TaxAmount));
        }
    }

    private static TaxSubledgerEntry Entry(
        long factId,
        long journalId,
        DateOnly postingDate,
        string code,
        TaxFlowDirection direction,
        TaxAdjustmentKind kind,
        bool isReversal,
        decimal net,
        decimal tax,
        decimal recoverable,
        decimal nonRecoverable,
        TaxTreatment treatment = TaxTreatment.Standard) =>
        new(
            factId,
            journalId,
            $"TX-2026-{journalId:000000}",
            postingDate,
            postingDate,
            code,
            direction,
            treatment,
            kind,
            isReversal,
            "JOD",
            net,
            tax,
            recoverable,
            nonRecoverable);
}
