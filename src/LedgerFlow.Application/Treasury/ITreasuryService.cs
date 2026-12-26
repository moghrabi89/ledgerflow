using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Application.Treasury;

public interface ITreasuryService
{
    Task<TreasuryAccountView> CreateAccountAsync(
        TreasuryActor actor,
        CreateTreasuryAccountCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TreasuryAccountView>> ListAccountsAsync(
        TreasuryActor actor,
        CancellationToken cancellationToken);

    Task<BankStatementImportView> ImportBankStatementAsync(
        TreasuryActor actor,
        ImportBankStatementCommand command,
        CancellationToken cancellationToken);

    Task<BankReconciliationView> StartReconciliationAsync(
        TreasuryActor actor,
        StartBankReconciliationCommand command,
        CancellationToken cancellationToken);

    Task<BankReconciliationView?> GetReconciliationAsync(
        TreasuryActor actor,
        long reconciliationId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<BankReconciliationMatchSuggestionView>> GetMatchSuggestionsAsync(
        TreasuryActor actor,
        long reconciliationId,
        CancellationToken cancellationToken);

    Task<BankReconciliationView> ApplyManualMatchAsync(
        TreasuryActor actor,
        ApplyManualReconciliationMatchCommand command,
        CancellationToken cancellationToken);

    Task<BankReconciliationView> FinalizeReconciliationAsync(
        TreasuryActor actor,
        FinalizeBankReconciliationCommand command,
        CancellationToken cancellationToken);

    Task<BankReconciliationView> ReverseReconciliationAsync(
        TreasuryActor actor,
        ReverseBankReconciliationCommand command,
        CancellationToken cancellationToken);

    Task<ChequeView> RegisterChequeAsync(
        TreasuryActor actor,
        RegisterChequeCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ChequeView>> ListChequesAsync(
        TreasuryActor actor,
        long? treasuryAccountId,
        ChequeStatus? status,
        CancellationToken cancellationToken);

    Task<ChequeView> TransitionChequeAsync(
        TreasuryActor actor,
        TransitionChequeCommand command,
        CancellationToken cancellationToken);

    Task<TreasuryTransferView> PostTransferAsync(
        TreasuryActor actor,
        PostTreasuryTransferCommand command,
        CancellationToken cancellationToken);

    Task<TreasuryTransferView> ReverseTransferAsync(
        TreasuryActor actor,
        ReverseTreasuryTransferCommand command,
        CancellationToken cancellationToken);

    Task<TreasuryAdjustmentView> PostAdjustmentAsync(
        TreasuryActor actor,
        PostTreasuryAdjustmentCommand command,
        CancellationToken cancellationToken);

    Task<TreasuryAdjustmentView> ReverseAdjustmentAsync(
        TreasuryActor actor,
        ReverseTreasuryAdjustmentCommand command,
        CancellationToken cancellationToken);

    Task<TreasuryCashPositionView> GetCashPositionAsync(
        TreasuryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken);
}
