namespace LedgerFlow.Domain.Inventory;

public sealed record ValuationPolicyDefinition(
    DateOnly EffectiveFromDate,
    InventoryValuationMethod Method,
    bool AllowNegativeStock = false);

public static class ValuationPolicyRules
{
    public const string InvalidPolicyErrorCode = "INV_INVALID_VALUATION_POLICY";
    public const string RetroactivePolicyChangeBlockedErrorCode = "INV_RETROACTIVE_POLICY_CHANGE_BLOCKED";

    public static IReadOnlyList<string> ValidatePolicy(ValuationPolicyDefinition policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var errors = new List<string>();

        if (policy.EffectiveFromDate == default)
        {
            errors.Add("Valuation policy effective-from date is required.");
        }

        if (!Enum.IsDefined(policy.Method))
        {
            errors.Add($"Inventory valuation method '{policy.Method}' is not supported.");
        }

        return errors;
    }

    public static void EnsureValidPolicy(ValuationPolicyDefinition policy)
    {
        var errors = ValidatePolicy(policy);
        if (errors.Count > 0)
        {
            throw new InventoryDomainException(
                InvalidPolicyErrorCode,
                string.Join(" ", errors));
        }
    }

    public static void EnsureNonRetroactivePolicyChange(
        ValuationPolicyDefinition proposedPolicy,
        DateOnly? lastPostedMovementDate)
    {
        EnsureValidPolicy(proposedPolicy);

        if (lastPostedMovementDate.HasValue &&
            proposedPolicy.EffectiveFromDate <= lastPostedMovementDate.Value)
        {
            throw new InventoryDomainException(
                RetroactivePolicyChangeBlockedErrorCode,
                $"Valuation policy change effective {proposedPolicy.EffectiveFromDate:yyyy-MM-dd} cannot be applied retroactively on or before the last posted stock movement date ({lastPostedMovementDate.Value:yyyy-MM-dd}).");
        }
    }

    public static ValuationPolicyDefinition ResolveEffectivePolicy(
        IReadOnlyList<ValuationPolicyDefinition> policies,
        DateOnly asOfDate)
    {
        ArgumentNullException.ThrowIfNull(policies);

        if (asOfDate == default)
        {
            throw new InventoryDomainException(
                InvalidPolicyErrorCode,
                "As-of date is required to resolve an effective valuation policy.");
        }

        if (policies.Count == 0)
        {
            throw new InventoryDomainException(
                InvalidPolicyErrorCode,
                "At least one valuation policy must be configured.");
        }

        var seenDates = new HashSet<DateOnly>();
        ValuationPolicyDefinition? selected = null;

        foreach (var policy in policies)
        {
            EnsureValidPolicy(policy);

            if (!seenDates.Add(policy.EffectiveFromDate))
            {
                throw new InventoryDomainException(
                    InvalidPolicyErrorCode,
                    $"Duplicate valuation policy effective-from date '{policy.EffectiveFromDate:yyyy-MM-dd}'.");
            }

            if (policy.EffectiveFromDate <= asOfDate &&
                (selected is null || policy.EffectiveFromDate > selected.EffectiveFromDate))
            {
                selected = policy;
            }
        }

        if (selected is null)
        {
            throw new InventoryDomainException(
                InvalidPolicyErrorCode,
                $"No valuation policy is effective on or before {asOfDate:yyyy-MM-dd}.");
        }

        return selected;
    }
}
