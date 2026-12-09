using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class PrivacyOperationalAssuranceRulesTests
{
    [Fact]
    public void SensitivePersonalProcessingRequiresDpiaEvenWhenRiskIsNotHigh()
    {
        Assert.True(PrivacyProcessingGovernanceRules.RequiresDpia(
            PrivacyProcessingRiskLevel.Standard,
            DataClassification.SensitivePersonal,
            false));
    }

    [Fact]
    public void CrossBorderProcessingRequiresDpiaEvenWhenClassificationIsInternal()
    {
        Assert.True(PrivacyProcessingGovernanceRules.RequiresDpia(
            PrivacyProcessingRiskLevel.Standard,
            DataClassification.Internal,
            true));
    }

    [Fact]
    public void LowRiskInternalDomesticProcessingDoesNotForceDpia()
    {
        Assert.False(PrivacyProcessingGovernanceRules.RequiresDpia(
            PrivacyProcessingRiskLevel.Standard,
            DataClassification.Internal,
            false));
    }

    [Fact]
    public void AccessAndPortabilityCompletionRequireVerifiableArtifactHash()
    {
        var accessErrors = PrivacySubjectRequestRules.ValidateCompletionEvidence(
            PrivacySubjectRequestKind.Access,
            "EXPORT-001",
            null);
        Assert.Contains(
            "Access and portability completion require a SHA-256 artifact hash.",
            accessErrors);

        Assert.Empty(PrivacySubjectRequestRules.ValidateCompletionEvidence(
            PrivacySubjectRequestKind.Portability,
            "EXPORT-002",
            new string('A', 64)));
    }

    [Fact]
    public void SeriousHarmIncidentComputesCurrentStatutoryEvidenceWindows()
    {
        var discovered = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);

        Assert.Equal(
            discovered.AddHours(24),
            PrivacyIncidentRules.SubjectNotificationDueAtUtc(discovered, true));
        Assert.Equal(
            discovered.AddHours(72),
            PrivacyIncidentRules.AuthorityNotificationDueAtUtc(discovered, true));
    }

    [Fact]
    public void SeriousIncidentCannotCloseWithoutBothNotificationEvidenceRecords()
    {
        Assert.False(PrivacyIncidentRules.CanClose(
            PrivacyIncidentStatus.Assessed,
            true,
            DateTime.UtcNow,
            null));

        Assert.True(PrivacyIncidentRules.CanClose(
            PrivacyIncidentStatus.NotificationsRecorded,
            true,
            DateTime.UtcNow,
            DateTime.UtcNow));
    }
}
