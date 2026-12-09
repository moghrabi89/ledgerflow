namespace LedgerFlow.Contracts;

public sealed record JournalLineRequest(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignmentRequest? Dimensions = null);

public sealed record CreateJournalDraftRequest(
    string JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<JournalLineRequest> Lines);

public sealed record ReplaceJournalDraftRequest(
    string JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<JournalLineRequest> Lines,
    string RowVersion);

public sealed record JournalDraftDiscardRequest(
    string RowVersion);

public sealed record SubmitJournalApprovalRequest(
    string RowVersion);

public sealed record PostJournalRequest(
    Guid CommandId,
    string RowVersion);

public sealed record ReverseJournalRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason);

public sealed record JournalLineResponse(
    long Id,
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignmentResponse? Dimensions = null);

public sealed record JournalResponse(
    long Id,
    string? JournalNo,
    string JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    string Status,
    decimal TotalDebit,
    decimal TotalCredit,
    DateTime? PostedAtUtc,
    string RowVersion,
    IReadOnlyList<JournalLineResponse> Lines);

public sealed record JournalPostResponse(
    long JournalEntryId,
    string JournalNo,
    string Status,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    DateTime PostedAtUtc,
    string RowVersion);

public sealed record JournalReversalResponse(
    long OriginalJournalEntryId,
    long ReversalJournalEntryId,
    string JournalNo,
    string Status,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string Reason,
    DateTime PostedAtUtc,
    string RowVersion);
