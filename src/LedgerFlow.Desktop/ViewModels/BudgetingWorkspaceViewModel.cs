using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class BudgetingWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IBudgetingApiClient _client;

    private string _filterFiscalYearIdInput = string.Empty;
    private string _filterBudgetCodeInput = string.Empty;
    private string _filterStatusInput = "All";

    private string _draftFiscalYearIdInput = "1";
    private string _draftBudgetCodeInput = string.Empty;
    private string _draftNameEnInput = string.Empty;
    private string _draftNameArInput = string.Empty;
    private string _draftKindInput = "OriginalBudget";
    private string _draftWarningThresholdInput = "85.00";
    private string _draftExceededThresholdInput = "100.00";
    private string _draftNotesInput = string.Empty;

    private string _workflowApprovalRequestIdInput = string.Empty;
    private string _actionReasonInput = string.Empty;

    private string _revisionKindInput = "Supplementary";
    private string _revisionReasonInput = string.Empty;
    private string _revisionAccountIdInput = string.Empty;
    private string _revisionPeriodIdInput = string.Empty;
    private string _revisionDeltaAmountInput = string.Empty;

    private string _fromPeriodNoInput = string.Empty;
    private string _toPeriodNoInput = string.Empty;
    private bool _includeUnbudgeted = true;
    private string _closedThroughPeriodNoInput = string.Empty;

    private BudgetVersionSummaryResponse? _selectedVersion;
    private BudgetVersionDetailResponse? _selectedVersionDetail;
    private BudgetRevisionResponse? _selectedRevision;

    private string _selectedVersionCode = string.Empty;
    private string _selectedVersionStatus = string.Empty;
    private string _selectedVersionKind = string.Empty;
    private decimal _selectedVersionPlannedTotal;
    private decimal _selectedVersionEffectiveTotal;
    private string _selectedVersionContentSha256 = string.Empty;

    private BudgetVarianceReportResponse? _varianceReport;
    private decimal _varianceTotalBudget;
    private decimal _varianceTotalBudgetedActuals;
    private decimal _varianceTotalUnbudgetedActuals;
    private decimal _varianceTotalGlActuals;
    private decimal _varianceReconciliationDifference;
    private bool _varianceIsReconciled;
    private int _varianceExceededCount;
    private int _varianceWarningCount;
    private int _varianceUnbudgetedCount;
    private string _variancePeriodRangeDisplay = string.Empty;

    private RollingForecastReportResponse? _rollingForecastReport;
    private decimal _forecastTotalBudget;
    private decimal _forecastTotalActualToDate;
    private decimal _forecastTotalRemainingForecast;
    private decimal _forecastTotalFullYearForecast;
    private decimal _forecastTotalVarianceToBudget;
    private int _forecastClosedThroughPeriodNo;

    private bool _isBusy;

    public BudgetingWorkspaceViewModel(
        IBudgetingApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;

        LoadVersionsCommand = new AsyncRelayCommand(LoadVersionsAsync, () => !IsBusy);
        LoadVersionDetailCommand = new AsyncRelayCommand(LoadVersionDetailAsync, () => !IsBusy);
        CreateVersionDraftCommand = new AsyncRelayCommand(CreateVersionDraftAsync, () => !IsBusy);
        ApproveVersionCommand = new AsyncRelayCommand(ApproveVersionAsync, () => !IsBusy);
        LockVersionCommand = new AsyncRelayCommand(LockVersionAsync, () => !IsBusy);
        CreateRevisionDraftCommand = new AsyncRelayCommand(CreateRevisionDraftAsync, () => !IsBusy);
        ApproveRevisionCommand = new AsyncRelayCommand(ApproveRevisionAsync, () => !IsBusy);
        LoadVarianceReportCommand = new AsyncRelayCommand(LoadVarianceReportAsync, () => !IsBusy);
        LoadRollingForecastCommand = new AsyncRelayCommand(LoadRollingForecastAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> VersionStatusFilterOptions { get; } =
    [
        "All",
        "Draft",
        "Approved",
        "Locked",
        "Superseded"
    ];

    public IReadOnlyList<string> VersionKindOptions { get; } =
    [
        "OriginalBudget",
        "RevisedBudget",
        "RollingForecast",
        "Scenario"
    ];

    public IReadOnlyList<string> RevisionKindOptions { get; } =
    [
        "Transfer",
        "Supplementary",
        "Reduction"
    ];

    public ObservableCollection<BudgetVersionSummaryResponse> Versions { get; } = [];

    public ObservableCollection<BudgetLineResponse> VersionLines { get; } = [];

    public ObservableCollection<BudgetRevisionResponse> VersionRevisions { get; } = [];

    public ObservableCollection<BudgetVarianceLineResponse> VarianceLines { get; } = [];

    public ObservableCollection<RollingForecastLineResponse> RollingForecastLines { get; } = [];

    public string FilterFiscalYearIdInput
    {
        get => _filterFiscalYearIdInput;
        set => SetProperty(ref _filterFiscalYearIdInput, value);
    }

    public string FilterBudgetCodeInput
    {
        get => _filterBudgetCodeInput;
        set => SetProperty(ref _filterBudgetCodeInput, value);
    }

    public string FilterStatusInput
    {
        get => _filterStatusInput;
        set => SetProperty(ref _filterStatusInput, value);
    }

    public string DraftFiscalYearIdInput
    {
        get => _draftFiscalYearIdInput;
        set => SetProperty(ref _draftFiscalYearIdInput, value);
    }

    public string DraftBudgetCodeInput
    {
        get => _draftBudgetCodeInput;
        set => SetProperty(ref _draftBudgetCodeInput, value);
    }

    public string DraftNameEnInput
    {
        get => _draftNameEnInput;
        set => SetProperty(ref _draftNameEnInput, value);
    }

    public string DraftNameArInput
    {
        get => _draftNameArInput;
        set => SetProperty(ref _draftNameArInput, value);
    }

    public string DraftKindInput
    {
        get => _draftKindInput;
        set => SetProperty(ref _draftKindInput, value);
    }

    public string DraftWarningThresholdInput
    {
        get => _draftWarningThresholdInput;
        set => SetProperty(ref _draftWarningThresholdInput, value);
    }

    public string DraftExceededThresholdInput
    {
        get => _draftExceededThresholdInput;
        set => SetProperty(ref _draftExceededThresholdInput, value);
    }

    public string DraftNotesInput
    {
        get => _draftNotesInput;
        set => SetProperty(ref _draftNotesInput, value);
    }

    public string WorkflowApprovalRequestIdInput
    {
        get => _workflowApprovalRequestIdInput;
        set => SetProperty(ref _workflowApprovalRequestIdInput, value);
    }

    public string ActionReasonInput
    {
        get => _actionReasonInput;
        set => SetProperty(ref _actionReasonInput, value);
    }

    public string RevisionKindInput
    {
        get => _revisionKindInput;
        set => SetProperty(ref _revisionKindInput, value);
    }

    public string RevisionReasonInput
    {
        get => _revisionReasonInput;
        set => SetProperty(ref _revisionReasonInput, value);
    }

    public string RevisionAccountIdInput
    {
        get => _revisionAccountIdInput;
        set => SetProperty(ref _revisionAccountIdInput, value);
    }

    public string RevisionPeriodIdInput
    {
        get => _revisionPeriodIdInput;
        set => SetProperty(ref _revisionPeriodIdInput, value);
    }

    public string RevisionDeltaAmountInput
    {
        get => _revisionDeltaAmountInput;
        set => SetProperty(ref _revisionDeltaAmountInput, value);
    }

    public string FromPeriodNoInput
    {
        get => _fromPeriodNoInput;
        set => SetProperty(ref _fromPeriodNoInput, value);
    }

    public string ToPeriodNoInput
    {
        get => _toPeriodNoInput;
        set => SetProperty(ref _toPeriodNoInput, value);
    }

    public bool IncludeUnbudgeted
    {
        get => _includeUnbudgeted;
        set => SetProperty(ref _includeUnbudgeted, value);
    }

    public string ClosedThroughPeriodNoInput
    {
        get => _closedThroughPeriodNoInput;
        set => SetProperty(ref _closedThroughPeriodNoInput, value);
    }

    public BudgetVersionSummaryResponse? SelectedVersion
    {
        get => _selectedVersion;
        set => SetProperty(ref _selectedVersion, value);
    }

    public BudgetVersionDetailResponse? SelectedVersionDetail
    {
        get => _selectedVersionDetail;
        private set => SetProperty(ref _selectedVersionDetail, value);
    }

    public BudgetRevisionResponse? SelectedRevision
    {
        get => _selectedRevision;
        set => SetProperty(ref _selectedRevision, value);
    }

    public string SelectedVersionCode
    {
        get => _selectedVersionCode;
        private set => SetProperty(ref _selectedVersionCode, value);
    }

    public string SelectedVersionStatus
    {
        get => _selectedVersionStatus;
        private set => SetProperty(ref _selectedVersionStatus, value);
    }

    public string SelectedVersionKind
    {
        get => _selectedVersionKind;
        private set => SetProperty(ref _selectedVersionKind, value);
    }

    public decimal SelectedVersionPlannedTotal
    {
        get => _selectedVersionPlannedTotal;
        private set => SetProperty(ref _selectedVersionPlannedTotal, value);
    }

    public decimal SelectedVersionEffectiveTotal
    {
        get => _selectedVersionEffectiveTotal;
        private set => SetProperty(ref _selectedVersionEffectiveTotal, value);
    }

    public string SelectedVersionContentSha256
    {
        get => _selectedVersionContentSha256;
        private set => SetProperty(ref _selectedVersionContentSha256, value);
    }

    public BudgetVarianceReportResponse? VarianceReport
    {
        get => _varianceReport;
        private set => SetProperty(ref _varianceReport, value);
    }

    public decimal VarianceTotalBudget
    {
        get => _varianceTotalBudget;
        private set => SetProperty(ref _varianceTotalBudget, value);
    }

    public decimal VarianceTotalBudgetedActuals
    {
        get => _varianceTotalBudgetedActuals;
        private set => SetProperty(ref _varianceTotalBudgetedActuals, value);
    }

    public decimal VarianceTotalUnbudgetedActuals
    {
        get => _varianceTotalUnbudgetedActuals;
        private set => SetProperty(ref _varianceTotalUnbudgetedActuals, value);
    }

    public decimal VarianceTotalGlActuals
    {
        get => _varianceTotalGlActuals;
        private set => SetProperty(ref _varianceTotalGlActuals, value);
    }

    public decimal VarianceReconciliationDifference
    {
        get => _varianceReconciliationDifference;
        private set => SetProperty(ref _varianceReconciliationDifference, value);
    }

    public bool VarianceIsReconciled
    {
        get => _varianceIsReconciled;
        private set => SetProperty(ref _varianceIsReconciled, value);
    }

    public int VarianceExceededCount
    {
        get => _varianceExceededCount;
        private set => SetProperty(ref _varianceExceededCount, value);
    }

    public int VarianceWarningCount
    {
        get => _varianceWarningCount;
        private set => SetProperty(ref _varianceWarningCount, value);
    }

    public int VarianceUnbudgetedCount
    {
        get => _varianceUnbudgetedCount;
        private set => SetProperty(ref _varianceUnbudgetedCount, value);
    }

    public string VariancePeriodRangeDisplay
    {
        get => _variancePeriodRangeDisplay;
        private set => SetProperty(ref _variancePeriodRangeDisplay, value);
    }

    public RollingForecastReportResponse? RollingForecastReport
    {
        get => _rollingForecastReport;
        private set => SetProperty(ref _rollingForecastReport, value);
    }

    public decimal ForecastTotalBudget
    {
        get => _forecastTotalBudget;
        private set => SetProperty(ref _forecastTotalBudget, value);
    }

    public decimal ForecastTotalActualToDate
    {
        get => _forecastTotalActualToDate;
        private set => SetProperty(ref _forecastTotalActualToDate, value);
    }

    public decimal ForecastTotalRemainingForecast
    {
        get => _forecastTotalRemainingForecast;
        private set => SetProperty(ref _forecastTotalRemainingForecast, value);
    }

    public decimal ForecastTotalFullYearForecast
    {
        get => _forecastTotalFullYearForecast;
        private set => SetProperty(ref _forecastTotalFullYearForecast, value);
    }

    public decimal ForecastTotalVarianceToBudget
    {
        get => _forecastTotalVarianceToBudget;
        private set => SetProperty(ref _forecastTotalVarianceToBudget, value);
    }

    public int ForecastClosedThroughPeriodNo
    {
        get => _forecastClosedThroughPeriodNo;
        private set => SetProperty(ref _forecastClosedThroughPeriodNo, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadVersionsCommand.NotifyCanExecuteChanged();
                LoadVersionDetailCommand.NotifyCanExecuteChanged();
                CreateVersionDraftCommand.NotifyCanExecuteChanged();
                ApproveVersionCommand.NotifyCanExecuteChanged();
                LockVersionCommand.NotifyCanExecuteChanged();
                CreateRevisionDraftCommand.NotifyCanExecuteChanged();
                ApproveRevisionCommand.NotifyCanExecuteChanged();
                LoadVarianceReportCommand.NotifyCanExecuteChanged();
                LoadRollingForecastCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadVersionsCommand { get; }

    public IAsyncRelayCommand LoadVersionDetailCommand { get; }

    public IAsyncRelayCommand CreateVersionDraftCommand { get; }

    public IAsyncRelayCommand ApproveVersionCommand { get; }

    public IAsyncRelayCommand LockVersionCommand { get; }

    public IAsyncRelayCommand CreateRevisionDraftCommand { get; }

    public IAsyncRelayCommand ApproveRevisionCommand { get; }

    public IAsyncRelayCommand LoadVarianceReportCommand { get; }

    public IAsyncRelayCommand LoadRollingForecastCommand { get; }

    public async Task LoadVersionsAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("BudgetingFiscalYearIdInvalid");
            return;
        }

        var statusFilter = string.IsNullOrWhiteSpace(FilterStatusInput) ||
            string.Equals(FilterStatusInput.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : FilterStatusInput.Trim();

        var budgetCodeFilter = string.IsNullOrWhiteSpace(FilterBudgetCodeInput)
            ? null
            : FilterBudgetCodeInput.Trim();

        await ExecuteAsync(async () =>
        {
            var versions = await _client.ListVersionsAsync(
                fiscalYearId,
                budgetCodeFilter,
                statusFilter,
                cancellationToken);

            var previousId = SelectedVersion?.Id;
            ReplaceCollection(Versions, versions);
            SelectedVersion = previousId.HasValue
                ? Versions.FirstOrDefault(v => v.Id == previousId.Value) ?? Versions.FirstOrDefault()
                : Versions.FirstOrDefault();

            SetStatus("BudgetingVersionsLoaded", Versions.Count);
        });
    }

    public async Task LoadVersionDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetVersionDetailAsync(selected.Id, cancellationToken);
            ApplyVersionDetail(detail);
            SetStatus(
                "BudgetingVersionDetailLoaded",
                detail.Summary.BudgetCode,
                detail.Summary.VersionNumber,
                detail.Lines.Count);
        });
    }

    public async Task CreateVersionDraftAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseRequiredPositiveLong(DraftFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("BudgetingFiscalYearIdInvalid");
            return;
        }

        if (string.IsNullOrWhiteSpace(DraftBudgetCodeInput) ||
            string.IsNullOrWhiteSpace(DraftNameEnInput) ||
            string.IsNullOrWhiteSpace(DraftNameArInput))
        {
            SetStatus("BudgetingDraftRequiredFieldsMissing");
            return;
        }

        if (!TryParseThresholdPercent(DraftWarningThresholdInput, out var warningPercent) ||
            !TryParseThresholdPercent(DraftExceededThresholdInput, out var exceededPercent) ||
            warningPercent > exceededPercent)
        {
            SetStatus("BudgetingThresholdsInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateVersionDraftAsync(
                new CreateBudgetVersionDraftRequest(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: fiscalYearId,
                    BudgetCode: DraftBudgetCodeInput.Trim(),
                    NameEn: DraftNameEnInput.Trim(),
                    NameAr: DraftNameArInput.Trim(),
                    Kind: string.IsNullOrWhiteSpace(DraftKindInput) ? "OriginalBudget" : DraftKindInput.Trim(),
                    WarningThresholdPercent: warningPercent,
                    ExceededThresholdPercent: exceededPercent,
                    Notes: string.IsNullOrWhiteSpace(DraftNotesInput) ? null : DraftNotesInput.Trim()),
                cancellationToken);

            UpsertVersionSummary(created.Summary);
            ApplyVersionDetail(created);
            SetStatus(
                "BudgetingVersionDraftCreated",
                created.Summary.BudgetCode,
                created.Summary.VersionNumber);
        });
    }

    public async Task ApproveVersionAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        if (!TryParseOptionalPositiveLong(WorkflowApprovalRequestIdInput, out var workflowRequestId))
        {
            SetStatus("BudgetingWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var approved = await _client.ApproveVersionAsync(
                selected.Id,
                new ApproveBudgetVersionRequest(
                    CommandId: Guid.NewGuid(),
                    ExpectedRowVersion: selected.RowVersion,
                    WorkflowApprovalRequestId: workflowRequestId,
                    Reason: string.IsNullOrWhiteSpace(ActionReasonInput) ? null : ActionReasonInput.Trim()),
                cancellationToken);

            UpsertVersionSummary(approved.Summary);
            ApplyVersionDetail(approved);
            SetStatus(
                "BudgetingVersionApproved",
                approved.Summary.BudgetCode,
                approved.Summary.VersionNumber);
        });
    }

    public async Task LockVersionAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var locked = await _client.LockVersionAsync(
                selected.Id,
                new LockBudgetVersionRequest(
                    CommandId: Guid.NewGuid(),
                    ExpectedRowVersion: selected.RowVersion,
                    Reason: string.IsNullOrWhiteSpace(ActionReasonInput) ? null : ActionReasonInput.Trim()),
                cancellationToken);

            UpsertVersionSummary(locked.Summary);
            ApplyVersionDetail(locked);
            SetStatus(
                "BudgetingVersionLocked",
                locked.Summary.BudgetCode,
                locked.Summary.VersionNumber);
        });
    }

    public async Task CreateRevisionDraftAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(RevisionReasonInput))
        {
            SetStatus("BudgetingRevisionReasonRequired");
            return;
        }

        if (!TryParseRequiredPositiveLong(RevisionAccountIdInput, out var accountId) ||
            !TryParseRequiredPositiveLong(RevisionPeriodIdInput, out var periodId) ||
            !decimal.TryParse(RevisionDeltaAmountInput?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var deltaAmount) ||
            deltaAmount == 0m)
        {
            SetStatus("BudgetingRevisionLineInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var revision = await _client.CreateRevisionDraftAsync(
                selected.Id,
                new CreateBudgetRevisionDraftRequest(
                    CommandId: Guid.NewGuid(),
                    Kind: string.IsNullOrWhiteSpace(RevisionKindInput) ? "Supplementary" : RevisionKindInput.Trim(),
                    Reason: RevisionReasonInput.Trim(),
                    Lines:
                    [
                        new BudgetRevisionLineInputContract(
                            AccountId: accountId,
                            AccountingPeriodId: periodId,
                            DeltaAmount: deltaAmount)
                    ]),
                cancellationToken);

            var detail = await _client.GetVersionDetailAsync(selected.Id, cancellationToken);
            UpsertVersionSummary(detail.Summary);
            ApplyVersionDetail(detail);
            SelectedRevision = VersionRevisions.FirstOrDefault(r => r.Id == revision.Id)
                ?? VersionRevisions.FirstOrDefault();

            SetStatus(
                "BudgetingRevisionDraftCreated",
                revision.RevisionNo,
                selected.BudgetCode);
        });
    }

    public async Task ApproveRevisionAsync(CancellationToken cancellationToken = default)
    {
        var revision = SelectedRevision;
        if (revision is null)
        {
            SetStatus("BudgetingSelectRevisionFirst");
            return;
        }

        if (!TryParseOptionalPositiveLong(WorkflowApprovalRequestIdInput, out var workflowRequestId))
        {
            SetStatus("BudgetingWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var approved = await _client.ApproveRevisionAsync(
                revision.Id,
                new ApproveBudgetRevisionRequest(
                    CommandId: Guid.NewGuid(),
                    ExpectedRowVersion: revision.RowVersion,
                    WorkflowApprovalRequestId: workflowRequestId,
                    Reason: string.IsNullOrWhiteSpace(ActionReasonInput) ? null : ActionReasonInput.Trim()),
                cancellationToken);

            var detail = await _client.GetVersionDetailAsync(approved.BudgetVersionId, cancellationToken);
            UpsertVersionSummary(detail.Summary);
            ApplyVersionDetail(detail);
            SelectedRevision = VersionRevisions.FirstOrDefault(r => r.Id == approved.Id)
                ?? VersionRevisions.FirstOrDefault();

            SetStatus(
                "BudgetingRevisionApproved",
                approved.RevisionNo,
                detail.Summary.BudgetCode);
        });
    }

    public async Task LoadVarianceReportAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        if (!TryParseOptionalPositiveInt(FromPeriodNoInput, out var fromPeriodNo) ||
            !TryParseOptionalPositiveInt(ToPeriodNoInput, out var toPeriodNo))
        {
            SetStatus("BudgetingPeriodNoInvalid");
            return;
        }

        if (fromPeriodNo.HasValue && toPeriodNo.HasValue && fromPeriodNo.Value > toPeriodNo.Value)
        {
            SetStatus("BudgetingPeriodRangeInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var report = await _client.GetVarianceReportAsync(
                selected.Id,
                fromPeriodNo: fromPeriodNo,
                toPeriodNo: toPeriodNo,
                includeUnbudgeted: IncludeUnbudgeted,
                cancellationToken: cancellationToken);

            ApplyVarianceReport(report);
            SetStatus(
                "BudgetingVarianceLoaded",
                report.BudgetCode,
                report.Lines.Count,
                report.ExceededCount);
        });
    }

    public async Task LoadRollingForecastAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedVersion;
        if (selected is null)
        {
            SetStatus("BudgetingSelectVersionFirst");
            return;
        }

        if (!TryParseOptionalNonNegativeInt(ClosedThroughPeriodNoInput, out var closedThroughPeriodNo))
        {
            SetStatus("BudgetingClosedThroughPeriodInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var report = await _client.GetRollingForecastReportAsync(
                selected.Id,
                closedThroughPeriodNo: closedThroughPeriodNo,
                cancellationToken: cancellationToken);

            ApplyRollingForecastReport(report);
            SetStatus(
                "BudgetingRollingForecastLoaded",
                report.BudgetCode,
                report.ClosedThroughPeriodNo,
                report.Lines.Count);
        });
    }

    private void ApplyVersionDetail(BudgetVersionDetailResponse detail)
    {
        SelectedVersionDetail = detail;
        SelectedVersionCode = $"{detail.Summary.BudgetCode} v{detail.Summary.VersionNumber.ToString(CultureInfo.InvariantCulture)}";
        SelectedVersionStatus = detail.Summary.Status;
        SelectedVersionKind = detail.Summary.Kind;
        SelectedVersionPlannedTotal = detail.Summary.TotalPlannedAmount;
        SelectedVersionEffectiveTotal = detail.Summary.EffectiveTotalAmount;
        SelectedVersionContentSha256 = detail.Summary.ContentSha256 ?? string.Empty;

        ReplaceCollection(VersionLines, detail.Lines);
        ReplaceCollection(VersionRevisions, detail.Revisions);
        SelectedRevision = VersionRevisions.FirstOrDefault();
    }

    private void ApplyVarianceReport(BudgetVarianceReportResponse report)
    {
        VarianceReport = report;
        VarianceTotalBudget = report.TotalBudget;
        VarianceTotalBudgetedActuals = report.TotalBudgetedActuals;
        VarianceTotalUnbudgetedActuals = report.TotalUnbudgetedActuals;
        VarianceTotalGlActuals = report.TotalGlActuals;
        VarianceReconciliationDifference = report.ReconciliationDifference;
        VarianceIsReconciled = report.IsReconciled;
        VarianceExceededCount = report.ExceededCount;
        VarianceWarningCount = report.WarningCount;
        VarianceUnbudgetedCount = report.UnbudgetedCount;
        VariancePeriodRangeDisplay = string.Create(
            CultureInfo.InvariantCulture,
            $"P{report.FromPeriodNo} — P{report.ToPeriodNo}");

        ReplaceCollection(VarianceLines, report.Lines);
    }

    private void ApplyRollingForecastReport(RollingForecastReportResponse report)
    {
        RollingForecastReport = report;
        ForecastTotalBudget = report.TotalBudget;
        ForecastTotalActualToDate = report.TotalActualToDate;
        ForecastTotalRemainingForecast = report.TotalRemainingForecast;
        ForecastTotalFullYearForecast = report.TotalFullYearForecast;
        ForecastTotalVarianceToBudget = report.TotalVarianceToBudget;
        ForecastClosedThroughPeriodNo = report.ClosedThroughPeriodNo;

        ReplaceCollection(RollingForecastLines, report.Lines);
    }

    private void UpsertVersionSummary(BudgetVersionSummaryResponse summary)
    {
        for (var i = 0; i < Versions.Count; i++)
        {
            if (Versions[i].Id == summary.Id)
            {
                Versions[i] = summary;
                SelectedVersion = summary;
                return;
            }
        }

        Versions.Insert(0, summary);
        SelectedVersion = summary;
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
        catch (BudgetingApiException ex)
        {
            SetStatus(
                "BudgetingServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (BudgetingOutcomeUnknownException ex)
        {
            SetStatus("BudgetingOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("BudgetingOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParseOptionalPositiveLong(string? raw, out long? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseRequiredPositiveLong(string? raw, out long value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            long.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryParseOptionalPositiveInt(string? raw, out int? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseOptionalNonNegativeInt(string? raw, out int? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= 0)
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseThresholdPercent(string? raw, out decimal value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0m &&
            parsed <= 1000m)
        {
            value = parsed;
            return true;
        }

        value = 0m;
        return false;
    }

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
