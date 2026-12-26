using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Domain.Tests.EInvoicing;

public sealed class EInvoiceStateTransitionsAndActivationTests
{
    [Theory]
    // Pending -> {Accepted, Rejected, Retry, ManualReview}
    [InlineData(EInvoiceSubmissionStatus.Pending, EInvoiceSubmissionStatus.Pending, false)]
    [InlineData(EInvoiceSubmissionStatus.Pending, EInvoiceSubmissionStatus.Accepted, true)]
    [InlineData(EInvoiceSubmissionStatus.Pending, EInvoiceSubmissionStatus.Rejected, true)]
    [InlineData(EInvoiceSubmissionStatus.Pending, EInvoiceSubmissionStatus.Retry, true)]
    [InlineData(EInvoiceSubmissionStatus.Pending, EInvoiceSubmissionStatus.ManualReview, true)]
    // Retry -> {Accepted, Rejected, Retry, ManualReview}
    [InlineData(EInvoiceSubmissionStatus.Retry, EInvoiceSubmissionStatus.Pending, false)]
    [InlineData(EInvoiceSubmissionStatus.Retry, EInvoiceSubmissionStatus.Accepted, true)]
    [InlineData(EInvoiceSubmissionStatus.Retry, EInvoiceSubmissionStatus.Rejected, true)]
    [InlineData(EInvoiceSubmissionStatus.Retry, EInvoiceSubmissionStatus.Retry, true)]
    [InlineData(EInvoiceSubmissionStatus.Retry, EInvoiceSubmissionStatus.ManualReview, true)]
    // Rejected -> {Pending, ManualReview}
    [InlineData(EInvoiceSubmissionStatus.Rejected, EInvoiceSubmissionStatus.Pending, true)]
    [InlineData(EInvoiceSubmissionStatus.Rejected, EInvoiceSubmissionStatus.Accepted, false)]
    [InlineData(EInvoiceSubmissionStatus.Rejected, EInvoiceSubmissionStatus.Rejected, false)]
    [InlineData(EInvoiceSubmissionStatus.Rejected, EInvoiceSubmissionStatus.Retry, false)]
    [InlineData(EInvoiceSubmissionStatus.Rejected, EInvoiceSubmissionStatus.ManualReview, true)]
    // ManualReview -> {Pending, Accepted, Rejected}
    [InlineData(EInvoiceSubmissionStatus.ManualReview, EInvoiceSubmissionStatus.Pending, true)]
    [InlineData(EInvoiceSubmissionStatus.ManualReview, EInvoiceSubmissionStatus.Accepted, true)]
    [InlineData(EInvoiceSubmissionStatus.ManualReview, EInvoiceSubmissionStatus.Rejected, true)]
    [InlineData(EInvoiceSubmissionStatus.ManualReview, EInvoiceSubmissionStatus.Retry, false)]
    [InlineData(EInvoiceSubmissionStatus.ManualReview, EInvoiceSubmissionStatus.ManualReview, false)]
    // Accepted -> {} (terminal, immutable)
    [InlineData(EInvoiceSubmissionStatus.Accepted, EInvoiceSubmissionStatus.Pending, false)]
    [InlineData(EInvoiceSubmissionStatus.Accepted, EInvoiceSubmissionStatus.Accepted, false)]
    [InlineData(EInvoiceSubmissionStatus.Accepted, EInvoiceSubmissionStatus.Rejected, false)]
    [InlineData(EInvoiceSubmissionStatus.Accepted, EInvoiceSubmissionStatus.Retry, false)]
    [InlineData(EInvoiceSubmissionStatus.Accepted, EInvoiceSubmissionStatus.ManualReview, false)]
    public void StateMachineEnforcesAllFiveStateTransitions(
        EInvoiceSubmissionStatus from,
        EInvoiceSubmissionStatus to,
        bool expectedAllowed)
    {
        Assert.Equal(expectedAllowed, EInvoiceStateTransitions.CanTransition(from, to));

        if (expectedAllowed)
        {
            EInvoiceStateTransitions.EnsureValidTransition(from, to);
            return;
        }

        var ex = Assert.Throws<EInvoicingDomainException>(() =>
            EInvoiceStateTransitions.EnsureValidTransition(from, to));

        var expectedCode = from == EInvoiceSubmissionStatus.Accepted
            ? EInvoiceStateTransitions.TerminalStateImmutableErrorCode
            : EInvoiceStateTransitions.InvalidTransitionErrorCode;

        Assert.Equal(expectedCode, ex.ErrorCode);
    }

    [Fact]
    public void AcceptedStatusIsTerminalAndUndefinedStatusesAreRejected()
    {
        Assert.True(EInvoiceStateTransitions.IsTerminal(EInvoiceSubmissionStatus.Accepted));
        Assert.False(EInvoiceStateTransitions.IsTerminal(EInvoiceSubmissionStatus.Pending));
        Assert.False(EInvoiceStateTransitions.IsTerminal(EInvoiceSubmissionStatus.Retry));
        Assert.False(EInvoiceStateTransitions.IsTerminal(EInvoiceSubmissionStatus.Rejected));
        Assert.False(EInvoiceStateTransitions.IsTerminal(EInvoiceSubmissionStatus.ManualReview));

        var ex = Assert.Throws<EInvoicingDomainException>(() =>
            EInvoiceStateTransitions.EnsureValidTransition((EInvoiceSubmissionStatus)99, EInvoiceSubmissionStatus.Pending));
        Assert.Equal(EInvoiceStateTransitions.InvalidTransitionErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ActivationPolicyFailsClosedWithoutSandboxVerificationAndReferences()
    {
        var noSandbox = EInvoiceActivationPolicy.EvaluateProductionActivation(
            isSandboxVerified: false,
            istdGuideReference: "ISTD-JOFOTARA-v2.1",
            professionalReviewReference: "PR-EINV-2026-01");

        Assert.False(noSandbox.IsAllowed);
        Assert.Equal(EInvoiceActivationState.Disabled, noSandbox.ResultingState);
        Assert.Equal(EInvoiceActivationPolicy.SandboxNotVerifiedErrorCode, noSandbox.DenialErrorCode);

        var noGuide = EInvoiceActivationPolicy.EvaluateProductionActivation(
            isSandboxVerified: true,
            istdGuideReference: " ",
            professionalReviewReference: "PR-EINV-2026-01");

        Assert.False(noGuide.IsAllowed);
        Assert.Equal(EInvoiceActivationState.SandboxReady, noGuide.ResultingState);
        Assert.Equal(EInvoiceActivationPolicy.MissingIstdGuideReferenceErrorCode, noGuide.DenialErrorCode);

        var noReview = EInvoiceActivationPolicy.EvaluateProductionActivation(
            isSandboxVerified: true,
            istdGuideReference: "ISTD-JOFOTARA-v2.1",
            professionalReviewReference: null);

        Assert.False(noReview.IsAllowed);
        Assert.Equal(EInvoiceActivationState.SandboxReady, noReview.ResultingState);
        Assert.Equal(EInvoiceActivationPolicy.MissingProfessionalReviewReferenceErrorCode, noReview.DenialErrorCode);

        var ex = Assert.Throws<EInvoicingDomainException>(() =>
            EInvoiceActivationPolicy.EnsureProductionActivationAllowed(true, "ISTD-JOFOTARA-v2.1", null));
        Assert.Equal(EInvoiceActivationPolicy.MissingProfessionalReviewReferenceErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ActivationPolicyAllowsProductionOnlyWhenAllPrerequisitesAreSatisfied()
    {
        var allowed = EInvoiceActivationPolicy.EvaluateProductionActivation(
            isSandboxVerified: true,
            istdGuideReference: "ISTD-JOFOTARA-v2.1",
            professionalReviewReference: "PR-EINV-2026-01");

        Assert.True(allowed.IsAllowed);
        Assert.Equal(EInvoiceActivationState.ProductionActivated, allowed.ResultingState);
        Assert.Null(allowed.DenialErrorCode);

        EInvoiceActivationPolicy.EnsureProductionActivationAllowed(
            isSandboxVerified: true,
            istdGuideReference: "ISTD-JOFOTARA-v2.1",
            professionalReviewReference: "PR-EINV-2026-01");

        Assert.Equal(
            EInvoiceActivationState.Disabled,
            EInvoiceActivationPolicy.DetermineCurrentState(false, true, "ISTD-JOFOTARA-v2.1", "PR-EINV-2026-01"));
        Assert.Equal(
            EInvoiceActivationState.SandboxReady,
            EInvoiceActivationPolicy.DetermineCurrentState(true, true, "ISTD-JOFOTARA-v2.1", null));
        Assert.Equal(
            EInvoiceActivationState.ProductionActivated,
            EInvoiceActivationPolicy.DetermineCurrentState(true, true, "ISTD-JOFOTARA-v2.1", "PR-EINV-2026-01"));
    }
}
