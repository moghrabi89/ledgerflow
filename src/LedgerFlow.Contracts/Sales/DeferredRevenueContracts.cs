namespace LedgerFlow.Contracts;

public sealed record DeferredRevenueMilestoneRequest(
    DateOnly RecognitionDate,
    decimal Amount);

public sealed record CreateDeferredRevenueContractRequest(
    Guid CommandId,
    string ContractNo,
    long CustomerPartyId,
    long? CustomerDocumentId,
    long DeferredRevenueAccountId,
    long RevenueAccountId,
    string RecognitionMethod,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalAmount,
    IReadOnlyList<DeferredRevenueMilestoneRequest>? Milestones = null,
    string? Notes = null);

public sealed record RecognizeDeferredRevenueLineRequest(
    Guid CommandId,
    DateOnly? PostingDate = null,
    string? RowVersion = null);

public sealed record CancelDeferredRevenueContractRequest(
    string? Reason = null,
    string? RowVersion = null);

public sealed record DeferredRevenueScheduleLineResponse(
    long Id,
    long DeferredRevenueContractId,
    int SequenceNo,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    DateOnly RecognitionDate,
    decimal Amount,
    string Status,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    long? RecognizedByUserId,
    DateTimeOffset? RecognizedAtUtc,
    string RowVersion);

public sealed record DeferredRevenueContractResponse(
    long Id,
    string ContractNo,
    long CustomerPartyId,
    long? CustomerDocumentId,
    long DeferredRevenueAccountId,
    long RevenueAccountId,
    string RecognitionMethod,
    DateOnly StartDate,
    DateOnly EndDate,
    decimal TotalAmount,
    decimal RecognizedAmount,
    decimal UnrecognizedAmount,
    string Status,
    Guid CommandId,
    string? Notes,
    long CreatedByUserId,
    DateTimeOffset CreatedAtUtc,
    long? CancelledByUserId,
    DateTimeOffset? CancelledAtUtc,
    IReadOnlyList<DeferredRevenueScheduleLineResponse> Lines,
    string RowVersion);
