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
    decimal ReceivedAfterQuantity,
    decimal MaximumAcceptableQuantity,
    IReadOnlyList<string> Errors)
{
    public bool IsAccepted => Errors.Count == 0;
}

public sealed record InvoiceLineMatchRequest(
    PurchaseMatchingMode Mode,
    decimal OrderedQuantity,
    decimal ReceivedQuantity,
    decimal AlreadyInvoicedQuantity,
    decimal InvoicingQuantity,
    decimal OrderedUnitPrice,
    decimal InvoiceUnitPrice);

public sealed record InvoiceMatchEvaluation(
    decimal InvoicedAfterQuantity,
    decimal QuantityLimit,
    decimal UnitPriceVariance,
    IReadOnlyList<string> Errors)
{
    public bool IsMatched => Errors.Count == 0;
}

public static class PurchaseMatching
{
    public const int QuantityScale = 4;
    public const int UnitPriceScale = 6;
    public const int PercentScale = 4;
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

    public static bool IsValidQuantity(decimal quantity) =>
        quantity > 0m && CurrencyRules.HasScale(quantity, QuantityScale);

    public static bool IsValidUnitPrice(decimal unitPrice) =>
        unitPrice >= 0m && CurrencyRules.HasScale(unitPrice, UnitPriceScale);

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

        if (!IsValidQuantity(orderedQuantity))
        {
            errors.Add("Ordered quantity must be positive with at most four decimals.");
        }

        if (alreadyReceivedQuantity < 0m || !CurrencyRules.HasScale(alreadyReceivedQuantity, QuantityScale))
        {
            errors.Add("Already received quantity must not be negative and has at most four decimals.");
        }

        if (!IsValidQuantity(receivingQuantity))
        {
            errors.Add("Receiving quantity must be positive with at most four decimals.");
        }

        if (errors.Count > 0)
        {
            return new ReceiptMatchEvaluation(alreadyReceivedQuantity, 0m, errors);
        }

        var receivedAfter = alreadyReceivedQuantity + receivingQuantity;
        var maximumAcceptable = MaximumAcceptableQuantity(orderedQuantity, tolerance);

        if (receivedAfter > maximumAcceptable)
        {
            errors.Add("Received quantity exceeds the ordered quantity plus the over-receipt tolerance.");
        }

        return new ReceiptMatchEvaluation(receivedAfter, maximumAcceptable, errors);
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

    public static InvoiceMatchEvaluation EvaluateInvoiceLine(
        InvoiceLineMatchRequest request,
        PurchaseMatchTolerance tolerance)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(tolerance);

        var errors = new List<string>(Validate(tolerance));

        if (!Enum.IsDefined(request.Mode) || request.Mode == PurchaseMatchingMode.NotRequired)
        {
            errors.Add("Order-line matching requires the two-way or three-way matching mode.");
        }

        if (!IsValidQuantity(request.OrderedQuantity))
        {
            errors.Add("Ordered quantity must be positive with at most four decimals.");
        }

        if (request.ReceivedQuantity < 0m || !CurrencyRules.HasScale(request.ReceivedQuantity, QuantityScale))
        {
            errors.Add("Received quantity must not be negative and has at most four decimals.");
        }

        if (request.AlreadyInvoicedQuantity < 0m || !CurrencyRules.HasScale(request.AlreadyInvoicedQuantity, QuantityScale))
        {
            errors.Add("Already invoiced quantity must not be negative and has at most four decimals.");
        }

        if (!IsValidQuantity(request.InvoicingQuantity))
        {
            errors.Add("Invoicing quantity must be positive with at most four decimals.");
        }

        if (!IsValidUnitPrice(request.OrderedUnitPrice))
        {
            errors.Add("Ordered unit price must not be negative and has at most six decimals.");
        }

        if (!IsValidUnitPrice(request.InvoiceUnitPrice))
        {
            errors.Add("Invoice unit price must not be negative and has at most six decimals.");
        }

        if (errors.Count > 0)
        {
            return new InvoiceMatchEvaluation(request.AlreadyInvoicedQuantity, 0m, 0m, errors);
        }

        var quantityLimit = request.Mode == PurchaseMatchingMode.ThreeWay
            ? request.ReceivedQuantity
            : MaximumAcceptableQuantity(request.OrderedQuantity, tolerance);
        var invoicedAfter = request.AlreadyInvoicedQuantity + request.InvoicingQuantity;
        var variance = request.InvoiceUnitPrice - request.OrderedUnitPrice;
        var allowedVariance = decimal.Round(
            request.OrderedUnitPrice * tolerance.PriceVariancePercent / PercentBase,
            UnitPriceScale,
            MidpointRounding.ToEven);

        if (invoicedAfter > quantityLimit)
        {
            errors.Add(request.Mode == PurchaseMatchingMode.ThreeWay
                ? "Invoiced quantity exceeds the received quantity."
                : "Invoiced quantity exceeds the ordered quantity plus the over-receipt tolerance.");
        }

        if (Math.Abs(variance) > allowedVariance)
        {
            errors.Add("Invoice unit price differs from the order price beyond the price variance tolerance.");
        }

        return new InvoiceMatchEvaluation(invoicedAfter, quantityLimit, variance, errors);
    }

    private static void ValidatePercent(decimal value, string label, List<string> errors)
    {
        if (value < 0m || value > PercentBase || !CurrencyRules.HasScale(value, PercentScale))
        {
            errors.Add($"{label} must be between 0 and 100 with at most four decimals.");
        }
    }
}
