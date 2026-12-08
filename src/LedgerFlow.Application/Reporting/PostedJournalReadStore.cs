using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Application.Reporting;

public sealed record ReportAccountSnapshot(
    long Id,
    long CompanyId,
    string Code,
    string NameEn,
    string? NameAr,
    string NormalBalanceCode);

public sealed record PostedJournalLineSnapshot(
    long JournalEntryId,
    string? JournalNo,
    byte JournalType,
    byte JournalStatus,
    DateOnly PostingDate,
    string? JournalReferenceNo,
    string JournalDescription,
    long? ReversalOfJournalEntryId,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string AccountNormalBalanceCode,
    long? PartyId,
    string? PartyCode,
    string? PartyNameEn,
    string? PartyNameAr,
    decimal Debit,
    decimal Credit,
    string? LineDescription,
    string? LineReferenceNo);

public sealed record ReportMovementTotals(
    decimal Debit,
    decimal Credit);

public sealed record OrganizationalDimensionMovementSnapshot(
    long? DimensionId,
    string? Code,
    string? NameEn,
    string? NameAr,
    decimal Debit,
    decimal Credit,
    int LineCount);

public sealed record TrialBalanceAccountSnapshot(
    long AccountId,
    long CompanyId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalanceCode,
    decimal OpeningDebit,
    decimal OpeningCredit,
    decimal PeriodDebit,
    decimal PeriodCredit);

public sealed record ReportPartySnapshot(
    long Id,
    long CompanyId,
    string PartyCode,
    byte PartyTypeCode,
    string NameEn,
    string? NameAr);

public sealed record ControlAccountReconciliationSnapshot(
    long AccountId,
    long CompanyId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalanceCode,
    ControlAccountType ControlAccountType,
    decimal GeneralLedgerDebit,
    decimal GeneralLedgerCredit,
    decimal SubledgerDebit,
    decimal SubledgerCredit,
    int InvalidPartyLineCount);

public interface IPostedJournalReadStore
{
    Task<ReportAccountSnapshot?> GetAccountAsync(
        long companyId,
        long accountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PostedJournalLineSnapshot>> ListLinesAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        long? accountId,
        CancellationToken cancellationToken);

    Task<ReportMovementTotals> GetAccountMovementBeforeAsync(
        long companyId,
        long accountId,
        DateOnly beforeDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TrialBalanceAccountSnapshot>> ListTrialBalanceAccountsAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<OrganizationalDimensionMovementSnapshot>> ListOrganizationalDimensionMovementsAsync(
        long companyId,
        OrganizationalDimensionType dimensionType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);

    Task<ReportPartySnapshot?> GetPartyAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PostedJournalLineSnapshot>> ListPartyControlLinesAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);

    Task<ReportMovementTotals> GetPartyControlMovementBeforeAsync(
        long companyId,
        long partyId,
        ControlAccountType controlAccountType,
        DateOnly beforeDate,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ControlAccountReconciliationSnapshot>> ListControlAccountReconciliationAsync(
        long companyId,
        ControlAccountType controlAccountType,
        CancellationToken cancellationToken);
}
