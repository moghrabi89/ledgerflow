using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class FixedAssetsWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IFixedAssetsApiClient _client;
    private decimal _subledgerTotalCostBase;
    private decimal _subledgerTotalAccumulatedDepreciationBase;
    private decimal _subledgerTotalNetBookValueBase;
    private decimal _glAssetCostBalanceBase;
    private decimal _glAccumulatedDepreciationBalanceBase;
    private bool _isReconciled;
    private string _baseCurrencyCode = string.Empty;
    private bool _isBusy;

    public FixedAssetsWorkspaceViewModel(
        IFixedAssetsApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        RefreshCommand = new AsyncRelayCommand(RefreshAsync, () => !IsBusy);
    }

    public ObservableCollection<AssetCategoryResponse> Categories { get; } = [];

    public ObservableCollection<FixedAssetResponse> Assets { get; } = [];

    public ObservableCollection<AssetRegisterSummaryItemResponse> RegisterItems { get; } = [];

    public decimal SubledgerTotalCostBase
    {
        get => _subledgerTotalCostBase;
        private set => SetProperty(ref _subledgerTotalCostBase, value);
    }

    public decimal SubledgerTotalAccumulatedDepreciationBase
    {
        get => _subledgerTotalAccumulatedDepreciationBase;
        private set => SetProperty(ref _subledgerTotalAccumulatedDepreciationBase, value);
    }

    public decimal SubledgerTotalNetBookValueBase
    {
        get => _subledgerTotalNetBookValueBase;
        private set => SetProperty(ref _subledgerTotalNetBookValueBase, value);
    }

    public decimal GlAssetCostBalanceBase
    {
        get => _glAssetCostBalanceBase;
        private set => SetProperty(ref _glAssetCostBalanceBase, value);
    }

    public decimal GlAccumulatedDepreciationBalanceBase
    {
        get => _glAccumulatedDepreciationBalanceBase;
        private set => SetProperty(ref _glAccumulatedDepreciationBalanceBase, value);
    }

    public bool IsReconciled
    {
        get => _isReconciled;
        private set => SetProperty(ref _isReconciled, value);
    }

    public string BaseCurrencyCode
    {
        get => _baseCurrencyCode;
        private set => SetProperty(ref _baseCurrencyCode, value);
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
            var categories = await _client.ListCategoriesAsync(cancellationToken);
            var assets = await _client.ListAssetsAsync(cancellationToken);
            var report = await _client.GetRegisterReportAsync(cancellationToken: cancellationToken);

            Categories.Clear();
            foreach (var category in categories)
            {
                Categories.Add(category);
            }

            Assets.Clear();
            foreach (var asset in assets)
            {
                Assets.Add(asset);
            }

            RegisterItems.Clear();
            foreach (var item in report.Assets)
            {
                RegisterItems.Add(item);
            }

            SubledgerTotalCostBase = report.SubledgerTotalCostBase;
            SubledgerTotalAccumulatedDepreciationBase = report.SubledgerTotalAccumulatedDepreciationBase;
            SubledgerTotalNetBookValueBase = report.SubledgerTotalNetBookValueBase;
            GlAssetCostBalanceBase = report.GlAssetCostBalanceBase;
            GlAccumulatedDepreciationBalanceBase = report.GlAccumulatedDepreciationBalanceBase;
            IsReconciled = report.IsReconciled;
            BaseCurrencyCode = report.BaseCurrencyCode;

            SetStatus("FixedAssetsLoadedStatus", Categories.Count, Assets.Count, RegisterItems.Count);
        }
        catch (FixedAssetsApiException exception)
        {
            SetStatus(
                "FixedAssetsServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("FixedAssetsOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
