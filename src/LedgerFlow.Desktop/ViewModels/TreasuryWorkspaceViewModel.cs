using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class TreasuryWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly ITreasuryApiClient _client;
    private decimal _totalBaseCurrencyBalance;
    private string _baseCurrencyCode = string.Empty;
    private string _reconciliationIdInput = string.Empty;
    private string _reconciliationSummary = string.Empty;
    private BankReconciliationResponse? _loadedReconciliation;
    private bool _isBusy;

    public TreasuryWorkspaceViewModel(
        ITreasuryApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        LoadReconciliationCommand = new AsyncRelayCommand(LoadReconciliationAsync, () => !IsBusy);
    }

    public ObservableCollection<TreasuryAccountResponse> Accounts { get; } = [];

    public ObservableCollection<CashForecastBucketResponse> ForecastBuckets { get; } = [];

    public ObservableCollection<ChequeResponse> Cheques { get; } = [];

    public decimal TotalBaseCurrencyBalance
    {
        get => _totalBaseCurrencyBalance;
        private set => SetProperty(ref _totalBaseCurrencyBalance, value);
    }

    public string BaseCurrencyCode
    {
        get => _baseCurrencyCode;
        private set => SetProperty(ref _baseCurrencyCode, value);
    }

    public string ReconciliationIdInput
    {
        get => _reconciliationIdInput;
        set => SetProperty(ref _reconciliationIdInput, value);
    }

    public string ReconciliationSummary
    {
        get => _reconciliationSummary;
        private set => SetProperty(ref _reconciliationSummary, value);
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

    public IAsyncRelayCommand LoadReconciliationCommand { get; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var accounts = await _client.ListAccountsAsync(cancellationToken);
            var cashPosition = await _client.GetCashPositionAsync(cancellationToken: cancellationToken);
            var cheques = await _client.ListChequesAsync(cancellationToken: cancellationToken);

            Accounts.Clear();
            foreach (var account in accounts)
            {
                Accounts.Add(account);
            }

            ForecastBuckets.Clear();
            foreach (var bucket in cashPosition.ForecastBuckets)
            {
                ForecastBuckets.Add(bucket);
            }

            Cheques.Clear();
            foreach (var cheque in cheques)
            {
                Cheques.Add(cheque);
            }

            TotalBaseCurrencyBalance = cashPosition.TotalBaseCurrencyBalance;
            BaseCurrencyCode = cashPosition.BaseCurrencyCode;

            SetStatus("TreasuryLoadedStatus", Accounts.Count, Cheques.Count);
        }
        catch (TreasuryApiException exception)
        {
            SetStatus(
                "TreasuryServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("TreasuryOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task LoadReconciliationAsync(CancellationToken cancellationToken = default)
    {
        if (!long.TryParse(
                ReconciliationIdInput.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var reconciliationId) ||
            reconciliationId <= 0)
        {
            SetStatus("TreasuryReconciliationIdInvalid");
            return;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var reconciliation = await _client.GetReconciliationAsync(
                reconciliationId,
                cancellationToken);

            if (reconciliation is null)
            {
                _loadedReconciliation = null;
                ReconciliationSummary = string.Empty;
                SetStatus("TreasuryReconciliationNotFound", reconciliationId);
                return;
            }

            _loadedReconciliation = reconciliation;
            ReconciliationSummary = FormatReconciliationSummary(reconciliation);
            SetStatus("TreasuryReconciliationLoaded", reconciliation.Id, reconciliation.Status);
        }
        catch (TreasuryApiException exception)
        {
            SetStatus(
                "TreasuryServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("TreasuryOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    protected override void OnCultureChanged()
    {
        if (_loadedReconciliation is not null)
        {
            ReconciliationSummary = FormatReconciliationSummary(_loadedReconciliation);
        }
    }

    private string FormatReconciliationSummary(BankReconciliationResponse reconciliation) =>
        T(
            "TreasuryReconciliationSummaryFormat",
            reconciliation.Id,
            reconciliation.Status,
            Localization.FormatDate(reconciliation.StatementDate),
            Localization.FormatNumber(reconciliation.BookBalance),
            Localization.FormatNumber(reconciliation.StatementClosingBalance),
            Localization.FormatNumber(reconciliation.Difference),
            reconciliation.MatchedCount,
            reconciliation.UnmatchedStatementLineCount);

    private void NotifyCommandStates()
    {
        RefreshCommand.NotifyCanExecuteChanged();
        LoadReconciliationCommand.NotifyCanExecuteChanged();
    }
}
