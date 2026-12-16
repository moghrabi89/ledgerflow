using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Purchasing;

public sealed record PurchaseMatchTolerance(
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent);

public enum PurchaseLineFulfilmentStatus : byte
{
    Open = 1,
    PartiallyReceived = 2,
    Received = 3,
    OverReceived = 4
}

public sealed record ReceiptMatchEvaluation(
    decimal OrderedQuantity,
    decimal ReceivedAfterQuantity,
    decimal MaximumAcceptableQuantity,
    IReadOnlyList<string> Errors)
{
    public bool IsAccepted => Errors.Count == 0;
}

public sealed record InvoiceMatchEvaluation(
    decimal InvoicedAfterQuantity,
    decimal UnitPriceVariance,
    IReadOnlyList<string> Errors)
{
    public bool IsMatched => Errors.Count == 0;
}

public static class PurchaseMatching
{
    public const int QuantityScale = 4;
    public const int UnitPriceScale = 6;
    public const decimal PercentBase = 100m;

    public static IReadOnlyList<string> Validate(PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        var errors = new List<string>();
        ValidatePercent(tolerance.OverReceiptPercent, "Over-receipt tolerance", errors);
        ValidatePercent(tolerance.UnderReceiptPercent, "Under-receipt tolerance", errors);
        ValidatePercent(tolerance.PriceVariancePercent, "Price variance tolerance", errors);
        return errors;
    }

    public static decimal MaximumAcceptableQuantity(decimal orderedQuantity, PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        return orderedQuantity + decimal.Round(
            orderedQuantity * tolerance.OverReceiptPercent / PercentBase,
            QuantityScale,
            MidpointRounding.ToEven);
    }

    public static decimal MinimumCompleteQuantity(decimal orderedQuantity, PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        return orderedQuantity - decimal.Round(
            orderedQuantity * tolerance.UnderReceiptPercent / PercentBase,
            QuantityScale,
            MidpointRounding.ToEven);
    }

    public static ReceiptMatchEvaluation EvaluateReceipt(
        decimal orderedQuantity,
        decimal alreadyReceivedQuantity,
        decimal receivingQuantity,
        PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        var errors = new List<string>(Validate(tolerance));

        if (orderedQuantity <= 0m || !CurrencyRules.HasScale(orderedQuantity, QuantityScale))
        {
            errors.Add("Ordered quantity must be positive with at most four decimals.");
        }

        if (alreadyReceivedQuantity < 0m || !CurrencyRules.HasScale(alreadyReceivedQuantity, QuantityScale))
        {
            errors.Add("Already received quantity must not be negative and has at most four decimals.");
        }

        if (receivingQuantity <= 0m || !CurrencyRules.HasScale(receivingQuantity, QuantityScale))
        {
            errors.Add("Receiving quantity must be positive with at most four decimals.");
        }

        if (errors.Count > 0)
        {
            return new ReceiptMatchEvaluation(orderedQuantity, alreadyReceivedQuantity, orderedQuantity, errors);
        }

        var receivedAfter = alreadyReceivedQuantity + receivingQuantity;
        var maximumAcceptable = MaximumAcceptableQuantity(orderedQuantity, tolerance);

        if (receivedAfter > maximumAcceptable)
        {
            errors.Add("Received quantity exceeds the ordered quantity plus the over-receipt tolerance.");
        }

        return new ReceiptMatchEvaluation(orderedQuantity, receivedAfter, maximumAcceptable, errors);
    }

    public static PurchaseLineFulfilmentStatus ClassifyFulfilment(
        decimal orderedQuantity,
        decimal receivedQuantity,
        PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        if (receivedQuantity <= 0m)
        {
            return PurchaseLineFulfilmentStatus.Open;
        }

        if (receivedQuantity > MaximumAcceptableQuantity(orderedQuantity, tolerance))
        {
            return PurchaseLineFulfilmentStatus.OverReceived;
        }

        return receivedQuantity >= MinimumCompleteQuantity(orderedQuantity, tolerance)
            ? PurchaseLineFulfilmentStatus.Received
            : PurchaseLineFulfilmentStatus.PartiallyReceived;
    }

    public static InvoiceMatchEvaluation EvaluateInvoice(
        decimal receivedQuantity,
        decimal alreadyInvoicedQuantity,
        decimal invoicingQuantity,
        decimal orderedUnitPrice,
        decimal invoiceUnitPrice,
        PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(tolerance);

        var errors = new List<string>(Validate(tolerance));

        if (receivedQuantity < 0m || !CurrencyRules.HasScale(receivedQuantity, QuantityScale))
        {
            errors.Add("Received quantity must not be negative and has at most four decimals.");
        }

        if (alreadyInvoicedQuantity < 0m || !CurrencyRules.HasScale(alreadyInvoicedQuantity, QuantityScale))
        {
            errors.Add("Already invoiced quantity must not be negative and has at most four decimals.");
        }

        if (invoicingQuantity <= 0m || !CurrencyRules.HasScale(invoicingQuantity, QuantityScale))
        {
            errors.Add("Invoicing quantity must be positive with at most four decimals.");
        }

        if (orderedUnitPrice < 0m || !CurrencyRules.HasScale(orderedUnitPrice, UnitPriceScale))
        {
            errors.Add("Ordered unit price must not be negative and has at most six decimals.");
        }

        if (invoiceUnitPrice < 0m || !CurrencyRules.HasScale(invoiceUnitPrice, UnitPriceScale))
        {
            errors.Add("Invoice unit price must not be negative and has at most six decimals.");
        }

        if (errors.Count > 0)
        {
            return new InvoiceMatchEvaluation(alreadyInvoicedQuantity, 0m, errors);
        }

        var invoicedAfter = alreadyInvoicedQuantity + invoicingQuantity;
        var variance = invoiceUnitPrice - orderedUnitPrice;
        var allowedVariance = decimal.Round(
            orderedUnitPrice * tolerance.PriceVariancePercent / PercentBase,
            UnitPriceScale,
            MidpointRounding.ToEven);

        if (invoicedAfter > receivedQuantity)
        {
            errors.Add("Invoiced quantity exceeds the received quantity; three-way match fails.");
        }

        if (Math.Abs(variance) > allowedVariance)
        {
            errors.Add("Invoice unit price differs from the order price beyond the price variance tolerance.");
        }

        return new InvoiceMatchEvaluation(invoicedAfter, variance, errors);
    }

    private static void ValidatePercent(decimal value, string label, List<string> errors)
    {
        if (value < 0m || value > PercentBase || !CurrencyRules.HasScale(value, 4))
        {
            errors.Add($"{label} must be between 0 and 100 with at most four decimals.");
        }
    }
}
