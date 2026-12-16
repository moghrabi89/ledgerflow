using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class DataGovernanceRulesTests
{
    [Fact]
    public void LinkedEvidenceCannotDowngradeParentClassification()
    {
        var inherited = DataGovernanceRules.InheritClassification(
            DataClassification.SensitivePersonal,
            DataClassification.Internal);

        Assert.Equal(
            DataClassification.SensitivePersonal,
            inherited);
    }

    [Fact]
    public void LinkedEvidenceCannotShortenParentRetention()
    {
        var inherited = DataGovernanceRules.InheritRetentionDays(
            2_555,
            365);

        Assert.Equal(2_555, inherited);
    }

    [Fact]
    public void ActiveLegalHoldBlocksDispositionAfterRetentionExpires()
    {
        var policy = Policy(365);
        var recordDate = new DateOnly(2024, 1, 1);
        var legalHold = new LegalHoldState(
            new DateTimeOffset(
                2025,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero),
            null);

        var decision = DataGovernanceRules.ResolveDisposition(
            recordDate,
            policy,
            legalHold,
            new DateTimeOffset(
                2026,
                12,
                9,
                0,
                0,
                0,
                TimeSpan.Zero));

        Assert.Equal(
            GovernedDispositionDecision.BlockedByLegalHold,
            decision);
    }

    [Fact]
    public void RetentionExpiryRequiresGovernedReviewRatherThanAutoDelete()
    {
        var decision = DataGovernanceRules.ResolveDisposition(
            new DateOnly(2024, 1, 1),
            Policy(365),
            null,
            new DateTimeOffset(
                2026,
                12,
                9,
                0,
                0,
                0,
                TimeSpan.Zero));

        Assert.Equal(
            GovernedDispositionDecision.EligibleForDispositionReview,
            decision);
    }

    [Fact]
    public void PolicyOutsideEffectiveWindowDoesNotAuthorizeDisposition()
    {
        var policy = new RetentionPolicyDefinition(
            "party-sensitive-data",
            DataClassification.SensitivePersonal,
            new DateOnly(2025, 1, 1),
            null,
            365);

        var decision = DataGovernanceRules.ResolveDisposition(
            new DateOnly(2024, 12, 31),
            policy,
            null,
            new DateTimeOffset(
                2026,
                12,
                9,
                0,
                0,
                0,
                TimeSpan.Zero));

        Assert.Equal(
            GovernedDispositionDecision.PolicyNotApplicable,
            decision);
    }

    [Fact]
    public void InvalidLegalHoldTimelineCannotAuthorizeDisposition()
    {
        var legalHold = new LegalHoldState(
            new DateTimeOffset(
                2026,
                1,
                2,
                0,
                0,
                0,
                TimeSpan.Zero),
            new DateTimeOffset(
                2026,
                1,
                1,
                0,
                0,
                0,
                TimeSpan.Zero));

        var decision = DataGovernanceRules.ResolveDisposition(
            new DateOnly(2024, 1, 1),
            Policy(365),
            legalHold,
            new DateTimeOffset(
                2026,
                12,
                9,
                0,
                0,
                0,
                TimeSpan.Zero));

        Assert.Equal(
            GovernedDispositionDecision.PolicyNotApplicable,
            decision);
    }

    private static RetentionPolicyDefinition Policy(
        int retentionDays) =>
        new(
            "sensitive-financial-record",
            DataClassification.SensitivePersonal,
            new DateOnly(2024, 1, 1),
            null,
            retentionDays);
}
