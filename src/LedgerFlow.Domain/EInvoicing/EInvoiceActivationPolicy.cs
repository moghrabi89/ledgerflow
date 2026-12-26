namespace LedgerFlow.Domain.EInvoicing;

public sealed record EInvoiceActivationDecision(
    bool IsAllowed,
    EInvoiceActivationState ResultingState,
    string? DenialErrorCode,
    string Reason);

public static class EInvoiceActivationPolicy
{
    public const string SandboxNotVerifiedErrorCode = "EINV_ACTIVATION_SANDBOX_NOT_VERIFIED";
    public const string MissingIstdGuideReferenceErrorCode = "EINV_ACTIVATION_ISTD_GUIDE_REQUIRED";
    public const string MissingProfessionalReviewReferenceErrorCode = "EINV_ACTIVATION_PROFESSIONAL_REVIEW_REQUIRED";

    public static EInvoiceActivationDecision EvaluateProductionActivation(
        bool isSandboxVerified,
        string? istdGuideReference,
        string? professionalReviewReference)
    {
        if (!isSandboxVerified)
        {
            return new EInvoiceActivationDecision(
                IsAllowed: false,
                ResultingState: EInvoiceActivationState.Disabled,
                DenialErrorCode: SandboxNotVerifiedErrorCode,
                Reason: "Production e-invoicing activation is denied until sandbox verification has completed.");
        }

        if (string.IsNullOrWhiteSpace(istdGuideReference))
        {
            return new EInvoiceActivationDecision(
                IsAllowed: false,
                ResultingState: EInvoiceActivationState.SandboxReady,
                DenialErrorCode: MissingIstdGuideReferenceErrorCode,
                Reason: "Production e-invoicing activation requires a non-empty ISTD technical guide reference.");
        }

        if (string.IsNullOrWhiteSpace(professionalReviewReference))
        {
            return new EInvoiceActivationDecision(
                IsAllowed: false,
                ResultingState: EInvoiceActivationState.SandboxReady,
                DenialErrorCode: MissingProfessionalReviewReferenceErrorCode,
                Reason: "Production e-invoicing activation requires a non-empty professional review reference (for example, PR-EINV).");
        }

        return new EInvoiceActivationDecision(
            IsAllowed: true,
            ResultingState: EInvoiceActivationState.ProductionActivated,
            DenialErrorCode: null,
            Reason: "Production e-invoicing activation prerequisites are satisfied.");
    }

    public static void EnsureProductionActivationAllowed(
        bool isSandboxVerified,
        string? istdGuideReference,
        string? professionalReviewReference)
    {
        var decision = EvaluateProductionActivation(
            isSandboxVerified,
            istdGuideReference,
            professionalReviewReference);

        if (!decision.IsAllowed)
        {
            throw new EInvoicingDomainException(decision.DenialErrorCode!, decision.Reason);
        }
    }

    public static EInvoiceActivationState DetermineCurrentState(
        bool isEnabled,
        bool isSandboxVerified,
        string? istdGuideReference,
        string? professionalReviewReference)
    {
        if (!isEnabled)
        {
            return EInvoiceActivationState.Disabled;
        }

        var decision = EvaluateProductionActivation(
            isSandboxVerified,
            istdGuideReference,
            professionalReviewReference);

        if (decision.IsAllowed)
        {
            return EInvoiceActivationState.ProductionActivated;
        }

        return isSandboxVerified
            ? EInvoiceActivationState.SandboxReady
            : EInvoiceActivationState.Disabled;
    }
}
