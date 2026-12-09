namespace LedgerFlow.Domain.Workflow;

public enum WorkflowState : byte
{
    Draft = 0,
    Submitted = 1,
    Approved = 2,
    Rejected = 3,
    Returned = 4,
    Posted = 5,
    Cancelled = 6
}

public enum WorkflowDecisionKind : byte
{
    Approve = 0,
    Reject = 1,
    Return = 2
}

public sealed record WorkflowApprovalStepDefinition(
    int Sequence,
    string RequiredPermission);

public sealed record WorkflowThresholdRoute(
    decimal MinimumAmountInclusive,
    decimal? MaximumAmountExclusive,
    IReadOnlyList<WorkflowApprovalStepDefinition> Steps);

public sealed record WorkflowPolicyDefinition(
    string PolicyKey,
    string SubjectType,
    bool RequireMakerCheckerSeparation,
    IReadOnlyList<WorkflowThresholdRoute> Routes);

public static class WorkflowPolicyRules
{
    public static IReadOnlyList<string> Validate(WorkflowPolicyDefinition policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var errors = new List<string>();

        ValidateText(policy.PolicyKey, "PolicyKey", 100, errors);
        ValidateText(policy.SubjectType, "SubjectType", 100, errors);

        if (policy.Routes is null || policy.Routes.Count == 0)
        {
            errors.Add("At least one approval route is required.");
            return errors;
        }

        var orderedRoutes = policy.Routes
            .OrderBy(route => route.MinimumAmountInclusive)
            .ToArray();

        for (var routeIndex = 0; routeIndex < orderedRoutes.Length; routeIndex++)
        {
            var route = orderedRoutes[routeIndex];

            if (route.MinimumAmountInclusive < 0m)
            {
                errors.Add("Approval route minimum amount cannot be negative.");
            }

            if (route.MaximumAmountExclusive is { } maximum &&
                maximum <= route.MinimumAmountInclusive)
            {
                errors.Add("Approval route maximum amount must be greater than its minimum amount.");
            }

            if (route.Steps is null || route.Steps.Count == 0)
            {
                errors.Add("Every approval route must contain at least one approval step.");
                continue;
            }

            var orderedSteps = route.Steps.OrderBy(step => step.Sequence).ToArray();
            for (var stepIndex = 0; stepIndex < orderedSteps.Length; stepIndex++)
            {
                var step = orderedSteps[stepIndex];
                if (step.Sequence != stepIndex + 1)
                {
                    errors.Add("Approval step sequence must be contiguous and start at 1.");
                    break;
                }

                ValidateText(step.RequiredPermission, "RequiredPermission", 200, errors);
            }

            if (routeIndex == 0)
            {
                continue;
            }

            var previous = orderedRoutes[routeIndex - 1];
            if (previous.MaximumAmountExclusive is null ||
                previous.MaximumAmountExclusive > route.MinimumAmountInclusive)
            {
                errors.Add("Approval amount routes must not overlap.");
            }
        }

        return errors;
    }

    public static WorkflowThresholdRoute? ResolveRoute(
        WorkflowPolicyDefinition policy,
        decimal amount)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (amount < 0m || Validate(policy).Count > 0)
        {
            return null;
        }

        var matches = policy.Routes
            .Where(route =>
                amount >= route.MinimumAmountInclusive &&
                (route.MaximumAmountExclusive is null ||
                 amount < route.MaximumAmountExclusive.Value))
            .ToArray();

        return matches.Length == 1 ? matches[0] : null;
    }

    private static void ValidateText(
        string? value,
        string fieldName,
        int maximumLength,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            errors.Add($"{fieldName} is required.");
            return;
        }

        if (value.Trim().Length > maximumLength)
        {
            errors.Add($"{fieldName} must not exceed {maximumLength} characters.");
        }
    }
}

public static class WorkflowPayloadVersionRules
{
    public static IReadOnlyList<string> Validate(long payloadVersion, string? payloadHash)
    {
        var errors = new List<string>();

        if (payloadVersion <= 0)
        {
            errors.Add("PayloadVersion must be greater than zero.");
        }

        if (!IsSha256Hex(payloadHash))
        {
            errors.Add("PayloadHash must be a 64-character SHA-256 hexadecimal value.");
        }

        return errors;
    }

    public static bool IsSha256Hex(string? value)
    {
        if (value is null || value.Length != 64)
        {
            return false;
        }

        foreach (var character in value)
        {
            var isDigit = character is >= '0' and <= '9';
            var isLowerHex = character is >= 'a' and <= 'f';
            var isUpperHex = character is >= 'A' and <= 'F';

            if (!isDigit && !isLowerHex && !isUpperHex)
            {
                return false;
            }
        }

        return true;
    }
}
