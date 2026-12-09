using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ReceiptWorkspaceViewModel : ObservableObject
{
    private const int LookupPageSize = 500;

    private readonly IReceiptsApiClient _receiptsApiClient;
    private readonly IAccountsApiClient _accountsApiClient;
    private readonly IPartiesApiClient _partiesApiClient;
    private readonly Dictionary<long, ReceiptAccountLookupItem> _allAccounts = [];
    private readonly Dictionary<long, ReceiptPartyLookupItem> _allParties = [];

    private ReceiptAllocationLineViewModel? _selectedLine;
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
    private string _statusMessage = "New Receipt Draft";
    private bool _isBusy;
    private bool _isDirty;
    private bool _hasConcurrencyConflict;
    private Guid? _pendingCommandId;
    private string? _lastProblemCode;
    private string? _lastCorrelationId;
    private bool _suppressDirty;

    public ReceiptWorkspaceViewModel(
        IReceiptsApiClient receiptsApiClient,
        IAccountsApiClient accountsApiClient,
        IPartiesApiClient partiesApiClient,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null)
    {
        _receiptsApiClient = receiptsApiClient;
        _accountsApiClient = accountsApiClient;
        _partiesApiClient = partiesApiClient;
        Evidence = new DocumentEvidencePanelViewModel(documentEvidenceApiClient);
        ResetLocalDraft();
    }

    public IReadOnlyList<string> PaymentMethods { get; } =
        ["Cash", "BankTransfer", "Cheque", "Other"];

    public ObservableCollection<ReceiptAccountLookupItem> CashBankAccounts { get; } = [];

    public ObservableCollection<ReceiptAccountLookupItem> CounterpartAccounts { get; } = [];

    public ObservableCollection<ReceiptPartyLookupItem> CustomerParties { get; } = [];

    public ObservableCollection<ReceiptPartyLookupItem> ActiveParties { get; } = [];

    public ObservableCollection<ReceiptAllocationLineViewModel> Lines { get; } = [];

    public DocumentEvidencePanelViewModel Evidence { get; }

    public ReceiptAllocationLineViewModel? SelectedLine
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

    public string StatusMessage
    {
        get => _statusMessage;
        private set => SetProperty(ref _statusMessage, value);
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

    public string AllocationStatus =>
        AllocationDifference == 0m
            ? $"Allocated {TotalAllocated.ToString("N3", CultureInfo.CurrentCulture)} JOD"
            : $"Allocation difference {AllocationDifference.ToString("N3", CultureInfo.CurrentCulture)} JOD";

    public string OfficialNumberDisplay =>
        string.IsNullOrWhiteSpace(VoucherNo)
            ? "No official number"
            : VoucherNo;

    public string VoucherIdentityDisplay =>
        !string.IsNullOrWhiteSpace(VoucherNo)
            ? VoucherNo
            : VoucherId is { } id
                ? $"Draft #{id.ToString(CultureInfo.InvariantCulture)}"
                : "New Receipt Draft";

    public string JournalDisplay =>
        string.IsNullOrWhiteSpace(JournalNo)
            ? "Not posted"
            : JournalNo;

    public string ReversalJournalDisplay =>
        string.IsNullOrWhiteSpace(ReversalJournalNo)
            ? "Not reversed"
            : ReversalJournalNo;

    public string PendingCommandDisplay =>
        PendingCommandId is { } commandId
            ? $"Command ID: {commandId}"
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
                StatusMessage = VoucherId.HasValue ? StatusMessage : "New Receipt Draft";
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
                StatusMessage = "Cash/Bank, Account and Party lookups refreshed.";
            });

    public void NewDraft()
    {
        if (IsBusy)
        {
            return;
        }

        ResetLocalDraft();
    }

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
            StatusMessage = string.Join(" ", issues);
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                var lines = BuildLineRequests();

                VoucherResponse saved;
                if (VoucherId is null)
                {
                    saved = await _receiptsApiClient.CreateDraftAsync(
                        new CreateReceiptDraftRequest(
                            DateOnly.FromDateTime(VoucherDate),
                            DateOnly.FromDateTime(PostingDate),
                            CashBankAccountId.GetValueOrDefault(),
                            PrimaryPartyId,
                            NormalizeOptional(CounterpartyName),
                            NormalizeOptional(ReferenceNo),
                            PaymentMethod,
                            Description.Trim(),
                            lines),
                        cancellationToken);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(_rowVersion))
                    {
                        throw new InvalidOperationException("The Receipt Draft has no rowversion.");
                    }

                    saved = await _receiptsApiClient.ReplaceDraftAsync(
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
                StatusMessage = $"Saved {VoucherIdentityDisplay}.";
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
            StatusMessage = "The Draft rowversion is unavailable; create a new Receipt Draft.";
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                await _receiptsApiClient.DiscardDraftAsync(
                    VoucherId.Value,
                    new VoucherDraftDiscardRequest(_rowVersion),
                    cancellationToken);
                ResetLocalDraft();
                StatusMessage = "Receipt Draft discarded.";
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
            StatusMessage = "Save the Receipt Draft before posting.";
            return;
        }

        if (IsDirty)
        {
            StatusMessage = "Save the latest Receipt Draft changes before posting.";
            return;
        }

        var issues = ValidateLocalPosting();
        if (issues.Count > 0)
        {
            StatusMessage = string.Join(" ", issues);
            return;
        }

        IsBusy = true;
        ClearServerProblem();
        HasConcurrencyConflict = false;
        var commandId = Guid.NewGuid();
        PendingCommandId = commandId;

        try
        {
            var posted = await _receiptsApiClient.PostAsync(
                VoucherId.Value,
                new PostVoucherRequest(commandId, _rowVersion),
                cancellationToken);
            ApplyPostOutcome(posted);
            await Evidence.RefreshAsync(cancellationToken);
            PendingCommandId = null;
            StatusMessage =
                $"Posted {OfficialNumberDisplay}. Journal {JournalDisplay} is the canonical accounting entry.";
        }
        catch (ReceiptApiException exception)
        {
            PendingCommandId = null;
            HandleApiException(exception);
        }
        catch (ReceiptOutcomeUnknownException exception)
        {
            PendingCommandId = exception.CommandId;
            StatusMessage =
                $"Posting status unknown. Do not create a new command or post again manually. {PendingCommandDisplay}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage =
                $"Posting status unknown because the request was interrupted. {PendingCommandDisplay}";
        }
        catch (Exception exception)
        {
            PendingCommandId = null;
            StatusMessage = $"Receipt posting could not be completed: {exception.Message}";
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
            StatusMessage = "Only a Posted Receipt with a current rowversion can be reversed.";
            return;
        }

        var reason = ReversalReason.Trim();
        if (reason.Length == 0)
        {
            StatusMessage = "Enter a reversal reason.";
            return;
        }

        if (reason.Length > 500)
        {
            StatusMessage = "Reversal reason must not exceed 500 characters.";
            return;
        }

        IsBusy = true;
        ClearServerProblem();
        HasConcurrencyConflict = false;
        var commandId = Guid.NewGuid();
        PendingCommandId = commandId;

        try
        {
            var reversed = await _receiptsApiClient.ReverseAsync(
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
            StatusMessage =
                $"Reversed {OfficialNumberDisplay} with {ReversalJournalDisplay}. The original Receipt and Journal remain immutable.";
        }
        catch (ReceiptApiException exception)
        {
            PendingCommandId = null;
            HandleApiException(exception);
        }
        catch (ReceiptOutcomeUnknownException exception)
        {
            PendingCommandId = exception.CommandId;
            StatusMessage =
                $"Reversal status unknown. Do not create a new reversal command manually. {PendingCommandDisplay}";
        }
        catch (OperationCanceledException)
        {
            StatusMessage =
                $"Reversal status unknown because the request was interrupted. {PendingCommandDisplay}";
        }
        catch (Exception exception)
        {
            PendingCommandId = null;
            StatusMessage = $"Receipt reversal could not be completed: {exception.Message}";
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

        StatusMessage =
            "Your local Receipt Draft changes remain visible. No silent merge was applied. Review them before saving as a new Draft.";
    }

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
        catch (ReceiptApiException exception)
        {
            HandleApiException(exception);
        }
        catch (HttpRequestException)
        {
            StatusMessage = "The LedgerFlow server is unavailable.";
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            StatusMessage = $"Receipt operation failed: {exception.Message}";
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void HandleApiException(ReceiptApiException exception)
    {
        LastProblemCode = exception.ProblemCode;
        LastCorrelationId = exception.CorrelationId;

        switch (exception.ProblemCode)
        {
            case "CONCURRENCY_CONFLICT":
                HasConcurrencyConflict = true;
                StatusMessage =
                    "This Receipt Draft changed in another session. Your local changes were not applied.";
                break;
            case "PERIOD_LOCKED":
                StatusMessage =
                    "Cannot post: the Receipt posting date belongs to a locked accounting period.";
                break;
            case "PERMISSION_DENIED":
                StatusMessage =
                    "Permission denied. The server did not authorize this Receipt action.";
                break;
            case "CASH_BANK_ACCOUNT_INVALID":
                StatusMessage =
                    "Select an active posting Cash or Bank account.";
                break;
            case "ACCOUNT_PARTY_REQUIRED":
                StatusMessage =
                    "A counterpart Account requires a Party on its allocation line.";
                break;
            case "VOUCHER_ALREADY_POSTED":
                StatusMessage =
                    "This Receipt is already Posted and cannot be edited or discarded.";
                break;
            case "VOUCHER_ALREADY_REVERSED":
                StatusMessage =
                    "This Receipt is already Reversed; the original financial history remains read-only.";
                break;
            case "VOUCHER_NOT_POSTED":
                StatusMessage =
                    "Only a Posted Receipt can be reversed.";
                break;
            case "VOUCHER_REVERSAL_SOURCE_INVALID":
                StatusMessage =
                    "The Receipt cannot be reversed because its canonical Journal linkage is inconsistent.";
                break;
            case "COMMAND_ID_REUSE_MISMATCH":
                StatusMessage =
                    "The posting CommandId was reused with different material and was rejected.";
                break;
            default:
                StatusMessage =
                    $"Server rejected the Receipt operation ({(int)exception.StatusCode}).";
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
                _allAccounts[account.Id] = ReceiptAccountLookupItem.FromContract(account);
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
                _allParties[party.Id] = ReceiptPartyLookupItem.FromContract(party);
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
            var item = ReceiptAccountLookupItem.FromContract(account);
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

        CustomerParties.Clear();
        ActiveParties.Clear();
        foreach (var party in parties.Items.Where(party => party.IsActive))
        {
            var item = ReceiptPartyLookupItem.FromContract(party);
            ActiveParties.Add(item);
            if (item.IsCustomer)
            {
                CustomerParties.Add(item);
            }
        }

        RefreshLineLookupLabels();
    }

    private List<string> ValidateLocalDraft()
    {
        var issues = new List<string>();

        if (CashBankAccountId is not { } cashBankId)
        {
            issues.Add("Select a Cash/Bank account.");
        }
        else if (!_allAccounts.TryGetValue(cashBankId, out var cashBank) ||
                 !cashBank.IsActive ||
                 !cashBank.IsPostingAccount ||
                 !cashBank.IsCashOrBank)
        {
            issues.Add("Select an active posting Cash/Bank account.");
        }

        if (!PaymentMethods.Contains(PaymentMethod, StringComparer.Ordinal))
        {
            issues.Add("Select a valid Payment Method.");
        }

        if (Amount <= 0m)
        {
            issues.Add("Receipt Amount must be greater than zero.");
        }
        else if (!HasCurrencyScale(Amount))
        {
            issues.Add("Receipt Amount allows at most three decimals.");
        }

        if (AllocationDifference != 0m)
        {
            issues.Add(
                $"Allocation lines must equal Receipt Amount; difference is {AllocationDifference.ToString("N3", CultureInfo.CurrentCulture)} JOD.");
        }

        if ((CounterpartyName?.Trim().Length ?? 0) > 200)
        {
            issues.Add("Received From must not exceed 200 characters.");
        }

        if ((ReferenceNo?.Trim().Length ?? 0) > 100)
        {
            issues.Add("Reference must not exceed 100 characters.");
        }

        if (Description.Trim().Length > 1000)
        {
            issues.Add("Description must not exceed 1000 characters.");
        }

        if (PrimaryPartyId is { } primaryPartyId)
        {
            if (!_allParties.TryGetValue(primaryPartyId, out var primaryParty) ||
                !primaryParty.IsActive ||
                !primaryParty.IsCustomer)
            {
                issues.Add("Primary Party must be an active Customer or Both.");
            }
        }

        var lines = EffectiveLines();
        if (lines.Count == 0)
        {
            issues.Add("Add at least one counterpart allocation line.");
        }

        foreach (var line in lines)
        {
            if (line.AccountId is not { } accountId)
            {
                issues.Add($"Line {line.LineNo}: select an Account.");
                continue;
            }

            if (!_allAccounts.TryGetValue(accountId, out var account) ||
                !account.IsActive ||
                !account.IsPostingAccount)
            {
                issues.Add($"Line {line.LineNo}: select an active posting Account.");
                continue;
            }

            if (line.Amount <= 0m)
            {
                issues.Add($"Line {line.LineNo}: Amount must be greater than zero.");
            }
            else if (!HasCurrencyScale(line.Amount))
            {
                issues.Add($"Line {line.LineNo}: JOD Amount allows at most three decimals.");
            }

            if (line.PartyRequired && line.PartyId is null)
            {
                issues.Add($"Line {line.LineNo}: the selected Account requires a Party.");
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!_allParties.TryGetValue(partyId, out var party) || !party.IsActive)
            {
                issues.Add($"Line {line.LineNo}: select an active Party.");
                continue;
            }

            if (!IsPartyRoleAllowed(account.PartyRoleRequirement, party.PartyType))
            {
                issues.Add($"Line {line.LineNo}: Party type is incompatible with the selected Account.");
            }
        }

        return issues;
    }

    private List<string> ValidateLocalPosting()
    {
        var issues = ValidateLocalDraft();
        if (VoucherId is null || string.IsNullOrWhiteSpace(_rowVersion))
        {
            issues.Add("Save the Receipt Draft before posting.");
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

    private List<ReceiptAllocationLineViewModel> EffectiveLines() =>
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
            Evidence.BindRecord(
                "Voucher",
                voucher.Id,
                $"Receipt {VoucherIdentityDisplay}");

            Lines.Clear();
            foreach (var line in voucher.Lines.OrderBy(line => line.LineNo))
            {
                Lines.Add(new ReceiptAllocationLineViewModel(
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
                $"Receipt {VoucherIdentityDisplay}");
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
                $"Receipt {VoucherIdentityDisplay}");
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
            Evidence.BindRecord("Voucher", null, "Receipt");
            Lines.Clear();
            Lines.Add(NewLine(1));
            SelectedLine = Lines[0];
            IsDirty = false;
            HasConcurrencyConflict = false;
            PendingCommandId = null;
            ClearServerProblem();
            StatusMessage = "New Receipt Draft";
            NotifyAllocationTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }

    private ReceiptAllocationLineViewModel NewLine(int lineNo) =>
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

    private void LineChanged(ReceiptAllocationLineViewModel line)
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

    private ReceiptAccountLookupItem? ResolveAccount(long? accountId) =>
        accountId is { } id && _allAccounts.TryGetValue(id, out var account)
            ? account
            : null;

    private ReceiptPartyLookupItem? ResolveParty(long? partyId) =>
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

public sealed class ReceiptAllocationLineViewModel : ObservableObject
{
    private readonly Action<ReceiptAllocationLineViewModel> _changed;
    private readonly Func<long?, ReceiptAccountLookupItem?> _accountResolver;
    private readonly Func<long?, ReceiptPartyLookupItem?> _partyResolver;

    private int _lineNo;
    private long? _accountId;
    private long? _partyId;
    private decimal _amount;
    private string? _description;
    private string? _referenceNo;
    private string _accountDisplay = string.Empty;
    private string _partyDisplay = string.Empty;
    private bool _partyRequired;

    public ReceiptAllocationLineViewModel(
        int lineNo,
        long? accountId,
        long? partyId,
        decimal amount,
        string? description,
        string? referenceNo,
        Action<ReceiptAllocationLineViewModel> changed,
        Func<long?, ReceiptAccountLookupItem?> accountResolver,
        Func<long?, ReceiptPartyLookupItem?> partyResolver)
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

public sealed record ReceiptAccountLookupItem(
    long Id,
    string DisplayName,
    bool IsPostingAccount,
    bool IsActive,
    bool IsCashOrBank,
    bool RequiresParty,
    string PartyRoleRequirement)
{
    public static ReceiptAccountLookupItem FromContract(AccountResponse account) =>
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

public sealed record ReceiptPartyLookupItem(
    long Id,
    string DisplayName,
    string PartyType,
    bool IsActive)
{
    public bool IsCustomer => PartyType is "Customer" or "Both";

    public static ReceiptPartyLookupItem FromContract(PartyResponse party) =>
        new(
            party.Id,
            string.IsNullOrWhiteSpace(party.NameAr)
                ? $"{party.PartyCode} — {party.NameEn}"
                : $"{party.PartyCode} — {party.NameEn} / {party.NameAr}",
            party.PartyType,
            party.IsActive);
}
