using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class FiscalPeriodsViewModel : LocalizedViewModelBase
{
    private readonly IFiscalPeriodsApiClient _client;
    private FiscalYearResponse? _selectedFiscalYear;
    private AccountingPeriodResponse? _selectedPeriod;
    private bool _isBusy;

    public FiscalPeriodsViewModel(
        IFiscalPeriodsApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<FiscalYearResponse> FiscalYears { get; } = [];

    public ObservableCollection<AccountingPeriodResponse> Periods { get; } = [];

    public FiscalYearResponse? SelectedFiscalYear
    {
        get => _selectedFiscalYear;
        set => SetProperty(ref _selectedFiscalYear, value);
    }

    public AccountingPeriodResponse? SelectedPeriod
    {
        get => _selectedPeriod;
        set => SetProperty(ref _selectedPeriod, value);
    }
    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadFiscalYearsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var years = await _client.ListFiscalYearsAsync(cancellationToken);
            FiscalYears.Clear();
            foreach (var year in years)
            {
                FiscalYears.Add(year);
            }

            SetStatus("FiscalYearsLoaded", years.Count);
        });
    }

    public async Task LoadSelectedPeriodsAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedFiscalYear;
        if (selected is null)
        {
            Periods.Clear();
            SetStatus("FiscalSelectYear");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var periods = await _client.ListPeriodsAsync(selected.Id, cancellationToken);
            ReplacePeriods(periods);
            SetStatus("FiscalPeriodsLoaded", periods.Count, selected.Code);
        });
    }

    public async Task CreateFiscalYearAsync(
        CreateFiscalYearRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateFiscalYearAsync(request, cancellationToken);
            await ReloadYearsAndSelectAsync(created.Id, cancellationToken);
            SetStatus("FiscalYearCreated", created.Code);
        });
    }

    public async Task GeneratePeriodsAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedFiscalYear
            ?? throw new InvalidOperationException(T("FiscalSelectYearBeforeGenerating"));

        await ExecuteAsync(async () =>
        {
            var periods = await _client.GeneratePeriodsAsync(selected.Id, cancellationToken);
            ReplacePeriods(periods);
            SetStatus("FiscalPeriodsGenerated", periods.Count);
        });
    }

    public async Task LockSelectedPeriodAsync(
        string reason,
        CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod
            ?? throw new InvalidOperationException(T("FiscalSelectPeriodBeforeLocking"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.LockPeriodAsync(
                selected.Id,
                selected.RowVersion,
                reason,
                cancellationToken);
            await ReloadPeriodsAndSelectAsync(updated.Id, cancellationToken);
            SetStatus("FiscalPeriodLocked", updated.Name);
        });
    }

    public async Task ReopenSelectedPeriodAsync(
        string reason,
        CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod
            ?? throw new InvalidOperationException(T("FiscalSelectPeriodBeforeReopening"));

        await ExecuteAsync(async () =>
        {
            var updated = await _client.ReopenPeriodAsync(
                selected.Id,
                selected.RowVersion,
                reason,
                cancellationToken);
            await ReloadPeriodsAndSelectAsync(updated.Id, cancellationToken);
            SetStatus("FiscalPeriodReopened", updated.Name);
        });
    }

    private async Task ReloadYearsAndSelectAsync(
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        var years = await _client.ListFiscalYearsAsync(cancellationToken);
        FiscalYears.Clear();
        foreach (var year in years)
        {
            FiscalYears.Add(year);
        }

        SelectedFiscalYear = FiscalYears.SingleOrDefault(year => year.Id == fiscalYearId);
        Periods.Clear();
    }

    private async Task ReloadPeriodsAndSelectAsync(
        long periodId,
        CancellationToken cancellationToken)
    {
        var selectedYear = SelectedFiscalYear
            ?? throw new InvalidOperationException(T("FiscalYearSelectionLost"));

        var periods = await _client.ListPeriodsAsync(selectedYear.Id, cancellationToken);
        ReplacePeriods(periods);
        SelectedPeriod = Periods.SingleOrDefault(period => period.Id == periodId);
    }

    private void ReplacePeriods(IReadOnlyList<AccountingPeriodResponse> periods)
    {
        Periods.Clear();
        foreach (var period in periods)
        {
            Periods.Add(period);
        }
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
        catch (FiscalPeriodApiException exception)
        {
            SetStatus("FiscalServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("FiscalOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
