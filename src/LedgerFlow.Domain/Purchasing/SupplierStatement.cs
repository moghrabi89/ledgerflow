namespace LedgerFlow.Domain.Purchasing;

public enum SupplierStatementEntryKind : byte
{
    Invoice = 1,
    DebitNote = 2,
    CreditNote = 3,
    Payment = 4,
    Advance = 5,
    Reversal = 6
}

public sealed record SupplierStatementEntry(
    DateOnly Date,
    string DocumentNumber,
    SupplierStatementEntryKind Kind,
    decimal Debit,
    decimal Credit);

public sealed record SupplierStatementLine(
    SupplierStatementEntry Entry,
    decimal RunningBalance);

public sealed record SupplierStatement(
    string CurrencyCode,
    decimal OpeningBalance,
    IReadOnlyList<SupplierStatementLine> Lines,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal ClosingBalance);

public static class SupplierStatementBuilder
{
    public static SupplierStatement Build(
        string currencyCode,
        decimal openingBalance,
        IReadOnlyList<SupplierStatementEntry> entries)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currencyCode);
        ArgumentNullException.ThrowIfNull(entries);

        foreach (var entry in entries)
        {
            if (entry.Debit < 0m || entry.Credit < 0m || (entry.Debit > 0m && entry.Credit > 0m))
            {
                throw new ArgumentException(
                    "A statement entry carries exactly one non-negative side.",
                    nameof(entries));
            }
        }

        var running = openingBalance;
        var lines = new List<SupplierStatementLine>(entries.Count);

        foreach (var entry in entries.OrderBy(item => item.Date))
        {
            running += entry.Credit - entry.Debit;
            lines.Add(new SupplierStatementLine(entry, running));
        }

        return new SupplierStatement(
            currencyCode,
            openingBalance,
            lines,
            entries.Sum(item => item.Debit),
            entries.Sum(item => item.Credit),
            running);
    }
}
