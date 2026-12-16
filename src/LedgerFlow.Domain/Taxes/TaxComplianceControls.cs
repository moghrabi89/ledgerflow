namespace LedgerFlow.Domain.Taxes;

public enum TaxPeriodStatus : byte
{
    Open = 1,
    Closed = 2,
    Filed = 3
}

public enum TaxPeriodResolutionStatus
{
    Open = 0,
    NotDefined = 1,
    Locked = 2,
    Ambiguous = 3
}

public enum TaxActivationGateStatus
{
    Allowed = 0,
    NotConfigured = 1,
    Inactive = 2,
    AuthorityNotYetVerified = 3,
    AuthorityExpired = 4
}

public sealed record TaxPeriodDefinition(
    long Id,
    DateOnly StartDate,
    DateOnly EndDate,
    TaxPeriodStatus Status);

public sealed record TaxPeriodResolution(
    TaxPeriodResolutionStatus Status,
    TaxPeriodDefinition? Period);

public sealed record TaxActivationDefinition(
    bool IsActive,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    DateOnly ReviewValidUntil);

public static class TaxPeriodRules
{
    public const int MaximumPeriodDays = 366;

    public static IReadOnlyList<string> ValidateNew(
        DateOnly startDate,
        DateOnly endDate,
        IReadOnlyList<TaxPeriodDefinition> existingPeriods)
    {
        ArgumentNullException.ThrowIfNull(existingPeriods);

        var errors = new List<string>();
        if (startDate == default || endDate == default)
        {
            errors.Add("Tax period start and end dates are required.");
            return errors;
        }

        if (endDate < startDate)
        {
            errors.Add("Tax period end date must not precede its start date.");
            return errors;
        }

        if (endDate.DayNumber - startDate.DayNumber + 1 > MaximumPeriodDays)
        {
            errors.Add($"A tax period must not exceed {MaximumPeriodDays} days.");
        }

        if (existingPeriods.Any(period => Overlaps(period, startDate, endDate)))
        {
            errors.Add("Tax periods of a company must not overlap.");
        }

        return errors;
    }

    public static bool CanTransition(TaxPeriodStatus current, TaxPeriodStatus target) =>
        (current, target) switch
        {
            (TaxPeriodStatus.Open, TaxPeriodStatus.Closed) => true,
            (TaxPeriodStatus.Closed, TaxPeriodStatus.Open) => true,
            (TaxPeriodStatus.Closed, TaxPeriodStatus.Filed) => true,
            _ => false
        };

    public static TaxPeriodResolution ResolveForPosting(
        DateOnly postingDate,
        IReadOnlyList<TaxPeriodDefinition> periods)
    {
        ArgumentNullException.ThrowIfNull(periods);

        var matches = periods
            .Where(period => period.StartDate <= postingDate && period.EndDate >= postingDate)
            .ToArray();

        return matches.Length switch
        {
            0 => new TaxPeriodResolution(TaxPeriodResolutionStatus.NotDefined, null),
            > 1 => new TaxPeriodResolution(TaxPeriodResolutionStatus.Ambiguous, null),
            _ when matches[0].Status == TaxPeriodStatus.Open =>
                new TaxPeriodResolution(TaxPeriodResolutionStatus.Open, matches[0]),
            _ => new TaxPeriodResolution(TaxPeriodResolutionStatus.Locked, matches[0])
        };
    }

    private static bool Overlaps(TaxPeriodDefinition period, DateOnly startDate, DateOnly endDate) =>
        period.StartDate <= endDate && period.EndDate >= startDate;
}

public static class TaxActivationRules
{
    public const int MaximumReferenceLength = 200;
    public const int MaximumAuthorityValidityDays = 366;

    public static IReadOnlyList<string> Validate(TaxActivationDefinition activation)
    {
        ArgumentNullException.ThrowIfNull(activation);

        var errors = new List<string>();
        var authority = activation.AuthorityReference?.Trim();
        if (string.IsNullOrEmpty(authority) || authority.Length > MaximumReferenceLength)
        {
            errors.Add($"The tax authority reference is required and must not exceed {MaximumReferenceLength} characters.");
        }

        var review = activation.ProfessionalReviewReference?.Trim();
        if (string.IsNullOrEmpty(review) || review.Length > MaximumReferenceLength)
        {
            errors.Add($"The professional review reference is required and must not exceed {MaximumReferenceLength} characters.");
        }

        if (activation.AuthorityVerifiedOn == default || activation.ReviewValidUntil == default)
        {
            errors.Add("The authority verification date and review validity date are required.");
            return errors;
        }

        if (activation.ReviewValidUntil < activation.AuthorityVerifiedOn)
        {
            errors.Add("The review validity date must not precede the authority verification date.");
        }
        else if (activation.ReviewValidUntil.DayNumber - activation.AuthorityVerifiedOn.DayNumber > MaximumAuthorityValidityDays)
        {
            errors.Add($"Tax authority verification must be renewed at least every {MaximumAuthorityValidityDays} days.");
        }

        return errors;
    }

    public static TaxActivationGateStatus Evaluate(
        TaxActivationDefinition? activation,
        DateOnly operationDate)
    {
        if (activation is null)
        {
            return TaxActivationGateStatus.NotConfigured;
        }

        if (!activation.IsActive)
        {
            return TaxActivationGateStatus.Inactive;
        }

        if (operationDate < activation.AuthorityVerifiedOn)
        {
            return TaxActivationGateStatus.AuthorityNotYetVerified;
        }

        return operationDate > activation.ReviewValidUntil
            ? TaxActivationGateStatus.AuthorityExpired
            : TaxActivationGateStatus.Allowed;
    }
}
