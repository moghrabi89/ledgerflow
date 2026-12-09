using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class PrivacySubjectRequestRulesTests
{
    [Fact]
    public void ValidDefinitionSupportsControlledSubjectRequestLifecycle()
    {
        var received = new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc);
        var definition = new PrivacySubjectRequestDefinition(
            "DSR-2026-001",
            PrivacySubjectRequestKind.Access,
            "Party",
            42,
            "Access to governed Party data.",
            received,
            received.AddDays(20),
            [10, 11]);

        Assert.Empty(PrivacySubjectRequestRules.Validate(definition));
        Assert.True(PrivacySubjectRequestRules.CanStartReview(PrivacySubjectRequestStatus.Open));
        Assert.True(PrivacySubjectRequestRules.CanDecide(PrivacySubjectRequestStatus.InReview));
        Assert.True(PrivacySubjectRequestRules.CanComplete(PrivacySubjectRequestStatus.Approved));
    }

    [Fact]
    public void ErasureRequiresRetentionAndLegalHoldConflictCheck()
    {
        Assert.True(PrivacySubjectRequestRules.RequiresDispositionConflictCheck(
            PrivacySubjectRequestKind.ErasureOrConcealment));
        Assert.False(PrivacySubjectRequestRules.RequiresDispositionConflictCheck(
            PrivacySubjectRequestKind.Access));
    }

    [Fact]
    public void DuplicateTargetsAndInvalidDueDateAreRejected()
    {
        var received = new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc);
        var definition = new PrivacySubjectRequestDefinition(
            "DSR-2026-002",
            PrivacySubjectRequestKind.Correction,
            "Party",
            42,
            "Correction request.",
            received,
            received,
            [10, 10]);

        var errors = PrivacySubjectRequestRules.Validate(definition);

        Assert.Contains("DueAtUtc must be later than ReceivedAtUtc.", errors);
        Assert.Contains("Governed record targets must not contain duplicates.", errors);
    }

    [Fact]
    public void BlockedRequestCanBeReviewedAgainAfterConflictChanges()
    {
        Assert.True(PrivacySubjectRequestRules.CanStartReview(
            PrivacySubjectRequestStatus.BlockedRetentionConflict));
        Assert.False(PrivacySubjectRequestRules.CanDecide(
            PrivacySubjectRequestStatus.BlockedRetentionConflict));
        Assert.False(PrivacySubjectRequestRules.CanComplete(
            PrivacySubjectRequestStatus.BlockedRetentionConflict));
    }
}
