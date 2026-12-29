using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class ComplianceViewModel : LocalizedViewModelBase
{
    private readonly IComplianceApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private ComplianceDashboardResponse? _dashboard;
    private AuditChainSealResponse? _selectedSeal;
    private AuditChainVerificationResponse? _lastChainVerification;
    private ComplianceScanSummaryResponse? _lastScanSummary;
    private ComplianceFindingResponse? _selectedFinding;
    private ComplianceAttestationResponse? _selectedAttestation;
    private AuditEvidencePackSummaryResponse? _selectedEvidencePack;
    private AuditEvidencePackDetailResponse? _selectedEvidencePackDetail;
    private AuditEvidencePackVerificationResponse? _lastPackVerification;
    private PrintLayoutDocument? _lastPrintDocument;

    private int _totalAuditSeals;
    private int _unsealedAuditEventCount;
    private int _openFindingsCount;
    private int _criticalOpenFindingsCount;
    private int _highOpenFindingsCount;
    private int _activeAttestationsCount;
    private int _expiringAttestationsCount;
    private int _expiredAttestationsCount;
    private int _evidencePacksCount;
    private string _evaluationDateDisplay = "-";

    private bool _isAuditChainValid = true;
    private string _sealNotesInput = string.Empty;

    private string _filterFindingCategoryInput = "All";
    private string _filterFindingSeverityInput = "All";
    private string _filterFindingStatusInput = "All";
    private string _scanNotesInput = string.Empty;
    private string _findingActionNotesInput = string.Empty;

    private string _filterAttestationCheckpointInput = "All";
    private string _filterAttestationStatusInput = "All";
    private string _newAttestationCheckpointKeyInput = "PR-TAX";
    private string _newAttestationScopeInput = string.Empty;
    private string _newAttestationAuthorityInput = string.Empty;
    private string _newAttestationAttestedByInput = string.Empty;
    private string _newAttestationAttestedOnInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newAttestationValidUntilInput = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(180)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private bool _newAttestationIsExternal = true;
    private string _newAttestationResidualRisksInput = string.Empty;
    private string _revokeAttestationReasonInput = string.Empty;

    private string _newPackFromDateInput = DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-30)).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newPackToDateInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newPackFiscalYearIdInput = string.Empty;
    private string _newPackNotesInput = string.Empty;
    private string _pdfExportPathInput = string.Empty;
    private bool _isSelectedPackVerified;

    private bool _isBusy;

    public ComplianceViewModel(
        IComplianceApiClient client,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadDashboardCommand = new AsyncRelayCommand(LoadDashboardAsync, () => !IsBusy);
        PrintExecutiveSummaryCommand = new AsyncRelayCommand(PrintExecutiveSummaryAsync, () => !IsBusy);
        ExportExecutiveSummaryPdfCommand = new AsyncRelayCommand(ExportExecutiveSummaryPdfAsync, () => !IsBusy);

        LoadSealsCommand = new AsyncRelayCommand(LoadSealsAsync, () => !IsBusy);
        SealAuditChainCommand = new AsyncRelayCommand(SealAuditChainAsync, () => !IsBusy);
        VerifyAuditChainCommand = new AsyncRelayCommand(VerifyAuditChainAsync, () => !IsBusy);

        RunScanCommand = new AsyncRelayCommand(RunScanAsync, () => !IsBusy);
        LoadFindingsCommand = new AsyncRelayCommand(LoadFindingsAsync, () => !IsBusy);
        AcknowledgeFindingCommand = new AsyncRelayCommand(AcknowledgeFindingAsync, () => !IsBusy);
        ResolveFindingCommand = new AsyncRelayCommand(ResolveFindingAsync, () => !IsBusy);

        LoadAttestationsCommand = new AsyncRelayCommand(LoadAttestationsAsync, () => !IsBusy);
        RecordAttestationCommand = new AsyncRelayCommand(RecordAttestationAsync, () => !IsBusy);
        RevokeAttestationCommand = new AsyncRelayCommand(RevokeAttestationAsync, () => !IsBusy);

        LoadEvidencePacksCommand = new AsyncRelayCommand(LoadEvidencePacksAsync, () => !IsBusy);
        LoadEvidencePackDetailCommand = new AsyncRelayCommand(LoadEvidencePackDetailAsync, () => !IsBusy);
        GenerateEvidencePackCommand = new AsyncRelayCommand(GenerateEvidencePackAsync, () => !IsBusy);
        VerifyEvidencePackCommand = new AsyncRelayCommand(VerifyEvidencePackAsync, () => !IsBusy);
        PrintEvidencePackCommand = new AsyncRelayCommand(PrintEvidencePackAsync, () => !IsBusy);
        ExportEvidencePackPdfCommand = new AsyncRelayCommand(ExportEvidencePackPdfAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> FindingCategoryFilterOptions { get; } =
    [
        "All",
        "AuditGap",
        "SegregationOfDuties",
        "WorkflowOverride",
        "PeriodReopenAnomaly",
        "AuthorityFreshness",
        "SubledgerReconciliation"
    ];

    public IReadOnlyList<string> FindingSeverityFilterOptions { get; } =
    [
        "All",
        "Info",
        "Warning",
        "High",
        "Critical"
    ];

    public IReadOnlyList<string> FindingStatusFilterOptions { get; } =
    [
        "All",
        "Open",
        "Acknowledged",
        "Resolved"
    ];

    public IReadOnlyList<string> CheckpointFilterOptions { get; } =
    [
        "All",
        "PR-TAX",
        "PR-EINV",
        "PR-IFRS",
        "PR-PAYROLL",
        "PR-PRIVACY",
        "PR-MARKET",
        "INTERNAL-ASSURANCE"
    ];

    public IReadOnlyList<string> CheckpointKeyOptions { get; } =
    [
        "PR-TAX",
        "PR-EINV",
        "PR-IFRS",
        "PR-PAYROLL",
        "PR-PRIVACY",
        "PR-MARKET",
        "INTERNAL-ASSURANCE"
    ];

    public IReadOnlyList<string> AttestationStatusFilterOptions { get; } =
    [
        "All",
        "Active",
        "Revoked"
    ];

    public ObservableCollection<ComplianceCheckpointStatusResponse> Checkpoints { get; } = [];

    public ObservableCollection<AuditChainSealResponse> Seals { get; } = [];

    public ObservableCollection<ComplianceFindingResponse> Findings { get; } = [];

    public ObservableCollection<ComplianceAttestationResponse> Attestations { get; } = [];

    public ObservableCollection<AuditEvidencePackSummaryResponse> EvidencePacks { get; } = [];

    public ComplianceDashboardResponse? Dashboard
    {
        get => _dashboard;
        private set => SetProperty(ref _dashboard, value);
    }

    public AuditChainSealResponse? SelectedSeal
    {
        get => _selectedSeal;
        set => SetProperty(ref _selectedSeal, value);
    }

    public AuditChainVerificationResponse? LastChainVerification
    {
        get => _lastChainVerification;
        private set => SetProperty(ref _lastChainVerification, value);
    }

    public ComplianceScanSummaryResponse? LastScanSummary
    {
        get => _lastScanSummary;
        private set => SetProperty(ref _lastScanSummary, value);
    }

    public ComplianceFindingResponse? SelectedFinding
    {
        get => _selectedFinding;
        set => SetProperty(ref _selectedFinding, value);
    }

    public ComplianceAttestationResponse? SelectedAttestation
    {
        get => _selectedAttestation;
        set => SetProperty(ref _selectedAttestation, value);
    }

    public AuditEvidencePackSummaryResponse? SelectedEvidencePack
    {
        get => _selectedEvidencePack;
        set => SetProperty(ref _selectedEvidencePack, value);
    }

    public AuditEvidencePackDetailResponse? SelectedEvidencePackDetail
    {
        get => _selectedEvidencePackDetail;
        private set => SetProperty(ref _selectedEvidencePackDetail, value);
    }

    public AuditEvidencePackVerificationResponse? LastPackVerification
    {
        get => _lastPackVerification;
        private set => SetProperty(ref _lastPackVerification, value);
    }

    public PrintLayoutDocument? LastPrintDocument
    {
        get => _lastPrintDocument;
        private set => SetProperty(ref _lastPrintDocument, value);
    }

    public int TotalAuditSeals
    {
        get => _totalAuditSeals;
        private set => SetProperty(ref _totalAuditSeals, value);
    }

    public int UnsealedAuditEventCount
    {
        get => _unsealedAuditEventCount;
        private set => SetProperty(ref _unsealedAuditEventCount, value);
    }

    public int OpenFindingsCount
    {
        get => _openFindingsCount;
        private set => SetProperty(ref _openFindingsCount, value);
    }

    public int CriticalOpenFindingsCount
    {
        get => _criticalOpenFindingsCount;
        private set => SetProperty(ref _criticalOpenFindingsCount, value);
    }

    public int HighOpenFindingsCount
    {
        get => _highOpenFindingsCount;
        private set => SetProperty(ref _highOpenFindingsCount, value);
    }

    public int ActiveAttestationsCount
    {
        get => _activeAttestationsCount;
        private set => SetProperty(ref _activeAttestationsCount, value);
    }

    public int ExpiringAttestationsCount
    {
        get => _expiringAttestationsCount;
        private set => SetProperty(ref _expiringAttestationsCount, value);
    }

    public int ExpiredAttestationsCount
    {
        get => _expiredAttestationsCount;
        private set => SetProperty(ref _expiredAttestationsCount, value);
    }

    public int EvidencePacksCount
    {
        get => _evidencePacksCount;
        private set => SetProperty(ref _evidencePacksCount, value);
    }

    public string EvaluationDateDisplay
    {
        get => _evaluationDateDisplay;
        private set => SetProperty(ref _evaluationDateDisplay, value);
    }

    public bool IsAuditChainValid
    {
        get => _isAuditChainValid;
        private set => SetProperty(ref _isAuditChainValid, value);
    }

    public string SealNotesInput
    {
        get => _sealNotesInput;
        set => SetProperty(ref _sealNotesInput, value);
    }

    public string FilterFindingCategoryInput
    {
        get => _filterFindingCategoryInput;
        set => SetProperty(ref _filterFindingCategoryInput, value);
    }

    public string FilterFindingSeverityInput
    {
        get => _filterFindingSeverityInput;
        set => SetProperty(ref _filterFindingSeverityInput, value);
    }

    public string FilterFindingStatusInput
    {
        get => _filterFindingStatusInput;
        set => SetProperty(ref _filterFindingStatusInput, value);
    }

    public string ScanNotesInput
    {
        get => _scanNotesInput;
        set => SetProperty(ref _scanNotesInput, value);
    }

    public string FindingActionNotesInput
    {
        get => _findingActionNotesInput;
        set => SetProperty(ref _findingActionNotesInput, value);
    }

    public string FilterAttestationCheckpointInput
    {
        get => _filterAttestationCheckpointInput;
        set => SetProperty(ref _filterAttestationCheckpointInput, value);
    }

    public string FilterAttestationStatusInput
    {
        get => _filterAttestationStatusInput;
        set => SetProperty(ref _filterAttestationStatusInput, value);
    }

    public string NewAttestationCheckpointKeyInput
    {
        get => _newAttestationCheckpointKeyInput;
        set => SetProperty(ref _newAttestationCheckpointKeyInput, value);
    }

    public string NewAttestationScopeInput
    {
        get => _newAttestationScopeInput;
        set => SetProperty(ref _newAttestationScopeInput, value);
    }

    public string NewAttestationAuthorityInput
    {
        get => _newAttestationAuthorityInput;
        set => SetProperty(ref _newAttestationAuthorityInput, value);
    }

    public string NewAttestationAttestedByInput
    {
        get => _newAttestationAttestedByInput;
        set => SetProperty(ref _newAttestationAttestedByInput, value);
    }

    public string NewAttestationAttestedOnInput
    {
        get => _newAttestationAttestedOnInput;
        set => SetProperty(ref _newAttestationAttestedOnInput, value);
    }

    public string NewAttestationValidUntilInput
    {
        get => _newAttestationValidUntilInput;
        set => SetProperty(ref _newAttestationValidUntilInput, value);
    }

    public bool NewAttestationIsExternal
    {
        get => _newAttestationIsExternal;
        set => SetProperty(ref _newAttestationIsExternal, value);
    }

    public string NewAttestationResidualRisksInput
    {
        get => _newAttestationResidualRisksInput;
        set => SetProperty(ref _newAttestationResidualRisksInput, value);
    }

    public string RevokeAttestationReasonInput
    {
        get => _revokeAttestationReasonInput;
        set => SetProperty(ref _revokeAttestationReasonInput, value);
    }

    public string NewPackFromDateInput
    {
        get => _newPackFromDateInput;
        set => SetProperty(ref _newPackFromDateInput, value);
    }

    public string NewPackToDateInput
    {
        get => _newPackToDateInput;
        set => SetProperty(ref _newPackToDateInput, value);
    }

    public string NewPackFiscalYearIdInput
    {
        get => _newPackFiscalYearIdInput;
        set => SetProperty(ref _newPackFiscalYearIdInput, value);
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
                LoadDashboardCommand.NotifyCanExecuteChanged();
                PrintExecutiveSummaryCommand.NotifyCanExecuteChanged();
                ExportExecutiveSummaryPdfCommand.NotifyCanExecuteChanged();
                LoadSealsCommand.NotifyCanExecuteChanged();
                SealAuditChainCommand.NotifyCanExecuteChanged();
                VerifyAuditChainCommand.NotifyCanExecuteChanged();
                RunScanCommand.NotifyCanExecuteChanged();
                LoadFindingsCommand.NotifyCanExecuteChanged();
                AcknowledgeFindingCommand.NotifyCanExecuteChanged();
                ResolveFindingCommand.NotifyCanExecuteChanged();
                LoadAttestationsCommand.NotifyCanExecuteChanged();
                RecordAttestationCommand.NotifyCanExecuteChanged();
                RevokeAttestationCommand.NotifyCanExecuteChanged();
                LoadEvidencePacksCommand.NotifyCanExecuteChanged();
                LoadEvidencePackDetailCommand.NotifyCanExecuteChanged();
                GenerateEvidencePackCommand.NotifyCanExecuteChanged();
                VerifyEvidencePackCommand.NotifyCanExecuteChanged();
                PrintEvidencePackCommand.NotifyCanExecuteChanged();
                ExportEvidencePackPdfCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadDashboardCommand { get; }

    public IAsyncRelayCommand PrintExecutiveSummaryCommand { get; }

    public IAsyncRelayCommand ExportExecutiveSummaryPdfCommand { get; }

    public IAsyncRelayCommand LoadSealsCommand { get; }

    public IAsyncRelayCommand SealAuditChainCommand { get; }

    public IAsyncRelayCommand VerifyAuditChainCommand { get; }

    public IAsyncRelayCommand RunScanCommand { get; }

    public IAsyncRelayCommand LoadFindingsCommand { get; }

    public IAsyncRelayCommand AcknowledgeFindingCommand { get; }

    public IAsyncRelayCommand ResolveFindingCommand { get; }

    public IAsyncRelayCommand LoadAttestationsCommand { get; }

    public IAsyncRelayCommand RecordAttestationCommand { get; }

    public IAsyncRelayCommand RevokeAttestationCommand { get; }

    public IAsyncRelayCommand LoadEvidencePacksCommand { get; }

    public IAsyncRelayCommand LoadEvidencePackDetailCommand { get; }

    public IAsyncRelayCommand GenerateEvidencePackCommand { get; }

    public IAsyncRelayCommand VerifyEvidencePackCommand { get; }

    public IAsyncRelayCommand PrintEvidencePackCommand { get; }

    public IAsyncRelayCommand ExportEvidencePackPdfCommand { get; }

    public PrintLayoutDocument BuildExecutiveSummaryPrintDocument(
        ComplianceExecutivePrintModelResponse model,
        string? applicationVersion = null) =>
        CompliancePrintTemplates.ExecutiveSummary(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public PrintLayoutDocument BuildEvidencePackPrintDocument(
        ComplianceEvidencePackPrintModelResponse model,
        string? applicationVersion = null) =>
        CompliancePrintTemplates.EvidencePackSummary(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var dashboard = await _client.GetDashboardAsync(cancellationToken);
            ApplyDashboard(dashboard);

            var seals = await _client.ListSealsAsync(cancellationToken);
            ReplaceCollection(Seals, seals);
            SelectedSeal = Seals.FirstOrDefault();

            var findings = await _client.ListFindingsAsync(
                NormalizeFilter(FilterFindingCategoryInput),
                NormalizeFilter(FilterFindingSeverityInput),
                NormalizeFilter(FilterFindingStatusInput),
                cancellationToken);
            ReplaceCollection(Findings, findings);
            SelectedFinding = Findings.FirstOrDefault();

            var attestations = await _client.ListAttestationsAsync(
                NormalizeFilter(FilterAttestationCheckpointInput),
                NormalizeFilter(FilterAttestationStatusInput),
                cancellationToken);
            ReplaceCollection(Attestations, attestations);
            SelectedAttestation = Attestations.FirstOrDefault();

            var packs = await _client.ListEvidencePacksAsync(cancellationToken);
            ReplaceCollection(EvidencePacks, packs);
            SelectedEvidencePack = EvidencePacks.FirstOrDefault();

            SetStatus(
                "ComplianceWorkspaceLoaded",
                Seals.Count,
                Findings.Count,
                Attestations.Count,
                EvidencePacks.Count);
        });
    }

    public async Task LoadDashboardAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var dashboard = await _client.GetDashboardAsync(cancellationToken);
            ApplyDashboard(dashboard);
            SetStatus("ComplianceDashboardLoaded", dashboard.Checkpoints.Count, dashboard.OpenFindingsCount);
        });
    }

    public async Task PrintExecutiveSummaryAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetDashboardPrintModelAsync(
                purpose: "Print",
                cancellationToken);

            ApplyDashboard(printModel.Dashboard);
            var layout = BuildExecutiveSummaryPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("ComplianceExecutiveSummaryPrepared");
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "ComplianceExecutiveSummaryPrinted"
                    : "ComplianceExecutiveSummaryPrintCancelled");
        });
    }

    public async Task ExportExecutiveSummaryPdfAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetDashboardPrintModelAsync(
                purpose: "Export",
                cancellationToken);

            ApplyDashboard(printModel.Dashboard);
            var layout = BuildExecutiveSummaryPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("ComplianceExecutiveSummaryPrepared");
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Compliance-Executive-Summary-{printModel.Dashboard.EvaluationDate:yyyyMMdd}.pdf")
                : PdfExportPathInput.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus("ComplianceExecutiveSummaryPdfExported", result.Pdf.FullPath);
        });
    }

    public async Task LoadSealsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var seals = await _client.ListSealsAsync(cancellationToken);
            ReplaceCollection(Seals, seals);
            SelectedSeal = Seals.FirstOrDefault();
            SetStatus("ComplianceSealsLoaded", seals.Count);
        });
    }

    public async Task SealAuditChainAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var seal = await _client.SealAuditChainAsync(
                new SealAuditChainRequest(
                    CommandId: Guid.NewGuid(),
                    Notes: string.IsNullOrWhiteSpace(SealNotesInput) ? null : SealNotesInput.Trim()),
                cancellationToken);

            UpsertSeal(seal);
            SealNotesInput = string.Empty;
            IsAuditChainValid = true;
            SetStatus("ComplianceAuditChainSealed", seal.SequenceNo, seal.EventCount);
        });
    }

    public async Task VerifyAuditChainAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var verification = await _client.VerifyAuditChainAsync(cancellationToken);
            LastChainVerification = verification;
            IsAuditChainValid = verification.IsValid;
            UnsealedAuditEventCount = verification.UnsealedAuditEventCount;

            if (verification.IsValid)
            {
                SetStatus(
                    "ComplianceAuditChainVerified",
                    verification.VerifiedSealCount,
                    verification.UnsealedAuditEventCount);
            }
            else
            {
                SetStatus(
                    "ComplianceAuditChainBroken",
                    verification.BrokenSequenceNo?.ToString(CultureInfo.InvariantCulture) ?? "?");
            }
        });
    }

    public async Task RunScanAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var summary = await _client.RunComplianceScanAsync(
                new RunComplianceScanRequest(
                    FromUtc: null,
                    ToUtc: null,
                    Notes: string.IsNullOrWhiteSpace(ScanNotesInput) ? null : ScanNotesInput.Trim()),
                cancellationToken);

            LastScanSummary = summary;
            ReplaceCollection(Findings, summary.Findings);
            SelectedFinding = Findings.FirstOrDefault();
            OpenFindingsCount = summary.TotalOpenFindings;
            CriticalOpenFindingsCount = summary.CriticalOpenCount;
            HighOpenFindingsCount = summary.HighOpenCount;
            ScanNotesInput = string.Empty;
            SetStatus("ComplianceScanCompleted", summary.NewFindingsCreated, summary.TotalOpenFindings);
        });
    }

    public async Task LoadFindingsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var findings = await _client.ListFindingsAsync(
                NormalizeFilter(FilterFindingCategoryInput),
                NormalizeFilter(FilterFindingSeverityInput),
                NormalizeFilter(FilterFindingStatusInput),
                cancellationToken);
            ReplaceCollection(Findings, findings);
            SelectedFinding = Findings.FirstOrDefault();
            SetStatus("ComplianceFindingsLoaded", findings.Count);
        });
    }

    public async Task AcknowledgeFindingAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedFinding;
        if (selected is null)
        {
            SetStatus("ComplianceSelectFindingFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.AcknowledgeFindingAsync(
                selected.Id,
                new AcknowledgeComplianceFindingRequest(
                    Notes: string.IsNullOrWhiteSpace(FindingActionNotesInput) ? null : FindingActionNotesInput.Trim(),
                    RowVersionBase64: selected.RowVersionBase64),
                cancellationToken);

            UpsertFinding(updated);
            FindingActionNotesInput = string.Empty;
            SetStatus("ComplianceFindingAcknowledged", updated.FindingCode);
        });
    }

    public async Task ResolveFindingAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedFinding;
        if (selected is null)
        {
            SetStatus("ComplianceSelectFindingFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(FindingActionNotesInput))
        {
            SetStatus("ComplianceResolutionNotesRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.ResolveFindingAsync(
                selected.Id,
                new ResolveComplianceFindingRequest(
                    ResolutionNotes: FindingActionNotesInput.Trim(),
                    RowVersionBase64: selected.RowVersionBase64),
                cancellationToken);

            UpsertFinding(updated);
            FindingActionNotesInput = string.Empty;
            SetStatus("ComplianceFindingResolved", updated.FindingCode);
        });
    }

    public async Task LoadAttestationsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var attestations = await _client.ListAttestationsAsync(
                NormalizeFilter(FilterAttestationCheckpointInput),
                NormalizeFilter(FilterAttestationStatusInput),
                cancellationToken);
            ReplaceCollection(Attestations, attestations);
            SelectedAttestation = Attestations.FirstOrDefault();
            SetStatus("ComplianceAttestationsLoaded", attestations.Count);
        });
    }

    public async Task RecordAttestationAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewAttestationCheckpointKeyInput) ||
            string.IsNullOrWhiteSpace(NewAttestationScopeInput) ||
            string.IsNullOrWhiteSpace(NewAttestationAuthorityInput) ||
            string.IsNullOrWhiteSpace(NewAttestationAttestedByInput))
        {
            SetStatus("ComplianceAttestationRequiredFieldsMissing");
            return;
        }

        if (!TryParseDate(NewAttestationAttestedOnInput, out var attestedOn) ||
            !TryParseDate(NewAttestationValidUntilInput, out var validUntil))
        {
            SetStatus("ComplianceDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.RecordAttestationAsync(
                new RecordComplianceAttestationRequest(
                    CheckpointKey: NewAttestationCheckpointKeyInput.Trim(),
                    ScopeDescription: NewAttestationScopeInput.Trim(),
                    AuthorityReference: NewAttestationAuthorityInput.Trim(),
                    AttestedBy: NewAttestationAttestedByInput.Trim(),
                    AttestedOn: attestedOn,
                    ValidUntil: validUntil,
                    IsExternalProfessionalSignOff: NewAttestationIsExternal,
                    ResidualRisks: string.IsNullOrWhiteSpace(NewAttestationResidualRisksInput)
                        ? null
                        : NewAttestationResidualRisksInput.Trim()),
                cancellationToken);

            Attestations.Insert(0, created);
            SelectedAttestation = created;
            NewAttestationScopeInput = string.Empty;
            NewAttestationAuthorityInput = string.Empty;
            NewAttestationAttestedByInput = string.Empty;
            NewAttestationResidualRisksInput = string.Empty;
            SetStatus("ComplianceAttestationRecorded", created.AttestationCode, created.CheckpointKey);
        });
    }

    public async Task RevokeAttestationAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedAttestation;
        if (selected is null)
        {
            SetStatus("ComplianceSelectAttestationFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(RevokeAttestationReasonInput))
        {
            SetStatus("ComplianceRevocationReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var revoked = await _client.RevokeAttestationAsync(
                selected.Id,
                new RevokeComplianceAttestationRequest(
                    RevocationReason: RevokeAttestationReasonInput.Trim(),
                    RowVersionBase64: selected.RowVersionBase64),
                cancellationToken);

            UpsertAttestation(revoked);
            RevokeAttestationReasonInput = string.Empty;
            SetStatus("ComplianceAttestationRevoked", revoked.AttestationCode);
        });
    }

    public async Task LoadEvidencePacksAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var packs = await _client.ListEvidencePacksAsync(cancellationToken);
            ReplaceCollection(EvidencePacks, packs);
            SelectedEvidencePack = EvidencePacks.FirstOrDefault();
            SetStatus("ComplianceEvidencePacksLoaded", packs.Count);
        });
    }

    public async Task LoadEvidencePackDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedEvidencePack;
        if (selected is null)
        {
            SetStatus("ComplianceSelectEvidencePackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetEvidencePackAsync(selected.Id, cancellationToken);
            SelectedEvidencePackDetail = detail;
            SetStatus("ComplianceEvidencePackDetailLoaded", detail.Summary.PackCode, detail.Summary.AuditEventCount);
        });
    }

    public async Task GenerateEvidencePackAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseDate(NewPackFromDateInput, out var fromDate) ||
            !TryParseDate(NewPackToDateInput, out var toDate))
        {
            SetStatus("ComplianceDateInvalid");
            return;
        }

        if (!TryParseOptionalPositiveLong(NewPackFiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("ComplianceFiscalYearIdInvalid");
            return;
        }

        var fromUtc = fromDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        var toUtc = toDate.ToDateTime(new TimeOnly(23, 59, 59), DateTimeKind.Utc);

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GenerateEvidencePackAsync(
                new GenerateAuditEvidencePackRequest(
                    CommandId: Guid.NewGuid(),
                    FromUtc: fromUtc,
                    ToUtc: toUtc,
                    FiscalYearId: fiscalYearId,
                    Notes: string.IsNullOrWhiteSpace(NewPackNotesInput) ? null : NewPackNotesInput.Trim()),
                cancellationToken);

            UpsertEvidencePack(detail.Summary);
            SelectedEvidencePackDetail = detail;
            NewPackNotesInput = string.Empty;
            SetStatus("ComplianceEvidencePackGenerated", detail.Summary.PackCode, detail.Summary.AuditEventCount);
        });
    }

    public async Task VerifyEvidencePackAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedEvidencePack;
        if (selected is null)
        {
            SetStatus("ComplianceSelectEvidencePackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var verification = await _client.VerifyEvidencePackAsync(selected.Id, cancellationToken);
            LastPackVerification = verification;
            IsSelectedPackVerified = verification.IsManifestHashValid;
            SetStatus(
                verification.IsManifestHashValid
                    ? "ComplianceEvidencePackVerified"
                    : "ComplianceEvidencePackVerificationFailed",
                verification.PackCode);
        });
    }

    public async Task PrintEvidencePackAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedEvidencePack;
        if (selected is null)
        {
            SetStatus("ComplianceSelectEvidencePackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetEvidencePackPrintModelAsync(
                selected.Id,
                purpose: "Print",
                cancellationToken);

            LastPackVerification = printModel.Verification;
            IsSelectedPackVerified = printModel.Verification.IsManifestHashValid;
            var layout = BuildEvidencePackPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("ComplianceEvidencePackPrintPrepared", printModel.PackSummary.PackCode);
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "ComplianceEvidencePackPrinted"
                    : "ComplianceEvidencePackPrintCancelled",
                printModel.PackSummary.PackCode);
        });
    }

    public async Task ExportEvidencePackPdfAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedEvidencePack;
        if (selected is null)
        {
            SetStatus("ComplianceSelectEvidencePackFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetEvidencePackPrintModelAsync(
                selected.Id,
                purpose: "Export",
                cancellationToken);

            LastPackVerification = printModel.Verification;
            IsSelectedPackVerified = printModel.Verification.IsManifestHashValid;
            var layout = BuildEvidencePackPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("ComplianceEvidencePackPrintPrepared", printModel.PackSummary.PackCode);
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Audit-Evidence-Pack-{printModel.PackSummary.PackCode}.pdf")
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
                "ComplianceEvidencePackPdfExported",
                printModel.PackSummary.PackCode,
                result.Pdf.FullPath);
        });
    }

    private void ApplyDashboard(ComplianceDashboardResponse dashboard)
    {
        Dashboard = dashboard;
        TotalAuditSeals = dashboard.TotalAuditSeals;
        UnsealedAuditEventCount = dashboard.UnsealedAuditEventCount;
        OpenFindingsCount = dashboard.OpenFindingsCount;
        CriticalOpenFindingsCount = dashboard.CriticalOpenFindingsCount;
        HighOpenFindingsCount = dashboard.HighOpenFindingsCount;
        ActiveAttestationsCount = dashboard.ActiveAttestationsCount;
        ExpiringAttestationsCount = dashboard.ExpiringAttestationsCount;
        ExpiredAttestationsCount = dashboard.ExpiredAttestationsCount;
        EvidencePacksCount = dashboard.EvidencePacksCount;
        EvaluationDateDisplay = dashboard.EvaluationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        ReplaceCollection(Checkpoints, dashboard.Checkpoints);
    }

    private void UpsertSeal(AuditChainSealResponse seal)
    {
        for (var i = 0; i < Seals.Count; i++)
        {
            if (Seals[i].Id == seal.Id)
            {
                Seals[i] = seal;
                SelectedSeal = seal;
                return;
            }
        }

        Seals.Insert(0, seal);
        SelectedSeal = seal;
        TotalAuditSeals = Seals.Count;
    }

    private void UpsertFinding(ComplianceFindingResponse finding)
    {
        for (var i = 0; i < Findings.Count; i++)
        {
            if (Findings[i].Id == finding.Id)
            {
                Findings[i] = finding;
                SelectedFinding = finding;
                return;
            }
        }

        Findings.Insert(0, finding);
        SelectedFinding = finding;
    }

    private void UpsertAttestation(ComplianceAttestationResponse attestation)
    {
        for (var i = 0; i < Attestations.Count; i++)
        {
            if (Attestations[i].Id == attestation.Id)
            {
                Attestations[i] = attestation;
                SelectedAttestation = attestation;
                return;
            }
        }

        Attestations.Insert(0, attestation);
        SelectedAttestation = attestation;
    }

    private void UpsertEvidencePack(AuditEvidencePackSummaryResponse pack)
    {
        for (var i = 0; i < EvidencePacks.Count; i++)
        {
            if (EvidencePacks[i].Id == pack.Id)
            {
                EvidencePacks[i] = pack;
                SelectedEvidencePack = pack;
                return;
            }
        }

        EvidencePacks.Insert(0, pack);
        SelectedEvidencePack = pack;
        EvidencePacksCount = EvidencePacks.Count;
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
        catch (ComplianceApiException ex)
        {
            SetStatus(
                "ComplianceServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (ComplianceOutcomeUnknownException ex)
        {
            SetStatus("ComplianceOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("ComplianceOperationFailed");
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

    private static bool TryParseDate(string? raw, out DateOnly value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            DateOnly.TryParse(raw.Trim(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = default;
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
