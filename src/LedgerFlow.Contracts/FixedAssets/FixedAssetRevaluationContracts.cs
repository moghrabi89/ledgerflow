namespace LedgerFlow.Contracts.FixedAssets;

public sealed record RevalueFixedAssetRequest(
    Guid CommandId,
    DateOnly RevaluationDate,
    decimal FairValue,
    long? RevaluationSurplusAccountId,
    long? RevaluationPnlAccountId,
    string? Notes,
    string? RowVersion = null);

public sealed record FixedAssetRevaluationResponse(
    long Id,
    long CompanyId,
    long FixedAssetId,
    string AssetCode,
    string RevaluationNo,
    DateOnly RevaluationDate,
    decimal PreviousCarryingAmount,
    decimal FairValue,
    decimal OciDelta,
    decimal PnlDelta,
    decimal NewRevaluationSurplus,
    decimal NewPriorRevaluationLossInPnl,
    long RevaluationSurplusAccountId,
    long RevaluationPnlAccountId,
    long JournalEntryId,
    string Status,
    string? Notes,
    DateTimeOffset CreatedAtUtc,
    string RowVersion);

public sealed record ReverseImpairmentRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    decimal RecoverableAmount,
    decimal UndepreciatedHistoricalCarryingCeiling,
    long ReversalGainAccountId,
    string Reason,
    string? RowVersion = null);

public sealed record FixedAssetImpairmentReversalResponse(
    long ImpairmentId,
    long CompanyId,
    long FixedAssetId,
    string AssetCode,
    string ImpairmentNumber,
    DateOnly ReversalDate,
    decimal PreviousCarryingAmount,
    decimal RecoverableAmount,
    decimal UndepreciatedHistoricalCarryingCeiling,
    decimal ReversalAmount,
    decimal NewCarryingAmount,
    decimal RemainingImpairmentBalance,
    long ReversalJournalEntryId,
    long ReversalGainAccountId,
    string Status,
    string Reason,
    DateTimeOffset ReversedAtUtc,
    string RowVersion);
