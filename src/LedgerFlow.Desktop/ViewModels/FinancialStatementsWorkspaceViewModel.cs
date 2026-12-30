using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class FinancialStatementsWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IFinancialStatementsApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private string _fiscalYearIdInput = "1";
    private string _fromDateInput = string.Empty;
    private string _toDateInput = string.Empty;
    private string _comparativeFiscalYearIdInput = string.Empty;
    private string _comparativeFromDateInput = string.Empty;
    private string _comparativeToDateInput = string.Empty;
    private string _reportMappingVersionIdInput = string.Empty;
    private string _dimensionKindInput = "None";
    private string _dimensionIdInput = string.Empty;
    private bool _includeNotes = true;
    private string _packageCodeInput = "FS-ANNUAL";
    private string _workflowApprovalRequestIdInput = string.Empty;

    private FinancialStatementPackageResponse? _currentPackage;
    private string _fiscalYearCode = string.Empty;
    private string _periodRangeDisplay = string.Empty;
    private string _comparativePeriodRangeDisplay = string.Empty;
    private string _mappingSummaryDisplay = string.Empty;
    private string _contentSha256 = string.Empty;
    private string _legalClaimDisclaimer = string.Empty;
    private string _entityProfile = string.Empty;
    private bool _hasComparative;
    private bool _isDimensionalSubset;
    private bool _isYearClosed;

    private decimal _totalAssets;
    private decimal _totalLiabilities;
    private decimal _totalEquity;
    private decimal _accountingEquationDifference;
    private bool _sofpIsBalanced;

    private decimal _totalRevenue;
    private decimal _totalExpenses;
    private decimal _netIncome;
    private decimal _otherComprehensiveIncome;
    private decimal _totalComprehensiveIncome;

    private decimal _soceOpeningEquity;
    private decimal _soceNetIncome;
    private decimal _soceOtherComprehensiveIncome;
    private decimal _soceOtherEquityMovements;
    private decimal _soceClosingEquity;
    private decimal _soceReconciliationDifference;
    private bool _soceIsReconciled;

    private decimal _operatingCashFlow;
    private decimal _investingCashFlow;
    private decimal _financingCashFlow;
    private decimal _netChangeInCash;
    private decimal _openingCash;
    private decimal _closingCash;
    private decimal _sofpCashAndBankTotal;
    private decimal _cashFlowReconciliationDifference;
    private decimal _cashToSofpDifference;
    private bool _cashFlowIsReconciled;

    private int _ppeActiveAssetCount;
    private decimal _ppeGrossCostBase;
    private decimal _ppeAccumulatedDepreciationBase;
    private decimal _ppeNetBookValueBase;
    private int _inventoryStockedItemCount;
    private decimal _inventoryTotalCarryingValueBase;
    private string _inventoryValuationMethod = string.Empty;
    private string _activationGateStatus = string.Empty;
    private string _periodCloseSummary = string.Empty;

    private FinancialStatementLineResponse? _selectedStatementLine;
    private string _drilldownHeader = string.Empty;
    private decimal _drilldownTotalDebit;
    private decimal _drilldownTotalCredit;
    private decimal _drilldownSignedAmount;

    private PublishedFinancialStatementPackageSummaryResponse? _selectedPublishedPackage;
    private PrintLayoutDocument? _lastPrintDocument;
    private string _pdfExportPathInput = string.Empty;
    private bool _isBusy;

    public FinancialStatementsWorkspaceViewModel(
        IFinancialStatementsApiClient client,
        LocalizationService? localizationService = null,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        LoadPackageCommand = new AsyncRelayCommand(LoadPackageAsync, () => !IsBusy);
        DrilldownLineCommand = new AsyncRelayCommand(DrilldownLineAsync, () => !IsBusy);
        PublishPackageCommand = new AsyncRelayCommand(PublishPackageAsync, () => !IsBusy);
        LoadPublishedPackagesCommand = new AsyncRelayCommand(LoadPublishedPackagesAsync, () => !IsBusy);
        LoadPublishedPackageDetailCommand = new AsyncRelayCommand(LoadPublishedPackageDetailAsync, () => !IsBusy);
        PreparePrintDocumentCommand = new AsyncRelayCommand(PreparePrintDocumentAsync, () => !IsBusy);
        ExportPdfCommand = new AsyncRelayCommand(ExportPdfAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> DimensionKindOptions { get; } =
    [
        "None",
        "Branch",
        "CostCenter",
        "Department",
        "Project",
        "ProfitCenter"
    ];

    public ObservableCollection<FinancialStatementLineResponse> SofpLines { get; } = [];

    public ObservableCollection<FinancialStatementLineResponse> SoplLines { get; } = [];

    public ObservableCollection<CashFlowLineResponse> CashFlowLines { get; } = [];

    public ObservableCollection<string> Warnings { get; } = [];

    public ObservableCollection<FinancialStatementPolicyNoteResponse> ActivePolicies { get; } = [];

    public ObservableCollection<FinancialStatementCashBankAccountDisclosureResponse> CashAndBankDisclosures { get; } = [];

    public ObservableCollection<FinancialStatementDrilldownEntryResponse> DrilldownEntries { get; } = [];

    public ObservableCollection<PublishedFinancialStatementPackageSummaryResponse> PublishedPackages { get; } = [];

    public string FiscalYearIdInput
    {
        get => _fiscalYearIdInput;
        set => SetProperty(ref _fiscalYearIdInput, value);
    }

    public string FromDateInput
    {
        get => _fromDateInput;
        set => SetProperty(ref _fromDateInput, value);
    }

    public string ToDateInput
    {
        get => _toDateInput;
        set => SetProperty(ref _toDateInput, value);
    }

    public string ComparativeFiscalYearIdInput
    {
        get => _comparativeFiscalYearIdInput;
        set => SetProperty(ref _comparativeFiscalYearIdInput, value);
    }

    public string ComparativeFromDateInput
    {
        get => _comparativeFromDateInput;
        set => SetProperty(ref _comparativeFromDateInput, value);
    }

    public string ComparativeToDateInput
    {
        get => _comparativeToDateInput;
        set => SetProperty(ref _comparativeToDateInput, value);
    }

    public string ReportMappingVersionIdInput
    {
        get => _reportMappingVersionIdInput;
        set => SetProperty(ref _reportMappingVersionIdInput, value);
    }

    public string DimensionKindInput
    {
        get => _dimensionKindInput;
        set => SetProperty(ref _dimensionKindInput, value);
    }

    public string DimensionIdInput
    {
        get => _dimensionIdInput;
        set => SetProperty(ref _dimensionIdInput, value);
    }

    public bool IncludeNotes
    {
        get => _includeNotes;
        set => SetProperty(ref _includeNotes, value);
    }

    public string PackageCodeInput
    {
        get => _packageCodeInput;
        set => SetProperty(ref _packageCodeInput, value);
    }

    public string WorkflowApprovalRequestIdInput
    {
        get => _workflowApprovalRequestIdInput;
        set => SetProperty(ref _workflowApprovalRequestIdInput, value);
    }

    public FinancialStatementPackageResponse? CurrentPackage
    {
        get => _currentPackage;
        private set => SetProperty(ref _currentPackage, value);
    }

    public string FiscalYearCode
    {
        get => _fiscalYearCode;
        private set => SetProperty(ref _fiscalYearCode, value);
    }

    public string PeriodRangeDisplay
    {
        get => _periodRangeDisplay;
        private set => SetProperty(ref _periodRangeDisplay, value);
    }

    public string ComparativePeriodRangeDisplay
    {
        get => _comparativePeriodRangeDisplay;
        private set => SetProperty(ref _comparativePeriodRangeDisplay, value);
    }

    public string MappingSummaryDisplay
    {
        get => _mappingSummaryDisplay;
        private set => SetProperty(ref _mappingSummaryDisplay, value);
    }

    public string ContentSha256
    {
        get => _contentSha256;
        private set => SetProperty(ref _contentSha256, value);
    }

    public string LegalClaimDisclaimer
    {
        get => _legalClaimDisclaimer;
        private set => SetProperty(ref _legalClaimDisclaimer, value);
    }

    public string EntityProfile
    {
        get => _entityProfile;
        private set => SetProperty(ref _entityProfile, value);
    }

    public bool HasComparative
    {
        get => _hasComparative;
        private set => SetProperty(ref _hasComparative, value);
    }

    public bool IsDimensionalSubset
    {
        get => _isDimensionalSubset;
        private set => SetProperty(ref _isDimensionalSubset, value);
    }

    public bool IsYearClosed
    {
        get => _isYearClosed;
        private set => SetProperty(ref _isYearClosed, value);
    }

    public decimal TotalAssets
    {
        get => _totalAssets;
        private set => SetProperty(ref _totalAssets, value);
    }

    public decimal TotalLiabilities
    {
        get => _totalLiabilities;
        private set => SetProperty(ref _totalLiabilities, value);
    }

    public decimal TotalEquity
    {
        get => _totalEquity;
        private set => SetProperty(ref _totalEquity, value);
    }

    public decimal AccountingEquationDifference
    {
        get => _accountingEquationDifference;
        private set => SetProperty(ref _accountingEquationDifference, value);
    }

    public bool SofpIsBalanced
    {
        get => _sofpIsBalanced;
        private set => SetProperty(ref _sofpIsBalanced, value);
    }

    public decimal TotalRevenue
    {
        get => _totalRevenue;
        private set => SetProperty(ref _totalRevenue, value);
    }

    public decimal TotalExpenses
    {
        get => _totalExpenses;
        private set => SetProperty(ref _totalExpenses, value);
    }

    public decimal NetIncome
    {
        get => _netIncome;
        private set => SetProperty(ref _netIncome, value);
    }

    public decimal OtherComprehensiveIncome
    {
        get => _otherComprehensiveIncome;
        private set => SetProperty(ref _otherComprehensiveIncome, value);
    }

    public decimal TotalComprehensiveIncome
    {
        get => _totalComprehensiveIncome;
        private set => SetProperty(ref _totalComprehensiveIncome, value);
    }

    public decimal SoceOpeningEquity
    {
        get => _soceOpeningEquity;
        private set => SetProperty(ref _soceOpeningEquity, value);
    }

    public decimal SoceNetIncome
    {
        get => _soceNetIncome;
        private set => SetProperty(ref _soceNetIncome, value);
    }

    public decimal SoceOtherComprehensiveIncome
    {
        get => _soceOtherComprehensiveIncome;
        private set => SetProperty(ref _soceOtherComprehensiveIncome, value);
    }

    public decimal SoceOtherEquityMovements
    {
        get => _soceOtherEquityMovements;
        private set => SetProperty(ref _soceOtherEquityMovements, value);
    }

    public decimal SoceClosingEquity
    {
        get => _soceClosingEquity;
        private set => SetProperty(ref _soceClosingEquity, value);
    }

    public decimal SoceReconciliationDifference
    {
        get => _soceReconciliationDifference;
        private set => SetProperty(ref _soceReconciliationDifference, value);
    }

    public bool SoceIsReconciled
    {
        get => _soceIsReconciled;
        private set => SetProperty(ref _soceIsReconciled, value);
    }

    public decimal OperatingCashFlow
    {
        get => _operatingCashFlow;
        private set => SetProperty(ref _operatingCashFlow, value);
    }

    public decimal InvestingCashFlow
    {
        get => _investingCashFlow;
        private set => SetProperty(ref _investingCashFlow, value);
    }

    public decimal FinancingCashFlow
    {
        get => _financingCashFlow;
        private set => SetProperty(ref _financingCashFlow, value);
    }

    public decimal NetChangeInCash
    {
        get => _netChangeInCash;
        private set => SetProperty(ref _netChangeInCash, value);
    }

    public decimal OpeningCash
    {
        get => _openingCash;
        private set => SetProperty(ref _openingCash, value);
    }

    public decimal ClosingCash
    {
        get => _closingCash;
        private set => SetProperty(ref _closingCash, value);
    }

    public decimal SofpCashAndBankTotal
    {
        get => _sofpCashAndBankTotal;
        private set => SetProperty(ref _sofpCashAndBankTotal, value);
    }

    public decimal CashFlowReconciliationDifference
    {
        get => _cashFlowReconciliationDifference;
        private set => SetProperty(ref _cashFlowReconciliationDifference, value);
    }

    public decimal CashToSofpDifference
    {
        get => _cashToSofpDifference;
        private set => SetProperty(ref _cashToSofpDifference, value);
    }

    public bool CashFlowIsReconciled
    {
        get => _cashFlowIsReconciled;
        private set => SetProperty(ref _cashFlowIsReconciled, value);
    }

    public int PpeActiveAssetCount
    {
        get => _ppeActiveAssetCount;
        private set => SetProperty(ref _ppeActiveAssetCount, value);
    }

    public decimal PpeGrossCostBase
    {
        get => _ppeGrossCostBase;
        private set => SetProperty(ref _ppeGrossCostBase, value);
    }

    public decimal PpeAccumulatedDepreciationBase
    {
        get => _ppeAccumulatedDepreciationBase;
        private set => SetProperty(ref _ppeAccumulatedDepreciationBase, value);
    }

    public decimal PpeNetBookValueBase
    {
        get => _ppeNetBookValueBase;
        private set => SetProperty(ref _ppeNetBookValueBase, value);
    }

    public int InventoryStockedItemCount
    {
        get => _inventoryStockedItemCount;
        private set => SetProperty(ref _inventoryStockedItemCount, value);
    }

    public decimal InventoryTotalCarryingValueBase
    {
        get => _inventoryTotalCarryingValueBase;
        private set => SetProperty(ref _inventoryTotalCarryingValueBase, value);
    }

    public string InventoryValuationMethod
    {
        get => _inventoryValuationMethod;
        private set => SetProperty(ref _inventoryValuationMethod, value);
    }

    public string ActivationGateStatus
    {
        get => _activationGateStatus;
        private set => SetProperty(ref _activationGateStatus, value);
    }

    public string PeriodCloseSummary
    {
        get => _periodCloseSummary;
        private set => SetProperty(ref _periodCloseSummary, value);
    }

    public FinancialStatementLineResponse? SelectedStatementLine
    {
        get => _selectedStatementLine;
        set => SetProperty(ref _selectedStatementLine, value);
    }

    public string DrilldownHeader
    {
        get => _drilldownHeader;
        private set => SetProperty(ref _drilldownHeader, value);
    }

    public decimal DrilldownTotalDebit
    {
        get => _drilldownTotalDebit;
        private set => SetProperty(ref _drilldownTotalDebit, value);
    }

    public decimal DrilldownTotalCredit
    {
        get => _drilldownTotalCredit;
        private set => SetProperty(ref _drilldownTotalCredit, value);
    }

    public decimal DrilldownSignedAmount
    {
        get => _drilldownSignedAmount;
        private set => SetProperty(ref _drilldownSignedAmount, value);
    }

    public PublishedFinancialStatementPackageSummaryResponse? SelectedPublishedPackage
    {
        get => _selectedPublishedPackage;
        set => SetProperty(ref _selectedPublishedPackage, value);
    }

    public PrintLayoutDocument? LastPrintDocument
    {
        get => _lastPrintDocument;
        private set => SetProperty(ref _lastPrintDocument, value);
    }

    public string PdfExportPathInput
    {
        get => _pdfExportPathInput;
        set => SetProperty(ref _pdfExportPathInput, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadPackageCommand.NotifyCanExecuteChanged();
                DrilldownLineCommand.NotifyCanExecuteChanged();
                PublishPackageCommand.NotifyCanExecuteChanged();
                LoadPublishedPackagesCommand.NotifyCanExecuteChanged();
                LoadPublishedPackageDetailCommand.NotifyCanExecuteChanged();
                PreparePrintDocumentCommand.NotifyCanExecuteChanged();
                ExportPdfCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadPackageCommand { get; }

    public IAsyncRelayCommand DrilldownLineCommand { get; }

    public IAsyncRelayCommand PublishPackageCommand { get; }

    public IAsyncRelayCommand LoadPublishedPackagesCommand { get; }

    public IAsyncRelayCommand LoadPublishedPackageDetailCommand { get; }

    public IAsyncRelayCommand PreparePrintDocumentCommand { get; }

    public IAsyncRelayCommand ExportPdfCommand { get; }

    public PrintLayoutDocument BuildPrintDocument(
        FinancialStatementPrintModelResponse model,
        string? applicationVersion = null) =>
        FinancialStatementPrintTemplates.Package(
            model,
            string.IsNullOrWhiteSpace(applicationVersion)
                ? ResolveApplicationVersion()
                : applicationVersion,
            Localization.CurrentCultureName);

    private static string ResolveApplicationVersion() =>
        typeof(FinancialStatementsWorkspaceViewModel).Assembly.GetName().Version?.ToString(3)
        ?? "0.15.1";

    public async Task LoadPackageAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseFilters(out var filters, out var errorKey))
        {
            SetStatus(errorKey);
            return;
        }

        await ExecuteAsync(async () =>
        {
            var package = await _client.GetPackageAsync(
                filters.FiscalYearId,
                filters.FromDate,
                filters.ToDate,
                filters.ComparativeFiscalYearId,
                filters.ComparativeFromDate,
                filters.ComparativeToDate,
                filters.ReportMappingVersionId,
                filters.DimensionKind,
                filters.DimensionId,
                IncludeNotes,
                cancellationToken);

            ApplyPackage(package);
            SetStatus(
                "FinancialStatementsPackageLoaded",
                package.FiscalYearCode,
                package.Sofp.Lines.Count,
                package.Sopl.Lines.Count);
        });
    }

    public async Task DrilldownLineAsync(CancellationToken cancellationToken = default)
    {
        var package = CurrentPackage;
        if (package is null)
        {
            SetStatus("FinancialStatementsLoadPackageFirst");
            return;
        }

        var selectedLine = SelectedStatementLine;
        if (selectedLine is null)
        {
            SetStatus("FinancialStatementsSelectLineFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var drilldown = await _client.GetLineDrilldownAsync(
                package.ReportMappingVersionId,
                selectedLine.LineCode,
                package.FromDate,
                package.ToDate,
                string.Equals(package.DimensionKind, "None", StringComparison.Ordinal)
                    ? null
                    : package.DimensionKind,
                package.DimensionId,
                cancellationToken);

            ApplyDrilldown(drilldown);
            SetStatus(
                "FinancialStatementsDrilldownLoaded",
                drilldown.LineCode,
                drilldown.Entries.Count);
        });
    }

    public async Task PublishPackageAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(PackageCodeInput))
        {
            SetStatus("FinancialStatementsPackageCodeRequired");
            return;
        }

        if (!TryParseFilters(out var filters, out var errorKey))
        {
            SetStatus(errorKey);
            return;
        }

        if (!TryParseOptionalPositiveId(WorkflowApprovalRequestIdInput, out var workflowRequestId))
        {
            SetStatus("FinancialStatementsWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var published = await _client.PublishPackageAsync(
                new PublishFinancialStatementPackageRequest(
                    Guid.NewGuid(),
                    PackageCodeInput.Trim(),
                    filters.FiscalYearId,
                    filters.FromDate,
                    filters.ToDate,
                    filters.ComparativeFiscalYearId,
                    filters.ComparativeFromDate,
                    filters.ComparativeToDate,
                    filters.ReportMappingVersionId,
                    workflowRequestId),
                cancellationToken);

            if (published.Package is not null)
            {
                ApplyPackage(published.Package);
            }

            var list = await _client.ListPublishedPackagesAsync(
                packageCode: null,
                fiscalYearId: filters.FiscalYearId,
                cancellationToken: cancellationToken);
            ReplaceCollection(PublishedPackages, list);
            SelectedPublishedPackage = PublishedPackages.FirstOrDefault(p => p.Id == published.Summary.Id)
                ?? PublishedPackages.FirstOrDefault();

            SetStatus(
                "FinancialStatementsPackagePublished",
                published.Summary.PackageCode,
                published.Summary.VersionNumber);
        });
    }

    public async Task LoadPublishedPackagesAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveId(FiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("FinancialStatementsFiscalYearIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var packages = await _client.ListPublishedPackagesAsync(
                packageCode: null,
                fiscalYearId: fiscalYearId,
                cancellationToken: cancellationToken);

            var previousId = SelectedPublishedPackage?.Id;
            ReplaceCollection(PublishedPackages, packages);
            SelectedPublishedPackage = previousId.HasValue
                ? PublishedPackages.FirstOrDefault(p => p.Id == previousId.Value) ?? PublishedPackages.FirstOrDefault()
                : PublishedPackages.FirstOrDefault();

            SetStatus("FinancialStatementsPublishedListLoaded", PublishedPackages.Count);
        });
    }

    public async Task LoadPublishedPackageDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPublishedPackage;
        if (selected is null)
        {
            SetStatus("FinancialStatementsSelectPublishedFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetPublishedPackageAsync(selected.Id, cancellationToken);
            if (detail.Package is not null)
            {
                ApplyPackage(detail.Package);
            }

            SetStatus(
                "FinancialStatementsPublishedDetailLoaded",
                detail.Summary.PackageCode,
                detail.Summary.VersionNumber);
        });
    }

    public async Task PreparePrintDocumentAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseFilters(out var filters, out var errorKey))
        {
            SetStatus(errorKey);
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetPackagePrintModelAsync(
                filters.FiscalYearId,
                filters.FromDate,
                filters.ToDate,
                filters.ComparativeFiscalYearId,
                filters.ComparativeFromDate,
                filters.ComparativeToDate,
                filters.ReportMappingVersionId,
                filters.DimensionKind,
                filters.DimensionId,
                IncludeNotes,
                purpose: "Print",
                cancellationToken: cancellationToken);

            ApplyPackage(printModel.Package);
            var layout = BuildPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus(
                    "FinancialStatementsPrintReady",
                    printModel.Package.FiscalYearCode,
                    layout.CultureName);
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "FinancialStatementsPrinted"
                    : "FinancialStatementsPrintCancelled",
                printModel.Package.FiscalYearCode);
        });
    }

    public async Task ExportPdfAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseFilters(out var filters, out var errorKey))
        {
            SetStatus(errorKey);
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetPackagePrintModelAsync(
                filters.FiscalYearId,
                filters.FromDate,
                filters.ToDate,
                filters.ComparativeFiscalYearId,
                filters.ComparativeFromDate,
                filters.ComparativeToDate,
                filters.ReportMappingVersionId,
                filters.DimensionKind,
                filters.DimensionId,
                IncludeNotes,
                purpose: "Export",
                cancellationToken: cancellationToken);

            ApplyPackage(printModel.Package);
            var layout = BuildPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus(
                    "FinancialStatementsPrintReady",
                    printModel.Package.FiscalYearCode,
                    layout.CultureName);
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Financial-Statements-{printModel.Package.FiscalYearCode}-{printModel.Package.ToDate:yyyyMMdd}.pdf")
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
                "FinancialStatementsPdfExported",
                printModel.Package.FiscalYearCode,
                result.Pdf.FullPath);
        });
    }

    private void ApplyPackage(FinancialStatementPackageResponse package)
    {
        CurrentPackage = package;
        FiscalYearCode = package.FiscalYearCode;
        PeriodRangeDisplay = $"{package.FromDate:yyyy-MM-dd} — {package.ToDate:yyyy-MM-dd}";
        ComparativePeriodRangeDisplay = package.HasComparative &&
            package.ComparativeFromDate.HasValue &&
            package.ComparativeToDate.HasValue
            ? $"{package.ComparativeFiscalYearCode}: {package.ComparativeFromDate.Value:yyyy-MM-dd} — {package.ComparativeToDate.Value:yyyy-MM-dd}"
            : string.Empty;
        MappingSummaryDisplay = $"{package.MappingCode} v{package.MappingVersionNumber.ToString(CultureInfo.InvariantCulture)}";
        ContentSha256 = package.ContentSha256;
        LegalClaimDisclaimer = package.LegalClaimDisclaimer;
        EntityProfile = package.EntityProfile;
        HasComparative = package.HasComparative;
        IsDimensionalSubset = package.IsDimensionalSubset;
        IsYearClosed = package.IsYearClosed;

        TotalAssets = package.Sofp.TotalAssets;
        TotalLiabilities = package.Sofp.TotalLiabilities;
        TotalEquity = package.Sofp.TotalEquity;
        AccountingEquationDifference = package.Sofp.AccountingEquationDifference;
        SofpIsBalanced = package.Sofp.IsBalanced;

        TotalRevenue = package.Sopl.TotalRevenue;
        TotalExpenses = package.Sopl.TotalExpenses;
        NetIncome = package.Sopl.NetIncome;
        OtherComprehensiveIncome = package.Sopl.OtherComprehensiveIncome;
        TotalComprehensiveIncome = package.Sopl.TotalComprehensiveIncome;

        SoceOpeningEquity = package.Soce.OpeningEquity;
        SoceNetIncome = package.Soce.NetIncome;
        SoceOtherComprehensiveIncome = package.Soce.OtherComprehensiveIncome;
        SoceOtherEquityMovements = package.Soce.OtherEquityMovements;
        SoceClosingEquity = package.Soce.ClosingEquity;
        SoceReconciliationDifference = package.Soce.ReconciliationDifferenceToSofp;
        SoceIsReconciled = package.Soce.IsReconciled;

        OperatingCashFlow = package.CashFlows.OperatingCashFlow;
        InvestingCashFlow = package.CashFlows.InvestingCashFlow;
        FinancingCashFlow = package.CashFlows.FinancingCashFlow;
        NetChangeInCash = package.CashFlows.NetChangeInCash;
        OpeningCash = package.CashFlows.OpeningCash;
        ClosingCash = package.CashFlows.ClosingCash;
        SofpCashAndBankTotal = package.CashFlows.SofpCashAndBankTotal;
        CashFlowReconciliationDifference = package.CashFlows.ReconciliationDifference;
        CashToSofpDifference = package.CashFlows.CashToSofpDifference;
        CashFlowIsReconciled = package.CashFlows.IsReconciled;

        ReplaceCollection(SofpLines, package.Sofp.Lines);
        ReplaceCollection(SoplLines, package.Sopl.Lines);
        ReplaceCollection(CashFlowLines, package.CashFlows.Lines);
        ReplaceCollection(Warnings, package.Warnings);

        if (package.Notes is not null)
        {
            ReplaceCollection(ActivePolicies, package.Notes.ActivePolicies);
            ReplaceCollection(CashAndBankDisclosures, package.Notes.CashAndBankAccounts);
            PpeActiveAssetCount = package.Notes.PropertyPlantAndEquipment.ActiveAssetCount;
            PpeGrossCostBase = package.Notes.PropertyPlantAndEquipment.GrossCostBase;
            PpeAccumulatedDepreciationBase = package.Notes.PropertyPlantAndEquipment.AccumulatedDepreciationBase;
            PpeNetBookValueBase = package.Notes.PropertyPlantAndEquipment.NetBookValueBase;
            InventoryStockedItemCount = package.Notes.Inventory.StockedItemCount;
            InventoryTotalCarryingValueBase = package.Notes.Inventory.TotalCarryingValueBase;
            InventoryValuationMethod = package.Notes.Inventory.ActiveValuationMethod ?? string.Empty;
            ActivationGateStatus = package.Notes.ProductionActivationGate.Status;
            PeriodCloseSummary =
                $"{package.Notes.PeriodCloseStatus.HardClosedPeriodCount}H / " +
                $"{package.Notes.PeriodCloseStatus.SoftClosedPeriodCount}S / " +
                $"{package.Notes.PeriodCloseStatus.OpenPeriodCount}O";
        }
        else
        {
            ActivePolicies.Clear();
            CashAndBankDisclosures.Clear();
            PpeActiveAssetCount = 0;
            PpeGrossCostBase = 0m;
            PpeAccumulatedDepreciationBase = 0m;
            PpeNetBookValueBase = 0m;
            InventoryStockedItemCount = 0;
            InventoryTotalCarryingValueBase = 0m;
            InventoryValuationMethod = string.Empty;
            ActivationGateStatus = string.Empty;
            PeriodCloseSummary = string.Empty;
        }
    }

    private void ApplyDrilldown(FinancialStatementDrilldownResponse drilldown)
    {
        DrilldownHeader = $"{drilldown.LineCode} — {drilldown.NameEn}";
        DrilldownTotalDebit = drilldown.TotalDebit;
        DrilldownTotalCredit = drilldown.TotalCredit;
        DrilldownSignedAmount = drilldown.SignedLineAmount;
        ReplaceCollection(DrilldownEntries, drilldown.Entries);
    }

    private bool TryParseFilters(out ParsedFilters filters, out string errorKey)
    {
        filters = default;
        errorKey = string.Empty;

        if (!TryParseOptionalPositiveId(FiscalYearIdInput, out var fiscalYearId))
        {
            errorKey = "FinancialStatementsFiscalYearIdInvalid";
            return false;
        }

        if (!TryParseOptionalDate(FromDateInput, out var fromDate) ||
            !TryParseOptionalDate(ToDateInput, out var toDate))
        {
            errorKey = "FinancialStatementsDateInvalid";
            return false;
        }

        if (!TryParseOptionalPositiveId(ComparativeFiscalYearIdInput, out var comparativeFiscalYearId))
        {
            errorKey = "FinancialStatementsComparativeFiscalYearIdInvalid";
            return false;
        }

        if (!TryParseOptionalDate(ComparativeFromDateInput, out var comparativeFromDate) ||
            !TryParseOptionalDate(ComparativeToDateInput, out var comparativeToDate))
        {
            errorKey = "FinancialStatementsDateInvalid";
            return false;
        }

        if (!TryParseOptionalPositiveId(ReportMappingVersionIdInput, out var reportMappingVersionId))
        {
            errorKey = "FinancialStatementsMappingVersionIdInvalid";
            return false;
        }

        if (!TryParseOptionalPositiveId(DimensionIdInput, out var dimensionId))
        {
            errorKey = "FinancialStatementsDimensionIdInvalid";
            return false;
        }

        var normalizedDimensionKind = string.IsNullOrWhiteSpace(DimensionKindInput) ||
            string.Equals(DimensionKindInput.Trim(), "None", StringComparison.OrdinalIgnoreCase)
            ? null
            : DimensionKindInput.Trim();

        filters = new ParsedFilters(
            fiscalYearId,
            fromDate,
            toDate,
            comparativeFiscalYearId,
            comparativeFromDate,
            comparativeToDate,
            reportMappingVersionId,
            normalizedDimensionKind,
            normalizedDimensionKind is null ? null : dimensionId);
        return true;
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
        catch (FinancialStatementsApiException ex)
        {
            SetStatus(
                "FinancialStatementsServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (FinancialStatementsOutcomeUnknownException ex)
        {
            SetStatus("FinancialStatementsOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("FinancialStatementsOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private static bool TryParseOptionalPositiveId(string? raw, out long? value)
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

        if (DateOnly.TryParseExact(
                raw.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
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

    private readonly record struct ParsedFilters(
        long? FiscalYearId,
        DateOnly? FromDate,
        DateOnly? ToDate,
        long? ComparativeFiscalYearId,
        DateOnly? ComparativeFromDate,
        DateOnly? ComparativeToDate,
        long? ReportMappingVersionId,
        string? DimensionKind,
        long? DimensionId);
}
