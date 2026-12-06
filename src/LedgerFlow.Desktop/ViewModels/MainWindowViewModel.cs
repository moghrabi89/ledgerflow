using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly ServerHealthClient _serverHealthClient;
    private string _connectionStatus = "Not checked";

    public MainWindowViewModel(ServerHealthClient serverHealthClient)
    {
        _serverHealthClient = serverHealthClient;
    }

    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await _serverHealthClient.ProbeAsync(cancellationToken);
        ConnectionStatus = result.IsReachable && result.Compatibility.IsCompatible
            ? "Connected / compatible"
            : result.IsReachable
                ? $"Incompatible: {result.Compatibility.Message}"
                : $"Unavailable: {result.Message}";
    }
}
