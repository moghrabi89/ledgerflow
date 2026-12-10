using System.Windows;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly LocalizationService _localizationService;
    private readonly ServerHealthClient _serverHealthClient;
    private string _connectionStatus = "Not checked";

    public MainWindowViewModel(
        ServerHealthClient serverHealthClient,
        LocalizationService localizationService)
    {
        _serverHealthClient = serverHealthClient;
        _localizationService = localizationService;
        SetCultureCommand = new RelayCommand<string>(
            SetCulture,
            LocalizationService.IsSupportedCulture);

        _localizationService.CultureChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(CurrentCultureName));
            OnPropertyChanged(nameof(LayoutDirection));
        };
    }

    public string ConnectionStatus
    {
        get => _connectionStatus;
        private set => SetProperty(ref _connectionStatus, value);
    }

    public string CurrentCultureName => _localizationService.CurrentCultureName;

    public FlowDirection LayoutDirection => _localizationService.FlowDirection;

    public ICommand SetCultureCommand { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await _serverHealthClient.ProbeAsync(cancellationToken);
        ConnectionStatus = result.IsReachable && result.Compatibility.IsCompatible
            ? "Connected / compatible"
            : result.IsReachable
                ? $"Incompatible: {result.Compatibility.Message}"
                : $"Unavailable: {result.Message}";
    }

    private void SetCulture(string? cultureName)
    {
        if (cultureName is null)
        {
            return;
        }

        _localizationService.SetCulture(cultureName);
    }
}
