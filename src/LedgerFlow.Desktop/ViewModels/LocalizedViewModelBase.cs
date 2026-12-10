using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public abstract class LocalizedViewModelBase : ObservableObject
{
    private string _statusResourceKey;
    private object?[] _statusArguments = [];

    protected LocalizedViewModelBase(
        LocalizationService? localizationService = null,
        string initialStatusResourceKey = "CommonStatusNotLoaded")
    {
        Localization = localizationService ??
            new LocalizationService(LocalizationService.DefaultCultureName);
        _statusResourceKey = initialStatusResourceKey;
        Localization.CultureChanged += HandleCultureChanged;
    }

    public LocalizationService Localization { get; }

    public string StatusMessage =>
        Localization.Format(_statusResourceKey, _statusArguments);

    public bool HasValidationSummary =>
        string.Equals(_statusResourceKey, "CommonMessage", StringComparison.Ordinal);

    protected string T(string key, params object?[] arguments) =>
        Localization.Format(key, arguments);

    public void AnnouncePrintPreviewShortcut() =>
        SetStatus("CommonPrintPreviewShortcutReserved");

    public void AnnouncePrintPreviewRequiresPostedDocument() =>
        SetStatus("CommonPrintPreviewRequiresPostedDocument");

    public void AnnouncePrintPreviewOpened() =>
        SetStatus("CommonPrintPreviewOpened");

    public void AnnouncePrintPreviewFailed() =>
        SetStatus("CommonPrintPreviewFailed");

    protected void SetStatus(string key, params object?[] arguments)
    {
        _statusResourceKey = key;
        _statusArguments = arguments;
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(HasValidationSummary));
    }

    protected void RaiseLocalized(params string[] propertyNames)
    {
        foreach (var propertyName in propertyNames)
        {
            OnPropertyChanged(propertyName);
        }
    }

    protected virtual void OnCultureChanged()
    {
    }

    private void HandleCultureChanged(object? sender, EventArgs e)
    {
        OnPropertyChanged(nameof(StatusMessage));
        OnPropertyChanged(nameof(HasValidationSummary));
        OnCultureChanged();
    }
}
