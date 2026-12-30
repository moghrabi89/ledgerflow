using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class EnterpriseOperationsWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IEnterpriseOperationsApiClient _client;
    private readonly OutputDeliveryWorkflow? _outputDeliveryWorkflow;

    private EnterpriseHealthCapacityResponse? _healthCapacity;
    private OperationalRehearsalRunResponse? _selectedRehearsal;
    private OperationalSlaPolicyResponse? _selectedSlaPolicy;
    private OperationalDiagnosticsBundleSummaryResponse? _selectedDiagnosticsBundle;
    private OperationalDiagnosticsBundleDetailResponse? _selectedDiagnosticsBundleDetail;
    private OperationalDiagnosticsBundleVerificationResponse? _lastBundleVerification;
    private PrintLayoutDocument? _lastPrintDocument;

    private string _complianceStatusDisplay = "Unconfigured";
    private bool _databaseReachable;
    private bool _schemaCompatible;
    private string _appliedSchemaVersionDisplay = "-";
    private bool _maintenanceModeEnabled;
    private int _databaseSizeMb;
    private int _integrityIssueCount;
    private int _pendingOutboxCount;
    private int _failedOutboxCount;
    private string _lastRehearsalAgeDaysDisplay = "-";
    private string _lastMeasuredRpoRtoDisplay = "- / -";
    private string _activeSlaPolicyCodeDisplay = "-";
    private bool _productionDeploymentClaim;

    private string _filterRehearsalKindInput = "All";
    private string _filterRehearsalOutcomeInput = "All";
    private string _newRehearsalKindInput = "BackupRestore";
    private string _newRehearsalAppVersionInput = "1.0.0";
    private string _newRehearsalSchemaVersionInput = string.Empty;
    private string _newRehearsalGitCommitShaInput = string.Empty;
    private string _newRehearsalArtifactSha256Input = string.Empty;
    private string _newRehearsalRpoSecondsInput = "0";
    private string _newRehearsalRtoSecondsInput = "0";
    private string _newRehearsalIntegrityIssuesInput = "0";
    private string _newRehearsalTrialBalanceDiffInput = "0";
    private string _newRehearsalArDiffInput = "0";
    private string _newRehearsalApDiffInput = "0";
    private bool _newRehearsalDocumentRecoveryPassed = true;
    private bool _newRehearsalPrivacyReconciliationPassed = true;
    private string _newRehearsalNotesInput = string.Empty;

    private string _filterSlaStatusInput = "All";
    private string _slaPolicyCodeInput = string.Empty;
    private string _slaTargetRpoSecondsInput = "900";
    private string _slaTargetRtoSecondsInput = "3600";
    private string _slaMaxBackupAgeHoursInput = "24";
    private string _slaRehearsalCadenceDaysInput = "30";
    private string _slaMaxDatabaseSizeMbInput = "10240";
    private string _slaMaxOutboxBacklogCountInput = "100";
    private string _slaPolicyNotesInput = string.Empty;
    private string _archiveSlaPolicyNotesInput = string.Empty;

    private string _newBundleNotesInput = string.Empty;
    private string _pdfExportPathInput = string.Empty;
    private bool _isSelectedBundleVerified;
    private bool _isBusy;

    public EnterpriseOperationsWorkspaceViewModel(
        IEnterpriseOperationsApiClient client,
        OutputDeliveryWorkflow? outputDeliveryWorkflow = null,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;
        _outputDeliveryWorkflow = outputDeliveryWorkflow;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        LoadHealthCapacityCommand = new AsyncRelayCommand(LoadHealthCapacityAsync, () => !IsBusy);
        PrintReadinessSummaryCommand = new AsyncRelayCommand(PrintReadinessSummaryAsync, () => !IsBusy);
        ExportReadinessSummaryPdfCommand = new AsyncRelayCommand(ExportReadinessSummaryPdfAsync, () => !IsBusy);

        LoadReleasesCommand = new AsyncRelayCommand(LoadReleasesAsync, () => !IsBusy);

        LoadRehearsalsCommand = new AsyncRelayCommand(LoadRehearsalsAsync, () => !IsBusy);
        RecordRehearsalCommand = new AsyncRelayCommand(RecordRehearsalAsync, () => !IsBusy);
        PrintRehearsalCertificateCommand = new AsyncRelayCommand(PrintRehearsalCertificateAsync, () => !IsBusy);
        ExportRehearsalCertificatePdfCommand = new AsyncRelayCommand(ExportRehearsalCertificatePdfAsync, () => !IsBusy);

        LoadSlaPoliciesCommand = new AsyncRelayCommand(LoadSlaPoliciesAsync, () => !IsBusy);
        UpsertSlaPolicyCommand = new AsyncRelayCommand(UpsertSlaPolicyAsync, () => !IsBusy);
        ArchiveSlaPolicyCommand = new AsyncRelayCommand(ArchiveSlaPolicyAsync, () => !IsBusy);

        LoadDiagnosticsBundlesCommand = new AsyncRelayCommand(LoadDiagnosticsBundlesAsync, () => !IsBusy);
        LoadDiagnosticsBundleDetailCommand = new AsyncRelayCommand(LoadDiagnosticsBundleDetailAsync, () => !IsBusy);
        GenerateDiagnosticsBundleCommand = new AsyncRelayCommand(GenerateDiagnosticsBundleAsync, () => !IsBusy);
        VerifyDiagnosticsBundleCommand = new AsyncRelayCommand(VerifyDiagnosticsBundleAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> RehearsalKindOptions { get; } =
    [
        "BackupRestore",
        "UpgradeRollback",
        "DeploymentCutover",
        "DisasterRecoveryDrill"
    ];

    public IReadOnlyList<string> RehearsalKindFilterOptions { get; } =
    [
        "All",
        "BackupRestore",
        "UpgradeRollback",
        "DeploymentCutover",
        "DisasterRecoveryDrill"
    ];

    public IReadOnlyList<string> RehearsalOutcomeFilterOptions { get; } =
    [
        "All",
        "Passed",
        "Failed"
    ];

    public IReadOnlyList<string> SlaStatusFilterOptions { get; } =
    [
        "All",
        "Active",
        "Archived"
    ];

    public ObservableCollection<string> ComplianceFindings { get; } = [];

    public ObservableCollection<OperationalReleaseHistoryItemResponse> Releases { get; } = [];

    public ObservableCollection<OperationalRehearsalRunResponse> Rehearsals { get; } = [];

    public ObservableCollection<OperationalSlaPolicyResponse> SlaPolicies { get; } = [];

    public ObservableCollection<OperationalDiagnosticsBundleSummaryResponse> DiagnosticsBundles { get; } = [];

    public EnterpriseHealthCapacityResponse? HealthCapacity
    {
        get => _healthCapacity;
        private set
        {
            if (SetProperty(ref _healthCapacity, value))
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
            if (_healthCapacity is not null)
            {
                var text = isArabic ? _healthCapacity.DisclaimerAr : _healthCapacity.DisclaimerEn;
                if (!string.IsNullOrWhiteSpace(text))
                {
                    return text;
                }
            }

            return T("OperationsDefaultTargetEnvironmentDisclaimer");
        }
    }

    public OperationalRehearsalRunResponse? SelectedRehearsal
    {
        get => _selectedRehearsal;
        set => SetProperty(ref _selectedRehearsal, value);
    }

    public OperationalSlaPolicyResponse? SelectedSlaPolicy
    {
        get => _selectedSlaPolicy;
        set => SetProperty(ref _selectedSlaPolicy, value);
    }

    public OperationalDiagnosticsBundleSummaryResponse? SelectedDiagnosticsBundle
    {
        get => _selectedDiagnosticsBundle;
        set => SetProperty(ref _selectedDiagnosticsBundle, value);
    }

    public OperationalDiagnosticsBundleDetailResponse? SelectedDiagnosticsBundleDetail
    {
        get => _selectedDiagnosticsBundleDetail;
        private set => SetProperty(ref _selectedDiagnosticsBundleDetail, value);
    }

    public OperationalDiagnosticsBundleVerificationResponse? LastBundleVerification
    {
        get => _lastBundleVerification;
        private set => SetProperty(ref _lastBundleVerification, value);
    }

    public PrintLayoutDocument? LastPrintDocument
    {
        get => _lastPrintDocument;
        private set => SetProperty(ref _lastPrintDocument, value);
    }

    public string ComplianceStatusDisplay
    {
        get => _complianceStatusDisplay;
        private set => SetProperty(ref _complianceStatusDisplay, value);
    }

    public bool DatabaseReachable
    {
        get => _databaseReachable;
        private set => SetProperty(ref _databaseReachable, value);
    }

    public bool SchemaCompatible
    {
        get => _schemaCompatible;
        private set => SetProperty(ref _schemaCompatible, value);
    }

    public string AppliedSchemaVersionDisplay
    {
        get => _appliedSchemaVersionDisplay;
        private set => SetProperty(ref _appliedSchemaVersionDisplay, value);
    }

    public bool MaintenanceModeEnabled
    {
        get => _maintenanceModeEnabled;
        private set => SetProperty(ref _maintenanceModeEnabled, value);
    }

    public int DatabaseSizeMb
    {
        get => _databaseSizeMb;
        private set => SetProperty(ref _databaseSizeMb, value);
    }

    public int IntegrityIssueCount
    {
        get => _integrityIssueCount;
        private set => SetProperty(ref _integrityIssueCount, value);
    }

    public int PendingOutboxCount
    {
        get => _pendingOutboxCount;
        private set => SetProperty(ref _pendingOutboxCount, value);
    }

    public int FailedOutboxCount
    {
        get => _failedOutboxCount;
        private set => SetProperty(ref _failedOutboxCount, value);
    }

    public string LastRehearsalAgeDaysDisplay
    {
        get => _lastRehearsalAgeDaysDisplay;
        private set => SetProperty(ref _lastRehearsalAgeDaysDisplay, value);
    }

    public string LastMeasuredRpoRtoDisplay
    {
        get => _lastMeasuredRpoRtoDisplay;
        private set => SetProperty(ref _lastMeasuredRpoRtoDisplay, value);
    }

    public string ActiveSlaPolicyCodeDisplay
    {
        get => _activeSlaPolicyCodeDisplay;
        private set => SetProperty(ref _activeSlaPolicyCodeDisplay, value);
    }

    public bool ProductionDeploymentClaim
    {
        get => _productionDeploymentClaim;
        private set => SetProperty(ref _productionDeploymentClaim, value);
    }

    public string FilterRehearsalKindInput
    {
        get => _filterRehearsalKindInput;
        set => SetProperty(ref _filterRehearsalKindInput, value);
    }

    public string FilterRehearsalOutcomeInput
    {
        get => _filterRehearsalOutcomeInput;
        set => SetProperty(ref _filterRehearsalOutcomeInput, value);
    }

    public string NewRehearsalKindInput
    {
        get => _newRehearsalKindInput;
        set => SetProperty(ref _newRehearsalKindInput, value);
    }

    public string NewRehearsalAppVersionInput
    {
        get => _newRehearsalAppVersionInput;
        set => SetProperty(ref _newRehearsalAppVersionInput, value);
    }

    public string NewRehearsalSchemaVersionInput
    {
        get => _newRehearsalSchemaVersionInput;
        set => SetProperty(ref _newRehearsalSchemaVersionInput, value);
    }

    public string NewRehearsalGitCommitShaInput
    {
        get => _newRehearsalGitCommitShaInput;
        set => SetProperty(ref _newRehearsalGitCommitShaInput, value);
    }

    public string NewRehearsalArtifactSha256Input
    {
        get => _newRehearsalArtifactSha256Input;
        set => SetProperty(ref _newRehearsalArtifactSha256Input, value);
    }

    public string NewRehearsalRpoSecondsInput
    {
        get => _newRehearsalRpoSecondsInput;
        set => SetProperty(ref _newRehearsalRpoSecondsInput, value);
    }

    public string NewRehearsalRtoSecondsInput
    {
        get => _newRehearsalRtoSecondsInput;
        set => SetProperty(ref _newRehearsalRtoSecondsInput, value);
    }

    public string NewRehearsalIntegrityIssuesInput
    {
        get => _newRehearsalIntegrityIssuesInput;
        set => SetProperty(ref _newRehearsalIntegrityIssuesInput, value);
    }

    public string NewRehearsalTrialBalanceDiffInput
    {
        get => _newRehearsalTrialBalanceDiffInput;
        set => SetProperty(ref _newRehearsalTrialBalanceDiffInput, value);
    }

    public string NewRehearsalArDiffInput
    {
        get => _newRehearsalArDiffInput;
        set => SetProperty(ref _newRehearsalArDiffInput, value);
    }

    public string NewRehearsalApDiffInput
    {
        get => _newRehearsalApDiffInput;
        set => SetProperty(ref _newRehearsalApDiffInput, value);
    }

    public bool NewRehearsalDocumentRecoveryPassed
    {
        get => _newRehearsalDocumentRecoveryPassed;
        set => SetProperty(ref _newRehearsalDocumentRecoveryPassed, value);
    }

    public bool NewRehearsalPrivacyReconciliationPassed
    {
        get => _newRehearsalPrivacyReconciliationPassed;
        set => SetProperty(ref _newRehearsalPrivacyReconciliationPassed, value);
    }

    public string NewRehearsalNotesInput
    {
        get => _newRehearsalNotesInput;
        set => SetProperty(ref _newRehearsalNotesInput, value);
    }

    public string FilterSlaStatusInput
    {
        get => _filterSlaStatusInput;
        set => SetProperty(ref _filterSlaStatusInput, value);
    }

    public string SlaPolicyCodeInput
    {
        get => _slaPolicyCodeInput;
        set => SetProperty(ref _slaPolicyCodeInput, value);
    }

    public string SlaTargetRpoSecondsInput
    {
        get => _slaTargetRpoSecondsInput;
        set => SetProperty(ref _slaTargetRpoSecondsInput, value);
    }

    public string SlaTargetRtoSecondsInput
    {
        get => _slaTargetRtoSecondsInput;
        set => SetProperty(ref _slaTargetRtoSecondsInput, value);
    }

    public string SlaMaxBackupAgeHoursInput
    {
        get => _slaMaxBackupAgeHoursInput;
        set => SetProperty(ref _slaMaxBackupAgeHoursInput, value);
    }

    public string SlaRehearsalCadenceDaysInput
    {
        get => _slaRehearsalCadenceDaysInput;
        set => SetProperty(ref _slaRehearsalCadenceDaysInput, value);
    }

    public string SlaMaxDatabaseSizeMbInput
    {
        get => _slaMaxDatabaseSizeMbInput;
        set => SetProperty(ref _slaMaxDatabaseSizeMbInput, value);
    }

    public string SlaMaxOutboxBacklogCountInput
    {
        get => _slaMaxOutboxBacklogCountInput;
        set => SetProperty(ref _slaMaxOutboxBacklogCountInput, value);
    }

    public string SlaPolicyNotesInput
    {
        get => _slaPolicyNotesInput;
        set => SetProperty(ref _slaPolicyNotesInput, value);
    }

    public string ArchiveSlaPolicyNotesInput
    {
        get => _archiveSlaPolicyNotesInput;
        set => SetProperty(ref _archiveSlaPolicyNotesInput, value);
    }

    public string NewBundleNotesInput
    {
        get => _newBundleNotesInput;
        set => SetProperty(ref _newBundleNotesInput, value);
    }

    public string PdfExportPathInput
    {
        get => _pdfExportPathInput;
        set => SetProperty(ref _pdfExportPathInput, value);
    }

    public bool IsSelectedBundleVerified
    {
        get => _isSelectedBundleVerified;
        private set => SetProperty(ref _isSelectedBundleVerified, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                LoadHealthCapacityCommand.NotifyCanExecuteChanged();
                PrintReadinessSummaryCommand.NotifyCanExecuteChanged();
                ExportReadinessSummaryPdfCommand.NotifyCanExecuteChanged();
                LoadReleasesCommand.NotifyCanExecuteChanged();
                LoadRehearsalsCommand.NotifyCanExecuteChanged();
                RecordRehearsalCommand.NotifyCanExecuteChanged();
                PrintRehearsalCertificateCommand.NotifyCanExecuteChanged();
                ExportRehearsalCertificatePdfCommand.NotifyCanExecuteChanged();
                LoadSlaPoliciesCommand.NotifyCanExecuteChanged();
                UpsertSlaPolicyCommand.NotifyCanExecuteChanged();
                ArchiveSlaPolicyCommand.NotifyCanExecuteChanged();
                LoadDiagnosticsBundlesCommand.NotifyCanExecuteChanged();
                LoadDiagnosticsBundleDetailCommand.NotifyCanExecuteChanged();
                GenerateDiagnosticsBundleCommand.NotifyCanExecuteChanged();
                VerifyDiagnosticsBundleCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadHealthCapacityCommand { get; }

    public IAsyncRelayCommand PrintReadinessSummaryCommand { get; }

    public IAsyncRelayCommand ExportReadinessSummaryPdfCommand { get; }

    public IAsyncRelayCommand LoadReleasesCommand { get; }

    public IAsyncRelayCommand LoadRehearsalsCommand { get; }

    public IAsyncRelayCommand RecordRehearsalCommand { get; }

    public IAsyncRelayCommand PrintRehearsalCertificateCommand { get; }

    public IAsyncRelayCommand ExportRehearsalCertificatePdfCommand { get; }

    public IAsyncRelayCommand LoadSlaPoliciesCommand { get; }

    public IAsyncRelayCommand UpsertSlaPolicyCommand { get; }

    public IAsyncRelayCommand ArchiveSlaPolicyCommand { get; }

    public IAsyncRelayCommand LoadDiagnosticsBundlesCommand { get; }

    public IAsyncRelayCommand LoadDiagnosticsBundleDetailCommand { get; }

    public IAsyncRelayCommand GenerateDiagnosticsBundleCommand { get; }

    public IAsyncRelayCommand VerifyDiagnosticsBundleCommand { get; }

    public PrintLayoutDocument BuildReadinessSummaryPrintDocument(
        OperationsReadinessSummaryPrintModelResponse model,
        string? applicationVersion = null) =>
        OperationsPrintTemplates.ReadinessSummary(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    public PrintLayoutDocument BuildRehearsalCertificatePrintDocument(
        OperationsRehearsalCertificatePrintModelResponse model,
        string? applicationVersion = null) =>
        OperationsPrintTemplates.RehearsalCertificate(
            model,
            applicationVersion ?? ResolveApplicationVersion(),
            Localization.CurrentCultureName);

    protected override void OnCultureChanged()
    {
        RaiseLocalized(nameof(DisclaimerBannerText));
    }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var health = await _client.GetHealthCapacityAsync(cancellationToken);
            ApplyHealthCapacity(health);

            var releases = await _client.ListReleasesAsync(cancellationToken);
            ReplaceCollection(Releases, releases);

            var rehearsals = await _client.ListRehearsalsAsync(
                NormalizeFilter(FilterRehearsalKindInput),
                NormalizeFilter(FilterRehearsalOutcomeInput),
                cancellationToken);
            ReplaceCollection(Rehearsals, rehearsals);
            SelectedRehearsal = Rehearsals.FirstOrDefault();

            var policies = await _client.ListSlaPoliciesAsync(
                NormalizeFilter(FilterSlaStatusInput),
                cancellationToken);
            ReplaceCollection(SlaPolicies, policies);
            SelectedSlaPolicy = SlaPolicies.FirstOrDefault();

            var bundles = await _client.ListDiagnosticsBundlesAsync(cancellationToken);
            ReplaceCollection(DiagnosticsBundles, bundles);
            SelectedDiagnosticsBundle = DiagnosticsBundles.FirstOrDefault();

            SetStatus(
                "OperationsWorkspaceLoaded",
                ComplianceStatusDisplay,
                Releases.Count,
                Rehearsals.Count,
                SlaPolicies.Count,
                DiagnosticsBundles.Count);
        });
    }

    public async Task LoadHealthCapacityAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var health = await _client.GetHealthCapacityAsync(cancellationToken);
            ApplyHealthCapacity(health);
            SetStatus("OperationsHealthCapacityLoaded", health.ComplianceStatus, health.ComplianceFindings.Count);
        });
    }

    public async Task PrintReadinessSummaryAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetReadinessSummaryPrintModelAsync(
                purpose: "Print",
                cancellationToken);

            ApplyHealthCapacity(printModel.HealthCapacity);
            var layout = BuildReadinessSummaryPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("OperationsReadinessPrintPrepared");
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "OperationsReadinessPrinted"
                    : "OperationsReadinessPrintCancelled");
        });
    }

    public async Task ExportReadinessSummaryPdfAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetReadinessSummaryPrintModelAsync(
                purpose: "Export",
                cancellationToken);

            ApplyHealthCapacity(printModel.HealthCapacity);
            var layout = BuildReadinessSummaryPrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("OperationsReadinessPrintPrepared");
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Operations-Readiness-Summary-{printModel.HealthCapacity.GeneratedAtUtc:yyyyMMddHHmm}.pdf")
                : PdfExportPathInput.Trim();

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.ExportPdfAsync(
                rendered,
                layout,
                outputPath,
                cancellationToken);

            SetStatus("OperationsReadinessPdfExported", result.Pdf.FullPath);
        });
    }

    public async Task LoadReleasesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var releases = await _client.ListReleasesAsync(cancellationToken);
            ReplaceCollection(Releases, releases);
            SetStatus("OperationsReleasesLoaded", releases.Count);
        });
    }

    public async Task LoadRehearsalsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var rehearsals = await _client.ListRehearsalsAsync(
                NormalizeFilter(FilterRehearsalKindInput),
                NormalizeFilter(FilterRehearsalOutcomeInput),
                cancellationToken);
            ReplaceCollection(Rehearsals, rehearsals);
            SelectedRehearsal = Rehearsals.FirstOrDefault();
            SetStatus("OperationsRehearsalsLoaded", rehearsals.Count);
        });
    }

    public async Task RecordRehearsalAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewRehearsalKindInput) ||
            string.IsNullOrWhiteSpace(NewRehearsalAppVersionInput) ||
            string.IsNullOrWhiteSpace(NewRehearsalSchemaVersionInput) ||
            string.IsNullOrWhiteSpace(NewRehearsalGitCommitShaInput) ||
            string.IsNullOrWhiteSpace(NewRehearsalArtifactSha256Input))
        {
            SetStatus("OperationsRehearsalRequiredFieldsMissing");
            return;
        }

        if (!TryParseNonNegativeInt(NewRehearsalRpoSecondsInput, out var rpoSeconds) ||
            !TryParseNonNegativeInt(NewRehearsalRtoSecondsInput, out var rtoSeconds) ||
            !TryParseNonNegativeInt(NewRehearsalIntegrityIssuesInput, out var integrityIssues))
        {
            SetStatus("OperationsRehearsalMetricsInvalid");
            return;
        }

        if (!TryParseDecimal(NewRehearsalTrialBalanceDiffInput, out var tbDiff) ||
            !TryParseDecimal(NewRehearsalArDiffInput, out var arDiff) ||
            !TryParseDecimal(NewRehearsalApDiffInput, out var apDiff))
        {
            SetStatus("OperationsRehearsalDiffInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var recorded = await _client.RecordRehearsalAsync(
                new RecordOperationalRehearsalRequest(
                    CommandId: Guid.NewGuid(),
                    Kind: NewRehearsalKindInput.Trim(),
                    ApplicationVersion: NewRehearsalAppVersionInput.Trim(),
                    SchemaVersion: NewRehearsalSchemaVersionInput.Trim(),
                    GitCommitSha: NewRehearsalGitCommitShaInput.Trim(),
                    ArtifactSha256: NewRehearsalArtifactSha256Input.Trim(),
                    MeasuredRpoSeconds: rpoSeconds,
                    MeasuredRtoSeconds: rtoSeconds,
                    IntegrityIssueCount: integrityIssues,
                    TrialBalanceDiff: tbDiff,
                    ArReconciliationDiff: arDiff,
                    ApReconciliationDiff: apDiff,
                    DocumentRecoveryPassed: NewRehearsalDocumentRecoveryPassed,
                    PrivacyReconciliationPassed: NewRehearsalPrivacyReconciliationPassed,
                    Notes: string.IsNullOrWhiteSpace(NewRehearsalNotesInput) ? null : NewRehearsalNotesInput.Trim()),
                cancellationToken);

            UpsertRehearsalItem(recorded);
            NewRehearsalNotesInput = string.Empty;
            SetStatus("OperationsRehearsalRecorded", recorded.RunCode, recorded.Outcome);
        });
    }

    public async Task PrintRehearsalCertificateAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRehearsal;
        if (selected is null)
        {
            SetStatus("OperationsSelectRehearsalFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetRehearsalPrintModelAsync(
                selected.Id,
                purpose: "Print",
                cancellationToken);

            var layout = BuildRehearsalCertificatePrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("OperationsRehearsalCertificatePrepared", printModel.Rehearsal.RunCode);
                return;
            }

            var rendered = await StaThreadRunner.RunAsync(
                () => FixedDocumentRenderer.Render(layout),
                cancellationToken);

            var result = await _outputDeliveryWorkflow.PrintAsync(rendered, layout, cancellationToken);
            SetStatus(
                result.Printer.Status == PrinterSubmissionStatus.Submitted
                    ? "OperationsRehearsalCertificatePrinted"
                    : "OperationsRehearsalCertificatePrintCancelled",
                printModel.Rehearsal.RunCode);
        });
    }

    public async Task ExportRehearsalCertificatePdfAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedRehearsal;
        if (selected is null)
        {
            SetStatus("OperationsSelectRehearsalFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var printModel = await _client.GetRehearsalPrintModelAsync(
                selected.Id,
                purpose: "Export",
                cancellationToken);

            var layout = BuildRehearsalCertificatePrintDocument(printModel);
            LastPrintDocument = layout;

            if (_outputDeliveryWorkflow is null)
            {
                SetStatus("OperationsRehearsalCertificatePrepared", printModel.Rehearsal.RunCode);
                return;
            }

            var outputPath = string.IsNullOrWhiteSpace(PdfExportPathInput)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    $"Operations-Rehearsal-Certificate-{printModel.Rehearsal.RunCode}.pdf")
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
                "OperationsRehearsalCertificatePdfExported",
                printModel.Rehearsal.RunCode,
                result.Pdf.FullPath);
        });
    }

    public async Task LoadSlaPoliciesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var policies = await _client.ListSlaPoliciesAsync(
                NormalizeFilter(FilterSlaStatusInput),
                cancellationToken);
            ReplaceCollection(SlaPolicies, policies);
            SelectedSlaPolicy = SlaPolicies.FirstOrDefault();
            SetStatus("OperationsSlaPoliciesLoaded", policies.Count);
        });
    }

    public async Task UpsertSlaPolicyAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(SlaPolicyCodeInput))
        {
            SetStatus("OperationsSlaPolicyCodeRequired");
            return;
        }

        if (!TryParsePositiveInt(SlaTargetRpoSecondsInput, out var targetRpoSeconds) ||
            !TryParsePositiveInt(SlaTargetRtoSecondsInput, out var targetRtoSeconds) ||
            !TryParsePositiveInt(SlaMaxBackupAgeHoursInput, out var maxBackupAgeHours) ||
            !TryParsePositiveInt(SlaRehearsalCadenceDaysInput, out var rehearsalCadenceDays) ||
            !TryParsePositiveInt(SlaMaxDatabaseSizeMbInput, out var maxDatabaseSizeMb) ||
            !TryParseNonNegativeInt(SlaMaxOutboxBacklogCountInput, out var maxOutboxBacklogCount))
        {
            SetStatus("OperationsSlaThresholdsInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var saved = await _client.UpsertSlaPolicyAsync(
                new UpsertOperationalSlaPolicyRequest(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: SlaPolicyCodeInput.Trim(),
                    TargetRpoSeconds: targetRpoSeconds,
                    TargetRtoSeconds: targetRtoSeconds,
                    MaxBackupAgeHours: maxBackupAgeHours,
                    RehearsalCadenceDays: rehearsalCadenceDays,
                    MaxDatabaseSizeMb: maxDatabaseSizeMb,
                    MaxOutboxBacklogCount: maxOutboxBacklogCount,
                    Notes: string.IsNullOrWhiteSpace(SlaPolicyNotesInput) ? null : SlaPolicyNotesInput.Trim()),
                cancellationToken);

            UpsertSlaPolicyItem(saved);
            SlaPolicyNotesInput = string.Empty;
            SetStatus("OperationsSlaPolicySaved", saved.PolicyCode);
        });
    }

    public async Task ArchiveSlaPolicyAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSlaPolicy;
        if (selected is null)
        {
            SetStatus("OperationsSelectSlaPolicyFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var archived = await _client.ArchiveSlaPolicyAsync(
                selected.Id,
                new ArchiveOperationalSlaPolicyRequest(
                    RowVersionBase64: selected.RowVersionBase64,
                    Notes: string.IsNullOrWhiteSpace(ArchiveSlaPolicyNotesInput)
                        ? null
                        : ArchiveSlaPolicyNotesInput.Trim()),
                cancellationToken);

            UpsertSlaPolicyItem(archived);
            ArchiveSlaPolicyNotesInput = string.Empty;
            SetStatus("OperationsSlaPolicyArchived", archived.PolicyCode);
        });
    }

    public async Task LoadDiagnosticsBundlesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var bundles = await _client.ListDiagnosticsBundlesAsync(cancellationToken);
            ReplaceCollection(DiagnosticsBundles, bundles);
            SelectedDiagnosticsBundle = DiagnosticsBundles.FirstOrDefault();
            SetStatus("OperationsDiagnosticsBundlesLoaded", bundles.Count);
        });
    }

    public async Task LoadDiagnosticsBundleDetailAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedDiagnosticsBundle;
        if (selected is null)
        {
            SetStatus("OperationsSelectDiagnosticsBundleFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var detail = await _client.GetDiagnosticsBundleAsync(selected.Id, cancellationToken);
            SelectedDiagnosticsBundleDetail = detail;
            SetStatus("OperationsDiagnosticsBundleDetailLoaded", detail.Summary.BundleCode);
        });
    }

    public async Task GenerateDiagnosticsBundleAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var detail = await _client.GenerateDiagnosticsBundleAsync(
                new GenerateOperationalDiagnosticsBundleRequest(
                    CommandId: Guid.NewGuid(),
                    Notes: string.IsNullOrWhiteSpace(NewBundleNotesInput) ? null : NewBundleNotesInput.Trim()),
                cancellationToken);

            UpsertDiagnosticsBundleItem(detail.Summary);
            SelectedDiagnosticsBundleDetail = detail;
            NewBundleNotesInput = string.Empty;
            SetStatus("OperationsDiagnosticsBundleGenerated", detail.Summary.BundleCode);
        });
    }

    public async Task VerifyDiagnosticsBundleAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedDiagnosticsBundle;
        if (selected is null)
        {
            SetStatus("OperationsSelectDiagnosticsBundleFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var verification = await _client.VerifyDiagnosticsBundleAsync(selected.Id, cancellationToken);
            LastBundleVerification = verification;
            IsSelectedBundleVerified = verification.IsManifestHashValid;
            SetStatus(
                verification.IsManifestHashValid
                    ? "OperationsDiagnosticsBundleVerified"
                    : "OperationsDiagnosticsBundleVerificationFailed",
                verification.BundleCode);
        });
    }

    private void ApplyHealthCapacity(EnterpriseHealthCapacityResponse health)
    {
        HealthCapacity = health;
        ComplianceStatusDisplay = health.ComplianceStatus;
        DatabaseReachable = health.DatabaseReachable;
        SchemaCompatible = health.SchemaCompatible;
        AppliedSchemaVersionDisplay = health.AppliedSchemaVersion;
        MaintenanceModeEnabled = health.MaintenanceModeEnabled;
        DatabaseSizeMb = health.DatabaseSizeMb;
        IntegrityIssueCount = health.IntegrityIssueCount;
        PendingOutboxCount = health.PendingOutboxCount;
        FailedOutboxCount = health.FailedOutboxCount;
        LastRehearsalAgeDaysDisplay = health.LastPassedRehearsalAgeDays.HasValue
            ? health.LastPassedRehearsalAgeDays.Value.ToString(CultureInfo.InvariantCulture)
            : "-";
        var rpoText = health.LastMeasuredRpoSeconds.HasValue
            ? health.LastMeasuredRpoSeconds.Value.ToString(CultureInfo.InvariantCulture)
            : "-";
        var rtoText = health.LastMeasuredRtoSeconds.HasValue
            ? health.LastMeasuredRtoSeconds.Value.ToString(CultureInfo.InvariantCulture)
            : "-";
        LastMeasuredRpoRtoDisplay = $"{rpoText} / {rtoText}";
        ActiveSlaPolicyCodeDisplay = health.ActiveSlaPolicy?.PolicyCode ?? "-";
        ProductionDeploymentClaim = health.ProductionDeploymentClaim;
        ReplaceCollection(ComplianceFindings, health.ComplianceFindings);

        if (string.IsNullOrWhiteSpace(NewRehearsalSchemaVersionInput) &&
            !string.IsNullOrWhiteSpace(health.AppliedSchemaVersion))
        {
            NewRehearsalSchemaVersionInput = health.AppliedSchemaVersion;
        }
    }

    private void UpsertRehearsalItem(OperationalRehearsalRunResponse item)
    {
        for (var i = 0; i < Rehearsals.Count; i++)
        {
            if (Rehearsals[i].Id == item.Id)
            {
                Rehearsals[i] = item;
                SelectedRehearsal = item;
                return;
            }
        }

        Rehearsals.Insert(0, item);
        SelectedRehearsal = item;
    }

    private void UpsertSlaPolicyItem(OperationalSlaPolicyResponse item)
    {
        for (var i = 0; i < SlaPolicies.Count; i++)
        {
            if (SlaPolicies[i].Id == item.Id)
            {
                SlaPolicies[i] = item;
                SelectedSlaPolicy = item;
                return;
            }
        }

        SlaPolicies.Insert(0, item);
        SelectedSlaPolicy = item;
    }

    private void UpsertDiagnosticsBundleItem(OperationalDiagnosticsBundleSummaryResponse item)
    {
        for (var i = 0; i < DiagnosticsBundles.Count; i++)
        {
            if (DiagnosticsBundles[i].Id == item.Id)
            {
                DiagnosticsBundles[i] = item;
                SelectedDiagnosticsBundle = item;
                return;
            }
        }

        DiagnosticsBundles.Insert(0, item);
        SelectedDiagnosticsBundle = item;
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
        catch (EnterpriseOperationsApiException ex)
        {
            SetStatus(
                "OperationsServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (EnterpriseOperationsOutcomeUnknownException ex)
        {
            SetStatus("OperationsOutcomeUnknown", ex.CommandId);
        }
        catch (Exception)
        {
            SetStatus("OperationsOperationFailed");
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

    private static bool TryParsePositiveInt(string? raw, out int value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed > 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryParseNonNegativeInt(string? raw, out int value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
            parsed >= 0)
        {
            value = parsed;
            return true;
        }

        value = 0;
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
