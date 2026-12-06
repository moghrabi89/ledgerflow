namespace LedgerFlow.Infrastructure.Journals;

public enum JournalTransactionCheckpoint
{
    BeforeSequenceAllocation = 0,
    AfterSequenceAllocationBeforeJournalWrite = 1,
    AfterJournalWriteBeforeAuditEvent = 2,
    BeforeCommit = 3,
    AfterCommitBeforeResponse = 4
}

public interface IJournalTransactionFaultInjector
{
    ValueTask CheckpointAsync(
        JournalTransactionCheckpoint checkpoint,
        CancellationToken cancellationToken);
}

internal sealed class NoOpJournalTransactionFaultInjector : IJournalTransactionFaultInjector
{
    public static NoOpJournalTransactionFaultInjector Instance { get; } = new();

    private NoOpJournalTransactionFaultInjector()
    {
    }

    public ValueTask CheckpointAsync(
        JournalTransactionCheckpoint checkpoint,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return ValueTask.CompletedTask;
    }
}
