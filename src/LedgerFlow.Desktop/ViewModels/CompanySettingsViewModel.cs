using System.Globalization;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class CompanySettingsViewModel : LocalizedViewModelBase
{
    private readonly ICompanySettingsApiClient _client;
    private string _companyCode = "-";
    private string _companyName = "-";
    private string _baseCurrencyCode = "JOD";
    private byte _currencyScale = 3;
    private string _taxRegistrationNo = "—";
    private string _nationalOrCompanyNo = "—";
    private string _reportHeaderEn = string.Empty;
    private string _reportHeaderAr = string.Empty;
    private string _reportLogoAssetName = string.Empty;
    private string _defaultFiscalStartMonth = "1";
    private string _defaultFiscalStartDay = "1";
    private string _retentionYears = "5";
    private bool _legalHoldEnabled;
    private bool _allowSoftClose;
    private bool _requireReversalReason = true;
    private string _timeZoneId = "Asia/Amman";
    private string? _rowVersion;
    private bool _isBusy;

    public CompanySettingsViewModel(
        ICompanySettingsApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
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

    public string MonetaryPolicy =>
        T("CompanyMonetaryPolicy", _baseCurrencyCode, _currencyScale);

    public string TaxRegistrationNo
    {
        get => _taxRegistrationNo;
        private set => SetProperty(ref _taxRegistrationNo, value);
    }

    public string NationalOrCompanyNo
    {
        get => _nationalOrCompanyNo;
        private set => SetProperty(ref _nationalOrCompanyNo, value);
    }

    public string ReportHeaderEn
    {
        get => _reportHeaderEn;
        set => SetProperty(ref _reportHeaderEn, value);
    }

    public string ReportHeaderAr
    {
        get => _reportHeaderAr;
        set => SetProperty(ref _reportHeaderAr, value);
    }

    public string ReportLogoAssetName
    {
        get => _reportLogoAssetName;
        set => SetProperty(ref _reportLogoAssetName, value);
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
            _baseCurrencyCode = company.BaseCurrencyCode;
            _currencyScale = company.CurrencyScale;
            TaxRegistrationNo = string.IsNullOrWhiteSpace(company.TaxRegistrationNo)
                ? "—"
                : company.TaxRegistrationNo;
            NationalOrCompanyNo = string.IsNullOrWhiteSpace(company.NationalOrCompanyNo)
                ? "—"
                : company.NationalOrCompanyNo;
            OnPropertyChanged(nameof(MonetaryPolicy));
            ApplySettings(settings);
            SetStatus("CompanySettingsLoaded");
        });
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!TryBuildRequest(out var request, out var validationMessage))
        {
            SetStatus(validationMessage);
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.UpdateSettingsAsync(request!, cancellationToken);
            ApplySettings(updated);
            SetStatus("CompanySettingsSaved");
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
            validationMessage = "CompanySettingsWholeNumbersRequired";
            return false;
        }

        if (string.IsNullOrWhiteSpace(_rowVersion))
        {
            validationMessage = "CompanySettingsReloadBeforeSaving";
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
            _rowVersion,
            ReportHeaderEn,
            ReportHeaderAr,
            ReportLogoAssetName);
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
        ReportHeaderEn = settings.ReportHeaderEn ?? string.Empty;
        ReportHeaderAr = settings.ReportHeaderAr ?? string.Empty;
        ReportLogoAssetName = settings.ReportLogoAssetName ?? string.Empty;
        _rowVersion = settings.RowVersion;
    }
    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(MonetaryPolicy));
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
            SetStatus("CompanySettingsServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("CompanySettingsOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
