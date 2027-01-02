using System.Collections.ObjectModel;
using System.Globalization;
using System.Net.Http;
using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class JournalWorkspaceViewModel : LocalizedViewModelBase
{
    private const int LookupPageSize = 500;

    private readonly IJournalsApiClient _journalsApiClient;
    private readonly IAccountsApiClient _accountsApiClient;
    private readonly IPartiesApiClient _partiesApiClient;
    private readonly IOrganizationalDimensionsApiClient? _dimensionsApiClient;
    private readonly Dictionary<long, AccountLookupItem> _allAccounts = [];
    private readonly Dictionary<long, PartyLookupItem> _allParties = [];

    private JournalLineEditorViewModel? _selectedLine;
    private long? _journalId;
    private string? _journalNo;
    private string _journalType = "General";
    private DateTime _documentDate = DateTime.Today;
    private DateTime _postingDate = DateTime.Today;
    private string? _referenceNo;
    private string _description = string.Empty;
    private string _status = "Draft";
    private string? _rowVersion;
    private DateTime? _postedAtUtc;
    private string _reversalDateText = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _reversalReason = string.Empty;
    private string? _reversalJournalNo;
    private bool _isBusy;
    private bool _isDirty;
    private bool _hasConcurrencyConflict;
    private Guid? _pendingCommandId;
    private string? _lastProblemCode;
    private string? _lastCorrelationId;
    private bool _suppressDirty;

    public JournalWorkspaceViewModel(
        IJournalsApiClient journalsApiClient,
        IAccountsApiClient accountsApiClient,
        IPartiesApiClient partiesApiClient,
        IOrganizationalDimensionsApiClient? dimensionsApiClient = null,
        IDocumentEvidenceApiClient? documentEvidenceApiClient = null,
        LocalizationService? localizationService = null)
        : base(localizationService, "JournalNewDraft")
    {
        _journalsApiClient = journalsApiClient;
        _accountsApiClient = accountsApiClient;
        _partiesApiClient = partiesApiClient;
        _dimensionsApiClient = dimensionsApiClient;
        Evidence = new DocumentEvidencePanelViewModel(documentEvidenceApiClient, Localization);
        ReverseCommand = new AsyncRelayCommand(ReverseAsync, () => CanReverse);
        ResetLocalDraft();
    }

    public IAsyncRelayCommand ReverseCommand { get; }

    public IReadOnlyList<LocalizedOption> JournalTypes =>
        [new("General", T("OptionJournalTypeGeneral"))];

    public ObservableCollection<AccountLookupItem> EligibleAccounts { get; } = [];

    public ObservableCollection<PartyLookupItem> ActiveParties { get; } = [];
    public ObservableCollection<DimensionLookupItem> CostCenters { get; } = [];
    public ObservableCollection<DimensionLookupItem> Departments { get; } = [];
    public ObservableCollection<DimensionLookupItem> Branches { get; } = [];
    public ObservableCollection<DimensionLookupItem> Projects { get; } = [];
    public ObservableCollection<DimensionLookupItem> ProfitCenters { get; } = [];

    public ObservableCollection<JournalLineEditorViewModel> Lines { get; } = [];

    public DocumentEvidencePanelViewModel Evidence { get; }

    public JournalLineEditorViewModel? SelectedLine
    {
        get => _selectedLine;
        set => SetProperty(ref _selectedLine, value);
    }

    public long? JournalId
    {
        get => _journalId;
        private set
        {
            if (SetProperty(ref _journalId, value))
            {
                OnPropertyChanged(nameof(JournalIdentityDisplay));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
                ReverseCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public string? JournalNo
    {
        get => _journalNo;
        private set
        {
            if (SetProperty(ref _journalNo, value))
            {
                OnPropertyChanged(nameof(OfficialNumberDisplay));
                OnPropertyChanged(nameof(JournalIdentityDisplay));
            }
        }
    }

    public string JournalType
    {
        get => _journalType;
        set => SetEditableProperty(ref _journalType, value);
    }

    public DateTime DocumentDate
    {
        get => _documentDate;
        set => SetEditableProperty(ref _documentDate, value.Date);
    }

    public DateTime PostingDate
    {
        get => _postingDate;
        set => SetEditableProperty(ref _postingDate, value.Date);
    }

    public string? ReferenceNo
    {
        get => _referenceNo;
        set => SetEditableProperty(ref _referenceNo, value);
    }

    public string Description
    {
        get => _description;
        set => SetEditableProperty(ref _description, value ?? string.Empty);
    }

    public string Status
    {
        get => _status;
        private set
        {
            if (SetProperty(ref _status, value))
            {
                OnPropertyChanged(nameof(IsPosted));
                OnPropertyChanged(nameof(IsEditable));
                OnPropertyChanged(nameof(CanSave));
                OnPropertyChanged(nameof(CanPost));
                OnPropertyChanged(nameof(CanReverse));
                ReverseCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public DateTime? PostedAtUtc
    {
        get => _postedAtUtc;
        private set => SetProperty(ref _postedAtUtc, value);
    }

    public string ReversalDateText
    {
        get => _reversalDateText;
        set => SetProperty(ref _reversalDateText, value ?? string.Empty);
    }

    public string ReversalReason
    {
        get => _reversalReason;
        set => SetProperty(ref _reversalReason, value ?? string.Empty);
    }

    public string? ReversalJournalNo
    {
        get => _reversalJournalNo;
        private set => SetProperty(ref _reversalJournalNo, value);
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
                ReverseCommand.NotifyCanExecuteChanged();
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

    public bool IsEditable => !IsPosted && !IsBusy;

    public bool CanSave => IsEditable;

    public bool CanReverse => IsPosted && !IsBusy && JournalId.HasValue;

    public bool CanPost =>
        IsEditable &&
        JournalId.HasValue &&
        !IsDirty &&
        IsBalanced &&
        EffectiveLines().Count >= 2;

    public decimal TotalDebit => Lines.Sum(line => line.Debit);

    public decimal TotalCredit => Lines.Sum(line => line.Credit);

    public decimal Difference => TotalDebit - TotalCredit;

    public bool IsBalanced => Difference == 0m;

    public string BalanceStatus =>
        IsBalanced
            ? T("JournalBalanced", Localization.FormatNumber(TotalDebit))
            : T("JournalUnbalanced", Localization.FormatNumber(Difference));

    public string OfficialNumberDisplay =>
        string.IsNullOrWhiteSpace(JournalNo)
            ? T("CommonNoOfficialNumber")
            : JournalNo;

    public string JournalIdentityDisplay =>
        !string.IsNullOrWhiteSpace(JournalNo)
            ? JournalNo
            : JournalId is { } id
                ? T("CommonDraftNumber", id.ToString(CultureInfo.InvariantCulture))
                : T("JournalNewDraft");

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
                if (!JournalId.HasValue)
                {
                    SetStatus("JournalNewDraft");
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
                SetStatus("JournalLookupsRefreshed");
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
        NotifyTotals();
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
        NotifyTotals();
    }

    public async Task LoadAsync(
        long journalId,
        CancellationToken cancellationToken = default) =>
        await ExecuteAsync(
            async () =>
            {
                var journal = await _journalsApiClient.GetAsync(journalId, cancellationToken);
                ApplyJournal(journal);
                await Evidence.RefreshAsync(cancellationToken);
                SetStatus(
                    IsPosted ? "JournalLoadedPosted" : "JournalLoaded",
                    IsPosted ? OfficialNumberDisplay : JournalIdentityDisplay);
            });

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
                var lineRequests = BuildLineRequests();

                JournalResponse saved;
                if (JournalId is null)
                {
                    saved = await _journalsApiClient.CreateDraftAsync(
                        new CreateJournalDraftRequest(
                            JournalType,
                            DateOnly.FromDateTime(DocumentDate),
                            DateOnly.FromDateTime(PostingDate),
                            ReferenceNo,
                            Description,
                            lineRequests),
                        cancellationToken);
                }
                else
                {
                    if (string.IsNullOrWhiteSpace(_rowVersion))
                    {
                        throw new InvalidOperationException(T("JournalDraftRowVersionMissing"));
                    }

                    saved = await _journalsApiClient.ReplaceDraftAsync(
                        JournalId.Value,
                        new ReplaceJournalDraftRequest(
                            JournalType,
                            DateOnly.FromDateTime(DocumentDate),
                            DateOnly.FromDateTime(PostingDate),
                            ReferenceNo,
                            Description,
                            lineRequests,
                            _rowVersion),
                        cancellationToken);
                }

                ApplyJournal(saved);
                await Evidence.RefreshAsync(cancellationToken);
                SetStatus("JournalSaved", JournalIdentityDisplay);
            });
    }

    public async Task DiscardAsync(CancellationToken cancellationToken = default)
    {
        if (IsPosted || IsBusy)
        {
            return;
        }

        if (JournalId is null)
        {
            ResetLocalDraft();
            return;
        }

        if (string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus("JournalReloadBeforeDiscard");
            return;
        }

        await ExecuteAsync(
            async () =>
            {
                await _journalsApiClient.DiscardDraftAsync(
                    JournalId.Value,
                    new JournalDraftDiscardRequest(_rowVersion),
                    cancellationToken);
                ResetLocalDraft();
                SetStatus("JournalDraftDiscarded");
            });
    }

    public async Task SubmitForApprovalAsync(
        CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (JournalId is null || string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus("JournalSaveBeforeApproval");
            return;
        }

        if (IsDirty)
        {
            SetStatus("JournalSaveLatestBeforeApproval");
            return;
        }

        var issues = ValidateLocalDraft();
        if (issues.Count > 0)
        {
            SetStatus("CommonMessage", string.Join(" ", issues));
            return;
        }

        await ExecuteAsync(async () =>
        {
            var workflow = await _journalsApiClient.SubmitForApprovalAsync(
                JournalId.Value,
                new SubmitJournalApprovalRequest(_rowVersion),
                cancellationToken);
            SetStatus(
                "JournalSubmittedApproval",
                JournalIdentityDisplay,
                workflow.Id,
                workflow.State);
        });
    }

    public async Task PostAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (JournalId is null || string.IsNullOrWhiteSpace(_rowVersion))
        {
            SetStatus("JournalSaveBeforePosting");
            return;
        }

        if (IsDirty)
        {
            SetStatus("JournalSaveLatestBeforePosting");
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
            await _journalsApiClient.PostAsync(
                JournalId.Value,
                new PostJournalRequest(commandId, _rowVersion),
                cancellationToken);

            var posted = await _journalsApiClient.GetAsync(
                JournalId.Value,
                cancellationToken);
            ApplyJournal(posted);
            await Evidence.RefreshAsync(cancellationToken);
            PendingCommandId = null;
            SetStatus("JournalPosted", OfficialNumberDisplay);
        }
        catch (JournalApiException exception)
        {
            PendingCommandId = null;
            HandleApiException(exception);
        }
        catch (HttpRequestException)
        {
            SetStatus("JournalPostingUnknown", PendingCommandDisplay);
        }
        catch (OperationCanceledException)
        {
            SetStatus("JournalPostingInterrupted", PendingCommandDisplay);
        }
        catch (Exception)
        {
            PendingCommandId = null;
            SetStatus("JournalPostingFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    public async Task ReloadLatestAsync(CancellationToken cancellationToken = default)
    {
        if (JournalId is not { } journalId)
        {
            return;
        }

        await LoadAsync(journalId, cancellationToken);
    }

    public async Task ReverseAsync(CancellationToken cancellationToken = default)
    {
        if (IsBusy)
        {
            return;
        }

        if (!IsPosted || JournalId is null)
        {
            SetStatus("JnlRevRequiresPosted");
            return;
        }

        if (!TryParseDate(ReversalDateText, out var reversalDate))
        {
            SetStatus("JnlRevInvalidDate");
            return;
        }

        var reason = ReversalReason.Trim();
        if (reason.Length == 0)
        {
            SetStatus("JnlRevReasonRequired");
            return;
        }

        if (reason.Length > 500)
        {
            SetStatus("JnlRevReasonMax500");
            return;
        }

        IsBusy = true;
        ClearServerProblem();
        HasConcurrencyConflict = false;
        var commandId = Guid.NewGuid();
        PendingCommandId = commandId;

        try
        {
            var reversal = await _journalsApiClient.ReverseAsync(
                JournalId.Value,
                new ReverseJournalRequest(commandId, reversalDate, reason),
                cancellationToken);

            ReversalJournalNo = reversal.JournalNo;
            PendingCommandId = null;
            SetStatus("JnlRevSuccess", OfficialNumberDisplay, reversal.JournalNo);
        }
        catch (JournalApiException exception)
        {
            PendingCommandId = null;
            HandleApiException(exception);
        }
        catch (JournalOutcomeUnknownException exception)
        {
            PendingCommandId = exception.CommandId;
            SetStatus("JnlRevOutcomeUnknown", PendingCommandDisplay);
        }
        catch (HttpRequestException)
        {
            SetStatus("JnlRevOutcomeUnknown", PendingCommandDisplay);
        }
        catch (OperationCanceledException)
        {
            SetStatus("JnlRevInterrupted", PendingCommandDisplay);
        }
        catch (Exception)
        {
            PendingCommandId = null;
            SetStatus("JnlRevFailed");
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

        SetStatus("JournalReviewLocalChanges");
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
        catch (JournalApiException exception)
        {
            HandleApiException(exception);
        }
        catch (HttpRequestException)
        {
            SetStatus("CommonServerUnavailable");
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("JournalOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void HandleApiException(JournalApiException exception)
    {
        LastProblemCode = exception.ProblemCode;
        LastCorrelationId = exception.CorrelationId;

        switch (exception.ProblemCode)
        {
            case "CONCURRENCY_CONFLICT":
                HasConcurrencyConflict = true;
                SetStatus("JournalConcurrencyConflict");
                break;
            case "PERIOD_LOCKED":
                SetStatus("JournalPeriodLocked");
                break;
            case "PERMISSION_DENIED":
                SetStatus("JournalPermissionDenied");
                break;
            case "JOURNAL_UNBALANCED":
                SetStatus("JournalUnbalancedServer");
                break;
            case "JOURNAL_ALREADY_POSTED":
                SetStatus("JournalAlreadyPosted");
                break;
            case "JOURNAL_ALREADY_REVERSED":
                SetStatus("JnlRevAlreadyReversed");
                break;
            default:
                SetStatus("JournalServerRejected", (int)exception.StatusCode);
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
                _allAccounts[account.Id] = AccountLookupItem.FromContract(account);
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
                _allParties[party.Id] = PartyLookupItem.FromContract(party);
            }

            if (page * response.PageSize >= response.TotalCount)
            {
                break;
            }
        }

        if (_dimensionsApiClient is not null)
        {
            await LoadDimensionLookupsAsync(cancellationToken);
        }

        RefreshLineLookupLabels();
    }

    private async Task LoadDimensionLookupsAsync(CancellationToken cancellationToken)
    {
        async Task LoadAsync(
            string type,
            ObservableCollection<DimensionLookupItem> target)
        {
            var result = await _dimensionsApiClient!.SearchAsync(
                type,
                null,
                true,
                DateOnly.FromDateTime(PostingDate),
                1,
                LookupPageSize,
                cancellationToken);

            target.Clear();
            foreach (var item in result.Items)
            {
                target.Add(DimensionLookupItem.FromContract(item));
            }
        }

        await LoadAsync("CostCenter", CostCenters);
        await LoadAsync("Department", Departments);
        await LoadAsync("Branch", Branches);
        await LoadAsync("Project", Projects);
        await LoadAsync("ProfitCenter", ProfitCenters);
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
        EligibleAccounts.Clear();
        foreach (var account in accounts.Items)
        {
            EligibleAccounts.Add(AccountLookupItem.FromContract(account));
        }

        var parties = await _partiesApiClient.SearchAsync(
            null,
            partySearch,
            1,
            LookupPageSize,
            cancellationToken);
        ActiveParties.Clear();
        foreach (var party in parties.Items.Where(party => party.IsActive))
        {
            ActiveParties.Add(PartyLookupItem.FromContract(party));
        }

        if (_dimensionsApiClient is not null)
        {
            await LoadDimensionLookupsAsync(cancellationToken);
        }

        RefreshLineLookupLabels();
    }

    private List<string> ValidateLocalDraft()
    {
        var issues = new List<string>();

        if (!string.Equals(JournalType, "General", StringComparison.Ordinal))
        {
            issues.Add(T("JournalValidationTypeGeneral"));
        }

        if ((ReferenceNo?.Length ?? 0) > 100)
        {
            issues.Add(T("ValidationReferenceMax100"));
        }

        if (Description.Length > 1000)
        {
            issues.Add(T("ValidationDescriptionMax1000"));
        }

        foreach (var line in EffectiveLines())
        {
            if (line.AccountId is null)
            {
                issues.Add(T("ValidationLineSelectAccount", line.LineNo));
            }

            if (line.Debit < 0m || line.Credit < 0m)
            {
                issues.Add(T("JournalValidationLineNegativeSides", line.LineNo));
            }

            var debitPositive = line.Debit > 0m;
            var creditPositive = line.Credit > 0m;
            if (debitPositive == creditPositive)
            {
                issues.Add(T("JournalValidationLineOneSide", line.LineNo));
            }

            if (Scale(line.Debit) > 3 || Scale(line.Credit) > 3)
            {
                issues.Add(T("ValidationLineJodThreeDecimals", line.LineNo));
            }

            if (line.PartyRequired && line.PartyId is null)
            {
                issues.Add(T("ValidationLinePartyRequired", line.LineNo));
            }
        }

        return issues;
    }

    private List<string> ValidateLocalPosting()
    {
        var issues = new List<string>(ValidateLocalDraft());
        if (EffectiveLines().Count < 2)
        {
            issues.Add(T("JournalValidationAtLeastTwoLines"));
        }

        if (!IsBalanced)
        {
            issues.Add(T("JournalValidationUnbalanced"));
        }

        return issues;
    }

    private JournalLineRequest[] BuildLineRequests() =>
        EffectiveLines()
            .Select((line, index) => new JournalLineRequest(
                index + 1,
                line.AccountId.GetValueOrDefault(),
                line.PartyId,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo,
                new DimensionAssignmentRequest(
                    line.CostCenterId,
                    line.DepartmentId,
                    line.BranchId,
                    line.ProjectId,
                    line.ProfitCenterId)))
            .ToArray();

    private List<JournalLineEditorViewModel> EffectiveLines() =>
        Lines.Where(line =>
                line.AccountId.HasValue ||
                line.PartyId.HasValue ||
                line.CostCenterId.HasValue ||
                line.DepartmentId.HasValue ||
                line.BranchId.HasValue ||
                line.ProjectId.HasValue ||
                line.ProfitCenterId.HasValue ||
                line.Debit != 0m ||
                line.Credit != 0m ||
                !string.IsNullOrWhiteSpace(line.Description) ||
                !string.IsNullOrWhiteSpace(line.ReferenceNo))
            .ToList();

    private void ApplyJournal(JournalResponse journal)
    {
        _suppressDirty = true;
        try
        {
            JournalId = journal.Id;
            JournalNo = journal.JournalNo;
            JournalType = journal.JournalType;
            DocumentDate = journal.DocumentDate.ToDateTime(TimeOnly.MinValue);
            PostingDate = journal.PostingDate.ToDateTime(TimeOnly.MinValue);
            ReferenceNo = journal.ReferenceNo;
            Description = journal.Description;
            Status = journal.Status;
            _rowVersion = journal.RowVersion;
            PostedAtUtc = journal.PostedAtUtc;
            ReversalDateText = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ReversalReason = string.Empty;
            ReversalJournalNo = null;
            Evidence.BindRecord(
                "JournalEntry",
                journal.Id,
                T("JournalEvidenceRecordDisplay", JournalIdentityDisplay));

            Lines.Clear();
            foreach (var line in journal.Lines.OrderBy(line => line.LineNo))
            {
                Lines.Add(new JournalLineEditorViewModel(
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo,
                    LineChanged,
                    ResolveAccount,
                    ResolveParty,
                    line.Dimensions));
            }

            if (!IsPosted && Lines.Count < 2)
            {
                while (Lines.Count < 2)
                {
                    Lines.Add(NewLine(Lines.Count + 1));
                }
            }

            IsDirty = false;
            HasConcurrencyConflict = false;
            PendingCommandId = null;
            NotifyTotals();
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
            JournalId = null;
            JournalNo = null;
            JournalType = "General";
            DocumentDate = DateTime.Today;
            PostingDate = DateTime.Today;
            ReferenceNo = null;
            Description = string.Empty;
            Status = "Draft";
            _rowVersion = null;
            PostedAtUtc = null;
            ReversalDateText = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            ReversalReason = string.Empty;
            ReversalJournalNo = null;
            Evidence.BindRecord("JournalEntry", null, T("JournalEvidenceRecordLabel"));
            Lines.Clear();
            Lines.Add(NewLine(1));
            Lines.Add(NewLine(2));
            SelectedLine = Lines[0];
            IsDirty = false;
            HasConcurrencyConflict = false;
            PendingCommandId = null;
            ClearServerProblem();
            SetStatus("JournalNewDraft");
            NotifyTotals();
        }
        finally
        {
            _suppressDirty = false;
        }
    }
    protected override void OnCultureChanged()
    {
        RaiseLocalized(
            nameof(BalanceStatus),
            nameof(OfficialNumberDisplay),
            nameof(JournalIdentityDisplay),
            nameof(PendingCommandDisplay),
            nameof(JournalTypes));
        Evidence.BindRecord(
            "JournalEntry",
            JournalId,
            JournalId.HasValue
                ? T("JournalEvidenceRecordDisplay", JournalIdentityDisplay)
                : T("JournalEvidenceRecordLabel"));
    }


    private JournalLineEditorViewModel NewLine(int lineNo) =>
        new(
            lineNo,
            null,
            null,
            0m,
            0m,
            null,
            null,
            LineChanged,
            ResolveAccount,
            ResolveParty);

    private void LineChanged(JournalLineEditorViewModel line)
    {
        if (_suppressDirty)
        {
            return;
        }

        MarkDirty();
        NotifyTotals();
    }

    private void MarkDirty()
    {
        if (!_suppressDirty && !IsPosted)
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

    private void NotifyTotals()
    {
        OnPropertyChanged(nameof(TotalDebit));
        OnPropertyChanged(nameof(TotalCredit));
        OnPropertyChanged(nameof(Difference));
        OnPropertyChanged(nameof(IsBalanced));
        OnPropertyChanged(nameof(BalanceStatus));
        OnPropertyChanged(nameof(CanPost));
    }

    private void RefreshLineLookupLabels()
    {
        foreach (var line in Lines)
        {
            line.RefreshLookupLabels();
        }
    }

    private AccountLookupItem? ResolveAccount(long? accountId) =>
        accountId is { } id && _allAccounts.TryGetValue(id, out var account)
            ? account
            : EligibleAccounts.FirstOrDefault(item => item.Id == accountId);

    private PartyLookupItem? ResolveParty(long? partyId) =>
        partyId is { } id && _allParties.TryGetValue(id, out var party)
            ? party
            : ActiveParties.FirstOrDefault(item => item.Id == partyId);

    private void ClearServerProblem()
    {
        LastProblemCode = null;
        LastCorrelationId = null;
    }

    private static bool TryParseDate(string? text, out DateOnly value)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            value = default;
            return false;
        }

        var trimmed = text.Trim();
        return DateOnly.TryParseExact(
                   trimmed,
                   "yyyy-MM-dd",
                   CultureInfo.InvariantCulture,
                   DateTimeStyles.None,
                   out value) ||
               DateOnly.TryParse(
                   trimmed,
                   CultureInfo.CurrentCulture,
                   DateTimeStyles.None,
                   out value);
    }

    private static int Scale(decimal value)
    {
        var bits = decimal.GetBits(value);
        return (bits[3] >> 16) & 0x7F;
    }
}

public sealed class JournalLineEditorViewModel : ObservableObject
{
    private readonly Action<JournalLineEditorViewModel> _changed;
    private readonly Func<long?, AccountLookupItem?> _accountResolver;
    private readonly Func<long?, PartyLookupItem?> _partyResolver;

    private int _lineNo;
    private long? _accountId;
    private long? _partyId;
    private decimal _debit;
    private decimal _credit;
    private string? _description;
    private string? _referenceNo;
    private long? _costCenterId;
    private long? _departmentId;
    private long? _branchId;
    private long? _projectId;
    private long? _profitCenterId;
    private string _accountDisplay = string.Empty;
    private string _partyDisplay = string.Empty;
    private bool _partyRequired;

    public JournalLineEditorViewModel(
        int lineNo,
        long? accountId,
        long? partyId,
        decimal debit,
        decimal credit,
        string? description,
        string? referenceNo,
        Action<JournalLineEditorViewModel> changed,
        Func<long?, AccountLookupItem?> accountResolver,
        Func<long?, PartyLookupItem?> partyResolver,
        DimensionAssignmentResponse? dimensions = null)
    {
        _lineNo = lineNo;
        _accountId = accountId;
        _partyId = partyId;
        _debit = debit;
        _credit = credit;
        _description = description;
        _referenceNo = referenceNo;
        _costCenterId = dimensions?.CostCenterId;
        _departmentId = dimensions?.DepartmentId;
        _branchId = dimensions?.BranchId;
        _projectId = dimensions?.ProjectId;
        _profitCenterId = dimensions?.ProfitCenterId;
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

    public long? CostCenterId
    {
        get => _costCenterId;
        set
        {
            if (SetProperty(ref _costCenterId, value))
            {
                _changed(this);
            }
        }
    }

    public long? DepartmentId
    {
        get => _departmentId;
        set
        {
            if (SetProperty(ref _departmentId, value))
            {
                _changed(this);
            }
        }
    }

    public long? BranchId
    {
        get => _branchId;
        set
        {
            if (SetProperty(ref _branchId, value))
            {
                _changed(this);
            }
        }
    }

    public long? ProjectId
    {
        get => _projectId;
        set
        {
            if (SetProperty(ref _projectId, value))
            {
                _changed(this);
            }
        }
    }

    public long? ProfitCenterId
    {
        get => _profitCenterId;
        set
        {
            if (SetProperty(ref _profitCenterId, value))
            {
                _changed(this);
            }
        }
    }

    public decimal Debit
    {
        get => _debit;
        set
        {
            if (!SetProperty(ref _debit, value))
            {
                return;
            }

            if (value > 0m && _credit != 0m)
            {
                SetProperty(ref _credit, 0m, nameof(Credit));
            }

            _changed(this);
        }
    }

    public decimal Credit
    {
        get => _credit;
        set
        {
            if (!SetProperty(ref _credit, value))
            {
                return;
            }

            if (value > 0m && _debit != 0m)
            {
                SetProperty(ref _debit, 0m, nameof(Debit));
            }

            _changed(this);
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

public sealed record AccountLookupItem(
    long Id,
    string DisplayName,
    bool RequiresParty,
    string PartyRoleRequirement)
{
    public static AccountLookupItem FromContract(AccountResponse account) =>
        new(
            account.Id,
            string.IsNullOrWhiteSpace(account.NameAr)
                ? $"{account.Code} — {account.NameEn}"
                : $"{account.Code} — {account.NameEn} / {account.NameAr}",
            account.RequiresParty,
            account.PartyRoleRequirement);
}

public sealed record PartyLookupItem(long Id, string DisplayName)
{
    public static PartyLookupItem FromContract(PartyResponse party) =>
        new(
            party.Id,
            string.IsNullOrWhiteSpace(party.NameAr)
                ? $"{party.PartyCode} — {party.NameEn}"
                : $"{party.PartyCode} — {party.NameEn} / {party.NameAr}");
}

public sealed record DimensionLookupItem(
    long Id,
    string DisplayName)
{
    public static DimensionLookupItem FromContract(
        OrganizationalDimensionResponse item) =>
        new(
            item.Id,
            string.IsNullOrWhiteSpace(item.NameAr)
                ? $"{item.Code} — {item.NameEn}"
                : $"{item.Code} — {item.NameEn} / {item.NameAr}");
}
