namespace LedgerFlow.Contracts;

public sealed record CreateTreasuryAccountRequest(
    string Code,
    string Name,
    string Kind,
    long GlAccountId,
    string CurrencyCode,
    string? BankName,
    string? AccountNumberOrIban,
    string? SwiftBic,
    decimal OverdraftLimit,
    decimal ImprestLimit,
    long? CustodianUserId);

public sealed record TreasuryAccountResponse(
    long Id,
    long CompanyId,
    string Code,
    string Name,
    string Kind,
    long GlAccountId,
    string CurrencyCode,
    string? BankName,
    string? AccountNumberOrIban,
    string? SwiftBic,
    decimal OverdraftLimit,
    decimal ImprestLimit,
    long? CustodianUserId,
    bool IsActive,
    string RowVersion);

public sealed record ImportBankStatementRequest(
    long TreasuryAccountId,
    string StatementReference,
    DateOnly StatementStartDate,
    DateOnly StatementEndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    string CsvContent,
    string? DateColumn,
    string? DescriptionColumn,
    string? ReferenceColumn,
    string? DebitColumn,
    string? CreditColumn,
    string? BalanceColumn);

public sealed record BankStatementLineResponse(
    long Id,
    int LineNumber,
    DateOnly BookingDate,
    DateOnly ValueDate,
    string Description,
    string? Reference,
    decimal DebitAmount,
    decimal CreditAmount,
    decimal SignedAmount,
    string Status);

public sealed record BankStatementImportResponse(
    long Id,
    long TreasuryAccountId,
    string StatementReference,
    string FingerprintSha256,
    DateOnly StatementStartDate,
    DateOnly StatementEndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    int LineCount,
    IReadOnlyList<BankStatementLineResponse> Lines);

public sealed record StartBankReconciliationRequest(
    long TreasuryAccountId,
    long BankStatementImportId,
    DateOnly StatementDate);

public sealed record ManualReconciliationMatchRequest(
    long BankStatementLineId,
    IReadOnlyList<long> JournalEntryLineIds,
    string? Evidence,
    Guid? CommandId = null,
    string? RowVersion = null);

public sealed record FinalizeBankReconciliationRequest(
    string RowVersion,
    Guid? CommandId = null);

public sealed record ReverseBankReconciliationRequest(
    string Reason,
    string RowVersion,
    Guid? CommandId = null);

public sealed record BankReconciliationMatchSuggestionResponse(
    long BankStatementLineId,
    IReadOnlyList<long> JournalEntryLineIds,
    decimal Amount,
    string MatchKind,
    int ConfidenceScore,
    string Evidence);

public sealed record BankReconciliationResponse(
    long Id,
    long TreasuryAccountId,
    long BankStatementImportId,
    DateOnly StatementDate,
    decimal BookBalance,
    decimal StatementClosingBalance,
    decimal OutstandingDepositsTotal,
    decimal UnpresentedChequesTotal,
    decimal Difference,
    string Status,
    int MatchedCount,
    int UnmatchedStatementLineCount,
    DateTimeOffset? FinalizedAtUtc,
    string RowVersion);

public sealed record RegisterChequeRequest(
    long TreasuryAccountId,
    string Direction,
    string ChequeNumber,
    long? PartyId,
    long? VoucherId,
    DateOnly IssueDate,
    DateOnly MaturityDate,
    decimal Amount,
    string CurrencyCode);

public sealed record TransitionChequeRequest(
    Guid CommandId,
    string TargetStatus,
    DateOnly ActionDate,
    long? OffsetAccountId,
    string? Reason,
    string? ReplacementChequeNumber,
    string RowVersion);

public sealed record ChequeResponse(
    long Id,
    long TreasuryAccountId,
    string Direction,
    string ChequeNumber,
    long? PartyId,
    long? VoucherId,
    long? ClearingJournalEntryId,
    DateOnly IssueDate,
    DateOnly MaturityDate,
    bool IsPostDated,
    decimal Amount,
    string CurrencyCode,
    string Status,
    string? BounceReason,
    string RowVersion);

public sealed record PostTreasuryTransferRequest(
    Guid CommandId,
    long SourceTreasuryAccountId,
    long DestinationTreasuryAccountId,
    DateOnly TransferDate,
    decimal SourceAmount,
    decimal ExchangeRate,
    string Description,
    decimal? DestinationExchangeRate = null,
    long? FxGainLossAccountId = null);

public sealed record TreasuryTransferResponse(
    long Id,
    string TransferNumber,
    long SourceTreasuryAccountId,
    long DestinationTreasuryAccountId,
    DateOnly TransferDate,
    decimal SourceAmount,
    string SourceCurrencyCode,
    decimal ExchangeRate,
    decimal BaseAmount,
    long? JournalEntryId,
    string Status,
    string Description,
    string RowVersion);

public sealed record PostTreasuryAdjustmentRequest(
    Guid CommandId,
    long TreasuryAccountId,
    long OffsetAccountId,
    string Kind,
    DateOnly AdjustmentDate,
    decimal Amount,
    decimal ExchangeRate,
    string Description);

public sealed record TreasuryAdjustmentResponse(
    long Id,
    string AdjustmentNumber,
    long TreasuryAccountId,
    long OffsetAccountId,
    string Kind,
    DateOnly AdjustmentDate,
    decimal Amount,
    string CurrencyCode,
    decimal ExchangeRate,
    decimal BaseAmount,
    long? JournalEntryId,
    string Status,
    string Description,
    string RowVersion);

public sealed record ReverseTreasuryDocumentRequest(
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record CashPositionAccountResponse(
    long TreasuryAccountId,
    string Code,
    string Name,
    string Kind,
    string CurrencyCode,
    decimal NativeBalance,
    decimal BaseCurrencyBalance);

public sealed record CashForecastBucketResponse(
    string BucketLabel,
    int HorizonDays,
    decimal ExpectedInflows,
    decimal ExpectedOutflows,
    decimal NetChange,
    decimal ProjectedClosingBalance);

public sealed record TreasuryCashPositionResponse(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    decimal TotalBaseCurrencyBalance,
    IReadOnlyList<CashPositionAccountResponse> Accounts,
    IReadOnlyList<CashForecastBucketResponse> ForecastBuckets);
