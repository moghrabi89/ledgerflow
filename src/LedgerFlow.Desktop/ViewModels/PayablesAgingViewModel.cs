using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PayablesAgingViewModel : LocalizedViewModelBase
{
    private readonly IPurchasingApiClient _client;
    private DateTime? _asOfDate;
    private string _supplierPartyIdText = string.Empty;
    private PayablesAgingTotalsResponse? _totals;
    private decimal _unappliedPayments;
    private decimal _unappliedCreditNotes;
    private decimal _netOpenItems;
    private decimal _ledgerBalance;
    private decimal _difference;
    private bool _isReconciled;
    private bool _isBusy;

    public PayablesAgingViewModel(
        IPurchasingApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<PayablesAgingRowResponse> Rows { get; } = [];

    public DateTime? AsOfDate
    {
        get => _asOfDate;
        set => SetProperty(ref _asOfDate, value);
    }

    public string SupplierPartyIdText
    {
        get => _supplierPartyIdText;
        set => SetProperty(ref _supplierPartyIdText, value);
    }

    public PayablesAgingTotalsResponse? Totals
    {
        get => _totals;
        private set => SetProperty(ref _totals, value);
    }

    public decimal UnappliedPayments
    {
        get => _unappliedPayments;
        private set => SetProperty(ref _unappliedPayments, value);
    }

    public decimal UnappliedCreditNotes
    {
        get => _unappliedCreditNotes;
        private set => SetProperty(ref _unappliedCreditNotes, value);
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
        private set => SetProperty(ref _isReconciled, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => SetProperty(ref _isBusy, value);
    }

    public async Task LoadAsync(CancellationToken cancellationToken = default)
    {
        if (AsOfDate is null)
        {
            SetStatus("PayablesAsOfDateRequired");
            return;
        }

        long? supplierPartyId = null;
        if (!string.IsNullOrWhiteSpace(SupplierPartyIdText))
        {
            if (!long.TryParse(
                    SupplierPartyIdText.Trim(),
                    System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed) ||
                parsed <= 0)
            {
                SetStatus("PayablesSupplierInvalid");
                return;
            }

            supplierPartyId = parsed;
        }

        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        try
        {
            var aging = await _client.GetPayablesAgingAsync(
                DateOnly.FromDateTime(AsOfDate.Value),
                supplierPartyId,
                cancellationToken);
            Rows.Clear();
            foreach (var row in aging.Rows)
            {
                Rows.Add(row);
            }

            Totals = aging.OpenDocuments;
            UnappliedPayments = aging.UnappliedPayments;
            UnappliedCreditNotes = aging.UnappliedCreditNotes;
            NetOpenItems = aging.NetOpenItems;
            LedgerBalance = aging.LedgerBalance;
            Difference = aging.Difference;
            IsReconciled = aging.IsReconciled;
            SetStatus(
                aging.IsReconciled ? "PayablesAgingReconciled" : "PayablesAgingUnreconciled",
                aging.Rows.Count,
                Localization.FormatNumber(aging.Difference, 3));
        }
        catch (PurchasingApiException exception)
        {
            SetStatus(
                "PurchasingServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("PurchasingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }
}
