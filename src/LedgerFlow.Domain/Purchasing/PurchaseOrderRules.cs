using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Purchasing;

public sealed record PurchaseOrderLineDefinition(
    int LineNo,
    string Description,
    long AccountId,
    decimal Quantity,
    decimal UnitPrice,
    string? TaxCode);

public sealed record PurchaseOrderDefinition(
    long SupplierPartyId,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    CurrencyDefinition Currency,
    IReadOnlyList<PurchaseOrderLineDefinition> Lines);

public static class PurchaseOrderRules
{
    public const int MaximumLines = 200;

    public static decimal LineAmount(decimal quantity, decimal unitPrice, byte currencyScale) =>
        CurrencyRules.RoundMonetary(quantity * unitPrice, currencyScale);

    public static decimal Total(PurchaseOrderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        return definition.Lines.Sum(line => LineAmount(line.Quantity, line.UnitPrice, definition.Currency.Scale));
    }

    public static IReadOnlyList<string> Validate(PurchaseOrderDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Currency);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();
        errors.AddRange(CurrencyRules.Validate(definition.Currency).Select(error => $"Order currency: {error}"));

        if (definition.SupplierPartyId <= 0)
        {
            errors.Add("A supplier Party is required.");
        }

        if (definition.OrderDate == default)
        {
            errors.Add("Order date is required.");
        }

        if (definition.ExpectedDate is { } expected && expected < definition.OrderDate)
        {
            errors.Add("Expected date must not precede the order date.");
        }

        if (definition.Lines.Count == 0 || definition.Lines.Count > MaximumLines)
        {
            errors.Add($"A purchase order must contain between 1 and {MaximumLines} lines.");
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

            if (line.AccountId <= 0)
            {
                errors.Add($"Line {line.LineNo}: an expense, inventory or asset account is required.");
            }

            if (!PurchaseMatching.IsValidQuantity(line.Quantity))
            {
                errors.Add($"Line {line.LineNo}: quantity must be positive with at most four decimals.");
            }

            if (!PurchaseMatching.IsValidUnitPrice(line.UnitPrice))
            {
                errors.Add($"Line {line.LineNo}: unit price must not be negative and has at most six decimals.");
            }
        }

        return errors;
    }
}
