using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Domain.Tests;

public sealed class PayablesAgingTests
{
    private static readonly DateOnly AsOf = new(2026, 12, 31);

    [Fact]
    public void BucketBoundariesAreInclusiveOfTheUpperDay()
    {
        Assert.Equal(PayablesAgingBucket.Current, PayablesAging.Classify(AsOf.AddDays(5), AsOf));
        Assert.Equal(PayablesAgingBucket.Current, PayablesAging.Classify(AsOf, AsOf));
        Assert.Equal(PayablesAgingBucket.Days1To30, PayablesAging.Classify(AsOf.AddDays(-1), AsOf));
        Assert.Equal(PayablesAgingBucket.Days1To30, PayablesAging.Classify(AsOf.AddDays(-30), AsOf));
        Assert.Equal(PayablesAgingBucket.Days31To60, PayablesAging.Classify(AsOf.AddDays(-31), AsOf));
        Assert.Equal(PayablesAgingBucket.Days31To60, PayablesAging.Classify(AsOf.AddDays(-60), AsOf));
        Assert.Equal(PayablesAgingBucket.Days61To90, PayablesAging.Classify(AsOf.AddDays(-61), AsOf));
        Assert.Equal(PayablesAgingBucket.Days61To90, PayablesAging.Classify(AsOf.AddDays(-90), AsOf));
        Assert.Equal(PayablesAgingBucket.Over90, PayablesAging.Classify(AsOf.AddDays(-91), AsOf));
    }

    [Fact]
    public void ReportGroupsBySupplierAndCurrencyAndTotalsPerCurrency()
    {
        PayablesAgingItem[] items =
        [
            new(1, 11, "PI-1", AsOf.AddDays(5), "JOD", 100m),
            new(1, 12, "PI-2", AsOf.AddDays(-10), "JOD", 50m),
            new(1, 13, "PI-3", AsOf.AddDays(-45), "JOD", 25m),
            new(1, 14, "PI-4", AsOf.AddDays(-100), "USD", 7m),
            new(2, 21, "PI-5", AsOf.AddDays(-70), "JOD", 40m),
            new(2, 22, "DN-1", AsOf.AddDays(-5), "JOD", -10m),
            new(2, 23, "PI-6", AsOf.AddDays(-5), "JOD", 0m)
        ];

        var report = PayablesAging.Build(items, AsOf);

        Assert.Equal(3, report.Rows.Count);
        var first = report.Rows[0];
        Assert.Equal((1L, "JOD"), (first.SupplierPartyId, first.CurrencyCode));
        Assert.Equal(100m, first.Current);
        Assert.Equal(50m, first.Days1To30);
        Assert.Equal(25m, first.Days31To60);
        Assert.Equal(175m, first.Total);

        var usd = report.Rows[1];
        Assert.Equal((1L, "USD"), (usd.SupplierPartyId, usd.CurrencyCode));
        Assert.Equal(7m, usd.Over90);

        var second = report.Rows[2];
        Assert.Equal(-10m, second.Days1To30);
        Assert.Equal(40m, second.Days61To90);
        Assert.Equal(30m, second.Total);

        Assert.Equal(2, report.CurrencyTotals.Count);
        var jod = report.CurrencyTotals[0];
        Assert.Equal("JOD", jod.CurrencyCode);
        Assert.Equal(100m, jod.Current);
        Assert.Equal(40m, jod.Days1To30);
        Assert.Equal(25m, jod.Days31To60);
        Assert.Equal(40m, jod.Days61To90);
        Assert.Equal(0m, jod.Over90);
        Assert.Equal(205m, jod.Total);
        Assert.Equal(7m, report.CurrencyTotals[1].Total);
    }

    [Fact]
    public void EmptyInputProducesAnEmptyReport()
    {
        var report = PayablesAging.Build([], AsOf);

        Assert.Empty(report.Rows);
        Assert.Empty(report.CurrencyTotals);
    }
}
