using System.Windows;
using System.Windows.Input;
using System.Windows.Markup;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class MainWindowViewModel : ObservableObject
{
    private readonly LocalizationService _localizationService;
    private readonly ServerHealthClient _serverHealthClient;
    private string _connectionStatusKey = "ShellConnectionNotChecked";
    private object?[] _connectionStatusArguments = [];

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
            OnPropertyChanged(nameof(UiLanguage));
            OnPropertyChanged(nameof(ConnectionStatus));
        };
    }

    public string ConnectionStatus =>
        _localizationService.Format(
            _connectionStatusKey,
            _connectionStatusArguments);

    public string CurrentCultureName => _localizationService.CurrentCultureName;

    public FlowDirection LayoutDirection => _localizationService.FlowDirection;

    public XmlLanguage UiLanguage =>
        XmlLanguage.GetLanguage(_localizationService.CurrentCultureName);

    public ICommand SetCultureCommand { get; }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var result = await _serverHealthClient.ProbeAsync(cancellationToken);
        if (result.IsReachable && result.Compatibility.IsCompatible)
        {
            SetConnectionStatus("ShellConnectionCompatible");
        }
        else if (result.IsReachable)
        {
            SetConnectionStatus(
                "ShellConnectionIncompatible",
                result.Compatibility.Message);
        }
        else
        {
            SetConnectionStatus("ShellConnectionUnavailable");
        }
    }
    private void SetConnectionStatus(string key, params object?[] arguments)
    {
        _connectionStatusKey = key;
        _connectionStatusArguments = arguments;
        OnPropertyChanged(nameof(ConnectionStatus));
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
