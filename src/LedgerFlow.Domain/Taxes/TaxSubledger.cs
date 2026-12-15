namespace LedgerFlow.Domain.Taxes;

public sealed record TaxSubledgerEntry(
    long TaxFactId,
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    DateOnly TaxPointDate,
    string TaxCode,
    TaxFlowDirection Direction,
    TaxTreatment Treatment,
    TaxAdjustmentKind AdjustmentKind,
    bool IsReversal,
    string CurrencyCode,
    decimal NetAmount,
    decimal TaxAmount,
    decimal RecoverableTaxAmount,
    decimal NonRecoverableTaxAmount);

public sealed record TaxSubledgerLine(
    TaxSubledgerEntry Entry,
    int EffectSign,
    decimal SignedNetAmount,
    decimal SignedTaxAmount,
    decimal SignedRecoverableTaxAmount,
    decimal SignedNonRecoverableTaxAmount);

public sealed record TaxSubledgerCodeTotal(
    string TaxCode,
    TaxFlowDirection Direction,
    TaxTreatment Treatment,
    int EntryCount,
    decimal NetAmount,
    decimal TaxAmount,
    decimal RecoverableTaxAmount,
    decimal NonRecoverableTaxAmount);

public sealed record TaxSubledgerSummary(
    DateOnly FromDate,
    DateOnly ToDate,
    string? CurrencyCode,
    IReadOnlyList<TaxSubledgerLine> Lines,
    IReadOnlyList<TaxSubledgerCodeTotal> CodeTotals,
    decimal OutputTax,
    decimal RecoverableInputTax,
    decimal NonRecoverableInputTax,
    decimal NetTaxPayable);

public static class TaxSubledger
{
    public const int MaximumRangeDays = 366;

    public static int EffectSign(TaxAdjustmentKind adjustmentKind, bool isReversal)
    {
        var sign = adjustmentKind == TaxAdjustmentKind.Credit ? -1 : 1;
        return isReversal ? -sign : sign;
    }

    public static TaxSubledgerSummary Build(
        DateOnly fromDate,
        DateOnly toDate,
        IReadOnlyList<TaxSubledgerEntry> entries)
    {
        ArgumentNullException.ThrowIfNull(entries);

        if (toDate < fromDate)
        {
            throw new ArgumentException("The tax subledger range end must not precede its start.", nameof(toDate));
        }

        if (entries.Any(entry => entry.PostingDate < fromDate || entry.PostingDate > toDate))
        {
            throw new ArgumentException("Every tax subledger entry must be posted inside the requested range.", nameof(entries));
        }

        var currencies = entries.Select(entry => entry.CurrencyCode).Distinct(StringComparer.Ordinal).ToArray();
        if (currencies.Length > 1)
        {
            throw new ArgumentException("A tax subledger must be reported in a single currency.", nameof(entries));
        }

        var lines = entries
            .OrderBy(entry => entry.PostingDate)
            .ThenBy(entry => entry.JournalEntryId)
            .ThenBy(entry => entry.TaxFactId)
            .Select(entry =>
            {
                var sign = EffectSign(entry.AdjustmentKind, entry.IsReversal);
                return new TaxSubledgerLine(
                    entry,
                    sign,
                    sign * entry.NetAmount,
                    sign * entry.TaxAmount,
                    sign * entry.RecoverableTaxAmount,
                    sign * entry.NonRecoverableTaxAmount);
            })
            .ToArray();

        var codeTotals = lines
            .GroupBy(line => (line.Entry.TaxCode, line.Entry.Direction, line.Entry.Treatment))
            .OrderBy(group => group.Key.Direction)
            .ThenBy(group => group.Key.TaxCode, StringComparer.Ordinal)
            .Select(group => new TaxSubledgerCodeTotal(
                group.Key.TaxCode,
                group.Key.Direction,
                group.Key.Treatment,
                group.Count(),
                group.Sum(line => line.SignedNetAmount),
                group.Sum(line => line.SignedTaxAmount),
                group.Sum(line => line.SignedRecoverableTaxAmount),
                group.Sum(line => line.SignedNonRecoverableTaxAmount)))
            .ToArray();

        var outputTax = lines
            .Where(line => line.Entry.Direction == TaxFlowDirection.Output)
            .Sum(line => line.SignedTaxAmount);
        var recoverableInputTax = lines
            .Where(line => line.Entry.Direction == TaxFlowDirection.Input)
            .Sum(line => line.SignedRecoverableTaxAmount);
        var nonRecoverableInputTax = lines
            .Where(line => line.Entry.Direction == TaxFlowDirection.Input)
            .Sum(line => line.SignedNonRecoverableTaxAmount);

        return new TaxSubledgerSummary(
            fromDate,
            toDate,
            currencies.Length == 1 ? currencies[0] : null,
            lines,
            codeTotals,
            outputTax,
            recoverableInputTax,
            nonRecoverableInputTax,
            outputTax - recoverableInputTax);
    }
}
