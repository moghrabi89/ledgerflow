namespace LedgerFlow.Contracts;

public sealed record VoucherLineRequest(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record CreateReceiptDraftRequest(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineRequest> Lines);

public sealed record CreatePaymentDraftRequest(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineRequest> Lines);

public sealed record ReplaceVoucherDraftRequest(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineRequest> Lines,
    string RowVersion);

public sealed record VoucherDraftDiscardRequest(
    string RowVersion);

public sealed record PostVoucherRequest(
    Guid CommandId,
    string RowVersion);

public sealed record ReverseVoucherRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    string RowVersion);

public sealed record VoucherPostResponse(
    long VoucherId,
    string VoucherNo,
    string Status,
    decimal Amount,
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    DateTime PostedAtUtc,
    string RowVersion);

public sealed record VoucherReversalResponse(
    long VoucherId,
    string VoucherNo,
    string Status,
    decimal Amount,
    long OriginalJournalEntryId,
    long ReversalJournalEntryId,
    string ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string Reason,
    DateTime ReversedAtUtc,
    string RowVersion);

public sealed record VoucherLineResponse(
    long Id,
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record VoucherResponse(
    long Id,
    string VoucherType,
    string? VoucherNo,
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    string PaymentMethod,
    string Description,
    decimal Amount,
    string Status,
    long? JournalEntryId,
    DateTime? PostedAtUtc,
    string RowVersion,
    IReadOnlyList<VoucherLineResponse> Lines);
