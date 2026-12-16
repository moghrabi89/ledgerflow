using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class DocumentEvidenceRulesTests
{
    private const long MaximumContentLengthBytes = 10 * 1024 * 1024;

    [Fact]
    public void LinkedEvidenceCannotDowngradeParentPrivacyClassification()
    {
        var policy = DocumentEvidenceRules.ResolveInheritedPolicy(
            DataClassification.SensitivePersonal,
            DataClassification.Internal,
            2_555,
            365);

        Assert.Equal(DataClassification.SensitivePersonal, policy.Classification);
        Assert.Equal(2_555, policy.RetentionDays);
    }

    [Fact]
    public void LinkedEvidenceCanRaiseClassificationAndRetention()
    {
        var policy = DocumentEvidenceRules.ResolveInheritedPolicy(
            DataClassification.Internal,
            DataClassification.Restricted,
            365,
            2_555);

        Assert.Equal(DataClassification.Restricted, policy.Classification);
        Assert.Equal(2_555, policy.RetentionDays);
    }

    [Fact]
    public void ValidVersionRequiresVerifiableHashAndConfiguredSizeLimit()
    {
        var definition = ValidVersion();

        Assert.Empty(DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes));
    }

    [Fact]
    public void InvalidHashAndOversizedPayloadAreRejected()
    {
        var definition = ValidVersion() with
        {
            ContentLengthBytes = MaximumContentLengthBytes + 1,
            ContentHashSha256 = "not-a-sha256"
        };

        var errors = DocumentEvidenceRules.ValidateVersion(
            definition,
            MaximumContentLengthBytes);

        Assert.Contains(
            $"ContentLengthBytes must not exceed {MaximumContentLengthBytes} bytes.",
            errors);
        Assert.Contains(
            "ContentHashSha256 must be a 64-character hexadecimal SHA-256 value.",
            errors);
    }

    [Fact]
    public void VersionLineageMustAdvanceExactlyOneStep()
    {
        Assert.True(DocumentEvidenceRules.IsValidNextVersion(3, 4));
        Assert.False(DocumentEvidenceRules.IsValidNextVersion(3, 5));
        Assert.False(DocumentEvidenceRules.IsValidNextVersion(0, 1));
    }

    [Fact]
    public void ActiveLegalHoldAlwaysBlocksDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2025, 1, 1),
            true,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.BlockedByLegalHold,
            decision);
    }

    [Fact]
    public void UnexpiredRetentionBlocksDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2027, 1, 1),
            false,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.BlockedByRetention,
            decision);
    }

    [Fact]
    public void ExpiredRetentionOnlyMakesEvidenceEligibleForControlledDeletion()
    {
        var decision = DocumentEvidenceRules.ResolveDeletion(
            new DateOnly(2026, 12, 9),
            false,
            new DateOnly(2026, 12, 9));

        Assert.Equal(
            DocumentDeletionDecision.EligibleForControlledDeletion,
            decision);
    }

    [Fact]
    public void LinkedRecordMustHaveStableTypeAndPositiveIdentifier()
    {
        Assert.Empty(DocumentEvidenceRules.ValidateLinkedRecord(
            "Journal",
            42));

        var errors = DocumentEvidenceRules.ValidateLinkedRecord(
            " ",
            0);

        Assert.Contains("RecordType is required.", errors);
        Assert.Contains("RecordId must be positive.", errors);
    }

    private static DocumentEvidenceVersionDefinition ValidVersion() =>
        new(
            1,
            "SupportingEvidence",
            "invoice.pdf",
            "application/pdf",
            1_024,
            new string('A', 64),
            DataClassification.Confidential,
            365);
}
