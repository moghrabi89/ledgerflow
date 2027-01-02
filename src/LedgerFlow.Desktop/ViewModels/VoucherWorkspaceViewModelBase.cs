using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public abstract class VoucherWorkspaceViewModelBase : LocalizedViewModelBase
{
    private const int LookupPageSize = 500;

    private readonly IAccountsApiClient _accountsApiClient;
    private readonly IPartiesApiClient _partiesApiClient;
    private readonly Dictionary<long, VoucherAccountLookupItem> _allAccounts = [];
    private readonly Dictionary<long, VoucherPartyLookupItem> _allParties = [];

    private VoucherAllocationLineViewModel? _selectedLine;
    private string _lookupVoucherIdText = string.Empty;
    private long? _voucherId;
    private string? _voucherNo;
    private DateTime _voucherDate = DateTime.Today;
    private DateTime _postingDate = DateTime.Today;
    private long? _cashBankAccountId;
    private long? _primaryPartyId;
    private string? _counterpartyName;
    private string? _referenceNo;
    private string _paymentMethod = "BankTransfer";
    private string _description = string.Empty;
    private decimal _amount;
    private string _status = "Draft";
    private long? _journalEntryId;
    private string? _journalNo;
    private DateTime? _postedAtUtc;
    private DateTime _reversalPostingDate = DateTime.Today;
    private string _reversalReason = string.Empty;
    private long? _reversalJournalEntryId;
    private string? _reversalJournalNo;
    private DateTime? _reversedAtUtc;
    private string? _rowVersion;
    private bool _isBusy;
    private bool _isDirty;
    private bool _hasConcurrencyConflict;
    private Guid? _pendingCommandId;
    private string? _lastProblemCode;
    private string? _lastCorrelationId;
    private bool _suppressDirty;

    protected VoucherWorkspaceViewModelBase(
        string resourceKeyPrefix,
        IAccountsApiClient accountsApiClient,
        IPartiesApiClient partiesApiClient,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(localizationService, $"{resourceKeyPrefix}NewDraft")
    {
        ResourceKeyPrefix = resourceKeyPrefix;
        _accountsApiClient = accountsApiClient;
        _partiesApiClient = partiesApiClient;
        Evidence = new DocumentEvidencePanelViewModel(documentEvidenceApiClient, Localization);
        LoadVoucherCommand = new AsyncRelayCommand(LoadVoucherAsync, () => !IsBusy);
        ResetLocalDraft();
    }

    public IAsyncRelayCommand LoadVoucherCommand { get; }

    public string LookupVoucherIdText
    {
        get => _lookupVoucherIdText;
        set => SetProperty(ref _lookupVoucherIdText, value ?? string.Empty);
    }

    protected string ResourceKeyPrefix { get; }

    protected ObservableCollection<VoucherPartyLookupItem> PrimaryParties { get; } = [];

    public IReadOnlyList<LocalizedOption> PaymentMethods =>
        [
            new("Cash", T("OptionPaymentMethodCash")),
            new("BankTransfer", T("OptionPaymentMethodBankTransfer")),
            new("Cheque", T("OptionPaymentMethodCheque")),
            new("Other", T("OptionPaymentMethodOther"))
        ];

    public ObservableCollection<VoucherAccountLookupItem> CashBankAccounts { get; } = [];

    public ObservableCollection<VoucherAccountLookupItem> CounterpartAccounts { get; } = [];

    public ObservableCollection<VoucherPartyLookupItem> ActiveParties { get; } = [];

    public ObservableCollection<VoucherAllocationLineViewModel> Lines { get; } = [];

    public DocumentEvidencePanelViewModel Evidence { get; }

    public VoucherAllocationLineViewModel? SelectedLine
    {
        get => _selectedLine;
        set => SetProperty(ref _selectedLine, value);
    }

    public long? VoucherId
    {
        get => _voucherId;
        private set
        {
            if (SetProperty(ref _voucherId, value))
            {
                OnPropertyChanged(nameof(VoucherIdentityDisplay));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
            }
        }
    }

    public string? VoucherNo
    {
        get => _voucherNo;
        private set
        {
            if (SetProperty(ref _voucherNo, value))
            {
                OnPropertyChanged(nameof(OfficialNumberDisplay));
                OnPropertyChanged(nameof(VoucherIdentityDisplay));
            }
        }
    }

    public DateTime VoucherDate
    {
        get => _voucherDate;
        set => SetEditableProperty(ref _voucherDate, value.Date);
    }

    public DateTime PostingDate
    {
        get => _postingDate;
        set => SetEditableProperty(ref _postingDate, value.Date);
    }

    public long? CashBankAccountId
    {
        get => _cashBankAccountId;
        set => SetEditableProperty(ref _cashBankAccountId, value);
    }

    public long? PrimaryPartyId
    {
        get => _primaryPartyId;
        set => SetEditableProperty(ref _primaryPartyId, value);
    }

    public string? CounterpartyName
    {
        get => _counterpartyName;
        set => SetEditableProperty(ref _counterpartyName, value);
    }

    public string? ReferenceNo
    {
        get => _referenceNo;
        set => SetEditableProperty(ref _referenceNo, value);
    }

    public string PaymentMethod
    {
        get => _paymentMethod;
        set => SetEditableProperty(ref _paymentMethod, value ?? string.Empty);
    }

    public string Description
    {
        get => _description;
        set => SetEditableProperty(ref _description, value ?? string.Empty);
    }

    public decimal Amount
    {
        get => _amount;
        set
        {
            if (!SetEditableProperty(ref _amount, value))
            {
                return;
            }

            NotifyAllocationTotals();
        }
    }

    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsPosted));
                OnPropertyChanged(nameof(IsReversed));
                OnPropertyChanged(nameof(IsFinalized));
                OnPropertyChanged(nameof(IsEditable));
                OnPropertyChanged(nameof(CanSave));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
                LoadVoucherCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public long? JournalEntryId
    {
        get => _journalEntryId;
        private set => SetProperty(ref _journalEntryId, value);
    }

    public string? JournalNo
    {
        get => _journalNo;
        private set
        {
            if (SetProperty(ref _journalNo, value))
            {
                OnPropertyChanged(nameof(JournalDisplay));
            }
        }
    }

    public DateTime? PostedAtUtc
    {
        get => _postedAtUtc;
        private set => SetProperty(ref _postedAtUtc, value);
    }

    public DateTime ReversalPostingDate
    {
        get => _reversalPostingDate;
        set => SetProperty(ref _reversalPostingDate, value.Date);
    }

    public string ReversalReason
    {
        get => _reversalReason;
        set => SetProperty(ref _reversalReason, value ?? string.Empty);
    }

    public long? ReversalJournalEntryId
    {
        get => _reversalJournalEntryId;
        private set => SetProperty(ref _reversalJournalEntryId, value);
    }

    public string? ReversalJournalNo
    {
        get => _reversalJournalNo;
        private set
        {
            if (SetProperty(ref _reversalJournalNo, value))
            {
                OnPropertyChanged(nameof(ReversalJournalDisplay));
            }
        }
    }

    public DateTime? ReversedAtUtc
    {
        get => _reversedAtUtc;
        private set => SetProperty(ref _reversedAtUtc, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                OnPropertyChanged(nameof(IsEditable));
                OnPropertyChanged(nameof(CanSave));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
                LoadVoucherCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public bool IsDirty
    {
        get => _isDirty;
        private set
        {
            if (SetProperty(ref _isDirty, value))
            {
                OnPropertyChanged(nameof(CanPost));
            }
        }
    }

    public bool HasConcurrencyConflict
    {
        get => _hasConcurrencyConflict;
        private set => SetProperty(ref _hasConcurrencyConflict, value);
    }

    public Guid? PendingCommandId
    {
        get => _pendingCommandId;
        private set
        {
            if (SetProperty(ref _pendingCommandId, value))
            {
                OnPropertyChanged(nameof(PendingCommandDisplay));
            }
        }
    }

    public string? LastProblemCode
    {
        get => _lastProblemCode;
        private set => SetProperty(ref _lastProblemCode, value);
    }

    public string? LastCorrelationId
    {
        get => _lastCorrelationId;
        private set => SetProperty(ref _lastCorrelationId, value);
    }

    public bool IsPosted => string.Equals(Status, "Posted", StringComparison.Ordinal);

    public bool IsReversed => string.Equals(Status, "Reversed", StringComparison.Ordinal);

    public bool IsFinalized => IsPosted || IsReversed;

    public bool IsEditable =>
        string.Equals(Status, "Draft", StringComparison.Ordinal) && !IsBusy;

    public bool CanSave => IsEditable;

    public bool CanReverse =>
        IsPosted &&
        !IsBusy &&
        VoucherId.HasValue &&
        !string.IsNullOrWhiteSpace(_rowVersion);

    public bool CanPost =>
        IsEditable &&
        VoucherId.HasValue &&
        !IsDirty &&
        CashBankAccountId.HasValue &&
        Amount > 0m &&
        AllocationDifference == 0m &&
        EffectiveLines().Count > 0;

    public decimal TotalAllocated => Lines.Sum(line => line.Amount);

    public decimal AllocationDifference => Amount - TotalAllocated;

    public bool IsAllocated => AllocationDifference == 0m;

    public string AllocationStatus =>
        AllocationDifference == 0m
            ? T("VoucherAllocated", Localization.FormatNumber(TotalAllocated))
            : T("VoucherAllocationDifference", AllocationDifference);

    public string OfficialNumberDisplay =>
        string.IsNullOrWhiteSpace(VoucherNo)
            ? T("CommonNoOfficialNumber")
            : VoucherNo;

    public string VoucherIdentityDisplay =>
        !string.IsNullOrWhiteSpace(VoucherNo)
            ? VoucherNo
            : VoucherId is { } id
                ? T("CommonDraftNumber", id.ToString(CultureInfo.InvariantCulture))
                : T(Key("NewDraft"));

    public string JournalDisplay =>
        string.IsNullOrWhiteSpace(JournalNo)
            ? T("CommonNotPosted")
            : JournalNo;

    public string ReversalJournalDisplay =>
        string.IsNullOrWhiteSpace(ReversalJournalNo)
            ? T("CommonNotReversed")
            : ReversalJournalNo;

    public string PendingCommandDisplay =>
        PendingCommandId is { } commandId
            ? T("CommonCommandId", commandId)
            : string.Empty;

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        if (_allAccounts.Count > 0 && _allParties.Count > 0)
        {
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                await LoadAllLookupReferencesAsync(cancellationToken);
                await RefreshLookupsCoreAsync(null, null, cancellationToken);
                if (!VoucherId.HasValue)
                {
                    SetStatus(Key("NewDraft"));
                }
            });
    }

    public async Task RefreshLookupsAsync(
        string? accountSearch,
        string? partySearch,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            async () =>
            {
                await RefreshLookupsCoreAsync(accountSearch, partySearch, cancellationToken);
                SetStatus("VoucherLookupsRefreshed");
            });

    public void NewDraft()
    {
        if (IsBusy)
        {
            return;
        }

        ResetLocalDraft();
    }

    public async Task LoadVoucherAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (!long.TryParse(
                LookupVoucherIdText.Trim(),
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var voucherId) ||
            voucherId <= 0)
        {
            SetStatus("VoucherLoadInvalidId");
            return;
        }

        await LoadAsync(voucherId, cancellationToken);
    }

    public async Task LoadAsync(
        long voucherId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            async () =>
            {
                var voucher = await GetCoreAsync(voucherId, cancellationToken);
                ApplyVoucher(voucher);
                await Evidence.RefreshAsync(cancellationToken);
                SetStatus(
                    IsFinalized ? "VoucherLoadLoadedFinalized" : "VoucherLoadLoadedDraft",
                    VoucherIdentityDisplay,
                    Status);
            });

    public void AddLine()
    {
        if (!IsEditable)
        {
            return;
        }

        Lines.Add(NewLine(Lines.Count + 1));
        MarkDirty();
        NotifyAllocationTotals();
        SelectedLine = Lines[^1];
    }

    public void RemoveSelectedLine()
    {
        if (!IsEditable || SelectedLine is null)
        {
            return;
        }

        Lines.Remove(SelectedLine);
        SelectedLine = null;
        RenumberLines();
        MarkDirty();
        NotifyAllocationTotals();
    }

    public async Task SaveAsync(CancellationToken cancellationToken = default)
    {
        if (!CanSave)
        {
            return;
        }

        var issues = ValidateLocalDraft();
        if (issues.Count > 0)
        {
            SetStatus("CommonMessage", string.Join(" ", issues));
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                var lines = BuildLineRequests();

                VoucherResponse saved;
                if (VoucherId is null)
                {
                    saved = await CreateDraftCoreAsync(
                        DateOnly.FromDateTime(VoucherDate),
                        DateOnly.FromDateTime(PostingDate),
                        CashBankAccountId.GetValueOrDefault(),
                        PrimaryPartyId,
                        NormalizeOptional(CounterpartyName),
                        NormalizeOptional(ReferenceNo),
                        PaymentMethod,
                        Description.Trim(),
                        lines,
                        cancellationToken);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(_rowVersion))
                    {
                        throw new InvalidOperationException(T(Key("DraftRowVersionMissing")));
                    }

                    saved = await ReplaceDraftCoreAsync(
                        VoucherId.Value,
                        new ReplaceVoucherDraftRequest(
                            DateOnly.FromDateTime(VoucherDate),
                            DateOnly.FromDateTime(PostingDate),
                            CashBankAccountId.GetValueOrDefault(),
                            PrimaryPartyId,
                            NormalizeOptional(CounterpartyName),
                            NormalizeOptional(ReferenceNo),
                            PaymentMethod,
                            Description.Trim(),
                            lines,
                            _rowVersion),
                        cancellationToken);
                }

                ApplyVoucher(saved);
                await Evidence.RefreshAsync(cancellationToken);
                SetStatus(Key("Saved"), VoucherIdentityDisplay);
            });
    }

    public async Task DiscardAsync(CancellationToken cancellationToken = default)
    {
        if (!IsEditable)
        {
            return;
        }

        if (VoucherId is null)
        {
            ResetLocalDraft();
            return;
        }

        if (string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus(Key("DraftRowVersionUnavailable"));
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                await DiscardDraftCoreAsync(
                    VoucherId.Value,
                    new VoucherDraftDiscardRequest(_rowVersion),
                    cancellationToken);
                ResetLocalDraft();
                SetStatus(Key("DraftDiscarded"));
            });
    }

    public async Task PostAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (VoucherId is null || string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus(Key("SaveBeforePosting"));
            return;
        }

        if (IsDirty)
        {
            SetStatus(Key("SaveLatestBeforePosting"));
            return;
        }

        var issues = ValidateLocalPosting();
        if (issues.Count > 0)
        {
            SetStatus("CommonMessage", string.Join(" ", issues));
            return;
        }

        IsBusy = true;
        ClearServerProblem();
        HasConcurrencyConflict = false;
        var commandId = Guid.NewGuid();
        PendingCommandId = commandId;

        try
        {
            var posted = await PostCoreAsync(
                VoucherId.Value,
                new PostVoucherRequest(commandId, _rowVersion),
                cancellationToken);
            ApplyPostOutcome(posted);
            await Evidence.RefreshAsync(cancellationToken);
            PendingCommandId = null;
            SetStatus(Key("Posted"), OfficialNumberDisplay, JournalDisplay);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Key("PostingInterrupted"), PendingCommandDisplay);
        }
        catch (Exception exception)
        {
            if (TryExtractApiError(exception, out var statusCode, out var problemCode, out var correlationId))
            {
                PendingCommandId = null;
                HandleApiError(statusCode, problemCode, correlationId);
            }
            else if (TryExtractOutcomeUnknownCommandId(exception, out var unknownCommandId))
            {
                PendingCommandId = unknownCommandId;
                SetStatus(Key("PostingUnknown"), PendingCommandDisplay);
            }
            else
            {
                PendingCommandId = null;
                SetStatus(Key("PostingFailed"));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ReverseAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (!IsPosted ||
            VoucherId is null ||
            string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus(Key("ReverseRequiresPosted"));
            return;
        }

        var reason = ReversalReason.Trim();
        if (reason.Length == 0)
        {
            SetStatus("VoucherReversalReasonRequired");
            return;
        }

        if (reason.Length > 500)
        {
            SetStatus("VoucherReversalReasonMax500");
            return;
        }

        IsBusy = true;
        ClearServerProblem();
        HasConcurrencyConflict = false;
        var commandId = Guid.NewGuid();
        PendingCommandId = commandId;

        try
        {
            var reversed = await ReverseCoreAsync(
                VoucherId.Value,
                new ReverseVoucherRequest(
                    commandId,
                    DateOnly.FromDateTime(ReversalPostingDate),
                    reason,
                    _rowVersion),
                cancellationToken);
            ApplyReversalOutcome(reversed);
            await Evidence.RefreshAsync(cancellationToken);
            PendingCommandId = null;
            SetStatus(Key("Reversed"), OfficialNumberDisplay, ReversalJournalDisplay);
        }
        catch (OperationCanceledException)
        {
            SetStatus(Key("ReversalInterrupted"), PendingCommandDisplay);
        }
        catch (Exception exception)
        {
            if (TryExtractApiError(exception, out var statusCode, out var problemCode, out var correlationId))
            {
                PendingCommandId = null;
                HandleApiError(statusCode, problemCode, correlationId);
            }
            else if (TryExtractOutcomeUnknownCommandId(exception, out var unknownCommandId))
            {
                PendingCommandId = unknownCommandId;
                SetStatus(Key("ReversalUnknown"), PendingCommandDisplay);
            }
            else
            {
                PendingCommandId = null;
                SetStatus(Key("ReversalFailed"));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    public void ReviewMyChanges()
    {
        if (!HasConcurrencyConflict)
        {
            return;
        }

        SetStatus(Key("ReviewLocalChanges"));
    }

    protected abstract bool IsEligiblePrimaryParty(VoucherPartyLookupItem party);

    protected abstract Task<VoucherResponse> GetCoreAsync(
        long voucherId,
        CancellationToken cancellationToken);

    protected abstract Task<VoucherResponse> CreateDraftCoreAsync(
        DateOnly voucherDate,
        DateOnly postingDate,
        long cashBankAccountId,
        long? primaryPartyId,
        string? counterpartyName,
        string? referenceNo,
        string paymentMethod,
        string description,
        VoucherLineRequest[] lines,
        CancellationToken cancellationToken);

    protected abstract Task<VoucherResponse> ReplaceDraftCoreAsync(
        long voucherId,
        ReplaceVoucherDraftRequest request,
        CancellationToken cancellationToken);

    protected abstract Task DiscardDraftCoreAsync(
        long voucherId,
        VoucherDraftDiscardRequest request,
        CancellationToken cancellationToken);

    protected abstract Task<VoucherPostResponse> PostCoreAsync(
        long voucherId,
        PostVoucherRequest request,
        CancellationToken cancellationToken);

    protected abstract Task<VoucherReversalResponse> ReverseCoreAsync(
        long voucherId,
        ReverseVoucherRequest request,
        CancellationToken cancellationToken);

    protected abstract bool TryExtractApiError(
        Exception exception,
        out HttpStatusCode statusCode,
        out string? problemCode,
        out string? correlationId);

    protected abstract bool TryExtractOutcomeUnknownCommandId(
        Exception exception,
        out Guid commandId);

    private string Key(string suffix) => string.Concat(ResourceKeyPrefix, suffix);

    private async Task ExecuteAsync(Func<Task> action)
    {
        if (IsBusy)
        {
            return;
        }

        IsBusy = true;
        ClearServerProblem();

        try
        {
            await action();
        }
        catch (HttpRequestException)
        {
            SetStatus("CommonServerUnavailable");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (TryExtractApiError(exception, out var statusCode, out var problemCode, out var correlationId))
            {
                HandleApiError(statusCode, problemCode, correlationId);
            }
            else
            {
                SetStatus(Key("OperationFailed"));
            }
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void HandleApiError(
        HttpStatusCode statusCode,
        string? problemCode,
        string? correlationId)
    {
        LastProblemCode = problemCode;
        LastCorrelationId = correlationId;

        switch (problemCode)
        {
            case "CONCURRENCY_CONFLICT":
                HasConcurrencyConflict = true;
                SetStatus(Key("ConcurrencyConflict"));
                break;
            case "PERIOD_LOCKED":
                SetStatus(Key("PeriodLocked"));
                break;
            case "PERMISSION_DENIED":
                SetStatus(Key("PermissionDenied"));
                break;
            case "RESOURCE_NOT_FOUND":
                SetStatus("VoucherLoadNotFound");
                break;
            case "CASH_BANK_ACCOUNT_INVALID":
                SetStatus("VoucherCashBankInvalid");
                break;
            case "ACCOUNT_PARTY_REQUIRED":
                SetStatus("VoucherCounterpartPartyRequired");
                break;
            case "VOUCHER_ALREADY_POSTED":
                SetStatus(Key("AlreadyPosted"));
                break;
            case "VOUCHER_ALREADY_REVERSED":
                SetStatus(Key("AlreadyReversed"));
                break;
            case "VOUCHER_NOT_POSTED":
                SetStatus(Key("NotPostedForReversal"));
                break;
            case "VOUCHER_REVERSAL_SOURCE_INVALID":
                SetStatus(Key("ReversalSourceInvalid"));
                break;
            case "COMMAND_ID_REUSE_MISMATCH":
                SetStatus("VoucherCommandIdReuseMismatch");
                break;
            default:
                SetStatus(Key("ServerRejected"), (int)statusCode);
                break;
        }
    }

    private async Task LoadAllLookupReferencesAsync(CancellationToken cancellationToken)
    {
        _allAccounts.Clear();
        for (var page = 1; ; page++)
        {
            var response = await _accountsApiClient.SearchAsync(
                null,
                false,
                false,
                page,
                LookupPageSize,
                cancellationToken);

            foreach (var account in response.Items)
            {
                _allAccounts[account.Id] = VoucherAccountLookupItem.FromContract(account);
            }

            if (page * response.PageSize >= response.TotalCount)
            {
                break;
            }
        }

        _allParties.Clear();
        for (var page = 1; ; page++)
        {
            var response = await _partiesApiClient.SearchAsync(
                null,
                null,
                page,
                LookupPageSize,
                cancellationToken);

            foreach (var party in response.Items)
            {
                _allParties[party.Id] = VoucherPartyLookupItem.FromContract(party);
            }

            if (page * response.PageSize >= response.TotalCount)
            {
                break;
            }
        }

        RefreshLineLookupLabels();
    }

    private async Task RefreshLookupsCoreAsync(
        string? accountSearch,
        string? partySearch,
        CancellationToken cancellationToken)
    {
        var accounts = await _accountsApiClient.SearchAsync(
            accountSearch,
            true,
            true,
            1,
            LookupPageSize,
            cancellationToken);

        CashBankAccounts.Clear();
        CounterpartAccounts.Clear();
        foreach (var account in accounts.Items)
        {
            var item = VoucherAccountLookupItem.FromContract(account);
            CounterpartAccounts.Add(item);
            if (item.IsCashOrBank)
            {
                CashBankAccounts.Add(item);
            }
        }

        var parties = await _partiesApiClient.SearchAsync(
            null,
            partySearch,
            1,
            LookupPageSize,
            cancellationToken);

        PrimaryParties.Clear();
        ActiveParties.Clear();
        foreach (var party in parties.Items.Where(party => party.IsActive))
        {
            var item = VoucherPartyLookupItem.FromContract(party);
            ActiveParties.Add(item);
            if (IsEligiblePrimaryParty(item))
            {
                PrimaryParties.Add(item);
            }
        }

        RefreshLineLookupLabels();
    }

    private List<string> ValidateLocalDraft()
    {
        var issues = new List<string>();

        if (CashBankAccountId is not { } cashBankId)
        {
            issues.Add(T("VoucherSelectCashBank"));
        }
        else if (!_allAccounts.TryGetValue(cashBankId, out var cashBank) ||
                 !cashBank.IsActive ||
                 !cashBank.IsPostingAccount ||
                 !cashBank.IsCashOrBank)
        {
            issues.Add(T("VoucherSelectActiveCashBank"));
        }

        if (!PaymentMethods.Any(
                option => string.Equals(
                    option.Value,
                    PaymentMethod,
                    StringComparison.Ordinal)))
        {
            issues.Add(T("VoucherSelectValidPaymentMethod"));
        }

        if (Amount <= 0m)
        {
            issues.Add(T(Key("AmountPositive")));
        }
        else if (!HasCurrencyScale(Amount))
        {
            issues.Add(T(Key("AmountThreeDecimals")));
        }

        if (AllocationDifference != 0m)
        {
            issues.Add(T(Key("AllocationMustMatch"), Localization.FormatNumber(AllocationDifference)));
        }

        if ((CounterpartyName?.Trim().Length ?? 0) > 200)
        {
            issues.Add(T(Key("CounterpartyNameMax200")));
        }

        if ((ReferenceNo?.Trim().Length ?? 0) > 100)
        {
            issues.Add(T("ValidationReferenceMax100"));
        }

        if (Description.Trim().Length > 1000)
        {
            issues.Add(T("ValidationDescriptionMax1000"));
        }

        if (PrimaryPartyId is { } primaryPartyId)
        {
            if (!_allParties.TryGetValue(primaryPartyId, out var primaryParty) ||
                !primaryParty.IsActive ||
                !IsEligiblePrimaryParty(primaryParty))
            {
                issues.Add(T(Key("PrimaryPartyInvalid")));
            }
        }

        var lines = EffectiveLines();
        if (lines.Count == 0)
        {
            issues.Add(T("VoucherAddAllocationLine"));
        }

        foreach (var line in lines)
        {
            if (line.AccountId is not { } accountId)
            {
                issues.Add(T("ValidationLineSelectAccount", line.LineNo));
                continue;
            }

            if (!_allAccounts.TryGetValue(accountId, out var account) ||
                !account.IsActive ||
                !account.IsPostingAccount)
            {
                issues.Add(T("ValidationLineSelectActiveAccount", line.LineNo));
                continue;
            }

            if (line.Amount <= 0m)
            {
                issues.Add(T("ValidationLineAmountPositive", line.LineNo));
            }
            else if (!HasCurrencyScale(line.Amount))
            {
                issues.Add(T("ValidationLineJodThreeDecimals", line.LineNo));
            }

            if (line.PartyRequired && line.PartyId is null)
            {
                issues.Add(T("ValidationLinePartyRequired", line.LineNo));
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!_allParties.TryGetValue(partyId, out var party) || !party.IsActive)
            {
                issues.Add(T("ValidationLineSelectActiveParty", line.LineNo));
                continue;
            }

            if (!IsPartyRoleAllowed(account.PartyRoleRequirement, party.PartyType))
            {
                issues.Add(T("ValidationLinePartyIncompatible", line.LineNo));
            }
        }

        return issues;
    }

    private List<string> ValidateLocalPosting()
    {
        var issues = ValidateLocalDraft();
        if (VoucherId is null || string.IsNullOrWhiteSpace(_rowVersion))
        {
            issues.Add(T(Key("SaveBeforePosting")));
        }

        return issues;
    }

    private VoucherLineRequest[] BuildLineRequests() =>
        EffectiveLines()
            .Select((line, index) => new VoucherLineRequest(
                index + 1,
                line.AccountId.GetValueOrDefault(),
                line.PartyId,
                line.Amount,
                NormalizeOptional(line.Description),
                NormalizeOptional(line.ReferenceNo)))
            .ToArray();

    private List<VoucherAllocationLineViewModel> EffectiveLines() =>
        Lines.Where(line =>
                line.AccountId.HasValue ||
                line.PartyId.HasValue ||
                line.Amount != 0m ||
                !string.IsNullOrWhiteSpace(line.Description) ||
                !string.IsNullOrWhiteSpace(line.ReferenceNo))
            .ToList();

    private void ApplyVoucher(VoucherResponse voucher)
    {
        _suppressDirty = true;
        try
        {
            VoucherId = voucher.Id;
            VoucherNo = voucher.VoucherNo;
            VoucherDate = voucher.VoucherDate.ToDateTime(TimeOnly.MinValue);
            PostingDate = voucher.PostingDate.ToDateTime(TimeOnly.MinValue);
            CashBankAccountId = voucher.CashBankAccountId;
            PrimaryPartyId = voucher.PrimaryPartyId;
            CounterpartyName = voucher.CounterpartyName;
            ReferenceNo = voucher.ReferenceNo;
            PaymentMethod = voucher.PaymentMethod;
            Description = voucher.Description;
            Amount = voucher.Amount;
            Status = voucher.Status;
            JournalEntryId = voucher.JournalEntryId;
            JournalNo = voucher.VoucherNo;
            PostedAtUtc = voucher.PostedAtUtc;
            _rowVersion = voucher.RowVersion;
            OnPropertyChanged(nameof(CanReverse));
            Evidence.BindRecord(
                "Voucher",
                voucher.Id,
                T(Key("EvidenceRecordDisplay"), VoucherIdentityDisplay));

            Lines.Clear();
            foreach (var line in voucher.Lines.OrderBy(line => line.LineNo))
            {
                Lines.Add(new VoucherAllocationLineViewModel(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo,
                    LineChanged,
                    ResolveAccount,
                    ResolveParty));
            }

            if (!IsFinalized && Lines.Count == 0)
            {
                Lines.Add(NewLine(1));
            }

            IsDirty = false;
            HasConcurrencyConflict = false;
            PendingCommandId = null;
            RefreshLineLookupLabels();
            NotifyAllocationTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void ApplyPostOutcome(VoucherPostResponse posted)
    {
        _suppressDirty = true;
        try
        {
            VoucherId = posted.VoucherId;
            VoucherNo = posted.VoucherNo;
            Status = posted.Status;
            Amount = posted.Amount;
            JournalEntryId = posted.JournalEntryId;
            JournalNo = posted.JournalNo;
            PostingDate = posted.PostingDate.ToDateTime(TimeOnly.MinValue);
            PostedAtUtc = posted.PostedAtUtc;
            ReversalPostingDate = DateTime.Today;
            ReversalReason = string.Empty;
            ReversalJournalEntryId = null;
            ReversalJournalNo = null;
            ReversedAtUtc = null;
            _rowVersion = posted.RowVersion;
            Evidence.BindRecord(
                "Voucher",
                posted.VoucherId,
                T(Key("EvidenceRecordDisplay"), VoucherIdentityDisplay));
            IsDirty = false;
            HasConcurrencyConflict = false;
            NotifyAllocationTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void ApplyReversalOutcome(VoucherReversalResponse reversed)
    {
        _suppressDirty = true;
        try
        {
            VoucherId = reversed.VoucherId;
            VoucherNo = reversed.VoucherNo;
            Status = reversed.Status;
            Amount = reversed.Amount;
            JournalEntryId = reversed.OriginalJournalEntryId;
            JournalNo = reversed.VoucherNo;
            ReversalPostingDate = reversed.PostingDate.ToDateTime(TimeOnly.MinValue);
            ReversalReason = reversed.Reason;
            ReversalJournalEntryId = reversed.ReversalJournalEntryId;
            ReversalJournalNo = reversed.ReversalJournalNo;
            ReversedAtUtc = reversed.ReversedAtUtc;
            _rowVersion = reversed.RowVersion;
            Evidence.BindRecord(
                "Voucher",
                reversed.VoucherId,
                T(Key("EvidenceRecordDisplay"), VoucherIdentityDisplay));
            IsDirty = false;
            HasConcurrencyConflict = false;
            NotifyAllocationTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void ResetLocalDraft()
    {
        _suppressDirty = true;
        try
        {
            VoucherId = null;
            VoucherNo = null;
            VoucherDate = DateTime.Today;
            PostingDate = DateTime.Today;
            CashBankAccountId = null;
            PrimaryPartyId = null;
            CounterpartyName = null;
            ReferenceNo = null;
            PaymentMethod = "BankTransfer";
            Description = string.Empty;
            Amount = 0m;
            Status = "Draft";
            JournalEntryId = null;
            JournalNo = null;
            PostedAtUtc = null;
            ReversalPostingDate = DateTime.Today;
            ReversalReason = string.Empty;
            ReversalJournalEntryId = null;
            ReversalJournalNo = null;
            ReversedAtUtc = null;
            _rowVersion = null;
            Evidence.BindRecord("Voucher", null, T(Key("EvidenceRecordLabel")));
            Lines.Clear();
            Lines.Add(NewLine(1));
            SelectedLine = Lines[0];
            IsDirty = false;
            HasConcurrencyConflict = false;
            PendingCommandId = null;
            ClearServerProblem();
            SetStatus(Key("NewDraft"));
            NotifyAllocationTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    protected override void OnCultureChanged()
    {
        RaiseLocalized(
            nameof(AllocationStatus),
            nameof(OfficialNumberDisplay),
            nameof(VoucherIdentityDisplay),
            nameof(JournalDisplay),
            nameof(ReversalJournalDisplay),
            nameof(PendingCommandDisplay),
            nameof(PaymentMethods));
        Evidence.BindRecord(
            "Voucher",
            VoucherId,
            VoucherId.HasValue
                ? T(Key("EvidenceRecordDisplay"), VoucherIdentityDisplay)
                : T(Key("EvidenceRecordLabel")));
    }

    private VoucherAllocationLineViewModel NewLine(int lineNo) =>
        new(
            lineNo,
            null,
            null,
            0m,
            null,
            null,
            LineChanged,
            ResolveAccount,
            ResolveParty);

    private void LineChanged(VoucherAllocationLineViewModel line)
    {
        if (_suppressDirty)
        {
            return;
        }

        MarkDirty();
        NotifyAllocationTotals();
    }

    private void MarkDirty()
    {
        if (!_suppressDirty &&
            string.Equals(Status, "Draft", StringComparison.Ordinal))
        {
            IsDirty = true;
        }
    }

    private bool SetEditableProperty<T>(
        ref T field,
        T value,
        [CallerMemberName] string? propertyName = null)
    {
        if (!SetProperty(ref field, value, propertyName))
        {
            return false;
        }

        MarkDirty();
        return true;
    }

    private void RenumberLines()
    {
        _suppressDirty = true;
        try
        {
            for (var index = 0; index < Lines.Count; index++)
            {
                Lines[index].LineNo = index + 1;
            }
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private void NotifyAllocationTotals()
    {
        OnPropertyChanged(nameof(TotalAllocated));
        OnPropertyChanged(nameof(AllocationDifference));
        OnPropertyChanged(nameof(IsAllocated));
        OnPropertyChanged(nameof(AllocationStatus));
        OnPropertyChanged(nameof(CanPost));
    }

    private void RefreshLineLookupLabels()
    {
        foreach (var line in Lines)
        {
            line.RefreshLookupLabels();
        }
    }

    private VoucherAccountLookupItem? ResolveAccount(long? accountId) =>
        accountId is { } id && _allAccounts.TryGetValue(id, out var account)
            ? account
            : null;

    private VoucherPartyLookupItem? ResolveParty(long? partyId) =>
        partyId is { } id && _allParties.TryGetValue(id, out var party)
            ? party
            : null;

    private void ClearServerProblem()
    {
        LastProblemCode = null;
        LastCorrelationId = null;
    }

    private static bool HasCurrencyScale(decimal value) =>
        value == decimal.Round(value, 3, MidpointRounding.ToEven);

    private static bool IsPartyRoleAllowed(string role, string partyType) =>
        role switch
        {
            "None" => true,
            "AnyParty" => true,
            "CustomerOrBoth" => partyType is "Customer" or "Both",
            "SupplierOrBoth" => partyType is "Supplier" or "Both",
            _ => false
        };

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}

public sealed class VoucherAllocationLineViewModel : ObservableObject
{
    private readonly Action<VoucherAllocationLineViewModel> _changed;
    private readonly Func<long?, VoucherAccountLookupItem?> _accountResolver;
    private readonly Func<long?, VoucherPartyLookupItem?> _partyResolver;

    private int _lineNo;
    private long? _accountId;
    private long? _partyId;
    private decimal _amount;
    private string? _description;
    private string? _referenceNo;
    private string _accountDisplay = string.Empty;
    private string _partyDisplay = string.Empty;
    private bool _partyRequired;

    public VoucherAllocationLineViewModel(
        int lineNo,
        long? accountId,
        long? partyId,
        decimal amount,
        string? description,
        string? referenceNo,
        Action<VoucherAllocationLineViewModel> changed,
        Func<long?, VoucherAccountLookupItem?> accountResolver,
        Func<long?, VoucherPartyLookupItem?> partyResolver)
    {
        _lineNo = lineNo;
        _accountId = accountId;
        _partyId = partyId;
        _amount = amount;
        _description = description;
        _referenceNo = referenceNo;
        _changed = changed;
        _accountResolver = accountResolver;
        _partyResolver = partyResolver;
        RefreshLookupLabels();
    }

    public int LineNo
    {
        get => _lineNo;
        set => SetProperty(ref _lineNo, value);
    }

    public long? AccountId
    {
        get => _accountId;
        set
        {
            if (SetProperty(ref _accountId, value))
            {
                RefreshLookupLabels();
                _changed(this);
            }
        }
    }

    public long? PartyId
    {
        get => _partyId;
        set
        {
            if (SetProperty(ref _partyId, value))
            {
                RefreshLookupLabels();
                _changed(this);
            }
        }
    }

    public decimal Amount
    {
        get => _amount;
        set
        {
            if (SetProperty(ref _amount, value))
            {
                _changed(this);
            }
        }
    }

    public string? Description
    {
        get => _description;
        set
        {
            if (SetProperty(ref _description, value))
            {
                _changed(this);
            }
        }
    }

    public string? ReferenceNo
    {
        get => _referenceNo;
        set
        {
            if (SetProperty(ref _referenceNo, value))
            {
                _changed(this);
            }
        }
    }

    public string AccountDisplay
    {
        get => _accountDisplay;
        private set => SetProperty(ref _accountDisplay, value);
    }

    public string PartyDisplay
    {
        get => _partyDisplay;
        private set => SetProperty(ref _partyDisplay, value);
    }

    public bool PartyRequired
    {
        get => _partyRequired;
        private set => SetProperty(ref _partyRequired, value);
    }

    public void RefreshLookupLabels()
    {
        var account = _accountResolver(AccountId);
        AccountDisplay = account?.DisplayName ?? (AccountId is { } id ? $"Account #{id}" : string.Empty);
        PartyRequired = account?.RequiresParty ?? false;

        var party = _partyResolver(PartyId);
        PartyDisplay = party?.DisplayName ?? (PartyId is { } partyId ? $"Party #{partyId}" : string.Empty);
    }
}

public sealed record VoucherAccountLookupItem(
    long Id,
    string DisplayName,
    bool IsPostingAccount,
    bool IsActive,
    bool IsCashOrBank,
    bool RequiresParty,
    string PartyRoleRequirement)
{
    public static VoucherAccountLookupItem FromContract(AccountResponse account) =>
        new(
            account.Id,
            string.IsNullOrWhiteSpace(account.NameAr)
                ? $"{account.Code} — {account.NameEn}"
                : $"{account.Code} — {account.NameEn} / {account.NameAr}",
            account.IsPostingAccount,
            account.IsActive,
            account.IsCashAccount || account.IsBankAccount,
            account.RequiresParty,
            account.PartyRoleRequirement);
}

public sealed record VoucherPartyLookupItem(
    long Id,
    string DisplayName,
    string PartyType,
    bool IsActive)
{
    public bool IsCustomer => PartyType is "Customer" or "Both";

    public bool IsSupplier => PartyType is "Supplier" or "Both";

    public static VoucherPartyLookupItem FromContract(PartyResponse party) =>
        new(
            party.Id,
            string.IsNullOrWhiteSpace(party.NameAr)
                ? $"{party.PartyCode} — {party.NameEn}"
                : $"{party.PartyCode} — {party.NameEn} / {party.NameAr}",
            party.PartyType,
            party.IsActive);
}
