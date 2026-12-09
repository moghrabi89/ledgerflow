namespace LedgerFlow.Domain.Privacy;

public enum DataClassification : byte
{
    Public = 0,
    Internal = 1,
    Confidential = 2,
    SensitivePersonal = 3,
    Restricted = 4
}

public enum GovernedDispositionDecision : byte
{
    PolicyNotApplicable = 0,
    Retain = 1,
    BlockedByLegalHold = 2,
    EligibleForDispositionReview = 3
}

public sealed record RetentionPolicyDefinition(
    string PolicyKey,
    DataClassification MinimumClassification,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    int RetentionDays);

public sealed record LegalHoldState(
    DateTimeOffset PlacedAtUtc,
    DateTimeOffset? ReleasedAtUtc);

public static class DataGovernanceRules
{
    private const int MaximumRetentionDays = 36_500;

    public static IReadOnlyList<string> Validate(
        RetentionPolicyDefinition policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(policy.PolicyKey))
        {
            errors.Add("PolicyKey is required.");
        }
        else if (policy.PolicyKey.Trim().Length > 100)
        {
            errors.Add("PolicyKey must not exceed 100 characters.");
        }

        if (!Enum.IsDefined(
                typeof(DataClassification),
                policy.MinimumClassification))
        {
            errors.Add("MinimumClassification is invalid.");
        }

        if (policy.EffectiveTo is { } effectiveTo &&
            effectiveTo < policy.EffectiveFrom)
        {
            errors.Add(
                "EffectiveTo must not precede EffectiveFrom.");
        }

        if (policy.RetentionDays is < 1 or > MaximumRetentionDays)
        {
            errors.Add(
                $"RetentionDays must be between 1 and {MaximumRetentionDays}.");
        }

        return errors;
    }

    public static DataClassification InheritClassification(
        DataClassification parentClassification,
        DataClassification requestedClassification)
    {
        EnsureClassification(parentClassification);
        EnsureClassification(requestedClassification);

        return SensitivityRank(requestedClassification) >=
               SensitivityRank(parentClassification)
            ? requestedClassification
            : parentClassification;
    }

    public static int InheritRetentionDays(
        int parentRetentionDays,
        int requestedRetentionDays)
    {
        EnsureRetentionDays(parentRetentionDays);
        EnsureRetentionDays(requestedRetentionDays);

        return Math.Max(parentRetentionDays, requestedRetentionDays);
    }

    public static bool IsLegalHoldTimelineValid(
        LegalHoldState? legalHold)
    {
        if (legalHold is null)
        {
            return true;
        }

        return legalHold.ReleasedAtUtc is null ||
               legalHold.ReleasedAtUtc.Value >= legalHold.PlacedAtUtc;
    }

    public static bool IsLegalHoldActive(
        LegalHoldState? legalHold,
        DateTimeOffset asOfUtc)
    {
        if (legalHold is null)
        {
            return false;
        }

        if (!IsLegalHoldTimelineValid(legalHold))
        {
            throw new ArgumentException(
                "Legal hold release cannot precede placement.",
                nameof(legalHold));
        }

        return legalHold.PlacedAtUtc <= asOfUtc &&
               (legalHold.ReleasedAtUtc is null ||
                legalHold.ReleasedAtUtc.Value > asOfUtc);
    }

    public static DateOnly ResolveRetentionUntil(
        DateOnly recordDate,
        RetentionPolicyDefinition policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (Validate(policy).Count > 0)
        {
            throw new ArgumentException(
                "Retention policy is invalid.",
                nameof(policy));
        }

        return recordDate.AddDays(policy.RetentionDays);
    }

    public static GovernedDispositionDecision ResolveDisposition(
        DateOnly recordDate,
        RetentionPolicyDefinition policy,
        LegalHoldState? legalHold,
        DateTimeOffset asOfUtc)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (Validate(policy).Count > 0 ||
            !IsPolicyApplicable(policy, recordDate) ||
            !IsLegalHoldTimelineValid(legalHold))
        {
            return GovernedDispositionDecision.PolicyNotApplicable;
        }

        if (IsLegalHoldActive(legalHold, asOfUtc))
        {
            return GovernedDispositionDecision.BlockedByLegalHold;
        }

        var asOfDate = DateOnly.FromDateTime(asOfUtc.UtcDateTime);
        var retentionUntil = ResolveRetentionUntil(recordDate, policy);

        return asOfDate < retentionUntil
            ? GovernedDispositionDecision.Retain
            : GovernedDispositionDecision.EligibleForDispositionReview;
    }

    public static bool IsPolicyApplicable(
        RetentionPolicyDefinition policy,
        DateOnly recordDate)
    {
        ArgumentNullException.ThrowIfNull(policy);

        return recordDate >= policy.EffectiveFrom &&
               (policy.EffectiveTo is null ||
                recordDate <= policy.EffectiveTo.Value);
    }

    private static int SensitivityRank(
        DataClassification classification) =>
        classification switch
        {
            DataClassification.Public => 0,
            DataClassification.Internal => 1,
            DataClassification.Confidential => 2,
            DataClassification.SensitivePersonal => 3,
            DataClassification.Restricted => 4,
            _ => throw new ArgumentOutOfRangeException(
                nameof(classification))
        };

    private static void EnsureClassification(
        DataClassification classification)
    {
        _ = SensitivityRank(classification);
    }

    private static void EnsureRetentionDays(int retentionDays)
    {
        if (retentionDays is < 1 or > MaximumRetentionDays)
        {
            throw new ArgumentOutOfRangeException(
                nameof(retentionDays),
                $"Retention must be between 1 and {MaximumRetentionDays} days.");
        }
    }
}
