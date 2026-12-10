namespace LedgerFlow.Contracts;

public sealed record ReportPrintContextResponse(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string ReportType,
    DateTime GeneratedAtUtc,
    long GeneratedByUserId,
    string? TaxRegistrationNo = null,
    string? NationalOrCompanyNo = null,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record GeneralJournalPrintModelResponse(
    ReportPrintContextResponse Context,
    GeneralJournalReportResponse Report);

public sealed record GeneralLedgerPrintModelResponse(
    ReportPrintContextResponse Context,
    GeneralLedgerReportResponse Report);

public sealed record TrialBalancePrintModelResponse(
    ReportPrintContextResponse Context,
    TrialBalanceReportResponse Report);

public sealed record AccountStatementPrintModelResponse(
    ReportPrintContextResponse Context,
    AccountStatementReportResponse Report);

public sealed record PartyStatementPrintModelResponse(
    ReportPrintContextResponse Context,
    PartyStatementReportResponse Report);

public sealed record ControlAccountReconciliationPrintModelResponse(
    ReportPrintContextResponse Context,
    ControlAccountReconciliationReportResponse Report);

public sealed record DocumentPrintCompanyResponse(
    long CompanyId,
    string CompanyCode,
    string CompanyNameEn,
    string? CompanyNameAr,
    string? TaxRegistrationNo,
    string? NationalOrCompanyNo,
    string BaseCurrencyCode,
    byte CurrencyScale,
    string? ReportHeaderEn = null,
    string? ReportHeaderAr = null,
    string? ReportLogoAssetName = null);

public sealed record DocumentPrintUserResponse(
    long UserId,
    string DisplayName);

public sealed record DocumentPrintAccountResponse(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string? AccountNameAr);

public sealed record DocumentPrintPartyResponse(
    long PartyId,
    string PartyCode,
    string PartyType,
    string PartyNameEn,
    string? PartyNameAr);

public sealed record AccountingDocumentPrintContextResponse(
    DocumentPrintCompanyResponse Company,
    string DocumentType,
    DateTime GeneratedAtUtc,
    DocumentPrintUserResponse GeneratedBy,
    bool IsReprint);

public sealed record AccountingDocumentPrintLineResponse(
    int LineNo,
    DocumentPrintAccountResponse Account,
    DocumentPrintPartyResponse? Party,
    string? Description,
    string? ReferenceNo,
    decimal Debit,
    decimal Credit);

public sealed record VoucherAllocationPrintLineResponse(
    int LineNo,
    DocumentPrintAccountResponse Account,
    DocumentPrintPartyResponse? Party,
    string? Description,
    string? ReferenceNo,
    decimal Amount);

public sealed record VoucherDocumentPrintModelResponse(
    AccountingDocumentPrintContextResponse Context,
    long VoucherId,
    string VoucherType,
    string VoucherNo,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string Status,
    DocumentPrintAccountResponse CashBankAccount,
    DocumentPrintPartyResponse? PrimaryParty,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    decimal Amount,
    long JournalEntryId,
    string JournalNo,
    DocumentPrintUserResponse PreparedBy,
    DateTime PreparedAtUtc,
    DocumentPrintUserResponse PostedBy,
    DateTime PostedAtUtc,
    IReadOnlyList<VoucherAllocationPrintLineResponse> Allocations,
    IReadOnlyList<AccountingDocumentPrintLineResponse> AccountingLines,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed record JournalDocumentPrintModelResponse(
    AccountingDocumentPrintContextResponse Context,
    long JournalEntryId,
    string JournalNo,
    string JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    string Status,
    long? ReversalOfJournalEntryId,
    string? ReversalReason,
    DocumentPrintUserResponse PreparedBy,
    DateTime PreparedAtUtc,
    DocumentPrintUserResponse PostedBy,
    DateTime PostedAtUtc,
    IReadOnlyList<AccountingDocumentPrintLineResponse> AccountingLines,
    decimal TotalDebit,
    decimal TotalCredit);

public sealed record OutputDeliveryAuditRequest(
    string OutputKind,
    string TraceIdentity,
    string ApplicationVersion,
    string? ArtifactSha256,
    string? ClientMachine);

public sealed record OutputDeliveryAuditResponse(
    long AuditEventId,
    string EventType,
    bool IsReprint,
    Guid DeliveryId,
    string EntityType,
    long EntityId,
    string DocumentNo,
    DateTime OccurredAtUtc,
    string TraceIdentity);
