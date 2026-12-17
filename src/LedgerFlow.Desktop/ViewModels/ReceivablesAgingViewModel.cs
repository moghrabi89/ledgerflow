using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ReceivablesAgingViewModel : LocalizedViewModelBase
{
    private readonly ISalesApiClient _client;
    private DateTime? _asOfDate;
    private string _customerPartyIdText = string.Empty;
    private ReceivablesAgingTotalsResponse? _totals;
    private decimal _unappliedReceipts;
    private decimal _unappliedCredits;
    private decimal _netOpenItems;
    private decimal _ledgerBalance;
    private decimal _difference;
    private bool _isReconciled;
    private bool _hasReport;
    private bool _isBusy;

    public ReceivablesAgingViewModel(
        ISalesApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<ReceivablesAgingRowResponse> Rows { get; } = [];

    public DateTime? AsOfDate
    {
        get => _asOfDate;
        set => SetProperty(ref _asOfDate, value);
    }

    public string CustomerPartyIdText
    {
        get => _customerPartyIdText;
        set => SetProperty(ref _customerPartyIdText, value);
    }

    public ReceivablesAgingTotalsResponse? Totals
    {
        get => _totals;
        private set => SetProperty(ref _totals, value);
    }

    public decimal UnappliedReceipts
    {
        get => _unappliedReceipts;
        private set => SetProperty(ref _unappliedReceipts, value);
    }

    public decimal UnappliedCredits
    {
        get => _unappliedCredits;
        private set => SetProperty(ref _unappliedCredits, value);
    }

    public decimal NetOpenItems
    {
        get => _netOpenItems;
        private set => SetProperty(ref _netOpenItems, value);
    }

    public decimal LedgerBalance
    {
        get => _ledgerBalance;
        private set => SetProperty(ref _ledgerBalance, value);
    }

    public decimal Difference
    {
        get => _difference;
        private set => SetProperty(ref _difference, value);
    }

    public bool IsReconciled
    {
        get => _isReconciled;
        private set
        {
            if (SetProperty(ref _isReconciled, value))
            {
                OnPropertyChanged(nameof(ReconciliationBadgeText));
            }
        }
    }

    public bool HasReport
    {
        get => _hasReport;
        private set
        {
            if (SetProperty(ref _hasReport, value))
            {
                OnPropertyChanged(nameof(ReconciliationBadgeText));
            }
        }
    }

    public string ReconciliationBadgeText =>
        !HasReport
            ? string.Empty
            : T(IsReconciled ? "ReceivablesReconciledBadge" : "ReceivablesUnreconciledBadge");

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (AsOfDate is null)
        {
            SetStatus("ReceivablesAsOfDateRequired");
            return;
        }

        long? customerPartyId = null;
        if (!string.IsNullOrWhiteSpace(CustomerPartyIdText))
        {
            if (!long.TryParse(
                    CustomerPartyIdText.Trim(),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed) ||
                parsed <= 0)
            {
                SetStatus("ReceivablesCustomerInvalid");
                return;
            }

            customerPartyId = parsed;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var aging = await _client.GetReceivablesAgingAsync(
                DateOnly.FromDateTime(AsOfDate.Value),
                customerPartyId,
                cancellationToken);
            Rows.Clear();
            foreach (var row in aging.Rows)
            {
                Rows.Add(row);
            }

            Totals = aging.Totals;
            UnappliedReceipts = aging.UnappliedReceipts;
            UnappliedCredits = aging.UnappliedCredits;
            NetOpenItems = aging.NetOpenItems;
            LedgerBalance = aging.LedgerBalance;
            Difference = aging.Difference;
            IsReconciled = aging.IsReconciled;
            HasReport = true;
            SetStatus(
                aging.IsReconciled ? "ReceivablesAgingReconciled" : "ReceivablesAgingUnreconciled",
                aging.Rows.Count,
                Localization.FormatNumber(aging.Difference, 3));
        }
        catch (SalesApiException exception)
        {
            SetStatus(
                "SalesServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("SalesOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
