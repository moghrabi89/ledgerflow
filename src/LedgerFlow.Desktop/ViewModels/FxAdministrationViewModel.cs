using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class FxAdministrationViewModel : LocalizedViewModelBase
{
    private readonly IFxAdministrationApiClient _client;
    private CurrencyResponse? _selectedCurrency;
    private FxRevaluationRunResponse? _selectedRevaluation;
    private string _newCurrencyCode = string.Empty;
    private string _newCurrencyScale = "2";
    private string _rateTransactionCurrencyCode = string.Empty;
    private string _rateBaseCurrencyCode = "JOD";
    private string _rateValue = string.Empty;
    private DateTime? _rateEffectiveDate;
    private string _rateSource = string.Empty;
    private string _rateSourceReference = string.Empty;
    private DateTime? _reversalPostingDate;
    private string _reversalReason = string.Empty;
    private bool _isBusy;

    public FxAdministrationViewModel(
        IFxAdministrationApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<CurrencyResponse> Currencies { get; } = [];
    public ObservableCollection<ExchangeRateResponse> ExchangeRates { get; } = [];
    public ObservableCollection<FxRevaluationRunResponse> Revaluations { get; } = [];

    public CurrencyResponse? SelectedCurrency
    {
        get => _selectedCurrency;
        set => SetProperty(ref _selectedCurrency, value);
    }

    public FxRevaluationRunResponse? SelectedRevaluation
    {
        get => _selectedRevaluation;
        set
        {
            if (SetProperty(ref _selectedRevaluation, value) && value is not null)
            {
                ReversalPostingDate = value.PostingDate.ToDateTime(TimeOnly.MinValue);
            }
        }
    }

    public string NewCurrencyCode
    {
        get => _newCurrencyCode;
        set => SetProperty(ref _newCurrencyCode, value);
    }

    public string NewCurrencyScale
    {
        get => _newCurrencyScale;
        set => SetProperty(ref _newCurrencyScale, value);
    }

    public string RateTransactionCurrencyCode
    {
        get => _rateTransactionCurrencyCode;
        set => SetProperty(ref _rateTransactionCurrencyCode, value);
    }

    public string RateBaseCurrencyCode
    {
        get => _rateBaseCurrencyCode;
        set => SetProperty(ref _rateBaseCurrencyCode, value);
    }

    public string RateValue
    {
        get => _rateValue;
        set => SetProperty(ref _rateValue, value);
    }

    public DateTime? RateEffectiveDate
    {
        get => _rateEffectiveDate;
        set => SetProperty(ref _rateEffectiveDate, value);
    }

    public string RateSource
    {
        get => _rateSource;
        set => SetProperty(ref _rateSource, value);
    }

    public string RateSourceReference
    {
        get => _rateSourceReference;
        set => SetProperty(ref _rateSourceReference, value);
    }

    public DateTime? ReversalPostingDate
    {
        get => _reversalPostingDate;
        set => SetProperty(ref _reversalPostingDate, value);
    }

    public string ReversalReason
    {
        get => _reversalReason;
        set => SetProperty(ref _reversalReason, value);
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
            var currencies = await _client.ListCurrenciesAsync(cancellationToken);
            var rates = await _client.ListExchangeRatesAsync(cancellationToken);
            var revaluations = await _client.ListRevaluationsAsync(cancellationToken);

            Replace(Currencies, currencies);
            Replace(ExchangeRates, rates);
            Replace(Revaluations, revaluations.Items);

            if (string.IsNullOrWhiteSpace(RateTransactionCurrencyCode))
            {
                RateTransactionCurrencyCode = currencies.FirstOrDefault(item => item.Code != "JOD")?.Code ?? string.Empty;
            }

            SetStatus(
                "FxAdministrationLoaded",
                currencies.Count,
                rates.Count,
                revaluations.Items.Count);
        });
    }

    public async Task CreateCurrencyAsync(CancellationToken cancellationToken = default)
    {
        if (!byte.TryParse(NewCurrencyScale, out var scale))
        {
            SetStatus("FxCurrencyScaleInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateCurrencyAsync(
                new CreateCurrencyRequest(NewCurrencyCode.Trim().ToUpperInvariant(), scale),
                cancellationToken);
            Upsert(Currencies, created, item => item.Code == created.Code);
            NewCurrencyCode = string.Empty;
            SetStatus("FxCurrencyCreated", created.Code);
        });
    }

    public async Task SetSelectedCurrencyStateAsync(
        bool isActive,
        CancellationToken cancellationToken = default)
    {
        if (SelectedCurrency is null)
        {
            SetStatus("FxCurrencySelectFirst");
            return;
        }

        var selected = SelectedCurrency;
        await ExecuteAsync(async () =>
        {
            var updated = await _client.SetCurrencyStateAsync(
                selected.Code,
                new SetCurrencyStateRequest(isActive, selected.RowVersion),
                cancellationToken);
            Upsert(Currencies, updated, item => item.Code == updated.Code);
            SelectedCurrency = updated;
            SetStatus(
                isActive ? "FxCurrencyReactivated" : "FxCurrencyDeactivated",
                updated.Code);
        });
    }

    public async Task RecordRateAsync(CancellationToken cancellationToken = default)
    {
        if (!Localization.TryParseNumber(RateValue, out var rate) ||
            RateEffectiveDate is null ||
            string.IsNullOrWhiteSpace(RateTransactionCurrencyCode) ||
            string.IsNullOrWhiteSpace(RateBaseCurrencyCode) ||
            string.IsNullOrWhiteSpace(RateSource))
        {
            SetStatus("FxRateFieldsRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var recorded = await _client.RecordExchangeRateAsync(
                new RecordExchangeRateRequest(
                    RateTransactionCurrencyCode.Trim().ToUpperInvariant(),
                    RateBaseCurrencyCode.Trim().ToUpperInvariant(),
                    rate,
                    DateOnly.FromDateTime(RateEffectiveDate.Value),
                    RateSource.Trim(),
                    string.IsNullOrWhiteSpace(RateSourceReference)
                        ? null
                        : RateSourceReference.Trim()),
                cancellationToken);
            Upsert(ExchangeRates, recorded, item => item.Id == recorded.Id, insertAtStart: true);
            SetStatus(
                "FxRateRecorded",
                recorded.TransactionCurrencyCode,
                recorded.BaseCurrencyCode,
                Localization.FormatNumber(recorded.Rate, 6));
        });
    }

    public async Task ReverseSelectedAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedRevaluation is null)
        {
            SetStatus("FxRevaluationSelectFirst");
            return;
        }

        if (!string.Equals(SelectedRevaluation.Status, "Posted", StringComparison.Ordinal))
        {
            SetStatus("FxRevaluationMustBePosted");
            return;
        }

        if (ReversalPostingDate is null || string.IsNullOrWhiteSpace(ReversalReason))
        {
            SetStatus("FxReversalFieldsRequired");
            return;
        }

        var selected = SelectedRevaluation;
        await ExecuteAsync(async () =>
        {
            await _client.ReverseRevaluationAsync(
                selected.Id,
                new ReverseFxRevaluationRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ReversalPostingDate.Value),
                    ReversalReason.Trim(),
                    selected.RowVersion),
                cancellationToken);

            var refreshed = await _client.ListRevaluationsAsync(cancellationToken);
            Replace(Revaluations, refreshed.Items);
            SelectedRevaluation = refreshed.Items.FirstOrDefault(item => item.Id == selected.Id);
            SetStatus("FxRevaluationReversed", selected.RunKey);
        });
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
        catch (FxAdministrationApiException exception)
        {
            SetStatus("FxAdministrationServerRejected", (int)exception.StatusCode);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("FxAdministrationOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static void Replace<T>(
        ObservableCollection<T> target,
        IEnumerable<T> source)
    {
        target.Clear();
        foreach (var item in source)
        {
            target.Add(item);
        }
    }

    private static void Upsert<T>(
        ObservableCollection<T> target,
        T item,
        Func<T, bool> match,
        bool insertAtStart = false)
        where T : class
    {
        var existing = target.FirstOrDefault(match);
        if (existing is not null)
        {
            var index = target.IndexOf(existing);
            target[index] = item;
            return;
        }

        if (insertAtStart)
        {
            target.Insert(0, item);
        }
        else
        {
            target.Add(item);
        }
    }
}
