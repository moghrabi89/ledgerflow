using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Domain.Tests;

public sealed class PrivacyProcessingGovernanceRulesTests
{
    [Fact]
    public void NoticeRequiresStableSha256Evidence()
    {
        var definition = new PrivacyNoticeVersionDefinition(
            "PUBLIC-NOTICE",
            "1.0",
            new string('A', 64),
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc),
            new DateOnly(2026, 12, 9),
            null);

        Assert.Empty(PrivacyProcessingGovernanceRules.ValidateNotice(definition));
    }

    [Fact]
    public void HighRiskProcessingTriggersDpiaGovernance()
    {
        var definition = ValidProcessing() with
        {
            RiskLevel = PrivacyProcessingRiskLevel.High,
            DpiaStatus = PrivacyDpiaStatus.NotRequired
        };

        var errors = PrivacyProcessingGovernanceRules.ValidateProcessingActivity(definition);

        Assert.Contains("High-risk processing must trigger DPIA governance.", errors);
        Assert.True(PrivacyProcessingGovernanceRules.RequiresDpia(
            PrivacyProcessingRiskLevel.High));
    }

    [Fact]
    public void CompletedDpiaRequiresEvidenceReference()
    {
        var definition = ValidProcessing() with
        {
            DpiaStatus = PrivacyDpiaStatus.Completed,
            DpiaReference = null
        };

        Assert.Contains(
            "DpiaReference is required when DPIA status is Completed.",
            PrivacyProcessingGovernanceRules.ValidateProcessingActivity(definition));
    }

    [Fact]
    public void CrossBorderProcessingRequiresDestinationMetadata()
    {
        var definition = ValidProcessing() with
        {
            CrossBorderTransfer = true,
            TransferDestinationSummary = null
        };

        Assert.Contains(
            "TransferDestinationSummary is required for cross-border processing.",
            PrivacyProcessingGovernanceRules.ValidateProcessingActivity(definition));
    }

    [Fact]
    public void ConsentEvidenceRequiresSubjectAndNoticeLinkage()
    {
        var definition = new PrivacyConsentGrantDefinition(
            10,
            20,
            "Party",
            42,
            "CONSENT-EVIDENCE-001",
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc));

        Assert.Empty(
            PrivacyProcessingGovernanceRules.ValidateConsentGrant(definition));
        Assert.Empty(
            PrivacyProcessingGovernanceRules.ValidateWithdrawal(
                "Subject withdrew consent.",
                new DateTime(2026, 12, 9, 17, 0, 0, DateTimeKind.Utc)));
    }

    private static PrivacyProcessingActivityDefinition ValidProcessing() =>
        new(
            "CUSTOMER-BILLING",
            "Customer billing",
            "Generate and reconcile customer billing.",
            "DEPLOYMENT-CONFIGURED-BASIS",
            "Identity and financial billing data.",
            "Natural-person customers.",
            "Authorized billing recipients.",
            false,
            null,
            "Access control, encryption and audit.",
            DataClassification.SensitivePersonal,
            1,
            2,
            true,
            "LedgerFlow Controller",
            "controller-ref",
            "Approved Processor",
            "processor-ref",
            "Privacy DPO",
            "dpo-ref",
            PrivacyProcessingRiskLevel.Elevated,
            PrivacyDpiaStatus.NotRequired,
            null,
            new DateOnly(2026, 12, 9),
            null);
}
