using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed record IntegrationOutboxItemViewModel(
    long Id,
    string SystemKey,
    string Operation,
    Guid CorrelationId,
    string ContractVersion,
    byte Status,
    string StatusDisplay,
    int AttemptCount,
    int MaxAttempts,
    string AttemptsDisplay,
    DateTime? NextAttemptAtUtc,
    bool RemoteAcknowledged,
    string? RemoteExternalId,
    string? LastFailureCode,
    DateTime CreatedAtUtc,
    DateTime? LastAttemptAtUtc,
    DateTime? CompletedAtUtc,
    DateTime? DeadLetteredAtUtc)
{
    public static IntegrationOutboxItemViewModel FromResponse(IntegrationOutboxResponse response)
    {
        ArgumentNullException.ThrowIfNull(response);

        var statusDisplay = response.Status switch
        {
            0 => "Pending",
            1 => "InProgress",
            2 => "Delivered",
            3 => "DeadLettered",
            _ => $"Status ({response.Status.ToString(CultureInfo.InvariantCulture)})"
        };

        var attemptsDisplay = string.Create(
            CultureInfo.InvariantCulture,
            $"{response.AttemptCount} / {response.MaxAttempts}");

        return new IntegrationOutboxItemViewModel(
            response.Id,
            response.SystemKey,
            response.Operation,
            response.CorrelationId,
            response.ContractVersion,
            response.Status,
            statusDisplay,
            response.AttemptCount,
            response.MaxAttempts,
            attemptsDisplay,
            response.NextAttemptAtUtc,
            response.RemoteAcknowledged,
            response.RemoteExternalId,
            response.LastFailureCode,
            response.CreatedAtUtc,
            response.LastAttemptAtUtc,
            response.CompletedAtUtc,
            response.DeadLetteredAtUtc);
    }
}

public sealed class IntegrationPlatformViewModel : LocalizedViewModelBase
{
    private readonly IIntegrationPlatformApiClient _client;

    private IntegrationRuntimeStatusResponse? _runtimeStatus;
    private IntegrationRuntimeStatusResponse? _selectedConnector;
    private IntegrationOutboxItemViewModel? _currentOutboxMessage;
    private IntegrationOutboxItemViewModel? _selectedOutboxMessage;
    private IntegrationExecutionResponse? _lastExecution;

    private string _systemKeyInput = "BANK.API";
    private string _outboxMessageIdInput = string.Empty;

    private string _systemKeyDisplay = "-";
    private string _environmentDisplay = "-";
    private string _readinessStateDisplay = "Unconfigured";
    private bool _endpointConfigured;
    private string _baseUriDisplay = "-";
    private string _timeoutSecondsDisplay = "-";
    private bool _credentialConfigured;
    private bool _connectorRegistered;
    private string _connectorContractVersionDisplay = "-";
    private bool _webhookConfigured;
    private string _webhookContractVersionDisplay = "-";
    private string _webhookMaxPayloadBytesDisplay = "-";
    private string _webhookAllowedClockSkewDisplay = "-";

    private string _lastStatusResourceKey = "CommonStatusNotLoaded";
    private bool _isBusy;

    public IntegrationPlatformViewModel(
        IIntegrationPlatformApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        ArgumentNullException.ThrowIfNull(client);
        _client = client;

        RefreshWorkspaceCommand = new AsyncRelayCommand(RefreshWorkspaceAsync, () => !IsBusy);
        CheckStatusCommand = new AsyncRelayCommand(LoadRuntimeStatusAsync, () => !IsBusy);
        InspectOutboxCommand = new AsyncRelayCommand(LoadOutboxMessageAsync, () => !IsBusy);
        ExecuteOutboxCommand = new AsyncRelayCommand(ExecuteOutboxMessageAsync, () => !IsBusy);
        ClearHistoryCommand = new RelayCommand(ClearHistory, () => !IsBusy);
    }

    public ObservableCollection<IntegrationRuntimeStatusResponse> InspectedConnectors { get; } = [];

    public ObservableCollection<IntegrationOutboxItemViewModel> InspectedOutboxMessages { get; } = [];

    public ObservableCollection<IntegrationExecutionResponse> ExecutionHistory { get; } = [];

    public string LastStatusResourceKey
    {
        get => _lastStatusResourceKey;
        private set => SetProperty(ref _lastStatusResourceKey, value);
    }

    public IntegrationRuntimeStatusResponse? RuntimeStatus
    {
        get => _runtimeStatus;
        private set => SetProperty(ref _runtimeStatus, value);
    }

    public IntegrationRuntimeStatusResponse? SelectedConnector
    {
        get => _selectedConnector;
        set
        {
            if (SetProperty(ref _selectedConnector, value) && value is not null)
            {
                SystemKeyInput = value.SystemKey;
                ApplyRuntimeStatus(value);
            }
        }
    }

    public IntegrationOutboxItemViewModel? CurrentOutboxMessage
    {
        get => _currentOutboxMessage;
        private set => SetProperty(ref _currentOutboxMessage, value);
    }

    public IntegrationOutboxItemViewModel? SelectedOutboxMessage
    {
        get => _selectedOutboxMessage;
        set
        {
            if (SetProperty(ref _selectedOutboxMessage, value) && value is not null)
            {
                CurrentOutboxMessage = value;
                OutboxMessageIdInput = value.Id.ToString(CultureInfo.InvariantCulture);
            }
        }
    }

    public IntegrationExecutionResponse? LastExecution
    {
        get => _lastExecution;
        private set => SetProperty(ref _lastExecution, value);
    }

    public string SystemKeyInput
    {
        get => _systemKeyInput;
        set => SetProperty(ref _systemKeyInput, value);
    }

    public string OutboxMessageIdInput
    {
        get => _outboxMessageIdInput;
        set => SetProperty(ref _outboxMessageIdInput, value);
    }

    public string SystemKeyDisplay
    {
        get => _systemKeyDisplay;
        private set => SetProperty(ref _systemKeyDisplay, value);
    }

    public string EnvironmentDisplay
    {
        get => _environmentDisplay;
        private set => SetProperty(ref _environmentDisplay, value);
    }

    public string ReadinessStateDisplay
    {
        get => _readinessStateDisplay;
        private set => SetProperty(ref _readinessStateDisplay, value);
    }

    public bool EndpointConfigured
    {
        get => _endpointConfigured;
        private set => SetProperty(ref _endpointConfigured, value);
    }

    public string BaseUriDisplay
    {
        get => _baseUriDisplay;
        private set => SetProperty(ref _baseUriDisplay, value);
    }

    public string TimeoutSecondsDisplay
    {
        get => _timeoutSecondsDisplay;
        private set => SetProperty(ref _timeoutSecondsDisplay, value);
    }

    public bool CredentialConfigured
    {
        get => _credentialConfigured;
        private set => SetProperty(ref _credentialConfigured, value);
    }

    public bool ConnectorRegistered
    {
        get => _connectorRegistered;
        private set => SetProperty(ref _connectorRegistered, value);
    }

    public string ConnectorContractVersionDisplay
    {
        get => _connectorContractVersionDisplay;
        private set => SetProperty(ref _connectorContractVersionDisplay, value);
    }

    public bool WebhookConfigured
    {
        get => _webhookConfigured;
        private set => SetProperty(ref _webhookConfigured, value);
    }

    public string WebhookContractVersionDisplay
    {
        get => _webhookContractVersionDisplay;
        private set => SetProperty(ref _webhookContractVersionDisplay, value);
    }

    public string WebhookMaxPayloadBytesDisplay
    {
        get => _webhookMaxPayloadBytesDisplay;
        private set => SetProperty(ref _webhookMaxPayloadBytesDisplay, value);
    }

    public string WebhookAllowedClockSkewDisplay
    {
        get => _webhookAllowedClockSkewDisplay;
        private set => SetProperty(ref _webhookAllowedClockSkewDisplay, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshWorkspaceCommand.NotifyCanExecuteChanged();
                CheckStatusCommand.NotifyCanExecuteChanged();
                InspectOutboxCommand.NotifyCanExecuteChanged();
                ExecuteOutboxCommand.NotifyCanExecuteChanged();
                ClearHistoryCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand RefreshWorkspaceCommand { get; }

    public IAsyncRelayCommand CheckStatusCommand { get; }

    public IAsyncRelayCommand InspectOutboxCommand { get; }

    public IAsyncRelayCommand ExecuteOutboxCommand { get; }

    public IRelayCommand ClearHistoryCommand { get; }

    public async Task RefreshWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        var hasSystemKey = !string.IsNullOrWhiteSpace(SystemKeyInput);
        var hasOutboxId = TryParseOutboxMessageId(OutboxMessageIdInput, out var outboxMessageId);

        if (!hasSystemKey && !hasOutboxId)
        {
            SetLocalizedStatus("IntPlatSystemKeyOrOutboxIdRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            if (hasSystemKey)
            {
                var status = await _client.GetRuntimeStatusAsync(
                    SystemKeyInput.Trim(),
                    cancellationToken);
                ApplyRuntimeStatus(status);
                UpsertConnector(status);
            }

            if (hasOutboxId)
            {
                var outbox = await _client.GetOutboxMessageAsync(
                    outboxMessageId,
                    cancellationToken);
                var item = IntegrationOutboxItemViewModel.FromResponse(outbox);
                CurrentOutboxMessage = item;
                UpsertOutboxMessage(item);
            }

            SetLocalizedStatus(
                "IntPlatWorkspaceRefreshed",
                InspectedConnectors.Count,
                InspectedOutboxMessages.Count);
        });
    }

    public async Task LoadRuntimeStatusAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(SystemKeyInput))
        {
            SetLocalizedStatus("IntPlatSystemKeyRequired");
            return;
        }

        var normalizedKey = SystemKeyInput.Trim();
        await ExecuteAsync(async () =>
        {
            var status = await _client.GetRuntimeStatusAsync(normalizedKey, cancellationToken);
            ApplyRuntimeStatus(status);
            UpsertConnector(status);
            SetLocalizedStatus(
                "IntPlatStatusLoaded",
                status.SystemKey,
                status.Environment,
                ReadinessStateDisplay);
        });
    }

    public async Task LoadOutboxMessageAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOutboxMessageId(OutboxMessageIdInput, out var outboxMessageId))
        {
            SetLocalizedStatus("IntPlatOutboxIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var outbox = await _client.GetOutboxMessageAsync(outboxMessageId, cancellationToken);
            var item = IntegrationOutboxItemViewModel.FromResponse(outbox);
            CurrentOutboxMessage = item;
            UpsertOutboxMessage(item);
            SetLocalizedStatus(
                "IntPlatOutboxLoaded",
                item.Id,
                item.SystemKey,
                item.StatusDisplay);
        });
    }

    public async Task ExecuteOutboxMessageAsync(CancellationToken cancellationToken = default)
    {
        long targetOutboxId;
        if (TryParseOutboxMessageId(OutboxMessageIdInput, out var parsedId))
        {
            targetOutboxId = parsedId;
        }
        else if (SelectedOutboxMessage is not null)
        {
            targetOutboxId = SelectedOutboxMessage.Id;
            OutboxMessageIdInput = targetOutboxId.ToString(CultureInfo.InvariantCulture);
        }
        else
        {
            SetLocalizedStatus("IntPlatOutboxIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var execution = await _client.ExecuteOutboxMessageAsync(targetOutboxId, cancellationToken);
            LastExecution = execution;
            ExecutionHistory.Insert(0, execution);

            try
            {
                var refreshed = await _client.GetOutboxMessageAsync(targetOutboxId, cancellationToken);
                var item = IntegrationOutboxItemViewModel.FromResponse(refreshed);
                CurrentOutboxMessage = item;
                UpsertOutboxMessage(item);
            }
            catch (IntegrationPlatformApiException)
            {
                // Preserve execution result even if follow-up snapshot read fails.
            }

            SetLocalizedStatus(
                "IntPlatOutboxExecuted",
                execution.OutboxMessageId,
                execution.Status,
                execution.AttemptNumber);
        });
    }

    public void ClearHistory()
    {
        InspectedConnectors.Clear();
        InspectedOutboxMessages.Clear();
        ExecutionHistory.Clear();
        SelectedConnector = null;
        SelectedOutboxMessage = null;
        CurrentOutboxMessage = null;
        LastExecution = null;
        ResetRuntimeStatusDisplay();
        SetLocalizedStatus("IntPlatHistoryCleared");
    }

    private void ApplyRuntimeStatus(IntegrationRuntimeStatusResponse status)
    {
        RuntimeStatus = status;
        SystemKeyDisplay = status.SystemKey;
        EnvironmentDisplay = status.Environment;
        EndpointConfigured = status.EndpointConfigured;
        BaseUriDisplay = string.IsNullOrWhiteSpace(status.BaseUri) ? "-" : status.BaseUri;
        TimeoutSecondsDisplay = status.TimeoutSeconds.HasValue
            ? status.TimeoutSeconds.Value.ToString(CultureInfo.InvariantCulture)
            : "-";
        CredentialConfigured = status.CredentialConfigured;
        ConnectorRegistered = status.ConnectorRegistered;
        ConnectorContractVersionDisplay = string.IsNullOrWhiteSpace(status.ConnectorContractVersion)
            ? "-"
            : status.ConnectorContractVersion;
        WebhookConfigured = status.WebhookConfigured;
        WebhookContractVersionDisplay = string.IsNullOrWhiteSpace(status.WebhookContractVersion)
            ? "-"
            : status.WebhookContractVersion;
        WebhookMaxPayloadBytesDisplay = status.WebhookMaxPayloadBytes.HasValue
            ? status.WebhookMaxPayloadBytes.Value.ToString(CultureInfo.InvariantCulture)
            : "-";
        WebhookAllowedClockSkewDisplay = status.WebhookAllowedClockSkewSeconds.HasValue
            ? status.WebhookAllowedClockSkewSeconds.Value.ToString(CultureInfo.InvariantCulture)
            : "-";

        ReadinessStateDisplay = (status.EndpointConfigured && status.CredentialConfigured && status.ConnectorRegistered)
            ? "Ready"
            : (status.EndpointConfigured || status.ConnectorRegistered || status.WebhookConfigured)
                ? "Partial"
                : "Unconfigured";
    }

    private void ResetRuntimeStatusDisplay()
    {
        RuntimeStatus = null;
        SystemKeyDisplay = "-";
        EnvironmentDisplay = "-";
        ReadinessStateDisplay = "Unconfigured";
        EndpointConfigured = false;
        BaseUriDisplay = "-";
        TimeoutSecondsDisplay = "-";
        CredentialConfigured = false;
        ConnectorRegistered = false;
        ConnectorContractVersionDisplay = "-";
        WebhookConfigured = false;
        WebhookContractVersionDisplay = "-";
        WebhookMaxPayloadBytesDisplay = "-";
        WebhookAllowedClockSkewDisplay = "-";
    }

    private void UpsertConnector(IntegrationRuntimeStatusResponse status)
    {
        for (var i = 0; i < InspectedConnectors.Count; i++)
        {
            if (string.Equals(InspectedConnectors[i].SystemKey, status.SystemKey, StringComparison.OrdinalIgnoreCase))
            {
                InspectedConnectors[i] = status;
                _selectedConnector = status;
                OnPropertyChanged(nameof(SelectedConnector));
                return;
            }
        }

        InspectedConnectors.Insert(0, status);
        _selectedConnector = status;
        OnPropertyChanged(nameof(SelectedConnector));
    }

    private void UpsertOutboxMessage(IntegrationOutboxItemViewModel item)
    {
        for (var i = 0; i < InspectedOutboxMessages.Count; i++)
        {
            if (InspectedOutboxMessages[i].Id == item.Id)
            {
                InspectedOutboxMessages[i] = item;
                _selectedOutboxMessage = item;
                OnPropertyChanged(nameof(SelectedOutboxMessage));
                return;
            }
        }

        InspectedOutboxMessages.Insert(0, item);
        _selectedOutboxMessage = item;
        OnPropertyChanged(nameof(SelectedOutboxMessage));
    }

    private void SetLocalizedStatus(string resourceKey, params object?[] arguments)
    {
        LastStatusResourceKey = resourceKey;
        SetStatus(resourceKey, arguments);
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
        catch (IntegrationPlatformApiException ex)
        {
            SetLocalizedStatus(
                "IntPlatServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (Exception)
        {
            SetLocalizedStatus("IntPlatOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParseOutboxMessageId(string? raw, out long value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }
}
