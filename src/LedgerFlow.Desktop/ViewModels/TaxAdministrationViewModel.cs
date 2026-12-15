using System.Collections.ObjectModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class TaxAdministrationViewModel : LocalizedViewModelBase
{
    private readonly ITaxAdministrationApiClient _client;
    private TaxPeriodResponse? _selectedPeriod;
    private TaxSubledgerLineResponse? _selectedSubledgerLine;
    private DateTime? _newPeriodStartDate;
    private DateTime? _newPeriodEndDate;
    private string _periodChangeReason = string.Empty;
    private bool _isActivationConfigured;
    private bool _activationIsActive = true;
    private string _authorityReference = string.Empty;
    private DateTime? _authorityVerifiedOn;
    private string _professionalReviewReference = string.Empty;
    private DateTime? _reviewValidUntil;
    private string _activationReason = string.Empty;
    private string? _activationRowVersion;
    private DateTime? _subledgerFromDate;
    private DateTime? _subledgerToDate;
    private decimal _outputTax;
    private decimal _recoverableInputTax;
    private decimal _nonRecoverableInputTax;
    private decimal _netTaxPayable;
    private DateTime? _reversalPostingDate;
    private string _reversalReason = string.Empty;
    private bool _isBusy;

    public TaxAdministrationViewModel(
        ITaxAdministrationApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
    }

    public ObservableCollection<TaxPeriodResponse> Periods { get; } = [];
    public ObservableCollection<TaxSubledgerCodeTotalResponse> SubledgerTotals { get; } = [];
    public ObservableCollection<TaxSubledgerLineResponse> SubledgerLines { get; } = [];
    public ObservableCollection<TaxReconciliationAccountResponse> ReconciliationAccounts { get; } = [];

    public TaxPeriodResponse? SelectedPeriod
    {
        get => _selectedPeriod;
        set
        {
            if (SetProperty(ref _selectedPeriod, value) && value is not null)
            {
                SubledgerFromDate = value.StartDate.ToDateTime(TimeOnly.MinValue);
                SubledgerToDate = value.EndDate.ToDateTime(TimeOnly.MinValue);
            }
        }
    }

    public TaxSubledgerLineResponse? SelectedSubledgerLine
    {
        get => _selectedSubledgerLine;
        set => SetProperty(ref _selectedSubledgerLine, value);
    }

    public DateTime? NewPeriodStartDate
    {
        get => _newPeriodStartDate;
        set => SetProperty(ref _newPeriodStartDate, value);
    }

    public DateTime? NewPeriodEndDate
    {
        get => _newPeriodEndDate;
        set => SetProperty(ref _newPeriodEndDate, value);
    }

    public string PeriodChangeReason
    {
        get => _periodChangeReason;
        set => SetProperty(ref _periodChangeReason, value);
    }

    public bool IsActivationConfigured
    {
        get => _isActivationConfigured;
        private set => SetProperty(ref _isActivationConfigured, value);
    }

    public bool ActivationIsActive
    {
        get => _activationIsActive;
        set => SetProperty(ref _activationIsActive, value);
    }

    public string AuthorityReference
    {
        get => _authorityReference;
        set => SetProperty(ref _authorityReference, value);
    }

    public DateTime? AuthorityVerifiedOn
    {
        get => _authorityVerifiedOn;
        set => SetProperty(ref _authorityVerifiedOn, value);
    }

    public string ProfessionalReviewReference
    {
        get => _professionalReviewReference;
        set => SetProperty(ref _professionalReviewReference, value);
    }

    public DateTime? ReviewValidUntil
    {
        get => _reviewValidUntil;
        set => SetProperty(ref _reviewValidUntil, value);
    }

    public string ActivationReason
    {
        get => _activationReason;
        set => SetProperty(ref _activationReason, value);
    }

    public DateTime? SubledgerFromDate
    {
        get => _subledgerFromDate;
        set => SetProperty(ref _subledgerFromDate, value);
    }

    public DateTime? SubledgerToDate
    {
        get => _subledgerToDate;
        set => SetProperty(ref _subledgerToDate, value);
    }

    public decimal OutputTax
    {
        get => _outputTax;
        private set => SetProperty(ref _outputTax, value);
    }

    public decimal RecoverableInputTax
    {
        get => _recoverableInputTax;
        private set => SetProperty(ref _recoverableInputTax, value);
    }

    public decimal NonRecoverableInputTax
    {
        get => _nonRecoverableInputTax;
        private set => SetProperty(ref _nonRecoverableInputTax, value);
    }

    public decimal NetTaxPayable
    {
        get => _netTaxPayable;
        private set => SetProperty(ref _netTaxPayable, value);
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
            var periods = await _client.ListPeriodsAsync(cancellationToken);
            var activation = await _client.GetActivationAsync(cancellationToken);

            Replace(Periods, periods);
            ApplyActivation(activation);
            SetStatus(
                activation is null ? "TaxAdministrationLoadedNotActivated" : "TaxAdministrationLoaded",
                periods.Count);
        });
    }

    public async Task CreatePeriodAsync(CancellationToken cancellationToken = default)
    {
        if (NewPeriodStartDate is null || NewPeriodEndDate is null)
        {
            SetStatus("TaxPeriodDatesRequired");
            return;
        }

        if (NewPeriodEndDate.Value.Date < NewPeriodStartDate.Value.Date)
        {
            SetStatus("TaxPeriodDatesOrder");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreatePeriodAsync(
                new CreateTaxPeriodRequest(
                    DateOnly.FromDateTime(NewPeriodStartDate.Value),
                    DateOnly.FromDateTime(NewPeriodEndDate.Value)),
                cancellationToken);
            Upsert(Periods, created, item => item.Id == created.Id);
            NewPeriodStartDate = null;
            NewPeriodEndDate = null;
            SetStatus("TaxPeriodCreated", Localization.FormatDate(created.StartDate), Localization.FormatDate(created.EndDate));
        });
    }

    public Task CloseSelectedPeriodAsync(CancellationToken cancellationToken = default) =>
        ChangeSelectedPeriodStatusAsync("Closed", cancellationToken);

    public Task ReopenSelectedPeriodAsync(CancellationToken cancellationToken = default) =>
        ChangeSelectedPeriodStatusAsync("Open", cancellationToken);

    public Task FileSelectedPeriodAsync(CancellationToken cancellationToken = default) =>
        ChangeSelectedPeriodStatusAsync("Filed", cancellationToken);

    public async Task SaveActivationAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(AuthorityReference) ||
            string.IsNullOrWhiteSpace(ProfessionalReviewReference) ||
            AuthorityVerifiedOn is null ||
            ReviewValidUntil is null ||
            string.IsNullOrWhiteSpace(ActivationReason))
        {
            SetStatus("TaxActivationFieldsRequired");
            return;
        }

        if (ReviewValidUntil.Value.Date < AuthorityVerifiedOn.Value.Date)
        {
            SetStatus("TaxActivationWindowInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var saved = await _client.SetActivationAsync(
                new SetTaxActivationRequest(
                    ActivationIsActive,
                    AuthorityReference.Trim(),
                    DateOnly.FromDateTime(AuthorityVerifiedOn.Value),
                    ProfessionalReviewReference.Trim(),
                    DateOnly.FromDateTime(ReviewValidUntil.Value),
                    _activationRowVersion,
                    ActivationReason.Trim()),
                cancellationToken);
            ApplyActivation(saved);
            ActivationReason = string.Empty;
            SetStatus(
                saved.IsActive ? "TaxActivationSavedActive" : "TaxActivationSavedInactive",
                Localization.FormatDate(saved.ReviewValidUntil));
        });
    }

    public async Task LoadSubledgerAsync(CancellationToken cancellationToken = default)
    {
        if (SubledgerFromDate is null || SubledgerToDate is null)
        {
            SetStatus("TaxSubledgerRangeRequired");
            return;
        }

        if (SubledgerToDate.Value.Date < SubledgerFromDate.Value.Date)
        {
            SetStatus("TaxSubledgerRangeOrder");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var subledger = await _client.GetSubledgerAsync(
                DateOnly.FromDateTime(SubledgerFromDate.Value),
                DateOnly.FromDateTime(SubledgerToDate.Value),
                cancellationToken);
            Replace(SubledgerTotals, subledger.CodeTotals);
            Replace(SubledgerLines, subledger.Lines);
            OutputTax = subledger.OutputTax;
            RecoverableInputTax = subledger.RecoverableInputTax;
            NonRecoverableInputTax = subledger.NonRecoverableInputTax;
            NetTaxPayable = subledger.NetTaxPayable;
            SetStatus(
                "TaxSubledgerLoaded",
                subledger.Lines.Count,
                Localization.FormatNumber(subledger.NetTaxPayable, 3));
        });
    }

    public async Task ReconcileAsync(CancellationToken cancellationToken = default)
    {
        if (SubledgerFromDate is null || SubledgerToDate is null)
        {
            SetStatus("TaxSubledgerRangeRequired");
            return;
        }

        if (SubledgerToDate.Value.Date < SubledgerFromDate.Value.Date)
        {
            SetStatus("TaxSubledgerRangeOrder");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var reconciliation = await _client.GetReconciliationAsync(
                DateOnly.FromDateTime(SubledgerFromDate.Value),
                DateOnly.FromDateTime(SubledgerToDate.Value),
                cancellationToken);
            Replace(ReconciliationAccounts, reconciliation.Accounts);
            if (reconciliation.IsBalanced)
            {
                SetStatus("TaxReconciliationBalanced", reconciliation.Accounts.Count);
            }
            else
            {
                SetStatus(
                    "TaxReconciliationUnbalanced",
                    reconciliation.Accounts.Count(account => !account.IsBalanced),
                    reconciliation.Accounts.Count);
            }
        });
    }

    public async Task ReverseSelectedDocumentAsync(CancellationToken cancellationToken = default)
    {
        if (SelectedSubledgerLine is null)
        {
            SetStatus("TaxReversalSelectFirst");
            return;
        }

        if (SelectedSubledgerLine.IsReversal)
        {
            SetStatus("TaxReversalSourceInvalid");
            return;
        }

        if (ReversalPostingDate is null || string.IsNullOrWhiteSpace(ReversalReason))
        {
            SetStatus("TaxReversalFieldsRequired");
            return;
        }

        var selected = SelectedSubledgerLine;
        await ExecuteAsync(async () =>
        {
            var reversal = await _client.ReverseDocumentAsync(
                selected.JournalEntryId,
                new ReverseTaxDocumentRequest(
                    Guid.NewGuid(),
                    DateOnly.FromDateTime(ReversalPostingDate.Value),
                    ReversalReason.Trim()),
                cancellationToken);
            ReversalReason = string.Empty;
            SetStatus("TaxDocumentReversed", reversal.OriginalJournalNo, reversal.ReversalJournalNo);
        });
    }

    private async Task ChangeSelectedPeriodStatusAsync(
        string targetStatus,
        CancellationToken cancellationToken)
    {
        if (SelectedPeriod is null)
        {
            SetStatus("TaxPeriodSelectFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(PeriodChangeReason))
        {
            SetStatus("TaxPeriodReasonRequired");
            return;
        }

        var selected = SelectedPeriod;
        await ExecuteAsync(async () =>
        {
            var changed = await _client.ChangePeriodStatusAsync(
                selected.Id,
                new ChangeTaxPeriodStatusRequest(
                    targetStatus,
                    selected.RowVersion,
                    PeriodChangeReason.Trim()),
                cancellationToken);
            Upsert(Periods, changed, item => item.Id == changed.Id);
            SelectedPeriod = changed;
            PeriodChangeReason = string.Empty;
            SetStatus(
                "TaxPeriodStatusChanged",
                Localization.FormatDate(changed.StartDate),
                Localization.FormatDate(changed.EndDate),
                T("TaxPeriodStatus" + changed.Status));
        });
    }

    private void ApplyActivation(TaxActivationResponse? activation)
    {
        IsActivationConfigured = activation is not null;
        _activationRowVersion = activation?.RowVersion;
        if (activation is null)
        {
            return;
        }

        ActivationIsActive = activation.IsActive;
        AuthorityReference = activation.AuthorityReference;
        AuthorityVerifiedOn = activation.AuthorityVerifiedOn.ToDateTime(TimeOnly.MinValue);
        ProfessionalReviewReference = activation.ProfessionalReviewReference;
        ReviewValidUntil = activation.ReviewValidUntil.ToDateTime(TimeOnly.MinValue);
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
        catch (TaxAdministrationApiException exception)
        {
            SetStatus(
                "TaxAdministrationServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("TaxAdministrationOperationFailed");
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
        Func<T, bool> match)
        where T : class
    {
        var existing = target.FirstOrDefault(match);
        if (existing is not null)
        {
            target[target.IndexOf(existing)] = item;
            return;
        }

        target.Add(item);
    }
}
