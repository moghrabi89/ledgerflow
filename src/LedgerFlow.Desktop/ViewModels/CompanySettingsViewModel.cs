using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class CompanySettingsViewModel : ObservableObject
{
    private readonly ICompanySettingsApiClient _client;
    private string _companyCode = "-";
    private string _companyName = "-";
    private string _monetaryPolicy = "JOD / 3 decimals";
    private string _defaultFiscalStartMonth = "1";
    private string _defaultFiscalStartDay = "1";
    private string _retentionYears = "5";
    private bool _legalHoldEnabled;
    private bool _allowSoftClose;
    private bool _requireReversalReason = true;
    private string _timeZoneId = "Asia/Amman";
    private string? _rowVersion;
    private string _statusMessage = "Not loaded";
    private bool _isBusy;

    public CompanySettingsViewModel(ICompanySettingsApiClient client)
    {
        _client = client;
    }

    public string CompanyCode
    {
        get => _companyCode;
        private set => SetProperty(ref _companyCode, value);
    }

    public string CompanyName
    {
        get => _companyName;
        private set => SetProperty(ref _companyName, value);
    }

    public string MonetaryPolicy
    {
        get => _monetaryPolicy;
        private set => SetProperty(ref _monetaryPolicy, value);
    }

    public string DefaultFiscalStartMonth
    {
        get => _defaultFiscalStartMonth;
        set => SetProperty(ref _defaultFiscalStartMonth, value);
    }

    public string DefaultFiscalStartDay
    {
        get => _defaultFiscalStartDay;
        set => SetProperty(ref _defaultFiscalStartDay, value);
    }

    public string RetentionYears
    {
        get => _retentionYears;
        set => SetProperty(ref _retentionYears, value);
    }

    public bool LegalHoldEnabled
    {
        get => _legalHoldEnabled;
        set => SetProperty(ref _legalHoldEnabled, value);
    }

    public bool AllowSoftClose
    {
        get => _allowSoftClose;
        set => SetProperty(ref _allowSoftClose, value);
    }

    public bool RequireReversalReason
    {
        get => _requireReversalReason;
        set => SetProperty(ref _requireReversalReason, value);
    }

    public string TimeZoneId
    {
        get => _timeZoneId;
        set => SetProperty(ref _timeZoneId, value);
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var company = await _client.GetCompanyAsync(cancellationToken);
            var settings = await _client.GetSettingsAsync(cancellationToken);

            CompanyCode = company.Code;
            CompanyName = string.IsNullOrWhiteSpace(company.NameAr)
                ? company.NameEn
                : $"{company.NameEn} / {company.NameAr}";
            MonetaryPolicy = $"{company.BaseCurrencyCode} / {company.CurrencyScale} decimals";
            ApplySettings(settings);
            StatusMessage = "Company settings loaded.";
        });
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!TryBuildRequest(out var request, out var validationMessage))
        {
            StatusMessage = validationMessage;
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.UpdateSettingsAsync(request!, cancellationToken);
            ApplySettings(updated);
            StatusMessage = "Company settings saved.";
        });
    }

    private bool TryBuildRequest(
        out UpdateCompanySettingsRequest? request,
        out string validationMessage)
    {
        request = null;

        if (!byte.TryParse(
                DefaultFiscalStartMonth,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var startMonth) ||
            !byte.TryParse(
                DefaultFiscalStartDay,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var startDay) ||
            !short.TryParse(
                RetentionYears,
                NumberStyles.Integer,
                CultureInfo.InvariantCulture,
                out var retentionYears))
        {
            validationMessage = "Month, day and retention years must be valid whole numbers.";
            return false;
        }

        if (string.IsNullOrWhiteSpace(_rowVersion))
        {
            validationMessage = "Reload company settings before saving.";
            return false;
        }

        request = new UpdateCompanySettingsRequest(
            startMonth,
            startDay,
            retentionYears,
            LegalHoldEnabled,
            AllowSoftClose,
            RequireReversalReason,
            TimeZoneId,
            _rowVersion);
        validationMessage = string.Empty;
        return true;
    }

    private void ApplySettings(CompanySettingsResponse settings)
    {
        DefaultFiscalStartMonth =
            settings.DefaultFiscalStartMonth.ToString(CultureInfo.InvariantCulture);
        DefaultFiscalStartDay =
            settings.DefaultFiscalStartDay.ToString(CultureInfo.InvariantCulture);
        RetentionYears = settings.RetentionYears.ToString(CultureInfo.InvariantCulture);
        LegalHoldEnabled = settings.LegalHoldEnabled;
        AllowSoftClose = settings.AllowSoftClose;
        RequireReversalReason = settings.RequireReversalReason;
        TimeZoneId = settings.TimeZoneId;
        _rowVersion = settings.RowVersion;
    }

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            await action();
        }
        catch (CompanySettingsApiException exception)
        {
            StatusMessage =
                $"Server rejected the company-settings operation ({(int)exception.StatusCode}).";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Company-settings operation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }
}
