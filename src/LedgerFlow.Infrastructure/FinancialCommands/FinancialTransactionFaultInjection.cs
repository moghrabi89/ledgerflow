namespace LedgerFlow.Infrastructure.FinancialCommands;

public enum FinancialTransactionCheckpoint
{
    BeforeSequenceAllocation = 0,
    AfterSequenceAllocationBeforeFinancialWrite = 1,
    AfterFinancialWriteBeforeAuditEvent = 2,
    BeforeCommit = 3,
    AfterCommitBeforeResponse = 4
}

public interface IFinancialTransactionFaultInjector
{
    ValueTask CheckpointAsync(
        FinancialTransactionCheckpoint checkpoint,
        CancellationToken cancellationToken);
}

internal sealed class NoOpFinancialTransactionFaultInjector : IFinancialTransactionFaultInjector
{
    public static NoOpFinancialTransactionFaultInjector Instance { get; } = new();

    private NoOpFinancialTransactionFaultInjector()
    {
    }

    public ValueTask CheckpointAsync(
        FinancialTransactionCheckpoint checkpoint,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
