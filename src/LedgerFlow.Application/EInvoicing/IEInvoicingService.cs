namespace LedgerFlow.Application.EInvoicing;

public interface IEInvoicingService
{
    Task<EInvoiceCompanyConfigView?> GetCompanyConfigAsync(
        EInvoicingActor actor,
        CancellationToken cancellationToken);

    Task<EInvoiceCompanyConfigView> UpsertCompanyConfigAsync(
        EInvoicingActor actor,
        UpsertEInvoiceCompanyConfigCommand command,
        CancellationToken cancellationToken);

    Task<EInvoiceCompanyConfigView> ActivateProductionAsync(
        EInvoicingActor actor,
        ActivateEInvoiceProductionCommand command,
        CancellationToken cancellationToken);

    Task<EInvoiceDispatchResult> SubmitCustomerDocumentAsync(
        EInvoicingActor actor,
        SubmitCustomerDocumentEInvoiceCommand command,
        CancellationToken cancellationToken);

    Task<EInvoiceDispatchResult> ReconcileReadbackAsync(
        EInvoicingActor actor,
        ReconcileEInvoiceReadbackCommand command,
        CancellationToken cancellationToken);

    Task<EInvoiceDispatchResult> ResubmitAsync(
        EInvoicingActor actor,
        ResubmitEInvoiceCommand command,
        CancellationToken cancellationToken);

    Task<int> DrainOfflineQueueAsync(
        int maxBatchSize,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionView?> GetSubmissionAsync(
        EInvoicingActor actor,
        long submissionId,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionPageView> GetQueuePageAsync(
        EInvoicingActor actor,
        EInvoiceQueueQuery query,
        CancellationToken cancellationToken);
}
