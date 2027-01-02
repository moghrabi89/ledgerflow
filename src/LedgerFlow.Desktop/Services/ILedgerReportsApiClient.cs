using LedgerFlow.Contracts;

namespace LedgerFlow.Desktop.Services;

public interface ILedgerReportsApiClient
{
    void SetAccessToken(string? token);

    Task<TrialBalanceReportResponse> GetTrialBalanceAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<TrialBalancePrintModelResponse> GetTrialBalancePrintModelAsync(
        DateOnly fromDate,
        DateOnly toDate,
        string purpose = "Print",
        CancellationToken cancellationToken = default);

    Task<GeneralLedgerReportResponse> GetGeneralLedgerAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<AccountStatementReportResponse> GetAccountStatementAsync(
        long accountId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<PartyStatementReportResponse> GetCustomerStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<PartyStatementReportResponse> GetSupplierStatementAsync(
        long partyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<GeneralJournalReportResponse> GetGeneralJournalAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<AccountResponse>> ListPostingAccountsAsync(
        CancellationToken cancellationToken = default);

    Task<IReadOnlyList<PartyResponse>> ListPartiesAsync(
        string? partyType = null,
        CancellationToken cancellationToken = default);
}
