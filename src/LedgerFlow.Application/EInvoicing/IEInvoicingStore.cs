using LedgerFlow.Domain.EInvoicing;

namespace LedgerFlow.Application.EInvoicing;

public interface IEInvoicingStore
{
    Task<EInvoiceCompanyConfigurationRecord?> GetCompanyConfigAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<EInvoiceCompanyConfigurationRecord> UpsertCompanyConfigAsync(
        EInvoiceCompanyConfigurationRecord record,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionRecord?> GetSubmissionByIdAsync(
        long companyId,
        long submissionId,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionRecord?> GetAcceptedSubmissionForDocumentAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionRecord?> GetLatestSubmissionForDocumentAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken);

    Task<(IReadOnlyList<EInvoiceSubmissionRecord> Items, int TotalCount)> GetQueuePageAsync(
        long companyId,
        EInvoiceQueueQuery query,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<EInvoiceSubmissionRecord>> GetDueSubmissionsAsync(
        int maxBatchSize,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionRecord> CreateSubmissionAsync(
        EInvoiceSubmissionRecord record,
        CancellationToken cancellationToken);

    Task<EInvoiceSubmissionRecord> UpdateSubmissionAsync(
        EInvoiceSubmissionRecord record,
        CancellationToken cancellationToken);

    Task<EInvoiceDocumentContext?> LoadCustomerDocumentContextAsync(
        long companyId,
        long customerDocumentId,
        CancellationToken cancellationToken);
}
