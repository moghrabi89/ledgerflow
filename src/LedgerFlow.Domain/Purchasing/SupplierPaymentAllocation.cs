using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Purchasing;

public sealed record PayableOpenItem(
    long DocumentId,
    string DocumentNumber,
    DateOnly DueDate,
    string CurrencyCode,
    decimal OpenAmount);

public sealed record PaymentAllocationLine(
    long DocumentId,
    decimal Amount);

public sealed record PaymentAllocationResult(
    string CurrencyCode,
    decimal PaymentAmount,
    IReadOnlyList<PaymentAllocationLine> Lines,
    decimal AllocatedAmount,
    decimal UnappliedAmount,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Errors.Count == 0;
}

public static class SupplierPaymentAllocator
{
    public static PaymentAllocationResult Validate(
        string currencyCode,
        byte currencyScale,
        decimal paymentAmount,
        IReadOnlyList<PaymentAllocationLine> requested,
        IReadOnlyList<PayableOpenItem> openItems)
    {
        ArgumentNullException.ThrowIfNull(requested);
        ArgumentNullException.ThrowIfNull(openItems);

        var errors = new List<string>();
        ValidatePayment(currencyCode, currencyScale, paymentAmount, errors);

        var lookup = new Dictionary<long, PayableOpenItem>();
        foreach (var item in openItems)
        {
            lookup[item.DocumentId] = item;
        }

        var seen = new HashSet<long>();
        var allocated = 0m;

        foreach (var line in requested)
        {
            if (!seen.Add(line.DocumentId))
            {
                errors.Add($"Document {line.DocumentId} is allocated more than once.");
                continue;
            }

            if (line.Amount <= 0m || !CurrencyRules.HasScale(line.Amount, currencyScale))
            {
                errors.Add($"Allocation for document {line.DocumentId} must be positive at the currency scale.");
                continue;
            }

            if (!lookup.TryGetValue(line.DocumentId, out var open))
            {
                errors.Add($"Document {line.DocumentId} is not an open payable.");
                continue;
            }

            if (!string.Equals(open.CurrencyCode, currencyCode, StringComparison.Ordinal))
            {
                errors.Add($"Document {line.DocumentId} is in a different currency than the payment.");
                continue;
            }

            if (open.OpenAmount <= 0m || line.Amount > open.OpenAmount)
            {
                errors.Add($"Allocation for document {line.DocumentId} exceeds its open amount.");
                continue;
            }

            allocated += line.Amount;
        }

        if (allocated > paymentAmount)
        {
            errors.Add("Allocated amount exceeds the payment amount.");
        }

        return new PaymentAllocationResult(
            currencyCode,
            paymentAmount,
            requested,
            allocated,
            paymentAmount - allocated,
            errors);
    }

    public static PaymentAllocationResult AutoAllocate(
        string currencyCode,
        byte currencyScale,
        decimal paymentAmount,
        IReadOnlyList<PayableOpenItem> openItems)
    {
        ArgumentNullException.ThrowIfNull(openItems);

        var errors = new List<string>();
        ValidatePayment(currencyCode, currencyScale, paymentAmount, errors);

        var lines = new List<PaymentAllocationLine>();
        var remaining = paymentAmount;

        if (errors.Count == 0)
        {
            var ordered = openItems
                .Where(item => item.OpenAmount > 0m &&
                    string.Equals(item.CurrencyCode, currencyCode, StringComparison.Ordinal))
                .OrderBy(item => item.DueDate)
                .ThenBy(item => item.DocumentNumber, StringComparer.Ordinal)
                .ThenBy(item => item.DocumentId);

            foreach (var item in ordered)
            {
                if (remaining <= 0m)
                {
                    break;
                }

                var amount = Math.Min(remaining, item.OpenAmount);
                lines.Add(new PaymentAllocationLine(item.DocumentId, amount));
                remaining -= amount;
            }
        }

        return new PaymentAllocationResult(
            currencyCode,
            paymentAmount,
            lines,
            paymentAmount - remaining,
            remaining,
            errors);
    }

    private static void ValidatePayment(
        string currencyCode,
        byte currencyScale,
        decimal paymentAmount,
        List<string> errors)
    {
        if (!CurrencyRules.IsCanonicalCurrencyCode(currencyCode))
        {
            errors.Add("Payment currency code must contain exactly three uppercase ASCII letters.");
        }

        if (paymentAmount <= 0m || !CurrencyRules.HasScale(paymentAmount, currencyScale))
        {
            errors.Add("Payment amount must be positive at the currency scale.");
        }
    }
}
