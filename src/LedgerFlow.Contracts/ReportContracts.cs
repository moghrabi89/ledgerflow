namespace LedgerFlow.Contracts;

public sealed record ReportBalanceResponse(
    decimal Amount,
    string Side);

public sealed record GeneralJournalLineResponse(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    long? PartyId,
    string? PartyCode,
    string? PartyNameEn,
    string? PartyNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record GeneralJournalReportResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDebit,
    decimal TotalCredit,
    IReadOnlyList<GeneralJournalLineResponse> Lines);

public sealed record GeneralLedgerLineResponse(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long? PartyId,
    string? PartyCode,
    string? PartyNameEn,
    string? PartyNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    ReportBalanceResponse RunningBalance,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record GeneralLedgerReportResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalance,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalanceResponse OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalanceResponse ClosingBalance,
    IReadOnlyList<GeneralLedgerLineResponse> Lines);

public sealed record TrialBalanceRowResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalance,
    decimal OpeningDebit,
    decimal OpeningCredit,
    decimal PeriodDebit,
    decimal PeriodCredit,
    decimal ClosingDebit,
    decimal ClosingCredit);

public sealed record TrialBalanceReportResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalOpeningDebit,
    decimal TotalOpeningCredit,
    decimal TotalPeriodDebit,
    decimal TotalPeriodCredit,
    decimal TotalClosingDebit,
    decimal TotalClosingCredit,
    decimal Difference,
    IReadOnlyList<TrialBalanceRowResponse> Rows);

public sealed record OrganizationalDimensionSummaryRowResponse(
    long? DimensionId,
    string? Code,
    string? NameEn,
    string? NameAr,
    bool IsUnassigned,
    decimal Debit,
    decimal Credit,
    decimal NetDebit,
    int LineCount);

public sealed record OrganizationalDimensionSummaryReportResponse(
    string DimensionType,
    DateOnly FromDate,
    DateOnly ToDate,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal Difference,
    IReadOnlyList<OrganizationalDimensionSummaryRowResponse> Rows);

public sealed record AccountStatementReportResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalance,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalanceResponse OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalanceResponse ClosingBalance,
    IReadOnlyList<GeneralLedgerLineResponse> Lines);

public sealed record PartyStatementLineResponse(
    DateOnly PostingDate,
    long JournalEntryId,
    string JournalNo,
    string SourceType,
    string Status,
    string? ReferenceNo,
    int LineNo,
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string Description,
    decimal Debit,
    decimal Credit,
    ReportBalanceResponse RunningBalance,
    bool IsReversedOriginal,
    bool IsReversal);

public sealed record PartyStatementReportResponse(
    string StatementType,
    long PartyId,
    string PartyCode,
    string PartyType,
    string PartyNameEn,
    string? PartyNameAr,
    DateOnly FromDate,
    DateOnly ToDate,
    ReportBalanceResponse OpeningBalance,
    decimal PeriodDebit,
    decimal PeriodCredit,
    ReportBalanceResponse ClosingBalance,
    IReadOnlyList<PartyStatementLineResponse> Lines);

public sealed record ControlAccountReconciliationRowResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr,
    string NormalBalance,
    ReportBalanceResponse GeneralLedgerBalance,
    ReportBalanceResponse SubledgerBalance,
    decimal Difference);

public sealed record ControlAccountReconciliationReportResponse(
    string ControlAccountType,
    ReportBalanceResponse GeneralLedgerBalance,
    ReportBalanceResponse SubledgerBalance,
    decimal Difference,
    IReadOnlyList<ControlAccountReconciliationRowResponse> Rows);
