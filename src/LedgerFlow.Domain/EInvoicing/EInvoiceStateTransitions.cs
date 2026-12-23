namespace LedgerFlow.Domain.EInvoicing;

public static class EInvoiceStateTransitions
{
    public const string InvalidTransitionErrorCode = "EINV_INVALID_STATE_TRANSITION";
    public const string TerminalStateImmutableErrorCode = "EINV_ACCEPTED_IMMUTABLE";

    public static bool IsTerminal(EInvoiceSubmissionStatus status) =>
        status == EInvoiceSubmissionStatus.Accepted;

    public static bool CanTransition(EInvoiceSubmissionStatus from, EInvoiceSubmissionStatus to) =>
        from switch
        {
            EInvoiceSubmissionStatus.Pending => to is EInvoiceSubmissionStatus.Accepted
                or EInvoiceSubmissionStatus.Rejected
                or EInvoiceSubmissionStatus.Retry
                or EInvoiceSubmissionStatus.ManualReview,
            EInvoiceSubmissionStatus.Retry => to is EInvoiceSubmissionStatus.Accepted
                or EInvoiceSubmissionStatus.Rejected
                or EInvoiceSubmissionStatus.Retry
                or EInvoiceSubmissionStatus.ManualReview,
            EInvoiceSubmissionStatus.Rejected => to is EInvoiceSubmissionStatus.Pending
                or EInvoiceSubmissionStatus.ManualReview,
            EInvoiceSubmissionStatus.ManualReview => to is EInvoiceSubmissionStatus.Pending
                or EInvoiceSubmissionStatus.Accepted
                or EInvoiceSubmissionStatus.Rejected,
            EInvoiceSubmissionStatus.Accepted => false,
            _ => false
        };

    public static void EnsureValidTransition(EInvoiceSubmissionStatus from, EInvoiceSubmissionStatus to)
    {
        if (!Enum.IsDefined(from) || !Enum.IsDefined(to))
        {
            throw new EInvoicingDomainException(
                InvalidTransitionErrorCode,
                $"E-invoice submission status transition from '{from}' to '{to}' uses an undefined status.");
        }

        if (IsTerminal(from))
        {
            throw new EInvoicingDomainException(
                TerminalStateImmutableErrorCode,
                $"E-invoice submission in terminal status '{from}' is immutable and cannot transition to '{to}'.");
        }

        if (!CanTransition(from, to))
        {
            throw new EInvoicingDomainException(
                InvalidTransitionErrorCode,
                $"E-invoice submission cannot transition from '{from}' to '{to}'.");
        }
    }
}
