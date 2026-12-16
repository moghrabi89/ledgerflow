namespace LedgerFlow.Contracts;

public sealed record CurrencyResponse(
    string Code,
    byte Scale,
    bool IsActive,
    string RowVersion);

public sealed record CreateCurrencyRequest(
    string Code,
    byte Scale);

public sealed record SetCurrencyStateRequest(
    bool IsActive,
    string RowVersion);

public sealed record ExchangeRateResponse(
    long Id,
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly EffectiveDate,
    string Source,
    string? SourceReference,
    DateTime CreatedAtUtc,
    string RowVersion);

public sealed record RecordExchangeRateRequest(
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly EffectiveDate,
    string Source,
    string? SourceReference);

public sealed record FxRevaluationExposureRequest(
    long JournalLineCurrencyFactId,
    string Kind,
    string TransactionCurrencyCode,
    decimal OpenTransactionAmount,
    string BaseCurrencyCode,
    decimal BaseCarryingAmount);

public sealed record PostFxRevaluationRequest(
    Guid CommandId,
    string RunKey,
    DateOnly RevaluationDate,
    DateOnly PostingDate,
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly RateEffectiveDate,
    string RateSource,
    string? RateSourceReference,
    long? ExchangeRateRecordId,
    long UnrealizedGainAccountId,
    long UnrealizedLossAccountId,
    IReadOnlyList<FxRevaluationExposureRequest> Exposures);

public sealed record ReverseFxRevaluationRequest(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    string RowVersion);

public sealed record FxRevaluationLineResponse(
    long SourceJournalLineCurrencyFactId,
    string ExposureKind,
    decimal OpenTransactionAmount,
    decimal PriorBaseCarryingAmount,
    decimal RevaluedBaseAmount,
    decimal SignedGainLossAmount,
    bool IsActiveEffect);

public sealed record FxRevaluationRunResponse(
    long Id,
    string RunKey,
    DateOnly RevaluationDate,
    DateOnly PostingDate,
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly RateEffectiveDate,
    string RateSource,
    string? RateSourceReference,
    long? ExchangeRateRecordId,
    long UnrealizedGainAccountId,
    long UnrealizedLossAccountId,
    string Status,
    long? JournalEntryId,
    string? JournalNo,
    long? ReversalJournalEntryId,
    string? ReversalJournalNo,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? ReversedByUserId,
    DateTime? ReversedAtUtc,
    string RowVersion,
    IReadOnlyList<FxRevaluationLineResponse> Lines);

public sealed record FxRevaluationPageResponse(
    IReadOnlyList<FxRevaluationRunResponse> Items,
    long? NextBeforeId);


public sealed record FxRevaluationMutationResponse(
    long RunId,
    string RunKey,
    string Status,
    long? JournalEntryId,
    string? JournalNo,
    long? ReversalJournalEntryId,
    string? ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string RowVersion);
