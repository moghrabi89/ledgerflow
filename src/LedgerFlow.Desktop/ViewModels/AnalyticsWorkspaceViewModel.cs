using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class AnalyticsWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IAnalyticsApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private AnalyticsKpiScorecardResponse? _scorecard;
    private AnalyticsKpiEvaluationResponse? _selectedKpi;
    private AnalyticsMultiPeriodTrendResponse? _trends;
    private AnalyticsDimensionalBreakdownResponse? _dimensionalBreakdown;
    private AnalyticsKpiTargetResponse? _selectedKpiTarget;
    private AnalyticsSavedReportResponse? _selectedSavedReport;
    private AnalyticsManagementPackSummaryResponse? _selectedManagementPack;
    private AnalyticsManagementPackDetailResponse? _selectedManagementPackDetail;
    private AnalyticsManagementPackVerificationResponse? _lastPackVerification;
    private PrintLayoutDocument? _lastPrintDocument;

    private int _healthyCount;
    private int _warningCount;
    private int _criticalCount;
    private int _notComputableCount;
    private string _fiscalYearCodeDisplay = "-";
    private string _asOfDateDisplay = "-";
    private string _indicatorClassificationDisplay = "OperationalIndicator";

    private decimal _totalRevenue;
    private decimal _totalCostOfGoodsSold;
    private decimal _totalOperatingExpenses;
    private decimal _totalNetIncome;
    private decimal _totalBudget;

    private decimal _dimensionTotalRevenue;
    private decimal _dimensionTotalExpenses;
    private decimal _dimensionTotalNetContribution;
    private bool _isDimensionalSubset;

    private string _filterFiscalYearIdInput = string.Empty;
    private string _filterAccountingPeriodIdInput = string.Empty;
    private string _filterAsOfDateInput = string.Empty;

    private string _selectedDimensionTypeInput = "Branch";
    private string _dimensionFromDateInput = string.Empty;
    private string _dimensionToDateInput = string.Empty;

    private string _filterTargetStatusInput = "All";
    private string _targetFiscalYearIdInput = string.Empty;
    private string _targetKpiCodeInput = "GROSS_MARGIN_PCT";
    private string _targetDirectionInput = "HigherIsBetter";
    private string _targetValueInput = string.Empty;
    private string _targetWarningThresholdInput = string.Empty;
    private string _targetCriticalThresholdInput = string.Empty;
    private string _targetNotesInput = string.Empty;
    private string _archiveTargetNotesInput = string.Empty;

    private string _filterSavedReportKindInput = "All";
    private string _filterSavedReportStatusInput = "All";
    private string _newReportCodeInput = string.Empty;
    private string _newReportNameEnInput = string.Empty;
    private string _newReportNameArInput = string.Empty;
    private string _newReportKindInput = "ExecutiveKpiScorecard";
    private bool _newReportIsShared = true;
    private string _newReportDescriptionInput = string.Empty;

    private string _newPackFiscalYearIdInput = string.Empty;
    private string _newPackAccountingPeriodIdInput = string.Empty;
    private string _newPackAsOfDateInput = string.Empty;
    private string _newPackTitleEnInput = string.Empty;
    private string _newPackTitleArInput = string.Empty;
    private string _newPackNotesInput = string.Empty;
    private string _pdfExportPathInput = string.Empty;
    private string _csvExportPathInput = string.Empty;
    private string? _lastExportedCsvPath;
    private int _lastExportedCsvByteCount;
    private bool _isSelectedPackVerified;

    private bool _isBusy;

    public AnalyticsWorkspaceViewModel(
        IAnalyticsApiClient client,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadScorecardCommand = new AsyncRelayCommand(LoadScorecardAsync, () => !IsBusy);
        PrintExecutiveScorecardCommand = new AsyncRelayCommand(PrintExecutiveScorecardAsync, () => !IsBusy);
        ExportExecutiveScorecardPdfCommand = new AsyncRelayCommand(ExportExecutiveScorecardPdfAsync, () => !IsBusy);
        ExportScorecardCsvCommand = new AsyncRelayCommand(ExportScorecardCsvAsync, () => !IsBusy);

        LoadTrendsCommand = new AsyncRelayCommand(LoadTrendsAsync, () => !IsBusy);
        ExportTrendsCsvCommand = new AsyncRelayCommand(ExportTrendsCsvAsync, () => !IsBusy);

        LoadDimensionalBreakdownCommand = new AsyncRelayCommand(LoadDimensionalBreakdownAsync, () => !IsBusy);

        LoadKpiTargetsCommand = new AsyncRelayCommand(LoadKpiTargetsAsync, () => !IsBusy);
        UpsertKpiTargetCommand = new AsyncRelayCommand(UpsertKpiTargetAsync, () => !IsBusy);
        ArchiveKpiTargetCommand = new AsyncRelayCommand(ArchiveKpiTargetAsync, () => !IsBusy);

        LoadSavedReportsCommand = new AsyncRelayCommand(LoadSavedReportsAsync, () => !IsBusy);
        SaveReportCommand = new AsyncRelayCommand(SaveReportAsync, () => !IsBusy);
        LockSavedReportCommand = new AsyncRelayCommand(LockSavedReportAsync, () => !IsBusy);

        LoadManagementPacksCommand = new AsyncRelayCommand(LoadManagementPacksAsync, () => !IsBusy);
        LoadManagementPackDetailCommand = new AsyncRelayCommand(LoadManagementPackDetailAsync, () => !IsBusy);
        GenerateManagementPackCommand = new AsyncRelayCommand(GenerateManagementPackAsync, () => !IsBusy);
        VerifyManagementPackCommand = new AsyncRelayCommand(VerifyManagementPackAsync, () => !IsBusy);
        PrintManagementPackCommand = new AsyncRelayCommand(PrintManagementPackAsync, () => !IsBusy);
        ExportManagementPackPdfCommand = new AsyncRelayCommand(ExportManagementPackPdfAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> DimensionTypeOptions { get; } =
    [
        "Branch",
        "CostCenter",
        "Project",
        "Department",
        "ProfitCenter"
    ];

    public IReadOnlyList<string> KpiCodeOptions { get; } =
    [
        "CURRENT_RATIO",
        "QUICK_RATIO",
        "WORKING_CAPITAL",
        "GROSS_MARGIN_PCT",
        "NET_PROFIT_MARGIN_PCT",
        "RETURN_ON_ASSETS_PCT",
        "DEBT_TO_EQUITY",
        "DSO_DAYS",
        "DPO_DAYS",
        "INVENTORY_TURNOVER",
        "BUDGET_UTILIZATION_PCT"
    ];

    public IReadOnlyList<string> KpiDirectionOptions { get; } =
    [
        "HigherIsBetter",
        "LowerIsBetter"
    ];

    public IReadOnlyList<string> TargetStatusFilterOptions { get; } =
    [
        "All",
        "Active",
        "Archived"
    ];

    public IReadOnlyList<string> SavedReportKindOptions { get; } =
    [
        "ExecutiveKpiScorecard",
        "MultiPeriodTrend",
        "DimensionalBreakdown",
        "WorkingCapitalSummary"
    ];

    public IReadOnlyList<string> SavedReportKindFilterOptions { get; } =
    [
        "All",
        "ExecutiveKpiScorecard",
        "MultiPeriodTrend",
        "DimensionalBreakdown",
        "WorkingCapitalSummary"
    ];

    public IReadOnlyList<string> SavedReportStatusFilterOptions { get; } =
    [
        "All",
        "Active",
        "Locked"
    ];

    public ObservableCollection<AnalyticsKpiEvaluationResponse> ScorecardKpis { get; } = [];

    public ObservableCollection<AnalyticsPeriodTrendPointResponse> TrendPeriods { get; } = [];

    public ObservableCollection<AnalyticsDimensionalSliceRowResponse> DimensionSlices { get; } = [];

    public ObservableCollection<AnalyticsKpiTargetResponse> KpiTargets { get; } = [];

    public ObservableCollection<AnalyticsSavedReportResponse> SavedReports { get; } = [];

    public ObservableCollection<AnalyticsManagementPackSummaryResponse> ManagementPacks { get; } = [];

    public AnalyticsKpiScorecardResponse? Scorecard
    {
        get => _scorecard;
        private set
        {
            if (SetProperty(ref _scorecard, value))
            {
                OnPropertyChanged(nameof(DisclaimerBannerText));
            }
        }
    }

    public string DisclaimerBannerText
    {
        get
        {
            var isArabic = Localization.CurrentCultureName.StartsWith("ar", StringComparison.OrdinalIgnoreCase);
            if (_scorecard is not null)
            {
                var text = isArabic ? _scorecard.DisclaimerAr : _scorecard.DisclaimerEn;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }

            return T("AnalyticsDefaultNonStatutoryDisclaimer");
        }
    }

    public AnalyticsKpiEvaluationResponse? SelectedKpi
    {
        get => _selectedKpi;
        set => SetProperty(ref _selectedKpi, value);
    }

    public AnalyticsMultiPeriodTrendResponse? Trends
    {
        get => _trends;
        private set => SetProperty(ref _trends, value);
    }

    public AnalyticsDimensionalBreakdownResponse? DimensionalBreakdown
    {
        get => _dimensionalBreakdown;
        private set => SetProperty(ref _dimensionalBreakdown, value);
    }

    public AnalyticsKpiTargetResponse? SelectedKpiTarget
    {
        get => _selectedKpiTarget;
        set => SetProperty(ref _selectedKpiTarget, value);
    }

    public AnalyticsSavedReportResponse? SelectedSavedReport
    {
        get => _selectedSavedReport;
        set => SetProperty(ref _selectedSavedReport, value);
    }

    public AnalyticsManagementPackSummaryResponse? SelectedManagementPack
    {
        get => _selectedManagementPack;
        set => SetProperty(ref _selectedManagementPack, value);
    }

    public AnalyticsManagementPackDetailResponse? SelectedManagementPackDetail
    {
        get => _selectedManagementPackDetail;
        private set => SetProperty(ref _selectedManagementPackDetail, value);
    }

    public AnalyticsManagementPackVerificationResponse? LastPackVerification
    {
        get => _lastPackVerification;
        private set => SetProperty(ref _lastPackVerification, value);
    }

    public PrintLayoutDocument? LastPrintDocument
    {
        get => _lastPrintDocument;
        private set => SetProperty(ref _lastPrintDocument, value);
    }

    public int HealthyCount
    {
        get => _healthyCount;
        private set => SetProperty(ref _healthyCount, value);
    }

    public int WarningCount
    {
        get => _warningCount;
        private set => SetProperty(ref _warningCount, value);
    }

    public int CriticalCount
    {
        get => _criticalCount;
        private set => SetProperty(ref _criticalCount, value);
    }

    public int NotComputableCount
    {
        get => _notComputableCount;
        private set => SetProperty(ref _notComputableCount, value);
    }

    public string FiscalYearCodeDisplay
    {
        get => _fiscalYearCodeDisplay;
        private set => SetProperty(ref _fiscalYearCodeDisplay, value);
    }

    public string AsOfDateDisplay
    {
        get => _asOfDateDisplay;
        private set => SetProperty(ref _asOfDateDisplay, value);
    }

    public string IndicatorClassificationDisplay
    {
        get => _indicatorClassificationDisplay;
        private set => SetProperty(ref _indicatorClassificationDisplay, value);
    }

    public decimal TotalRevenue
    {
        get => _totalRevenue;
        private set => SetProperty(ref _totalRevenue, value);
    }

    public decimal TotalCostOfGoodsSold
    {
        get => _totalCostOfGoodsSold;
        private set => SetProperty(ref _totalCostOfGoodsSold, value);
    }

    public decimal TotalOperatingExpenses
    {
        get => _totalOperatingExpenses;
        private set => SetProperty(ref _totalOperatingExpenses, value);
    }

    public decimal TotalNetIncome
    {
        get => _totalNetIncome;
        private set => SetProperty(ref _totalNetIncome, value);
    }

    public decimal TotalBudget
    {
        get => _totalBudget;
        private set => SetProperty(ref _totalBudget, value);
    }

    public decimal DimensionTotalRevenue
    {
        get => _dimensionTotalRevenue;
        private set => SetProperty(ref _dimensionTotalRevenue, value);
    }

    public decimal DimensionTotalExpenses
    {
        get => _dimensionTotalExpenses;
        private set => SetProperty(ref _dimensionTotalExpenses, value);
    }

    public decimal DimensionTotalNetContribution
    {
        get => _dimensionTotalNetContribution;
        private set => SetProperty(ref _dimensionTotalNetContribution, value);
    }

    public bool IsDimensionalSubset
    {
        get => _isDimensionalSubset;
        private set => SetProperty(ref _isDimensionalSubset, value);
    }

    public string FilterFiscalYearIdInput
    {
        get => _filterFiscalYearIdInput;
        set => SetProperty(ref _filterFiscalYearIdInput, value);
    }

    public string FilterAccountingPeriodIdInput
    {
        get => _filterAccountingPeriodIdInput;
        set => SetProperty(ref _filterAccountingPeriodIdInput, value);
    }

    public string FilterAsOfDateInput
    {
        get => _filterAsOfDateInput;
        set => SetProperty(ref _filterAsOfDateInput, value);
    }

    public string SelectedDimensionTypeInput
    {
        get => _selectedDimensionTypeInput;
        set => SetProperty(ref _selectedDimensionTypeInput, value);
    }

    public string DimensionFromDateInput
    {
        get => _dimensionFromDateInput;
        set => SetProperty(ref _dimensionFromDateInput, value);
    }

    public string DimensionToDateInput
    {
        get => _dimensionToDateInput;
        set => SetProperty(ref _dimensionToDateInput, value);
    }

    public string FilterTargetStatusInput
    {
        get => _filterTargetStatusInput;
        set => SetProperty(ref _filterTargetStatusInput, value);
    }

    public string TargetFiscalYearIdInput
    {
        get => _targetFiscalYearIdInput;
        set => SetProperty(ref _targetFiscalYearIdInput, value);
    }

    public string TargetKpiCodeInput
    {
        get => _targetKpiCodeInput;
        set => SetProperty(ref _targetKpiCodeInput, value);
    }

    public string TargetDirectionInput
    {
        get => _targetDirectionInput;
        set => SetProperty(ref _targetDirectionInput, value);
    }

    public string TargetValueInput
    {
        get => _targetValueInput;
        set => SetProperty(ref _targetValueInput, value);
    }

    public string TargetWarningThresholdInput
    {
        get => _targetWarningThresholdInput;
        set => SetProperty(ref _targetWarningThresholdInput, value);
    }

    public string TargetCriticalThresholdInput
    {
        get => _targetCriticalThresholdInput;
        set => SetProperty(ref _targetCriticalThresholdInput, value);
    }

    public string TargetNotesInput
    {
        get => _targetNotesInput;
        set => SetProperty(ref _targetNotesInput, value);
    }

    public string ArchiveTargetNotesInput
    {
        get => _archiveTargetNotesInput;
        set => SetProperty(ref _archiveTargetNotesInput, value);
    }

    public string FilterSavedReportKindInput
    {
        get => _filterSavedReportKindInput;
        set => SetProperty(ref _filterSavedReportKindInput, value);
    }

    public string FilterSavedReportStatusInput
    {
        get => _filterSavedReportStatusInput;
        set => SetProperty(ref _filterSavedReportStatusInput, value);
    }

    public string NewReportCodeInput
    {
        get => _newReportCodeInput;
        set => SetProperty(ref _newReportCodeInput, value);
    }

    public string NewReportNameEnInput
    {
        get => _newReportNameEnInput;
        set => SetProperty(ref _newReportNameEnInput, value);
    }

    public string NewReportNameArInput
    {
        get => _newReportNameArInput;
        set => SetProperty(ref _newReportNameArInput, value);
    }

    public string NewReportKindInput
    {
        get => _newReportKindInput;
        set => SetProperty(ref _newReportKindInput, value);
    }

    public bool NewReportIsShared
    {
        get => _newReportIsShared;
        set => SetProperty(ref _newReportIsShared, value);
    }

    public string NewReportDescriptionInput
    {
        get => _newReportDescriptionInput;
        set => SetProperty(ref _newReportDescriptionInput, value);
    }

    public string NewPackFiscalYearIdInput
    {
        get => _newPackFiscalYearIdInput;
        set => SetProperty(ref _newPackFiscalYearIdInput, value);
    }

    public string NewPackAccountingPeriodIdInput
    {
        get => _newPackAccountingPeriodIdInput;
        set => SetProperty(ref _newPackAccountingPeriodIdInput, value);
    }

    public string NewPackAsOfDateInput
    {
        get => _newPackAsOfDateInput;
        set => SetProperty(ref _newPackAsOfDateInput, value);
    }

    public string NewPackTitleEnInput
    {
        get => _newPackTitleEnInput;
        set => SetProperty(ref _newPackTitleEnInput, value);
    }

    public string NewPackTitleArInput
    {
        get => _newPackTitleArInput;
        set => SetProperty(ref _newPackTitleArInput, value);
    }

    public string NewPackNotesInput
    {
        get => _newPackNotesInput;
        set => SetProperty(ref _newPackNotesInput, value);
    }

    public string PdfExportPathInput
    {
        get => _pdfExportPathInput;
        set => SetProperty(ref _pdfExportPathInput, value);
    }

    public string CsvExportPathInput
    {
        get => _csvExportPathInput;
        set => SetProperty(ref _csvExportPathInput, value);
    }

    public string? LastExportedCsvPath
    {
        get => _lastExportedCsvPath;
        private set => SetProperty(ref _lastExportedCsvPath, value);
    }

    public int LastExportedCsvByteCount
    {
        get => _lastExportedCsvByteCount;
        private set => SetProperty(ref _lastExportedCsvByteCount, value);
    }

    public bool IsSelectedPackVerified
    {
        get => _isSelectedPackVerified;
        private set => SetProperty(ref _isSelectedPackVerified, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                LoadScorecardCommand.NotifyCanExecuteChanged();
                PrintExecutiveScorecardCommand.NotifyCanExecuteChanged();
                ExportExecutiveScorecardPdfCommand.NotifyCanExecuteChanged();
                ExportScorecardCsvCommand.NotifyCanExecuteChanged();
                LoadTrendsCommand.NotifyCanExecuteChanged();
                ExportTrendsCsvCommand.NotifyCanExecuteChanged();
                LoadDimensionalBreakdownCommand.NotifyCanExecuteChanged();
                LoadKpiTargetsCommand.NotifyCanExecuteChanged();
                UpsertKpiTargetCommand.NotifyCanExecuteChanged();
                ArchiveKpiTargetCommand.NotifyCanExecuteChanged();
                LoadSavedReportsCommand.NotifyCanExecuteChanged();
                SaveReportCommand.NotifyCanExecuteChanged();
                LockSavedReportCommand.NotifyCanExecuteChanged();
                LoadManagementPacksCommand.NotifyCanExecuteChanged();
                LoadManagementPackDetailCommand.NotifyCanExecuteChanged();
                GenerateManagementPackCommand.NotifyCanExecuteChanged();
                VerifyManagementPackCommand.NotifyCanExecuteChanged();
                PrintManagementPackCommand.NotifyCanExecuteChanged();
                ExportManagementPackPdfCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadScorecardCommand { get; }

    public IAsyncRelayCommand PrintExecutiveScorecardCommand { get; }

    public IAsyncRelayCommand ExportExecutiveScorecardPdfCommand { get; }

    public IAsyncRelayCommand ExportScorecardCsvCommand { get; }

    public IAsyncRelayCommand LoadTrendsCommand { get; }

    public IAsyncRelayCommand ExportTrendsCsvCommand { get; }

    public IAsyncRelayCommand LoadDimensionalBreakdownCommand { get; }

    public IAsyncRelayCommand LoadKpiTargetsCommand { get; }

    public IAsyncRelayCommand UpsertKpiTargetCommand { get; }

    public IAsyncRelayCommand ArchiveKpiTargetCommand { get; }

    public IAsyncRelayCommand LoadSavedReportsCommand { get; }

    public IAsyncRelayCommand SaveReportCommand { get; }

    public IAsyncRelayCommand LockSavedReportCommand { get; }

    public IAsyncRelayCommand LoadManagementPacksCommand { get; }

    public IAsyncRelayCommand LoadManagementPackDetailCommand { get; }

    public IAsyncRelayCommand GenerateManagementPackCommand { get; }

    public IAsyncRelayCommand VerifyManagementPackCommand { get; }

    public IAsyncRelayCommand PrintManagementPackCommand { get; }

    public IAsyncRelayCommand ExportManagementPackPdfCommand { get; }

    public PrintLayoutDocument BuildExecutiveScorecardPrintDocument(
        AnalyticsExecutiveScorecardPrintModelResponse model,
        string? applicationVersion = null) =>
        AnalyticsPrintTemplates.ExecutiveScorecard(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public PrintLayoutDocument BuildManagementPackPrintDocument(
        AnalyticsManagementPackPrintModelResponse model,
        string? applicationVersion = null) =>
        AnalyticsPrintTemplates.ManagementPackSummary(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(DisclaimerBannerText));
    }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var scorecard = await _client.GetScorecardAsync(fiscalYearId, periodId, asOfDate, cancellationToken);
            ApplyScorecard(scorecard);

            var trends = await _client.GetTrendsAsync(fiscalYearId, cancellationToken);
            ApplyTrends(trends);

            var breakdown = await _client.GetDimensionalBreakdownAsync(
                SelectedDimensionTypeInput,
                fiscalYearId,
                fromDate: null,
                toDate: null,
                cancellationToken);
            ApplyDimensionalBreakdown(breakdown);

            var targets = await _client.ListKpiTargetsAsync(
                fiscalYearId,
                NormalizeFilter(FilterTargetStatusInput),
                cancellationToken);
            ReplaceCollection(KpiTargets, targets);
            SelectedKpiTarget = KpiTargets.FirstOrDefault();

            var reports = await _client.ListSavedReportsAsync(
                NormalizeFilter(FilterSavedReportKindInput),
                NormalizeFilter(FilterSavedReportStatusInput),
                cancellationToken);
            ReplaceCollection(SavedReports, reports);
            SelectedSavedReport = SavedReports.FirstOrDefault();

            var packs = await _client.ListManagementPacksAsync(cancellationToken);
            ReplaceCollection(ManagementPacks, packs);
            SelectedManagementPack = ManagementPacks.FirstOrDefault();

            SetStatus(
                "AnalyticsWorkspaceLoaded",
                ScorecardKpis.Count,
                TrendPeriods.Count,
                KpiTargets.Count,
                ManagementPacks.Count);
        });
    }

    public async Task LoadScorecardAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var scorecard = await _client.GetScorecardAsync(fiscalYearId, periodId, asOfDate, cancellationToken);
            ApplyScorecard(scorecard);
            SetStatus("AnalyticsScorecardLoaded", scorecard.Kpis.Count, scorecard.WarningCount, scorecard.CriticalCount);
        });
    }

    public async Task PrintExecutiveScorecardAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetScorecardPrintModelAsync(
                fiscalYearId,
                periodId,
                asOfDate,
                purpose: "Print",
                cancellationToken);

            ApplyScorecard(printModel.Scorecard);
            var layout = BuildExecutiveScorecardPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("AnalyticsScorecardPrintPrepared");
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "AnalyticsScorecardPrinted"
                    : "AnalyticsScorecardPrintCancelled");
        });
    }

    public async Task ExportExecutiveScorecardPdfAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetScorecardPrintModelAsync(
                fiscalYearId,
                periodId,
                asOfDate,
                purpose: "Export",
                cancellationToken);

            ApplyScorecard(printModel.Scorecard);
            var layout = BuildExecutiveScorecardPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("AnalyticsScorecardPrintPrepared");
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Analytics-Executive-Scorecard-{printModel.Scorecard.AsOfDate:yyyyMMdd}.pdf")
                : PdfExportPathInput.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus("AnalyticsScorecardPdfExported", result.Pdf.FullPath);
        });
    }

    public async Task ExportScorecardCsvAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var csv = await _client.ExportScorecardCsvAsync(fiscalYearId, periodId, asOfDate, cancellationToken);
            var outputPath = ResolveCsvOutputPath(csv.FileName);
            await WriteCsvFileAsync(outputPath, csv.ContentBytes, cancellationToken);
            LastExportedCsvPath = outputPath;
            LastExportedCsvByteCount = csv.ContentBytes.Length;
            SetStatus("AnalyticsCsvExported", outputPath);
        });
    }

    public async Task LoadTrendsAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var trends = await _client.GetTrendsAsync(fiscalYearId, cancellationToken);
            ApplyTrends(trends);
            SetStatus("AnalyticsTrendsLoaded", trends.Periods.Count, trends.FiscalYearCode);
        });
    }

    public async Task ExportTrendsCsvAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var csv = await _client.ExportTrendsCsvAsync(fiscalYearId, cancellationToken);
            var outputPath = ResolveCsvOutputPath(csv.FileName);
            await WriteCsvFileAsync(outputPath, csv.ContentBytes, cancellationToken);
            LastExportedCsvPath = outputPath;
            LastExportedCsvByteCount = csv.ContentBytes.Length;
            SetStatus("AnalyticsCsvExported", outputPath);
        });
    }

    public async Task LoadDimensionalBreakdownAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        if (!TryParseOptionalDate(DimensionFromDateInput, out var fromDate) ||
            !TryParseOptionalDate(DimensionToDateInput, out var toDate))
        {
            SetStatus("AnalyticsDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var breakdown = await _client.GetDimensionalBreakdownAsync(
                SelectedDimensionTypeInput,
                fiscalYearId,
                fromDate,
                toDate,
                cancellationToken);
            ApplyDimensionalBreakdown(breakdown);
            SetStatus("AnalyticsDimensionsLoaded", breakdown.DimensionType, breakdown.Slices.Count);
        });
    }

    public async Task LoadKpiTargetsAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var targets = await _client.ListKpiTargetsAsync(
                fiscalYearId,
                NormalizeFilter(FilterTargetStatusInput),
                cancellationToken);
            ReplaceCollection(KpiTargets, targets);
            SelectedKpiTarget = KpiTargets.FirstOrDefault();
            SetStatus("AnalyticsKpiTargetsLoaded", targets.Count);
        });
    }

    public async Task UpsertKpiTargetAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(TargetFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        if (string.IsNullOrWhiteSpace(TargetKpiCodeInput) ||
            string.IsNullOrWhiteSpace(TargetDirectionInput))
        {
            SetStatus("AnalyticsTargetRequiredFieldsMissing");
            return;
        }

        if (!TryParseDecimal(TargetValueInput, out var targetValue) ||
            !TryParseDecimal(TargetWarningThresholdInput, out var warningThreshold) ||
            !TryParseDecimal(TargetCriticalThresholdInput, out var criticalThreshold))
        {
            SetStatus("AnalyticsThresholdNumberInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var upserted = await _client.UpsertKpiTargetAsync(
                new UpsertAnalyticsKpiTargetRequest(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: fiscalYearId,
                    KpiCode: TargetKpiCodeInput.Trim(),
                    Direction: TargetDirectionInput.Trim(),
                    TargetValue: targetValue,
                    WarningThreshold: warningThreshold,
                    CriticalThreshold: criticalThreshold,
                    Notes: string.IsNullOrWhiteSpace(TargetNotesInput) ? null : TargetNotesInput.Trim()),
                cancellationToken);

            UpsertKpiTargetItem(upserted);
            TargetNotesInput = string.Empty;
            SetStatus("AnalyticsKpiTargetSaved", upserted.KpiCode);
        });
    }

    public async Task ArchiveKpiTargetAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedKpiTarget;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectKpiTargetFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var archived = await _client.ArchiveKpiTargetAsync(
                selected.Id,
                new ArchiveAnalyticsKpiTargetRequest(
                    RowVersionBase64: selected.RowVersionBase64,
                    Notes: string.IsNullOrWhiteSpace(ArchiveTargetNotesInput) ? null : ArchiveTargetNotesInput.Trim()),
                cancellationToken);

            UpsertKpiTargetItem(archived);
            ArchiveTargetNotesInput = string.Empty;
            SetStatus("AnalyticsKpiTargetArchived", archived.KpiCode);
        });
    }

    public async Task LoadSavedReportsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var reports = await _client.ListSavedReportsAsync(
                NormalizeFilter(FilterSavedReportKindInput),
                NormalizeFilter(FilterSavedReportStatusInput),
                cancellationToken);
            ReplaceCollection(SavedReports, reports);
            SelectedSavedReport = SavedReports.FirstOrDefault();
            SetStatus("AnalyticsSavedReportsLoaded", reports.Count);
        });
    }

    public async Task SaveReportAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewReportCodeInput) ||
            string.IsNullOrWhiteSpace(NewReportNameEnInput) ||
            string.IsNullOrWhiteSpace(NewReportNameArInput) ||
            string.IsNullOrWhiteSpace(NewReportKindInput))
        {
            SetStatus("AnalyticsSavedReportRequiredFieldsMissing");
            return;
        }

        if (!TryParseScorecardFilters(out var fiscalYearId, out var periodId, out var asOfDate))
        {
            return;
        }

        await ExecuteAsync(async () =>
        {
            var filters = new AnalyticsSavedReportFilterRequest(
                FiscalYearId: fiscalYearId,
                AccountingPeriodId: periodId,
                ToDate: asOfDate,
                DimensionType: string.Equals(NewReportKindInput, "DimensionalBreakdown", StringComparison.Ordinal)
                    ? SelectedDimensionTypeInput
                    : null);

            var saved = await _client.SaveReportAsync(
                new SaveAnalyticsReportRequest(
                    CommandId: Guid.NewGuid(),
                    ReportCode: NewReportCodeInput.Trim(),
                    NameEn: NewReportNameEnInput.Trim(),
                    NameAr: NewReportNameArInput.Trim(),
                    Kind: NewReportKindInput.Trim(),
                    Filters: filters,
                    IsShared: NewReportIsShared,
                    Description: string.IsNullOrWhiteSpace(NewReportDescriptionInput)
                        ? null
                        : NewReportDescriptionInput.Trim()),
                cancellationToken);

            UpsertSavedReportItem(saved);
            NewReportCodeInput = string.Empty;
            NewReportNameEnInput = string.Empty;
            NewReportNameArInput = string.Empty;
            NewReportDescriptionInput = string.Empty;
            SetStatus("AnalyticsSavedReportSaved", saved.ReportCode);
        });
    }

    public async Task LockSavedReportAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSavedReport;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectSavedReportFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var locked = await _client.LockSavedReportAsync(
                selected.Id,
                new LockAnalyticsSavedReportRequest(selected.RowVersionBase64),
                cancellationToken);

            UpsertSavedReportItem(locked);
            SetStatus("AnalyticsSavedReportLocked", locked.ReportCode);
        });
    }

    public async Task LoadManagementPacksAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var packs = await _client.ListManagementPacksAsync(cancellationToken);
            ReplaceCollection(ManagementPacks, packs);
            SelectedManagementPack = ManagementPacks.FirstOrDefault();
            SetStatus("AnalyticsManagementPacksLoaded", packs.Count);
        });
    }

    public async Task LoadManagementPackDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedManagementPack;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectManagementPackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetManagementPackAsync(selected.Id, cancellationToken);
            SelectedManagementPackDetail = detail;
            SetStatus("AnalyticsManagementPackDetailLoaded", detail.Summary.PackCode, detail.Summary.KpiCount);
        });
    }

    public async Task GenerateManagementPackAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveLong(NewPackFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return;
        }

        if (!TryParseOptionalPositiveLong(NewPackAccountingPeriodIdInput, out var periodId))
        {
            SetStatus("AnalyticsPeriodIdInvalid");
            return;
        }

        if (!TryParseOptionalDate(NewPackAsOfDateInput, out var asOfDate))
        {
            SetStatus("AnalyticsDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GenerateManagementPackAsync(
                new GenerateAnalyticsManagementPackRequest(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: fiscalYearId,
                    AccountingPeriodId: periodId,
                    AsOfDate: asOfDate,
                    TitleEn: string.IsNullOrWhiteSpace(NewPackTitleEnInput) ? null : NewPackTitleEnInput.Trim(),
                    TitleAr: string.IsNullOrWhiteSpace(NewPackTitleArInput) ? null : NewPackTitleArInput.Trim(),
                    Notes: string.IsNullOrWhiteSpace(NewPackNotesInput) ? null : NewPackNotesInput.Trim()),
                cancellationToken);

            UpsertManagementPackItem(detail.Summary);
            SelectedManagementPackDetail = detail;
            NewPackNotesInput = string.Empty;
            SetStatus("AnalyticsManagementPackGenerated", detail.Summary.PackCode, detail.Summary.KpiCount);
        });
    }

    public async Task VerifyManagementPackAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedManagementPack;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectManagementPackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var verification = await _client.VerifyManagementPackAsync(selected.Id, cancellationToken);
            LastPackVerification = verification;
            IsSelectedPackVerified = verification.IsManifestHashValid;
            SetStatus(
                verification.IsManifestHashValid
                    ? "AnalyticsManagementPackVerified"
                    : "AnalyticsManagementPackVerificationFailed",
                verification.PackCode);
        });
    }

    public async Task PrintManagementPackAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedManagementPack;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectManagementPackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetManagementPackPrintModelAsync(
                selected.Id,
                purpose: "Print",
                cancellationToken);

            LastPackVerification = printModel.Verification;
            IsSelectedPackVerified = printModel.Verification.IsManifestHashValid;
            var layout = BuildManagementPackPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("AnalyticsManagementPackPrintPrepared", printModel.PackSummary.PackCode);
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "AnalyticsManagementPackPrinted"
                    : "AnalyticsManagementPackPrintCancelled",
                printModel.PackSummary.PackCode);
        });
    }

    public async Task ExportManagementPackPdfAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedManagementPack;
        if (selected is null)
        {
            SetStatus("AnalyticsSelectManagementPackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetManagementPackPrintModelAsync(
                selected.Id,
                purpose: "Export",
                cancellationToken);

            LastPackVerification = printModel.Verification;
            IsSelectedPackVerified = printModel.Verification.IsManifestHashValid;
            var layout = BuildManagementPackPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("AnalyticsManagementPackPrintPrepared", printModel.PackSummary.PackCode);
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Analytics-Management-Pack-{printModel.PackSummary.PackCode}.pdf")
                : PdfExportPathInput.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus(
                "AnalyticsManagementPackPdfExported",
                printModel.PackSummary.PackCode,
                result.Pdf.FullPath);
        });
    }

    private void ApplyScorecard(AnalyticsKpiScorecardResponse scorecard)
    {
        Scorecard = scorecard;
        HealthyCount = scorecard.HealthyCount;
        WarningCount = scorecard.WarningCount;
        CriticalCount = scorecard.CriticalCount;
        NotComputableCount = scorecard.NotComputableCount;
        FiscalYearCodeDisplay = scorecard.FiscalYearCode;
        AsOfDateDisplay = scorecard.AsOfDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        IndicatorClassificationDisplay = scorecard.IndicatorClassification;
        ReplaceCollection(ScorecardKpis, scorecard.Kpis);
        SelectedKpi = ScorecardKpis.FirstOrDefault();
    }

    private void ApplyTrends(AnalyticsMultiPeriodTrendResponse trends)
    {
        Trends = trends;
        TotalRevenue = trends.TotalRevenue;
        TotalCostOfGoodsSold = trends.TotalCostOfGoodsSold;
        TotalOperatingExpenses = trends.TotalOperatingExpenses;
        TotalNetIncome = trends.TotalNetIncome;
        TotalBudget = trends.TotalBudget;
        ReplaceCollection(TrendPeriods, trends.Periods);
    }

    private void ApplyDimensionalBreakdown(AnalyticsDimensionalBreakdownResponse breakdown)
    {
        DimensionalBreakdown = breakdown;
        DimensionTotalRevenue = breakdown.TotalRevenue;
        DimensionTotalExpenses = breakdown.TotalExpenses;
        DimensionTotalNetContribution = breakdown.TotalNetContribution;
        IsDimensionalSubset = breakdown.IsDimensionalSubset;
        ReplaceCollection(DimensionSlices, breakdown.Slices);
    }

    private void UpsertKpiTargetItem(AnalyticsKpiTargetResponse target)
    {
        for (var i = 0; i < KpiTargets.Count; i++)
        {
            if (KpiTargets[i].Id == target.Id)
            {
                KpiTargets[i] = target;
                SelectedKpiTarget = target;
                return;
            }
        }

        KpiTargets.Insert(0, target);
        SelectedKpiTarget = target;
    }

    private void UpsertSavedReportItem(AnalyticsSavedReportResponse report)
    {
        for (var i = 0; i < SavedReports.Count; i++)
        {
            if (SavedReports[i].Id == report.Id)
            {
                SavedReports[i] = report;
                SelectedSavedReport = report;
                return;
            }
        }

        SavedReports.Insert(0, report);
        SelectedSavedReport = report;
    }

    private void UpsertManagementPackItem(AnalyticsManagementPackSummaryResponse pack)
    {
        for (var i = 0; i < ManagementPacks.Count; i++)
        {
            if (ManagementPacks[i].Id == pack.Id)
            {
                ManagementPacks[i] = pack;
                SelectedManagementPack = pack;
                return;
            }
        }

        ManagementPacks.Insert(0, pack);
        SelectedManagementPack = pack;
    }

    private bool TryParseScorecardFilters(
        out long? fiscalYearId,
        out long? accountingPeriodId,
        out DateOnly? asOfDate)
    {
        fiscalYearId = null;
        accountingPeriodId = null;
        asOfDate = null;

        if (!TryParseOptionalPositiveLong(FilterFiscalYearIdInput, out fiscalYearId))
        {
            SetStatus("AnalyticsFiscalYearIdInvalid");
            return false;
        }

        if (!TryParseOptionalPositiveLong(FilterAccountingPeriodIdInput, out accountingPeriodId))
        {
            SetStatus("AnalyticsPeriodIdInvalid");
            return false;
        }

        if (!TryParseOptionalDate(FilterAsOfDateInput, out asOfDate))
        {
            SetStatus("AnalyticsDateInvalid");
            return false;
        }

        return true;
    }

    private string ResolveCsvOutputPath(string suggestedFileName)
    {
        if (!string.IsNullOrWhiteSpace(CsvExportPathInput))
        {
            return CsvExportPathInput.Trim();
        }

        var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(suggestedFileName)
            ? "analytics-export.csv"
            : suggestedFileName.Trim());
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            safeName);
    }

    private static async Task WriteCsvFileAsync(
        string outputPath,
        byte[] contentBytes,
        CancellationToken cancellationToken)
    {
        var directory = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrWhiteSpace(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await File.WriteAllBytesAsync(outputPath, contentBytes, cancellationToken);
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
        catch (AnalyticsApiException ex)
        {
            SetStatus(
                "AnalyticsServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (AnalyticsOutcomeUnknownException ex)
        {
            SetStatus("AnalyticsOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("AnalyticsOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static string? NormalizeFilter(string? raw) =>
        string.IsNullOrWhiteSpace(raw) || string.Equals(raw.Trim(), "All", StringComparison.OrdinalIgnoreCase)
            ? null
            : raw.Trim();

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

    private static bool TryParseOptionalDate(string? raw, out DateOnly? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (DateOnly.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseDecimal(string? raw, out decimal value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            decimal.TryParse(raw.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = 0m;
        return false;
    }

    private static string ResolveApplicationVersion() =>
        Assembly.GetEntryAssembly()?.GetName().Version?.ToString() ??
        Assembly.GetExecutingAssembly().GetName().Version?.ToString() ??
        "1.0.0";

    private static void ReplaceCollection<T>(ObservableCollection<T> target, IEnumerable<T> items)
    {
        target.Clear();
        foreach (var item in items)
        {
            target.Add(item);
        }
    }
}
