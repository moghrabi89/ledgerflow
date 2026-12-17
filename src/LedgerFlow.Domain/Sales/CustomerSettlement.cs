using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Sales;

public enum CustomerSettlementSourceKind : byte
{
    ReceiptVoucher = 1,
    CreditNote = 2,
    SalesReturn = 3,
    CustomerAdvance = 4
}

public enum CustomerAllocationStatus : byte
{
    Active = 1,
    Released = 2
}

public enum ReceivablesAgingBucket : byte
{
    NotDue = 0,
    Days1To30 = 1,
    Days31To60 = 2,
    Days61To90 = 3,
    Over90 = 4
}

public sealed record CustomerAllocationRequest(
    long TargetCustomerPartyId,
    long SourceCustomerPartyId,
    CustomerSettlementSourceKind SourceKind,
    decimal Amount,
    decimal TargetOpenAmount,
    decimal SourceAvailableAmount,
    DateOnly AllocationDate,
    DateOnly TargetDocumentDate,
    DateOnly SourceDate,
    byte CurrencyScale);

public sealed record ReceivablesOpenItem(
    long CustomerPartyId,
    long CustomerDocumentId,
    DateOnly DueDate,
    decimal OpenAmount);

public sealed record ReceivablesAgingTotals(
    decimal NotDue,
    decimal Days1To30,
    decimal Days31To60,
    decimal Days61To90,
    decimal Over90)
{
    public decimal Total => NotDue + Days1To30 + Days31To60 + Days61To90 + Over90;
}

public sealed record ReceivablesReconciliation(
    decimal SubledgerOpenTotal,
    decimal GeneralLedgerControlBalance)
{
    public decimal Difference => SubledgerOpenTotal - GeneralLedgerControlBalance;

    public bool IsReconciled => Difference == 0m;
}

public static class CustomerSettlementRules
{
    public static bool IsSettlementTarget(CustomerDocumentKind kind) =>
        kind is CustomerDocumentKind.Invoice
            or CustomerDocumentKind.SupplementaryInvoice
            or CustomerDocumentKind.DebitNote;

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

    public static IReadOnlyList<string> ValidateAllocation(CustomerAllocationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();

        if (!Enum.IsDefined(request.SourceKind))
        {
            errors.Add("Settlement source kind is invalid.");
        }

        if (request.TargetCustomerPartyId <= 0 || request.SourceCustomerPartyId <= 0)
        {
            errors.Add("Target and source customer Parties are required.");
        }
        else if (request.TargetCustomerPartyId != request.SourceCustomerPartyId)
        {
            errors.Add("Allocation target and source must belong to the same customer.");
        }

        if (request.Amount <= 0m)
        {
            errors.Add("Allocation amount must be greater than zero.");
        }
        else if (request.CurrencyScale > CurrencyRules.MaximumCurrencyScale ||
                 !CurrencyRules.HasScale(request.Amount, request.CurrencyScale))
        {
            errors.Add($"Allocation amount must not exceed {request.CurrencyScale} decimal places.");
        }

        if (request.Amount > request.TargetOpenAmount)
        {
            errors.Add("Allocation amount exceeds the open amount of the customer document.");
        }

        if (request.Amount > request.SourceAvailableAmount)
        {
            errors.Add("Allocation amount exceeds the unallocated amount of the settlement source.");
        }

        if (request.AllocationDate == default)
        {
            errors.Add("Allocation date is required.");
        }
        else if (request.AllocationDate < request.TargetDocumentDate || request.AllocationDate < request.SourceDate)
        {
            errors.Add("Allocation date must not precede the customer document or the settling source.");
        }

        return errors;
    }

    public static int OverdueDays(DateOnly dueDate, DateOnly asOfDate) =>
        asOfDate.DayNumber - dueDate.DayNumber;

    public static ReceivablesAgingBucket Bucket(DateOnly dueDate, DateOnly asOfDate)
    {
        var daysOverdue = OverdueDays(dueDate, asOfDate);
        if (daysOverdue <= 0)
        {
            return ReceivablesAgingBucket.NotDue;
        }

        if (daysOverdue <= 30)
        {
            return ReceivablesAgingBucket.Days1To30;
        }

        if (daysOverdue <= 60)
        {
            return ReceivablesAgingBucket.Days31To60;
        }

        return daysOverdue <= 90 ? ReceivablesAgingBucket.Days61To90 : ReceivablesAgingBucket.Over90;
    }

    public static ReceivablesAgingTotals Age(IEnumerable<ReceivablesOpenItem> items, DateOnly asOfDate)
    {
        ArgumentNullException.ThrowIfNull(items);

        decimal notDue = 0m, d30 = 0m, d60 = 0m, d90 = 0m, over = 0m;
        foreach (var item in items)
        {
            ArgumentNullException.ThrowIfNull(item);

            switch (Bucket(item.DueDate, asOfDate))
            {
                case ReceivablesAgingBucket.NotDue:
                    notDue += item.OpenAmount;
                    break;
                case ReceivablesAgingBucket.Days1To30:
                    d30 += item.OpenAmount;
                    break;
                case ReceivablesAgingBucket.Days31To60:
                    d60 += item.OpenAmount;
                    break;
                case ReceivablesAgingBucket.Days61To90:
                    d90 += item.OpenAmount;
                    break;
                default:
                    over += item.OpenAmount;
                    break;
            }
        }

        return new ReceivablesAgingTotals(notDue, d30, d60, d90, over);
    }

    public static ReceivablesReconciliation Reconcile(
        ReceivablesAgingTotals agingTotals,
        decimal generalLedgerControlBalance)
    {
        ArgumentNullException.ThrowIfNull(agingTotals);

        return new ReceivablesReconciliation(agingTotals.Total, generalLedgerControlBalance);
    }

    public static ReceivablesReconciliation Reconcile(
        decimal subledgerOpenTotal,
        decimal generalLedgerControlBalance) =>
        new(subledgerOpenTotal, generalLedgerControlBalance);
}
