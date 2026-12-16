namespace LedgerFlow.Application.Operations;

public sealed record SystemReadinessSnapshot(
    bool DatabaseReachable,
    bool SchemaCompatible,
    string ExpectedSchemaVersion,
    string AppliedSchemaVersion)
{
    public bool IsReady => DatabaseReachable && SchemaCompatible;
}

public interface ISystemReadinessProbe
{
    Task<SystemReadinessSnapshot> CheckAsync(CancellationToken cancellationToken);
}
