namespace LedgerFlow.Application.Operations;

public interface IMaintenanceModeState
{
    bool IsEnabled { get; }
}

public sealed record MaintenanceModeState(bool IsEnabled) : IMaintenanceModeState;
