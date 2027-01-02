using System.Collections.ObjectModel;
using System.Globalization;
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
    private string _newItemCode = string.Empty;
    private string _newItemNameEn = string.Empty;
    private string _newItemNameAr = string.Empty;
    private string _newBaseUnitOfMeasure = "EA";
    private string _newInventoryAssetAccountIdText = string.Empty;
    private string _newCogsAccountIdText = string.Empty;
    private string _newVarianceAccountIdText = string.Empty;
    private string _newGrniAccountIdText = string.Empty;
    private bool _isBusy;

    public InventoryWorkspaceViewModel(
        IInventoryApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
        CreateItemCommand = new AsyncRelayCommand(CreateItemAsync, () => !IsBusy);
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

    public string NewItemCode
    {
        get => _newItemCode;
        set => SetProperty(ref _newItemCode, value);
    }

    public string NewItemNameEn
    {
        get => _newItemNameEn;
        set => SetProperty(ref _newItemNameEn, value);
    }

    public string NewItemNameAr
    {
        get => _newItemNameAr;
        set => SetProperty(ref _newItemNameAr, value);
    }

    public string NewBaseUnitOfMeasure
    {
        get => _newBaseUnitOfMeasure;
        set => SetProperty(ref _newBaseUnitOfMeasure, value);
    }

    public string NewInventoryAssetAccountIdText
    {
        get => _newInventoryAssetAccountIdText;
        set => SetProperty(ref _newInventoryAssetAccountIdText, value);
    }

    public string NewCogsAccountIdText
    {
        get => _newCogsAccountIdText;
        set => SetProperty(ref _newCogsAccountIdText, value);
    }

    public string NewVarianceAccountIdText
    {
        get => _newVarianceAccountIdText;
        set => SetProperty(ref _newVarianceAccountIdText, value);
    }

    public string NewGrniAccountIdText
    {
        get => _newGrniAccountIdText;
        set => SetProperty(ref _newGrniAccountIdText, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                RefreshCommand.NotifyCanExecuteChanged();
                CreateItemCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand RefreshCommand { get; }

    public IAsyncRelayCommand CreateItemCommand { get; }

    public async Task CreateItemAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(NewItemCode) ||
            string.IsNullOrWhiteSpace(NewItemNameEn) ||
            string.IsNullOrWhiteSpace(NewBaseUnitOfMeasure) ||
            !TryParsePositiveId(NewInventoryAssetAccountIdText, out var assetAccountId) ||
            !TryParsePositiveId(NewCogsAccountIdText, out var cogsAccountId) ||
            !TryParsePositiveId(NewVarianceAccountIdText, out var varianceAccountId))
        {
            SetStatus("InvItemUxValidationFailed");
            return;
        }

        long grniAccountId;
        if (string.IsNullOrWhiteSpace(NewGrniAccountIdText))
        {
            grniAccountId = varianceAccountId;
        }
        else if (!TryParsePositiveId(NewGrniAccountIdText, out grniAccountId))
        {
            SetStatus("InvItemUxValidationFailed");
            return;
        }

        var itemName = string.IsNullOrWhiteSpace(NewItemNameAr)
            ? NewItemNameEn.Trim()
            : $"{NewItemNameEn.Trim()} / {NewItemNameAr.Trim()}";

        var request = new CreateInventoryItemRequest(
            NewItemCode.Trim(),
            itemName,
            null,
            NewBaseUnitOfMeasure.Trim().ToUpperInvariant(),
            true,
            "None",
            assetAccountId,
            cogsAccountId,
            varianceAccountId,
            grniAccountId,
            0m,
            0m,
            90,
            180);

        IsBusy = true;
        try
        {
            var created = await _client.CreateItemAsync(request, cancellationToken);
            Items.Add(created);
            NewItemCode = string.Empty;
            NewItemNameEn = string.Empty;
            NewItemNameAr = string.Empty;
            SetStatus("InvItemUxCreated", created.Sku, created.Name);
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

    private static bool TryParsePositiveId(string? text, out long id) =>
        long.TryParse(
            text?.Trim(),
            NumberStyles.None,
            CultureInfo.InvariantCulture,
            out id) &&
        id > 0;
}
