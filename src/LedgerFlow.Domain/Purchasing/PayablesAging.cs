namespace LedgerFlow.Domain.Purchasing;

public enum PayablesAgingBucket : byte
{
    Current = 0,
    Days1To30 = 1,
    Days31To60 = 2,
    Days61To90 = 3,
    Over90 = 4
}

public sealed record PayablesAgingItem(
    long SupplierPartyId,
    long DocumentId,
    string DocumentNumber,
    DateOnly DueDate,
    string CurrencyCode,
    decimal OpenAmount);

public sealed record PayablesAgingRow(
    long SupplierPartyId,
    string CurrencyCode,
    decimal Current,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90,
    decimal Total);

public sealed record PayablesAgingReport(
    DateOnly AsOfDate,
    IReadOnlyList<PayablesAgingRow> Rows,
    IReadOnlyList<PayablesAgingRow> CurrencyTotals);

public static class PayablesAging
{
    public static PayablesAgingBucket Classify(DateOnly dueDate, DateOnly asOfDate)
    {
        var daysPastDue = asOfDate.DayNumber - dueDate.DayNumber;

        if (daysPastDue <= 0)
        {
            return PayablesAgingBucket.Current;
        }

        if (daysPastDue <= 30)
        {
            return PayablesAgingBucket.Days1To30;
        }

        if (daysPastDue <= 60)
        {
            return PayablesAgingBucket.Days31To60;
        }

        return daysPastDue <= 90
            ? PayablesAgingBucket.Days61To90
            : PayablesAgingBucket.Over90;
    }

    public static PayablesAgingReport Build(
        IReadOnlyList<PayablesAgingItem> items,
        DateOnly asOfDate)
    {
        ArgumentNullException.ThrowIfNull(items);

        var rows = items
            .Where(item => item.OpenAmount != 0m)
            .GroupBy(item => (item.SupplierPartyId, item.CurrencyCode))
            .OrderBy(group => group.Key.SupplierPartyId)
            .ThenBy(group => group.Key.CurrencyCode, StringComparer.Ordinal)
            .Select(group => Summarize(group.Key.SupplierPartyId, group.Key.CurrencyCode, group, asOfDate))
            .ToList();

        var totals = new List<PayablesAgingRow>();
        foreach (var currency in rows.Select(row => row.CurrencyCode).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
        {
            var forCurrency = rows.Where(row => string.Equals(row.CurrencyCode, currency, StringComparison.Ordinal)).ToList();
            totals.Add(new PayablesAgingRow(
                0,
                currency,
                forCurrency.Sum(row => row.Current),
                forCurrency.Sum(row => row.Days1To30),
                forCurrency.Sum(row => row.Days31To60),
                forCurrency.Sum(row => row.Days61To90),
                forCurrency.Sum(row => row.Over90),
                forCurrency.Sum(row => row.Total)));
        }

        return new PayablesAgingReport(asOfDate, rows, totals);
    }

    private static PayablesAgingRow Summarize(
        long supplierPartyId,
        string currencyCode,
        IEnumerable<PayablesAgingItem> items,
        DateOnly asOfDate)
    {
        decimal current = 0m, d30 = 0m, d60 = 0m, d90 = 0m, over = 0m;

        foreach (var item in items)
        {
            switch (Classify(item.DueDate, asOfDate))
            {
                case PayablesAgingBucket.Current:
                    current += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Days1To30:
                    d30 += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Days31To60:
                    d60 += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Days61To90:
                    d90 += item.OpenAmount;
                    break;
                default:
                    over += item.OpenAmount;
                    break;
            }
        }

        return new PayablesAgingRow(
            supplierPartyId,
            currencyCode,
            current,
            d30,
            d60,
            d90,
            over,
            current + d30 + d60 + d90 + over);
    }
}
