using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PeriodCloseWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IPeriodCloseApiClient _client;
    private string _fiscalYearIdInput = "1";
    private long _fiscalYearId;
    private string _fiscalYearCode = string.Empty;
    private string _fiscalYearStatus = string.Empty;
    private bool _allowSoftClose;
    private bool _hasActiveYearEndClose;
    private YearEndCloseRunResponse? _activeYearEndClose;
    private ClosingPeriodOverviewItemResponse? _selectedPeriod;
    private YearEndCloseRunResponse? _selectedYearEndCloseRun;
    private int _checklistBlockingCount;
    private int _checklistWarningCount;
    private bool _canSoftCloseSelected;
    private bool _canHardCloseSelected;
    private string _closeNotes = string.Empty;
    private string _reopenReason = string.Empty;
    private string _reopenWorkflowRequestIdInput = string.Empty;
    private string _retainedEarningsAccountIdInput = string.Empty;
    private string _yearEndNotes = string.Empty;
    private string _yearEndReversalReason = string.Empty;
    private string _snapshotSha256 = string.Empty;
    private decimal _snapshotTotalOpeningDebit;
    private decimal _snapshotTotalOpeningCredit;
    private int _snapshotAccountCount;
    private bool _isBusy;

    public PeriodCloseWorkspaceViewModel(
        IPeriodCloseApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        EvaluateChecklistCommand = new AsyncRelayCommand(EvaluateChecklistAsync, () => !IsBusy);
        SoftClosePeriodCommand = new AsyncRelayCommand(SoftClosePeriodAsync, () => !IsBusy);
        HardClosePeriodCommand = new AsyncRelayCommand(HardClosePeriodAsync, () => !IsBusy);
        ReopenPeriodCommand = new AsyncRelayCommand(ReopenPeriodAsync, () => !IsBusy);
        ExecuteYearEndCloseCommand = new AsyncRelayCommand(ExecuteYearEndCloseAsync, () => !IsBusy);
        ReverseYearEndCloseCommand = new AsyncRelayCommand(ReverseYearEndCloseAsync, () => !IsBusy);
        LoadOpeningSnapshotCommand = new AsyncRelayCommand(LoadOpeningSnapshotAsync, () => !IsBusy);
    }

    public ObservableCollection<ClosingPeriodOverviewItemResponse> Periods { get; } = [];

    public ObservableCollection<PeriodCloseChecklistItemResponse> ChecklistItems { get; } = [];

    public ObservableCollection<PeriodCloseRunResponse> RecentCloseRuns { get; } = [];

    public ObservableCollection<YearEndCloseRunResponse> YearEndCloseRuns { get; } = [];

    public ObservableCollection<OpeningBalanceSnapshotLineResponse> OpeningSnapshotLines { get; } = [];

    public ObservableCollection<PeriodCloseAuditEvidenceResponse> YearEndEvidence { get; } = [];

    public string FiscalYearIdInput
    {
        get => _fiscalYearIdInput;
        set => SetProperty(ref _fiscalYearIdInput, value);
    }

    public long FiscalYearId
    {
        get => _fiscalYearId;
        private set => SetProperty(ref _fiscalYearId, value);
    }

    public string FiscalYearCode
    {
        get => _fiscalYearCode;
        private set => SetProperty(ref _fiscalYearCode, value);
    }

    public string FiscalYearStatus
    {
        get => _fiscalYearStatus;
        private set => SetProperty(ref _fiscalYearStatus, value);
    }

    public bool AllowSoftClose
    {
        get => _allowSoftClose;
        private set => SetProperty(ref _allowSoftClose, value);
    }

    public bool HasActiveYearEndClose
    {
        get => _hasActiveYearEndClose;
        private set => SetProperty(ref _hasActiveYearEndClose, value);
    }

    public YearEndCloseRunResponse? ActiveYearEndClose
    {
        get => _activeYearEndClose;
        private set => SetProperty(ref _activeYearEndClose, value);
    }

    public ClosingPeriodOverviewItemResponse? SelectedPeriod
    {
        get => _selectedPeriod;
        set => SetProperty(ref _selectedPeriod, value);
    }

    public YearEndCloseRunResponse? SelectedYearEndCloseRun
    {
        get => _selectedYearEndCloseRun;
        set => SetProperty(ref _selectedYearEndCloseRun, value);
    }

    public int ChecklistBlockingCount
    {
        get => _checklistBlockingCount;
        private set
        {
            if (SetProperty(ref _checklistBlockingCount, value))
            {
                OnPropertyChanged(nameof(HasChecklistBlockers));
            }
        }
    }

    public int ChecklistWarningCount
    {
        get => _checklistWarningCount;
        private set => SetProperty(ref _checklistWarningCount, value);
    }

    public bool HasChecklistBlockers => ChecklistBlockingCount > 0;

    public bool CanSoftCloseSelected
    {
        get => _canSoftCloseSelected;
        private set => SetProperty(ref _canSoftCloseSelected, value);
    }

    public bool CanHardCloseSelected
    {
        get => _canHardCloseSelected;
        private set => SetProperty(ref _canHardCloseSelected, value);
    }

    public string CloseNotes
    {
        get => _closeNotes;
        set => SetProperty(ref _closeNotes, value);
    }

    public string ReopenReason
    {
        get => _reopenReason;
        set => SetProperty(ref _reopenReason, value);
    }

    public string ReopenWorkflowRequestIdInput
    {
        get => _reopenWorkflowRequestIdInput;
        set => SetProperty(ref _reopenWorkflowRequestIdInput, value);
    }

    public string RetainedEarningsAccountIdInput
    {
        get => _retainedEarningsAccountIdInput;
        set => SetProperty(ref _retainedEarningsAccountIdInput, value);
    }

    public string YearEndNotes
    {
        get => _yearEndNotes;
        set => SetProperty(ref _yearEndNotes, value);
    }

    public string YearEndReversalReason
    {
        get => _yearEndReversalReason;
        set => SetProperty(ref _yearEndReversalReason, value);
    }

    public string SnapshotSha256
    {
        get => _snapshotSha256;
        private set => SetProperty(ref _snapshotSha256, value);
    }

    public decimal SnapshotTotalOpeningDebit
    {
        get => _snapshotTotalOpeningDebit;
        private set => SetProperty(ref _snapshotTotalOpeningDebit, value);
    }

    public decimal SnapshotTotalOpeningCredit
    {
        get => _snapshotTotalOpeningCredit;
        private set => SetProperty(ref _snapshotTotalOpeningCredit, value);
    }

    public int SnapshotAccountCount
    {
        get => _snapshotAccountCount;
        private set => SetProperty(ref _snapshotAccountCount, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                EvaluateChecklistCommand.NotifyCanExecuteChanged();
                SoftClosePeriodCommand.NotifyCanExecuteChanged();
                HardClosePeriodCommand.NotifyCanExecuteChanged();
                ReopenPeriodCommand.NotifyCanExecuteChanged();
                ExecuteYearEndCloseCommand.NotifyCanExecuteChanged();
                ReverseYearEndCloseCommand.NotifyCanExecuteChanged();
                LoadOpeningSnapshotCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand EvaluateChecklistCommand { get; }

    public IAsyncRelayCommand SoftClosePeriodCommand { get; }

    public IAsyncRelayCommand HardClosePeriodCommand { get; }

    public IAsyncRelayCommand ReopenPeriodCommand { get; }

    public IAsyncRelayCommand ExecuteYearEndCloseCommand { get; }

    public IAsyncRelayCommand ReverseYearEndCloseCommand { get; }

    public IAsyncRelayCommand LoadOpeningSnapshotCommand { get; }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParsePositiveId(FiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("PeriodCloseFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var summary = await _client.GetWorkspaceAsync(fiscalYearId, cancellationToken);
            ApplyWorkspaceSummary(summary);
            SetStatus("PeriodCloseWorkspaceLoaded", summary.FiscalYearCode, summary.Periods.Count);
        });
    }

    public async Task EvaluateChecklistAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod;
        if (selected is null)
        {
            SetStatus("PeriodCloseSelectPeriodFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var checklist = await _client.EvaluateChecklistAsync(selected.PeriodId, cancellationToken);
            ApplyChecklist(checklist);
            SetStatus(
                "PeriodCloseChecklistEvaluated",
                checklist.PeriodName,
                checklist.BlockingCount,
                checklist.WarningCount);
        });
    }

    public async Task SoftClosePeriodAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod;
        if (selected is null)
        {
            SetStatus("PeriodCloseSelectPeriodFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var notes = string.IsNullOrWhiteSpace(CloseNotes) ? null : CloseNotes.Trim();
            var run = await _client.SoftClosePeriodAsync(
                selected.PeriodId,
                new SoftClosePeriodRequest(Guid.NewGuid(), notes),
                cancellationToken);

            await ReloadCurrentWorkspaceIfLoadedAsync(selected.PeriodId, cancellationToken);
            SetStatus("PeriodCloseSoftClosed", selected.PeriodName, run.Id);
        });
    }

    public async Task HardClosePeriodAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod;
        if (selected is null)
        {
            SetStatus("PeriodCloseSelectPeriodFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var notes = string.IsNullOrWhiteSpace(CloseNotes) ? null : CloseNotes.Trim();
            var run = await _client.HardClosePeriodAsync(
                selected.PeriodId,
                new HardClosePeriodRequest(Guid.NewGuid(), notes),
                cancellationToken);

            await ReloadCurrentWorkspaceIfLoadedAsync(selected.PeriodId, cancellationToken);
            SetStatus("PeriodCloseHardClosed", selected.PeriodName, run.Id);
        });
    }

    public async Task ReopenPeriodAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPeriod;
        if (selected is null)
        {
            SetStatus("PeriodCloseSelectPeriodFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(ReopenReason))
        {
            SetStatus("PeriodCloseReopenReasonRequired");
            return;
        }

        long? workflowRequestId = null;
        if (!string.IsNullOrWhiteSpace(ReopenWorkflowRequestIdInput))
        {
            if (!TryParsePositiveId(ReopenWorkflowRequestIdInput, out var parsedWorkflowId))
            {
                SetStatus("PeriodCloseWorkflowRequestIdInvalid");
                return;
            }

            workflowRequestId = parsedWorkflowId;
        }

        await ExecuteAsync(async () =>
        {
            var run = await _client.ReopenPeriodAsync(
                selected.PeriodId,
                new ReopenPeriodRequest(Guid.NewGuid(), ReopenReason.Trim(), workflowRequestId),
                cancellationToken);

            await ReloadCurrentWorkspaceIfLoadedAsync(selected.PeriodId, cancellationToken);
            SetStatus("PeriodCloseReopened", selected.PeriodName, run.Id);
        });
    }

    public async Task ExecuteYearEndCloseAsync(CancellationToken cancellationToken = default)
    {
        var fiscalYearId = FiscalYearId;
        if (fiscalYearId < 1 && !TryParsePositiveId(FiscalYearIdInput, out fiscalYearId))
        {
            SetStatus("PeriodCloseFiscalYearIdInvalid");
            return;
        }

        if (!TryParsePositiveId(RetainedEarningsAccountIdInput, out var retainedEarningsAccountId))
        {
            SetStatus("PeriodCloseRetainedEarningsAccountInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var notes = string.IsNullOrWhiteSpace(YearEndNotes) ? null : YearEndNotes.Trim();
            var run = await _client.ExecuteYearEndCloseAsync(
                new ExecuteYearEndCloseRequest(
                    Guid.NewGuid(),
                    fiscalYearId,
                    retainedEarningsAccountId,
                    notes),
                cancellationToken);

            await ReloadCurrentWorkspaceIfLoadedAsync(SelectedPeriod?.PeriodId, cancellationToken);
            SelectedYearEndCloseRun = YearEndCloseRuns.FirstOrDefault(r => r.Id == run.Id) ?? run;
            await LoadOpeningSnapshotInternalAsync(run.Id, cancellationToken);
            SetStatus("PeriodCloseYearEndExecuted", run.ClosingJournalNo ?? "-", run.NetIncome);
        });
    }

    public async Task ReverseYearEndCloseAsync(CancellationToken cancellationToken = default)
    {
        var targetRun = SelectedYearEndCloseRun ?? ActiveYearEndClose;
        if (targetRun is null)
        {
            SetStatus("PeriodCloseSelectYearEndRunFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(YearEndReversalReason))
        {
            SetStatus("PeriodCloseYearEndReversalReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var run = await _client.ReverseYearEndCloseAsync(
                targetRun.Id,
                new ReverseYearEndCloseRequest(Guid.NewGuid(), YearEndReversalReason.Trim()),
                cancellationToken);

            await ReloadCurrentWorkspaceIfLoadedAsync(SelectedPeriod?.PeriodId, cancellationToken);
            SetStatus("PeriodCloseYearEndReversed", run.ReversalJournalNo ?? "-");
        });
    }

    public async Task LoadOpeningSnapshotAsync(CancellationToken cancellationToken = default)
    {
        var targetRun = SelectedYearEndCloseRun ?? ActiveYearEndClose;
        if (targetRun is null)
        {
            SetStatus("PeriodCloseSelectYearEndRunFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var snapshot = await LoadOpeningSnapshotInternalAsync(targetRun.Id, cancellationToken);
            SetStatus("PeriodCloseSnapshotLoaded", snapshot.AccountCount, snapshot.SnapshotSha256);
        });
    }

    private async Task<OpeningBalanceSnapshotResponse> LoadOpeningSnapshotInternalAsync(
        long yearEndCloseRunId,
        CancellationToken cancellationToken)
    {
        var snapshot = await _client.GetOpeningBalanceSnapshotAsync(yearEndCloseRunId, cancellationToken);
        var evidence = await _client.GetYearEndEvidenceAsync(yearEndCloseRunId, cancellationToken);

        SnapshotSha256 = snapshot.SnapshotSha256;
        SnapshotTotalOpeningDebit = snapshot.TotalOpeningDebit;
        SnapshotTotalOpeningCredit = snapshot.TotalOpeningCredit;
        SnapshotAccountCount = snapshot.AccountCount;

        OpeningSnapshotLines.Clear();
        foreach (var line in snapshot.Lines)
        {
            OpeningSnapshotLines.Add(line);
        }

        YearEndEvidence.Clear();
        foreach (var item in evidence)
        {
            YearEndEvidence.Add(item);
        }

        return snapshot;
    }

    private async Task ReloadCurrentWorkspaceIfLoadedAsync(
        long? preferredPeriodId,
        CancellationToken cancellationToken)
    {
        var targetFiscalYearId = FiscalYearId > 0
            ? FiscalYearId
            : (TryParsePositiveId(FiscalYearIdInput, out var parsed) ? parsed : 0);

        if (targetFiscalYearId < 1)
        {
            return;
        }

        var summary = await _client.GetWorkspaceAsync(targetFiscalYearId, cancellationToken);
        ApplyWorkspaceSummary(summary, preferredPeriodId);
    }

    private void ApplyWorkspaceSummary(
        ClosingWorkspaceSummaryResponse summary,
        long? preferredPeriodId = null)
    {
        var previousPeriodId = preferredPeriodId ?? SelectedPeriod?.PeriodId;
        var previousYearEndRunId = SelectedYearEndCloseRun?.Id;

        FiscalYearId = summary.FiscalYearId;
        FiscalYearCode = summary.FiscalYearCode;
        FiscalYearStatus = summary.FiscalYearStatus;
        AllowSoftClose = summary.AllowSoftClose;
        HasActiveYearEndClose = summary.HasActiveYearEndClose;
        ActiveYearEndClose = summary.ActiveYearEndClose;

        Periods.Clear();
        foreach (var period in summary.Periods)
        {
            Periods.Add(period);
        }

        SelectedPeriod = previousPeriodId.HasValue
            ? Periods.FirstOrDefault(p => p.PeriodId == previousPeriodId.Value) ?? Periods.FirstOrDefault()
            : Periods.FirstOrDefault();

        RecentCloseRuns.Clear();
        foreach (var run in summary.RecentCloseRuns)
        {
            RecentCloseRuns.Add(run);
        }

        YearEndCloseRuns.Clear();
        foreach (var run in summary.YearEndCloseRuns)
        {
            YearEndCloseRuns.Add(run);
        }

        SelectedYearEndCloseRun = previousYearEndRunId.HasValue
            ? YearEndCloseRuns.FirstOrDefault(r => r.Id == previousYearEndRunId.Value)
                ?? summary.ActiveYearEndClose
                ?? YearEndCloseRuns.FirstOrDefault()
            : summary.ActiveYearEndClose ?? YearEndCloseRuns.FirstOrDefault();

        if (summary.ActiveYearEndClose is not null)
        {
            SnapshotSha256 = summary.ActiveYearEndClose.SnapshotSha256;
            SnapshotAccountCount = summary.ActiveYearEndClose.OpeningBalanceAccountCount;
        }
        else if (YearEndCloseRuns.Count == 0)
        {
            SnapshotSha256 = string.Empty;
            SnapshotTotalOpeningDebit = 0m;
            SnapshotTotalOpeningCredit = 0m;
            SnapshotAccountCount = 0;
            OpeningSnapshotLines.Clear();
            YearEndEvidence.Clear();
        }
    }

    private void ApplyChecklist(PeriodCloseChecklistResponse checklist)
    {
        ChecklistBlockingCount = checklist.BlockingCount;
        ChecklistWarningCount = checklist.WarningCount;
        CanSoftCloseSelected = checklist.CanSoftClose;
        CanHardCloseSelected = checklist.CanHardClose;

        ChecklistItems.Clear();
        foreach (var item in checklist.Items)
        {
            ChecklistItems.Add(item);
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
        catch (PeriodCloseApiException exception)
        {
            SetStatus(
                "PeriodCloseServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (PeriodCloseOutcomeUnknownException exception)
        {
            SetStatus("PeriodCloseOutcomeUnknown", exception.CommandId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("PeriodCloseOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParsePositiveId(string? value, out long id) =>
        long.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
        id > 0;
}
