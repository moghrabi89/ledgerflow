using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Sales;

public enum SalesQuotationStatus : byte
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Sent = 4,
    Converted = 5,
    Rejected = 6,
    Expired = 7,
    Cancelled = 8
}

public enum SalesQuotationAction : byte
{
    Submit = 1,
    Approve = 2,
    Reject = 3,
    Send = 4,
    ConvertToOrder = 5,
    Expire = 6,
    Cancel = 7
}

public enum SalesOrderStatus : byte
{
    Draft = 1,
    Submitted = 2,
    Approved = 3,
    Issued = 4,
    PartiallyInvoiced = 5,
    Invoiced = 6,
    Closed = 7,
    Cancelled = 8
}

public enum SalesOrderAction : byte
{
    Submit = 1,
    Approve = 2,
    Reject = 3,
    Issue = 4,
    Close = 5,
    Cancel = 6
}

public enum SalesLineFulfilmentStatus : byte
{
    Open = 1,
    PartiallyInvoiced = 2,
    Invoiced = 3,
    OverInvoiced = 4
}

public sealed record SalesOrderLineProgress(
    decimal OrderedQuantity,
    decimal InvoicedQuantity);

public sealed record SalesOrderLineDefinition(
    int LineNo,
    string Description,
    long RevenueAccountId,
    decimal Quantity,
    decimal UnitPrice,
    string? TaxCode);

public sealed record SalesOrderDefinition(
    long CustomerPartyId,
    DateOnly OrderDate,
    DateOnly? RequestedDeliveryDate,
    CurrencyDefinition Currency,
    IReadOnlyList<SalesOrderLineDefinition> Lines);

public static class SalesDocumentLifecycle
{
    private static readonly Dictionary<SalesQuotationStatus, SalesQuotationStatus[]> QuotationTransitions = new()
    {
        [SalesQuotationStatus.Draft] = [SalesQuotationStatus.Submitted, SalesQuotationStatus.Cancelled],
        [SalesQuotationStatus.Submitted] = [SalesQuotationStatus.Approved, SalesQuotationStatus.Rejected, SalesQuotationStatus.Cancelled],
        [SalesQuotationStatus.Approved] = [SalesQuotationStatus.Sent, SalesQuotationStatus.Converted, SalesQuotationStatus.Expired, SalesQuotationStatus.Cancelled],
        [SalesQuotationStatus.Sent] = [SalesQuotationStatus.Converted, SalesQuotationStatus.Expired, SalesQuotationStatus.Cancelled],
        [SalesQuotationStatus.Converted] = [],
        [SalesQuotationStatus.Rejected] = [SalesQuotationStatus.Draft, SalesQuotationStatus.Cancelled],
        [SalesQuotationStatus.Expired] = [],
        [SalesQuotationStatus.Cancelled] = []
    };

    private static readonly Dictionary<SalesOrderStatus, SalesOrderStatus[]> OrderTransitions = new()
    {
        [SalesOrderStatus.Draft] = [SalesOrderStatus.Submitted, SalesOrderStatus.Cancelled],
        [SalesOrderStatus.Submitted] = [SalesOrderStatus.Approved, SalesOrderStatus.Draft, SalesOrderStatus.Cancelled],
        [SalesOrderStatus.Approved] = [SalesOrderStatus.Issued, SalesOrderStatus.Cancelled],
        [SalesOrderStatus.Issued] = [SalesOrderStatus.PartiallyInvoiced, SalesOrderStatus.Invoiced, SalesOrderStatus.Cancelled],
        [SalesOrderStatus.PartiallyInvoiced] = [SalesOrderStatus.PartiallyInvoiced, SalesOrderStatus.Invoiced, SalesOrderStatus.Closed],
        [SalesOrderStatus.Invoiced] = [SalesOrderStatus.Closed],
        [SalesOrderStatus.Closed] = [],
        [SalesOrderStatus.Cancelled] = []
    };

    public static bool CanTransition(SalesQuotationStatus from, SalesQuotationStatus to) =>
        QuotationTransitions.TryGetValue(from, out var allowed) && Array.Exists(allowed, status => status == to);

    public static bool CanTransition(SalesOrderStatus from, SalesOrderStatus to) =>
        OrderTransitions.TryGetValue(from, out var allowed) && Array.Exists(allowed, status => status == to);

    public static SalesQuotationStatus Target(SalesQuotationAction action) =>
        action switch
        {
            SalesQuotationAction.Submit => SalesQuotationStatus.Submitted,
            SalesQuotationAction.Approve => SalesQuotationStatus.Approved,
            SalesQuotationAction.Reject => SalesQuotationStatus.Rejected,
            SalesQuotationAction.Send => SalesQuotationStatus.Sent,
            SalesQuotationAction.ConvertToOrder => SalesQuotationStatus.Converted,
            SalesQuotationAction.Expire => SalesQuotationStatus.Expired,
            SalesQuotationAction.Cancel => SalesQuotationStatus.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown sales quotation action.")
        };

    public static SalesOrderStatus Target(SalesOrderAction action) =>
        action switch
        {
            SalesOrderAction.Submit => SalesOrderStatus.Submitted,
            SalesOrderAction.Approve => SalesOrderStatus.Approved,
            SalesOrderAction.Reject => SalesOrderStatus.Draft,
            SalesOrderAction.Issue => SalesOrderStatus.Issued,
            SalesOrderAction.Close => SalesOrderStatus.Closed,
            SalesOrderAction.Cancel => SalesOrderStatus.Cancelled,
            _ => throw new ArgumentOutOfRangeException(nameof(action), action, "Unknown sales order action.")
        };

    public static bool RequiresSegregationOfDuties(SalesQuotationAction action) =>
        action is SalesQuotationAction.Approve or SalesQuotationAction.Reject;

    public static bool RequiresSegregationOfDuties(SalesOrderAction action) =>
        action is SalesOrderAction.Approve or SalesOrderAction.Reject;

    public static bool CanPerformAction(SalesQuotationAction action, long creatorUserId, long actorUserId) =>
        creatorUserId > 0 &&
        actorUserId > 0 &&
        (!RequiresSegregationOfDuties(action) || creatorUserId != actorUserId);

    public static bool CanPerformAction(SalesOrderAction action, long creatorUserId, long actorUserId) =>
        creatorUserId > 0 &&
        actorUserId > 0 &&
        (!RequiresSegregationOfDuties(action) || creatorUserId != actorUserId);

    public static bool AcceptsInvoices(SalesOrderStatus status) =>
        status is SalesOrderStatus.Issued or SalesOrderStatus.PartiallyInvoiced;

    public static bool CanCancelOrder(decimal totalInvoicedQuantity) =>
        totalInvoicedQuantity == 0m;

    public static SalesLineFulfilmentStatus ClassifyLineFulfilment(decimal orderedQuantity, decimal invoicedQuantity)
    {
        if (orderedQuantity <= 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(orderedQuantity), orderedQuantity, "Ordered quantity must be positive.");
        }

        if (invoicedQuantity < 0m)
        {
            throw new ArgumentOutOfRangeException(nameof(invoicedQuantity), invoicedQuantity, "Invoiced quantity must not be negative.");
        }

        if (invoicedQuantity == 0m)
        {
            return SalesLineFulfilmentStatus.Open;
        }

        if (invoicedQuantity > orderedQuantity)
        {
            return SalesLineFulfilmentStatus.OverInvoiced;
        }

        return invoicedQuantity == orderedQuantity
            ? SalesLineFulfilmentStatus.Invoiced
            : SalesLineFulfilmentStatus.PartiallyInvoiced;
    }

    public static SalesOrderStatus StatusAfterInvoicing(IReadOnlyCollection<SalesOrderLineProgress> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        if (lines.Count == 0)
        {
            throw new ArgumentException("A sales order has at least one line.", nameof(lines));
        }

        var statuses = lines
            .Select(line =>
            {
                ArgumentNullException.ThrowIfNull(line);
                return ClassifyLineFulfilment(line.OrderedQuantity, line.InvoicedQuantity);
            })
            .ToArray();

        return StatusAfterInvoicing(statuses);
    }

    public static SalesOrderStatus StatusAfterInvoicing(IReadOnlyCollection<SalesLineFulfilmentStatus> lineStatuses)
    {
        ArgumentNullException.ThrowIfNull(lineStatuses);

        if (lineStatuses.Count == 0)
        {
            throw new ArgumentException("A sales order has at least one line.", nameof(lineStatuses));
        }

        if (lineStatuses.Contains(SalesLineFulfilmentStatus.OverInvoiced))
        {
            throw new ArgumentException("An over-invoiced line must be rejected before the order status is derived.", nameof(lineStatuses));
        }

        if (lineStatuses.All(status => status == SalesLineFulfilmentStatus.Open))
        {
            return SalesOrderStatus.Issued;
        }

        return lineStatuses.All(status => status == SalesLineFulfilmentStatus.Invoiced)
            ? SalesOrderStatus.Invoiced
            : SalesOrderStatus.PartiallyInvoiced;
    }
}

public static class SalesOrderRules
{
    public const int MaximumLines = 200;
    public const int QuantityScale = 4;
    public const int UnitPriceScale = 6;

    public static bool IsValidQuantity(decimal quantity) =>
        quantity > 0m && CurrencyRules.HasScale(quantity, QuantityScale);

    public static bool IsValidUnitPrice(decimal unitPrice) =>
        unitPrice >= 0m && CurrencyRules.HasScale(unitPrice, UnitPriceScale);

    public static decimal LineAmount(decimal quantity, decimal unitPrice, byte currencyScale) =>
        CurrencyRules.RoundMonetary(quantity * unitPrice, currencyScale);

    public static decimal Total(SalesOrderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Currency);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        return definition.Lines.Sum(line => LineAmount(line.Quantity, line.UnitPrice, definition.Currency.Scale));
    }

    public static IReadOnlyList<string> Validate(SalesOrderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Currency);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();
        errors.AddRange(CurrencyRules.Validate(definition.Currency).Select(error => $"Order currency: {error}"));

        if (definition.CustomerPartyId <= 0)
        {
            errors.Add("A customer Party is required.");
        }

        if (definition.OrderDate == default)
        {
            errors.Add("Order date is required.");
        }

        if (definition.RequestedDeliveryDate is { } requested && requested < definition.OrderDate)
        {
            errors.Add("Requested delivery date must not precede the order date.");
        }

        if (definition.Lines.Count == 0 || definition.Lines.Count > MaximumLines)
        {
            errors.Add($"A sales order must contain between 1 and {MaximumLines} lines.");
        }

        var seen = new HashSet<int>();
        foreach (var line in definition.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.LineNo <= 0 || !seen.Add(line.LineNo))
            {
                errors.Add($"Line {line.LineNo}: line numbers must be positive and unique.");
            }

            var descriptionLength = line.Description?.Trim().Length ?? 0;
            if (descriptionLength is < 1 or > 500)
            {
                errors.Add($"Line {line.LineNo}: description is required and must not exceed 500 characters.");
            }

            if (line.RevenueAccountId <= 0)
            {
                errors.Add($"Line {line.LineNo}: a revenue account is required.");
            }

            if (!IsValidQuantity(line.Quantity))
            {
                errors.Add($"Line {line.LineNo}: quantity must be positive with at most four decimals.");
            }

            if (!IsValidUnitPrice(line.UnitPrice))
            {
                errors.Add($"Line {line.LineNo}: unit price must not be negative and has at most six decimals.");
            }
        }

        return errors;
    }
}
