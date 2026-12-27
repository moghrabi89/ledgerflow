using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class InventoryWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IInventoryApiClient _client;
    private decimal _totalSubledgerValuation;
    private decimal _glInventoryControlBalance;
    private decimal _reconciliationDifference;
    private string _activeValuationMethod = string.Empty;
    private string _baseCurrencyCode = string.Empty;
    private bool _isReconciled;
    private bool _isBusy;

    public InventoryWorkspaceViewModel(
        IInventoryApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
    }

    public ObservableCollection<InventoryItemResponse> Items { get; } = [];

    public ObservableCollection<WarehouseResponse> Warehouses { get; } = [];

    public ObservableCollection<StockBalanceItemResponse> ValuationBalances { get; } = [];

    public decimal TotalSubledgerValuation
    {
        get => _totalSubledgerValuation;
        private set => SetProperty(ref _totalSubledgerValuation, value);
    }

    public decimal GlInventoryControlBalance
    {
        get => _glInventoryControlBalance;
        private set => SetProperty(ref _glInventoryControlBalance, value);
    }

    public decimal ReconciliationDifference
    {
        get => _reconciliationDifference;
        private set => SetProperty(ref _reconciliationDifference, value);
    }

    public string ActiveValuationMethod
    {
        get => _activeValuationMethod;
        private set => SetProperty(ref _activeValuationMethod, value);
    }

    public string BaseCurrencyCode
    {
        get => _baseCurrencyCode;
        private set => SetProperty(ref _baseCurrencyCode, value);
    }

    public bool IsReconciled
    {
        get => _isReconciled;
        private set => SetProperty(ref _isReconciled, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand RefreshCommand { get; }

    public async Task RefreshAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var items = await _client.ListItemsAsync(cancellationToken);
            var warehouses = await _client.ListWarehousesAsync(cancellationToken);
            var policy = await _client.GetActiveValuationPolicyAsync(cancellationToken: cancellationToken);
            var report = await _client.GetValuationReportAsync(cancellationToken: cancellationToken);

            Items.Clear();
            foreach (var item in items)
            {
                Items.Add(item);
            }

            Warehouses.Clear();
            foreach (var warehouse in warehouses)
            {
                Warehouses.Add(warehouse);
            }

            ValuationBalances.Clear();
            foreach (var balance in report.Items)
            {
                ValuationBalances.Add(balance);
            }

            TotalSubledgerValuation = report.TotalSubledgerValuation;
            GlInventoryControlBalance = report.GlInventoryControlBalance;
            ReconciliationDifference = report.ReconciliationDifference;
            ActiveValuationMethod = !string.IsNullOrWhiteSpace(report.ActiveValuationMethod)
                ? report.ActiveValuationMethod
                : policy?.ValuationMethod ?? string.Empty;
            BaseCurrencyCode = report.BaseCurrencyCode;
            IsReconciled = report.IsReconciled;

            SetStatus("InventoryLoadedStatus", Items.Count, Warehouses.Count, ValuationBalances.Count);
        }
        catch (InventoryApiException exception)
        {
            SetStatus(
                "InventoryServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("InventoryOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
