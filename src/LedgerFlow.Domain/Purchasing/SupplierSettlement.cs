using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Purchasing;

public enum SupplierSettlementSourceKind : byte
{
    Payment = 1,
    CreditNote = 2
}

public enum SupplierAllocationStatus : byte
{
    Active = 1,
    Released = 2
}

public enum PayablesAgingBucket : byte
{
    NotDue = 0,
    Overdue1To30 = 1,
    Overdue31To60 = 2,
    Overdue61To90 = 3,
    OverdueOver90 = 4
}

public sealed record SupplierAllocationRequest(
    decimal Amount,
    decimal TargetOpenAmount,
    decimal SourceAvailableAmount,
    DateOnly AllocationDate,
    DateOnly TargetDocumentDate,
    DateOnly SourceDate,
    byte CurrencyScale);

public sealed record PayablesOpenItem(
    long SupplierPartyId,
    long SupplierDocumentId,
    DateOnly DueDate,
    decimal OpenAmount);

public sealed record PayablesAgingTotals(
    decimal NotDue,
    decimal Overdue1To30,
    decimal Overdue31To60,
    decimal Overdue61To90,
    decimal OverdueOver90)
{
    public decimal Total => NotDue + Overdue1To30 + Overdue31To60 + Overdue61To90 + OverdueOver90;
}

public static class SupplierSettlementRules
{
    public static bool IsSettlementTarget(SupplierDocumentKind kind) =>
        kind is SupplierDocumentKind.Invoice or SupplierDocumentKind.SupplementaryInvoice;

    public static decimal OpenAmount(decimal grossAmount, decimal activeAllocatedAmount)
    {
        if (grossAmount <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(grossAmount), grossAmount, "Gross amount must be positive.");
        }

        if (activeAllocatedAmount < 0m || activeAllocatedAmount > grossAmount)
        {
            throw new ArgumentOutOfRangeException(
                nameof(activeAllocatedAmount),
                activeAllocatedAmount,
                "Active allocations must be between zero and the gross amount.");
        }

        return grossAmount - activeAllocatedAmount;
    }

    public static IReadOnlyList<string> ValidateAllocation(SupplierAllocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();
        if (request.Amount <= 0m)
        {
            errors.Add("Allocation amount must be greater than zero.");
        }
        else if (CurrencyRules.RoundMonetary(request.Amount, request.CurrencyScale) != request.Amount)
        {
            errors.Add($"Allocation amount must not exceed {request.CurrencyScale} decimal places.");
        }

        if (request.Amount > request.TargetOpenAmount)
        {
            errors.Add("Allocation amount exceeds the open amount of the supplier document.");
        }

        if (request.Amount > request.SourceAvailableAmount)
        {
            errors.Add("Allocation amount exceeds the unallocated amount of the payment or credit note.");
        }

        if (request.AllocationDate == default)
        {
            errors.Add("Allocation date is required.");
        }
        else if (request.AllocationDate < request.TargetDocumentDate || request.AllocationDate < request.SourceDate)
        {
            errors.Add("Allocation date must not precede the supplier document or the settling source.");
        }

        return errors;
    }

    public static PayablesAgingBucket Bucket(DateOnly dueDate, DateOnly asOfDate)
    {
        var daysOverdue = asOfDate.DayNumber - dueDate.DayNumber;
        if (daysOverdue <= 0)
        {
            return PayablesAgingBucket.NotDue;
        }

        if (daysOverdue <= 30)
        {
            return PayablesAgingBucket.Overdue1To30;
        }

        if (daysOverdue <= 60)
        {
            return PayablesAgingBucket.Overdue31To60;
        }

        return daysOverdue <= 90 ? PayablesAgingBucket.Overdue61To90 : PayablesAgingBucket.OverdueOver90;
    }

    public static PayablesAgingTotals Age(IEnumerable<PayablesOpenItem> items, DateOnly asOfDate)
    {
        ArgumentNullException.ThrowIfNull(items);

        decimal notDue = 0m, d30 = 0m, d60 = 0m, d90 = 0m, over = 0m;
        foreach (var item in items)
        {
            switch (Bucket(item.DueDate, asOfDate))
            {
                case PayablesAgingBucket.NotDue:
                    notDue += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Overdue1To30:
                    d30 += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Overdue31To60:
                    d60 += item.OpenAmount;
                    break;
                case PayablesAgingBucket.Overdue61To90:
                    d90 += item.OpenAmount;
                    break;
                default:
                    over += item.OpenAmount;
                    break;
            }
        }

        return new PayablesAgingTotals(notDue, d30, d60, d90, over);
    }
}
