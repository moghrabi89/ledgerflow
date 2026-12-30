using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Application.Treasury;

public sealed record TreasuryActor(
    long UserId,
    long CompanyId,
    IReadOnlySet<string> Permissions,
    string? ClientMachine)
{
    public bool HasPermission(string permission) => Permissions.Contains(permission);
}

public sealed record CreateTreasuryAccountCommand(
    string Code,
    string Name,
    TreasuryAccountKind Kind,
    long GlAccountId,
    string CurrencyCode,
    string? BankName,
    string? AccountNumberOrIban,
    string? SwiftBic,
    decimal OverdraftLimit,
    decimal ImprestLimit,
    long? CustodianUserId);

public sealed record TreasuryAccountView(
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

public sealed record ImportBankStatementCommand(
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

public sealed record BankStatementLineView(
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

public sealed record BankStatementImportView(
    long Id,
    long TreasuryAccountId,
    string StatementReference,
    string FingerprintSha256,
    DateOnly StatementStartDate,
    DateOnly StatementEndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    int LineCount,
    IReadOnlyList<BankStatementLineView> Lines);

public sealed record StartBankReconciliationCommand(
    long TreasuryAccountId,
    long BankStatementImportId,
    DateOnly StatementDate);

public sealed record ApplyManualReconciliationMatchCommand(
    long ReconciliationId,
    long BankStatementLineId,
    IReadOnlyList<long> JournalEntryLineIds,
    string? Evidence,
    Guid? CommandId = null,
    string? RowVersion = null);

public sealed record FinalizeBankReconciliationCommand(
    long ReconciliationId,
    string RowVersion,
    Guid? CommandId = null);

public sealed record ReverseBankReconciliationCommand(
    long ReconciliationId,
    string Reason,
    string RowVersion,
    Guid? CommandId = null);

public sealed record BankReconciliationMatchSuggestionView(
    long BankStatementLineId,
    IReadOnlyList<long> JournalEntryLineIds,
    decimal Amount,
    string MatchKind,
    int ConfidenceScore,
    string Evidence);

public sealed record BankReconciliationView(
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

public sealed record RegisterChequeCommand(
    long TreasuryAccountId,
    ChequeDirection Direction,
    string ChequeNumber,
    long? PartyId,
    long? VoucherId,
    DateOnly IssueDate,
    DateOnly MaturityDate,
    decimal Amount,
    string CurrencyCode);

public sealed record TransitionChequeCommand(
    long ChequeId,
    Guid CommandId,
    ChequeStatus TargetStatus,
    DateOnly ActionDate,
    long? OffsetAccountId,
    string? Reason,
    string? ReplacementChequeNumber,
    string RowVersion);

public sealed record ChequeView(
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

public sealed record PostTreasuryTransferCommand(
    Guid CommandId,
    long SourceTreasuryAccountId,
    long DestinationTreasuryAccountId,
    DateOnly TransferDate,
    decimal SourceAmount,
    decimal ExchangeRate,
    string Description,
    decimal? DestinationExchangeRate = null,
    long? FxGainLossAccountId = null);

public sealed record ReverseTreasuryTransferCommand(
    long TransferId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record TreasuryTransferView(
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

public sealed record PostTreasuryAdjustmentCommand(
    Guid CommandId,
    long TreasuryAccountId,
    long OffsetAccountId,
    TreasuryAdjustmentKind Kind,
    DateOnly AdjustmentDate,
    decimal Amount,
    decimal ExchangeRate,
    string Description);

public sealed record ReverseTreasuryAdjustmentCommand(
    long AdjustmentId,
    Guid CommandId,
    DateOnly ReversalDate,
    string Reason,
    string RowVersion);

public sealed record TreasuryAdjustmentView(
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

public sealed record CashPositionAccountView(
    long TreasuryAccountId,
    string Code,
    string Name,
    string Kind,
    string CurrencyCode,
    decimal NativeBalance,
    decimal BaseCurrencyBalance);

public sealed record CashForecastBucketView(
    string BucketLabel,
    int HorizonDays,
    decimal ExpectedInflows,
    decimal ExpectedOutflows,
    decimal NetChange,
    decimal ProjectedClosingBalance);

public sealed record TreasuryCashPositionView(
    DateOnly AsOfDate,
    string BaseCurrencyCode,
    decimal TotalBaseCurrencyBalance,
    IReadOnlyList<CashPositionAccountView> Accounts,
    IReadOnlyList<CashForecastBucketView> ForecastBuckets);

public sealed record TreasuryCompanyContext(
    long CompanyId,
    string BaseCurrencyCode,
    byte BaseCurrencyScale);

public sealed record TreasuryCurrencyInfo(
    string Code,
    byte Scale,
    bool IsActive);

public sealed record TreasuryGlAccountInfo(
    long Id,
    string Code,
    string Name,
    bool IsActive,
    bool IsPostingAccount,
    bool IsControlAccount,
    bool RequiresParty,
    bool IsBankAccount,
    bool IsCashAccount);

public sealed record TreasuryBookLineData(
    long JournalEntryLineId,
    long JournalEntryId,
    DateOnly PostingDate,
    decimal SignedAmount,
    string? ReferenceNo,
    string Description,
    bool IsMatched);

public sealed record TreasuryReconciliationBundle(
    BankReconciliationRecord Reconciliation,
    TreasuryAccountRecord Account,
    BankStatementImportRecord StatementImport,
    IReadOnlyList<BankStatementLineRecord> StatementLines,
    IReadOnlyList<BankReconciliationMatchRecord> Matches);

public sealed record TreasuryAccountBalanceData(
    TreasuryAccountRecord Account,
    decimal NativeBalance);

public sealed record TreasuryOpenDocumentData(
    long DocumentId,
    string DocumentNumber,
    bool IsReceivable,
    DateOnly DueDate,
    string CurrencyCode,
    decimal OpenAmount);

public sealed record TreasuryCashPositionData(
    TreasuryCompanyContext Company,
    IReadOnlyList<TreasuryAccountBalanceData> Accounts,
    IReadOnlyList<ChequeRegisterRecord> ActiveCheques,
    IReadOnlyList<TreasuryOpenDocumentData> OpenDocuments,
    IReadOnlyDictionary<string, decimal> LatestRatesToBase,
    IReadOnlyDictionary<string, byte> CurrencyScales);
