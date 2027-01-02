using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class EInvoicingDashboardViewModel : LocalizedViewModelBase
{
    private readonly IEInvoicingApiClient _client;
    private EInvoiceSubmissionResponse? _selectedSubmission;
    private string _statusFilter = string.Empty;
    private string _customerDocumentIdInput = string.Empty;
    private string _creditNoteReasonInput = string.Empty;
    private string _configEnvironmentKey = "Sandbox";
    private string _configEndpointUrl = string.Empty;
    private string _configCredentialKey = string.Empty;
    private bool _configIsEnabled;
    private bool _configIsSandboxVerified;
    private string _configActivationState = string.Empty;
    private bool _isBusy;

    public EInvoicingDashboardViewModel(
        IEInvoicingApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        LoadConfigCommand = new AsyncRelayCommand(LoadConfigAsync, () => !IsBusy);
        SaveConfigCommand = new AsyncRelayCommand(SaveConfigAsync, () => !IsBusy);
        SubmitDocumentCommand = new AsyncRelayCommand(SubmitDocumentAsync, () => !IsBusy);
        ReadbackSelectedCommand = new AsyncRelayCommand(
            ReadbackSelectedAsync,
            () => !IsBusy && SelectedSubmission is not null);
        ResubmitSelectedCommand = new AsyncRelayCommand(
            ResubmitSelectedAsync,
            () => !IsBusy && SelectedSubmission is not null);
    }

    public IReadOnlyList<string> EnvironmentOptions { get; } =
        ["Sandbox", "Staging", "Test", "Development", "Production"];

    public ObservableCollection<EInvoiceSubmissionResponse> Submissions { get; } = [];

    public EInvoiceSubmissionResponse? SelectedSubmission
    {
        get => _selectedSubmission;
        set
        {
            if (SetProperty(ref _selectedSubmission, value))
            {
                NotifyCommandStates();
            }
        }
    }

    public string StatusFilter
    {
        get => _statusFilter;
        set => SetProperty(ref _statusFilter, value);
    }

    public string CustomerDocumentIdInput
    {
        get => _customerDocumentIdInput;
        set => SetProperty(ref _customerDocumentIdInput, value);
    }

    public string CreditNoteReasonInput
    {
        get => _creditNoteReasonInput;
        set => SetProperty(ref _creditNoteReasonInput, value);
    }

    public string ConfigEnvironmentKey
    {
        get => _configEnvironmentKey;
        set => SetProperty(ref _configEnvironmentKey, value);
    }

    public string ConfigEndpointUrl
    {
        get => _configEndpointUrl;
        set => SetProperty(ref _configEndpointUrl, value);
    }

    public string ConfigCredentialKey
    {
        get => _configCredentialKey;
        set => SetProperty(ref _configCredentialKey, value);
    }

    public bool ConfigIsEnabled
    {
        get => _configIsEnabled;
        set => SetProperty(ref _configIsEnabled, value);
    }

    public bool ConfigIsSandboxVerified
    {
        get => _configIsSandboxVerified;
        set => SetProperty(ref _configIsSandboxVerified, value);
    }

    public string ConfigActivationState
    {
        get => _configActivationState;
        private set => SetProperty(ref _configActivationState, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                NotifyCommandStates();
            }
        }
    }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand LoadConfigCommand { get; }

    public IAsyncRelayCommand SaveConfigCommand { get; }

    public IAsyncRelayCommand SubmitDocumentCommand { get; }

    public IAsyncRelayCommand ReadbackSelectedCommand { get; }

    public IAsyncRelayCommand ResubmitSelectedCommand { get; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var status = string.IsNullOrWhiteSpace(StatusFilter)
                ? null
                : StatusFilter.Trim();
            var page = await _client.GetSubmissionsAsync(
                status: status,
                cancellationToken: cancellationToken);
            var selectedId = SelectedSubmission?.Id;

            Submissions.Clear();
            foreach (var item in page.Items)
            {
                Submissions.Add(item);
            }

            SelectedSubmission = selectedId is null
                ? null
                : Submissions.FirstOrDefault(item => item.Id == selectedId);

            var config = await _client.GetConfigAsync(cancellationToken);
            if (config is not null)
            {
                ApplyConfig(config);
            }

            SetStatus("EInvoicingLoadedStatus", page.Items.Count, page.TotalCount);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadConfigAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var config = await _client.GetConfigAsync(cancellationToken);
            if (config is null)
            {
                ConfigActivationState = string.Empty;
                SetStatus("EInvCfgNotConfiguredStatus");
                return;
            }

            ApplyConfig(config);
            SetStatus("EInvCfgLoadedStatus", config.EnvironmentKey, config.ActivationState);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SaveConfigAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(ConfigEnvironmentKey) ||
            string.IsNullOrWhiteSpace(ConfigEndpointUrl) ||
            string.IsNullOrWhiteSpace(ConfigCredentialKey))
        {
            SetStatus("EInvCfgValidationRequired");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var saved = await _client.UpsertConfigAsync(
                new UpsertEInvoiceCompanyConfigRequest(
                    ConfigEnvironmentKey.Trim(),
                    ConfigEndpointUrl.Trim(),
                    ConfigCredentialKey.Trim(),
                    ConfigIsEnabled,
                    ConfigIsSandboxVerified),
                cancellationToken);
            ApplyConfig(saved);
            SetStatus("EInvCfgSavedStatus", saved.EnvironmentKey, saved.ActivationState);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task SubmitDocumentAsync(CancellationToken cancellationToken = default)
    {
        if (!long.TryParse(
                CustomerDocumentIdInput.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var customerDocumentId) ||
            customerDocumentId <= 0)
        {
            SetStatus("EInvoicingCustomerDocumentIdInvalid");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var reason = string.IsNullOrWhiteSpace(CreditNoteReasonInput)
                ? null
                : CreditNoteReasonInput.Trim();
            var submitted = await _client.SubmitDocumentAsync(
                new SubmitEInvoiceRequest(customerDocumentId, reason, null),
                cancellationToken);
            UpsertSubmission(submitted);
            SelectedSubmission = submitted;
            SetStatus("EInvoicingSubmittedStatus", submitted.Id, submitted.Status);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ReadbackSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSubmission;
        if (selected is null)
        {
            SetStatus("EInvoicingSelectSubmissionFirst");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var updated = await _client.ReconcileReadbackAsync(
                selected.Id,
                cancellationToken: cancellationToken);
            UpsertSubmission(updated);
            SelectedSubmission = updated;
            SetStatus("EInvoicingReadbackStatus", updated.Id, updated.Status);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ResubmitSelectedAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSubmission;
        if (selected is null)
        {
            SetStatus("EInvoicingSelectSubmissionFirst");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var reason = string.IsNullOrWhiteSpace(CreditNoteReasonInput)
                ? null
                : CreditNoteReasonInput.Trim();
            var updated = await _client.ResubmitAsync(
                selected.Id,
                new ResubmitEInvoiceRequest(reason, null),
                cancellationToken);
            UpsertSubmission(updated);
            SelectedSubmission = updated;
            SetStatus("EInvoicingResubmittedStatus", updated.Id, updated.Status);
        }
        catch (EInvoicingApiException exception)
        {
            SetStatus(
                "EInvoicingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("EInvoicingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpsertSubmission(EInvoiceSubmissionResponse updated)
    {
        for (var index = 0; index < Submissions.Count; index++)
        {
            if (Submissions[index].Id == updated.Id)
            {
                Submissions[index] = updated;
                return;
            }
        }

        Submissions.Insert(0, updated);
    }

    private void ApplyConfig(EInvoiceCompanyConfigResponse config)
    {
        ConfigEnvironmentKey = config.EnvironmentKey;
        ConfigEndpointUrl = config.EndpointUrl;
        ConfigCredentialKey = config.CredentialKey;
        ConfigIsEnabled = config.IsEnabled;
        ConfigIsSandboxVerified = config.IsSandboxVerified;
        ConfigActivationState = config.ActivationState;
    }

    private void NotifyCommandStates()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        LoadConfigCommand.NotifyCanExecuteChanged();
        SaveConfigCommand.NotifyCanExecuteChanged();
        SubmitDocumentCommand.NotifyCanExecuteChanged();
        ReadbackSelectedCommand.NotifyCanExecuteChanged();
        ResubmitSelectedCommand.NotifyCanExecuteChanged();
    }
}
