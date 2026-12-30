using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Application.Treasury;

public interface ITreasuryStore
{
    Task<TreasuryCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<TreasuryCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken);

    Task<decimal?> GetActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        CancellationToken cancellationToken);

    Task<TreasuryGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken);

    Task<TreasuryAccountRecord?> GetTreasuryAccountByIdAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken);

    Task<TreasuryAccountRecord?> GetTreasuryAccountByGlAccountIdAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TreasuryAccountRecord>> ListTreasuryAccountsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<TreasuryAccountRecord> CreateTreasuryAccountAsync(
        TreasuryAccountRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<DateOnly?> GetLastFinalizedStatementEndDateAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> GetStatementFingerprintsAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken);

    Task<(BankStatementImportRecord Import, IReadOnlyList<BankStatementLineRecord> Lines)> ImportBankStatementAsync(
        BankStatementImportRecord importRecord,
        IReadOnlyList<BankStatementLineRecord> lines,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<BankStatementImportRecord?> GetBankStatementImportAsync(
        long companyId,
        long importId,
        CancellationToken cancellationToken);

    Task<BankReconciliationRecord> StartReconciliationAsync(
        BankReconciliationRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<TreasuryReconciliationBundle?> GetReconciliationBundleAsync(
        long companyId,
        long reconciliationId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TreasuryBookLineData>> GetBookLinesForReconciliationAsync(
        long companyId,
        long glAccountId,
        DateOnly upToDate,
        string accountCurrencyCode,
        string baseCurrencyCode,
        CancellationToken cancellationToken);

    Task<decimal> GetGlBookBalanceAsync(
        long companyId,
        long glAccountId,
        DateOnly upToDate,
        string accountCurrencyCode,
        string baseCurrencyCode,
        CancellationToken cancellationToken);

    Task<TreasuryReconciliationBundle> ApplyManualMatchAsync(
        long companyId,
        long reconciliationId,
        long statementLineId,
        IReadOnlyList<BankReconciliationMatchRecord> matches,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null,
        byte[]? expectedRowVersion = null);

    Task<TreasuryReconciliationBundle> FinalizeReconciliationAsync(
        long companyId,
        long reconciliationId,
        decimal bookBalance,
        decimal statementClosingBalance,
        decimal outstandingDepositsTotal,
        decimal unpresentedChequesTotal,
        decimal difference,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset finalizedAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null);

    Task<TreasuryReconciliationBundle> ReverseReconciliationAsync(
        long companyId,
        long reconciliationId,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset reversedAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null);

    Task<ChequeRegisterRecord> RegisterChequeAsync(
        ChequeRegisterRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<ChequeRegisterRecord?> GetChequeByIdAsync(
        long companyId,
        long chequeId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ChequeRegisterRecord>> ListChequesAsync(
        long companyId,
        long? treasuryAccountId,
        ChequeStatus? status,
        CancellationToken cancellationToken);

    Task<ChequeRegisterRecord> TransitionChequeAsync(
        long companyId,
        long chequeId,
        Guid commandId,
        ChequeStatus targetStatus,
        DateOnly actionDate,
        long? offsetAccountId,
        string? reason,
        string? replacementChequeNumber,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<TreasuryTransferRecord> PostTransferAsync(
        long companyId,
        Guid commandId,
        TreasuryAccountRecord sourceAccount,
        TreasuryAccountRecord destinationAccount,
        DateOnly transferDate,
        decimal sourceAmount,
        decimal destinationAmount,
        decimal exchangeRate,
        decimal baseAmount,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        decimal? destinationExchangeRate = null,
        long? fxGainLossAccountId = null);

    Task<TreasuryTransferRecord> ReverseTransferAsync(
        long companyId,
        long transferId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<TreasuryAdjustmentRecord> PostAdjustmentAsync(
        long companyId,
        Guid commandId,
        TreasuryAccountRecord account,
        long offsetAccountId,
        TreasuryAdjustmentKind kind,
        DateOnly adjustmentDate,
        decimal amount,
        decimal exchangeRate,
        decimal baseAmount,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<TreasuryAdjustmentRecord> ReverseAdjustmentAsync(
        long companyId,
        long adjustmentId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<TreasuryCashPositionData?> LoadCashPositionDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
