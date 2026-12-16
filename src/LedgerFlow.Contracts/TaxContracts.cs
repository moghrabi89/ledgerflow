namespace LedgerFlow.Contracts;

public sealed record TaxDocumentLineRequest(
    int LineNo,
    long AccountId,
    long TaxCodeId,
    decimal Amount,
    string? Description);

public sealed record PostTaxDocumentRequest(
    Guid CommandId,
    string Direction,
    string AdjustmentKind,
    string PricingBasis,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    DateOnly TaxPointDate,
    DateOnly? OriginalTaxPointDate,
    long CounterpartyAccountId,
    long? CounterpartyPartyId,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<TaxDocumentLineRequest> Lines);

public sealed record TaxDocumentPostResponse(
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    decimal TaxAmount,
    decimal GrossAmount,
    int TaxFactCount,
    long PostedByUserId,
    DateTime PostedAtUtc);

public sealed record ReverseTaxDocumentRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason);

public sealed record TaxDocumentReversalResponse(
    long OriginalJournalEntryId,
    string OriginalJournalNo,
    long ReversalJournalEntryId,
    string ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    int TaxFactCount,
    string Reason,
    long ReversedByUserId,
    DateTime ReversedAtUtc);

public sealed record TaxPeriodResponse(
    long Id,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    long? StatusChangedByUserId,
    DateTime? StatusChangedAtUtc,
    string? StatusReason,
    string RowVersion);

public sealed record CreateTaxPeriodRequest(
    DateOnly StartDate,
    DateOnly EndDate);

public sealed record ChangeTaxPeriodStatusRequest(
    string Status,
    string RowVersion,
    string Reason);

public sealed record TaxActivationResponse(
    bool IsActive,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    DateOnly ReviewValidUntil,
    long UpdatedByUserId,
    DateTime UpdatedAtUtc,
    string RowVersion);

public sealed record SetTaxActivationRequest(
    bool IsActive,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    DateOnly ReviewValidUntil,
    string? RowVersion,
    string Reason);

public sealed record TaxSubledgerLineResponse(
    long TaxFactId,
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    DateOnly TaxPointDate,
    string TaxCode,
    string Direction,
    string Treatment,
    string AdjustmentKind,
    bool IsReversal,
    int EffectSign,
    decimal NetAmount,
    decimal TaxAmount,
    decimal RecoverableTaxAmount,
    decimal NonRecoverableTaxAmount);

public sealed record TaxSubledgerCodeTotalResponse(
    string TaxCode,
    string Direction,
    string Treatment,
    int EntryCount,
    decimal NetAmount,
    decimal TaxAmount,
    decimal RecoverableTaxAmount,
    decimal NonRecoverableTaxAmount);

public sealed record TaxReconciliationAccountResponse(
    long AccountId,
    string AccountCode,
    decimal ExpectedNetDebit,
    decimal LedgerNetDebit,
    decimal Difference,
    bool IsBalanced);

public sealed record TaxReconciliationResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsBalanced,
    IReadOnlyList<TaxReconciliationAccountResponse> Accounts);

public sealed record TaxSubledgerResponse(
    DateOnly FromDate,
    DateOnly ToDate,
    string? CurrencyCode,
    decimal OutputTax,
    decimal RecoverableInputTax,
    decimal NonRecoverableInputTax,
    decimal NetTaxPayable,
    IReadOnlyList<TaxSubledgerCodeTotalResponse> CodeTotals,
    IReadOnlyList<TaxSubledgerLineResponse> Lines);
