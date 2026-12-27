using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class IfrsReadinessWorkspaceViewModel : LocalizedViewModelBase
{
    private readonly IIfrsReadinessApiClient _client;
    private string _fiscalYearIdInput = "1";
    private string _asOfDateInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private long? _fiscalYearId;
    private string _fiscalYearCode = string.Empty;
    private DateOnly _asOfDate = DateOnly.FromDateTime(DateTime.UtcNow);
    private string _legalClaimDisclaimer = string.Empty;

    private string _gateStatus = "Blocked";
    private bool _hasPrIfrsSignOff;
    private string _prIfrsReviewerReference = string.Empty;
    private bool _hasActivePolicies;
    private bool _hasCompleteActiveMapping;

    private AccountingPolicyVersionResponse? _selectedPolicy;
    private string _policyCodeInput = string.Empty;
    private string _policyTitleInput = string.Empty;
    private string _policyScopeInput = "PresentationOfFinancialStatements";
    private string _policyEntityProfileInput = "GeneralCommercialSme";
    private string _policyStandardReferenceInput = string.Empty;
    private string _policyStandardVersionInput = "2026";
    private string _policyEffectiveFromInput = "2026-01-01";
    private string _policyEffectiveToInput = string.Empty;
    private string _policyApprovedTreatmentInput = string.Empty;
    private string _policyReportMappingImpactInput = string.Empty;
    private string _policyReviewerReferenceInput = string.Empty;
    private string _policyWorkflowApprovalRequestIdInput = string.Empty;

    private ReportMappingVersionResponse? _selectedReportMapping;
    private bool _completenessIsComplete;
    private int _completenessMappedAccountCount;
    private int _completenessUnmappedNonZeroCount;
    private int _completenessDuplicateAccountCount;
    private decimal _completenessTotalMappedDebit;
    private decimal _completenessTotalMappedCredit;
    private string _completenessContentSha256 = string.Empty;
    private string _mappingReviewerReferenceInput = string.Empty;
    private string _mappingWorkflowApprovalRequestIdInput = string.Empty;

    private string _authorityCodeInput = "IFRS-2026";
    private string _authoritySourceTitleInput = string.Empty;
    private string _authoritySourceReferenceInput = string.Empty;
    private string _authorityNextReviewDueDateInput = "2027-01-01";
    private string _authorityEvidenceReferenceInput = string.Empty;
    private bool _authorityHasConflict;
    private bool _authorityPrIfrsApproved;
    private string _authorityPrIfrsReviewerReferenceInput = string.Empty;

    private string _ifrs18EntityProfileInput = "PublicShareholdingJsc";
    private string _ifrs18Status = "NotStarted";
    private bool _ifrs18IsEffectiveForPeriod;
    private int _ifrs18CompletedDimensions;
    private int _ifrs18TotalDimensions = 5;
    private bool _ifrs18PresentationStructureReviewed;
    private bool _ifrs18MpmInventoryReviewed;
    private bool _ifrs18MappingDeltaReviewed;
    private bool _ifrs18ComparativeImpactReviewed;
    private bool _ifrs18TransitionPlanReviewed;
    private string _ifrs18ReviewerReferenceInput = string.Empty;
    private string _ifrs18NotesInput = string.Empty;
    private string? _ifrs18RowVersion;

    private bool _isBusy;

    public IfrsReadinessWorkspaceViewModel(
        IIfrsReadinessApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client;

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);
        EvaluateGateCommand = new AsyncRelayCommand(EvaluateGateAsync, () => !IsBusy);
        CreatePolicyDraftCommand = new AsyncRelayCommand(CreatePolicyDraftAsync, () => !IsBusy);
        ActivatePolicyCommand = new AsyncRelayCommand(ActivatePolicyAsync, () => !IsBusy);
        EvaluateMappingCompletenessCommand = new AsyncRelayCommand(EvaluateMappingCompletenessAsync, () => !IsBusy);
        ActivateReportMappingCommand = new AsyncRelayCommand(ActivateReportMappingAsync, () => !IsBusy);
        RecordAuthorityVerificationCommand = new AsyncRelayCommand(RecordAuthorityVerificationAsync, () => !IsBusy);
        SaveIfrs18AssessmentCommand = new AsyncRelayCommand(SaveIfrs18AssessmentAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> PolicyScopeOptions { get; } =
    [
        "PresentationOfFinancialStatements",
        "Inventories",
        "PropertyPlantAndEquipment",
        "ImpairmentOfAssets",
        "ForeignCurrency",
        "RevenueFromContracts",
        "TaxesAndLevies",
        "AccountingPoliciesAndEstimates"
    ];

    public IReadOnlyList<string> EntityProfileOptions { get; } =
    [
        "GeneralCommercialSme",
        "PublicShareholdingJsc",
        "RegulatedFinancialInstitution",
        "NonProfitEntity"
    ];

    public IReadOnlyList<string> AuthorityCodeOptions { get; } =
    [
        "IFRS-2026",
        "IFRS-JORDAN",
        "JO-JSC-IFRS18"
    ];

    public string Ifrs18EffectiveDateBoundary { get; } = "2027-01-01";

    public ObservableCollection<AccountingPolicyVersionResponse> Policies { get; } = [];

    public ObservableCollection<ReportMappingVersionResponse> ReportMappings { get; } = [];

    public ObservableCollection<ReportMappingCompletenessIssueResponse> CompletenessIssues { get; } = [];

    public ObservableCollection<IfrsAuthorityVerificationResponse> LatestAuthorityVerifications { get; } = [];

    public ObservableCollection<string> StaleOrMissingAuthorities { get; } = [];

    public ObservableCollection<string> BlockingReasons { get; } = [];

    public ObservableCollection<string> Ifrs18MissingItems { get; } = [];

    public string FiscalYearIdInput
    {
        get => _fiscalYearIdInput;
        set => SetProperty(ref _fiscalYearIdInput, value);
    }

    public string AsOfDateInput
    {
        get => _asOfDateInput;
        set => SetProperty(ref _asOfDateInput, value);
    }

    public long? FiscalYearId
    {
        get => _fiscalYearId;
        private set => SetProperty(ref _fiscalYearId, value);
    }

    public string FiscalYearCode
    {
        get => _fiscalYearCode;
        private set => SetProperty(ref _fiscalYearCode, value);
    }

    public DateOnly AsOfDate
    {
        get => _asOfDate;
        private set => SetProperty(ref _asOfDate, value);
    }

    public string LegalClaimDisclaimer
    {
        get => _legalClaimDisclaimer;
        private set => SetProperty(ref _legalClaimDisclaimer, value);
    }

    public string GateStatus
    {
        get => _gateStatus;
        private set
        {
            if (SetProperty(ref _gateStatus, value))
            {
                OnPropertyChanged(nameof(IsProductionEligible));
            }
        }
    }

    public bool IsProductionEligible =>
        string.Equals(GateStatus, "EligibleForProduction", StringComparison.Ordinal);

    public bool HasPrIfrsSignOff
    {
        get => _hasPrIfrsSignOff;
        private set => SetProperty(ref _hasPrIfrsSignOff, value);
    }

    public string PrIfrsReviewerReference
    {
        get => _prIfrsReviewerReference;
        private set => SetProperty(ref _prIfrsReviewerReference, value);
    }

    public bool HasActivePolicies
    {
        get => _hasActivePolicies;
        private set => SetProperty(ref _hasActivePolicies, value);
    }

    public bool HasCompleteActiveMapping
    {
        get => _hasCompleteActiveMapping;
        private set => SetProperty(ref _hasCompleteActiveMapping, value);
    }

    public AccountingPolicyVersionResponse? SelectedPolicy
    {
        get => _selectedPolicy;
        set => SetProperty(ref _selectedPolicy, value);
    }

    public string PolicyCodeInput
    {
        get => _policyCodeInput;
        set => SetProperty(ref _policyCodeInput, value);
    }

    public string PolicyTitleInput
    {
        get => _policyTitleInput;
        set => SetProperty(ref _policyTitleInput, value);
    }

    public string PolicyScopeInput
    {
        get => _policyScopeInput;
        set => SetProperty(ref _policyScopeInput, value);
    }

    public string PolicyEntityProfileInput
    {
        get => _policyEntityProfileInput;
        set => SetProperty(ref _policyEntityProfileInput, value);
    }

    public string PolicyStandardReferenceInput
    {
        get => _policyStandardReferenceInput;
        set => SetProperty(ref _policyStandardReferenceInput, value);
    }

    public string PolicyStandardVersionInput
    {
        get => _policyStandardVersionInput;
        set => SetProperty(ref _policyStandardVersionInput, value);
    }

    public string PolicyEffectiveFromInput
    {
        get => _policyEffectiveFromInput;
        set => SetProperty(ref _policyEffectiveFromInput, value);
    }

    public string PolicyEffectiveToInput
    {
        get => _policyEffectiveToInput;
        set => SetProperty(ref _policyEffectiveToInput, value);
    }

    public string PolicyApprovedTreatmentInput
    {
        get => _policyApprovedTreatmentInput;
        set => SetProperty(ref _policyApprovedTreatmentInput, value);
    }

    public string PolicyReportMappingImpactInput
    {
        get => _policyReportMappingImpactInput;
        set => SetProperty(ref _policyReportMappingImpactInput, value);
    }

    public string PolicyReviewerReferenceInput
    {
        get => _policyReviewerReferenceInput;
        set => SetProperty(ref _policyReviewerReferenceInput, value);
    }

    public string PolicyWorkflowApprovalRequestIdInput
    {
        get => _policyWorkflowApprovalRequestIdInput;
        set => SetProperty(ref _policyWorkflowApprovalRequestIdInput, value);
    }

    public ReportMappingVersionResponse? SelectedReportMapping
    {
        get => _selectedReportMapping;
        set => SetProperty(ref _selectedReportMapping, value);
    }

    public bool CompletenessIsComplete
    {
        get => _completenessIsComplete;
        private set => SetProperty(ref _completenessIsComplete, value);
    }

    public int CompletenessMappedAccountCount
    {
        get => _completenessMappedAccountCount;
        private set => SetProperty(ref _completenessMappedAccountCount, value);
    }

    public int CompletenessUnmappedNonZeroCount
    {
        get => _completenessUnmappedNonZeroCount;
        private set => SetProperty(ref _completenessUnmappedNonZeroCount, value);
    }

    public int CompletenessDuplicateAccountCount
    {
        get => _completenessDuplicateAccountCount;
        private set => SetProperty(ref _completenessDuplicateAccountCount, value);
    }

    public decimal CompletenessTotalMappedDebit
    {
        get => _completenessTotalMappedDebit;
        private set => SetProperty(ref _completenessTotalMappedDebit, value);
    }

    public decimal CompletenessTotalMappedCredit
    {
        get => _completenessTotalMappedCredit;
        private set => SetProperty(ref _completenessTotalMappedCredit, value);
    }

    public string CompletenessContentSha256
    {
        get => _completenessContentSha256;
        private set => SetProperty(ref _completenessContentSha256, value);
    }

    public string MappingReviewerReferenceInput
    {
        get => _mappingReviewerReferenceInput;
        set => SetProperty(ref _mappingReviewerReferenceInput, value);
    }

    public string MappingWorkflowApprovalRequestIdInput
    {
        get => _mappingWorkflowApprovalRequestIdInput;
        set => SetProperty(ref _mappingWorkflowApprovalRequestIdInput, value);
    }

    public string AuthorityCodeInput
    {
        get => _authorityCodeInput;
        set => SetProperty(ref _authorityCodeInput, value);
    }

    public string AuthoritySourceTitleInput
    {
        get => _authoritySourceTitleInput;
        set => SetProperty(ref _authoritySourceTitleInput, value);
    }

    public string AuthoritySourceReferenceInput
    {
        get => _authoritySourceReferenceInput;
        set => SetProperty(ref _authoritySourceReferenceInput, value);
    }

    public string AuthorityNextReviewDueDateInput
    {
        get => _authorityNextReviewDueDateInput;
        set => SetProperty(ref _authorityNextReviewDueDateInput, value);
    }

    public string AuthorityEvidenceReferenceInput
    {
        get => _authorityEvidenceReferenceInput;
        set => SetProperty(ref _authorityEvidenceReferenceInput, value);
    }

    public bool AuthorityHasConflict
    {
        get => _authorityHasConflict;
        set => SetProperty(ref _authorityHasConflict, value);
    }

    public bool AuthorityPrIfrsApproved
    {
        get => _authorityPrIfrsApproved;
        set => SetProperty(ref _authorityPrIfrsApproved, value);
    }

    public string AuthorityPrIfrsReviewerReferenceInput
    {
        get => _authorityPrIfrsReviewerReferenceInput;
        set => SetProperty(ref _authorityPrIfrsReviewerReferenceInput, value);
    }

    public string Ifrs18EntityProfileInput
    {
        get => _ifrs18EntityProfileInput;
        set => SetProperty(ref _ifrs18EntityProfileInput, value);
    }

    public string Ifrs18Status
    {
        get => _ifrs18Status;
        private set => SetProperty(ref _ifrs18Status, value);
    }

    public bool Ifrs18IsEffectiveForPeriod
    {
        get => _ifrs18IsEffectiveForPeriod;
        private set => SetProperty(ref _ifrs18IsEffectiveForPeriod, value);
    }

    public int Ifrs18CompletedDimensions
    {
        get => _ifrs18CompletedDimensions;
        private set => SetProperty(ref _ifrs18CompletedDimensions, value);
    }

    public int Ifrs18TotalDimensions
    {
        get => _ifrs18TotalDimensions;
        private set => SetProperty(ref _ifrs18TotalDimensions, value);
    }

    public bool Ifrs18PresentationStructureReviewed
    {
        get => _ifrs18PresentationStructureReviewed;
        set => SetProperty(ref _ifrs18PresentationStructureReviewed, value);
    }

    public bool Ifrs18MpmInventoryReviewed
    {
        get => _ifrs18MpmInventoryReviewed;
        set => SetProperty(ref _ifrs18MpmInventoryReviewed, value);
    }

    public bool Ifrs18MappingDeltaReviewed
    {
        get => _ifrs18MappingDeltaReviewed;
        set => SetProperty(ref _ifrs18MappingDeltaReviewed, value);
    }

    public bool Ifrs18ComparativeImpactReviewed
    {
        get => _ifrs18ComparativeImpactReviewed;
        set => SetProperty(ref _ifrs18ComparativeImpactReviewed, value);
    }

    public bool Ifrs18TransitionPlanReviewed
    {
        get => _ifrs18TransitionPlanReviewed;
        set => SetProperty(ref _ifrs18TransitionPlanReviewed, value);
    }

    public string Ifrs18ReviewerReferenceInput
    {
        get => _ifrs18ReviewerReferenceInput;
        set => SetProperty(ref _ifrs18ReviewerReferenceInput, value);
    }

    public string Ifrs18NotesInput
    {
        get => _ifrs18NotesInput;
        set => SetProperty(ref _ifrs18NotesInput, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                EvaluateGateCommand.NotifyCanExecuteChanged();
                CreatePolicyDraftCommand.NotifyCanExecuteChanged();
                ActivatePolicyCommand.NotifyCanExecuteChanged();
                EvaluateMappingCompletenessCommand.NotifyCanExecuteChanged();
                ActivateReportMappingCommand.NotifyCanExecuteChanged();
                RecordAuthorityVerificationCommand.NotifyCanExecuteChanged();
                SaveIfrs18AssessmentCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand EvaluateGateCommand { get; }

    public IAsyncRelayCommand CreatePolicyDraftCommand { get; }

    public IAsyncRelayCommand ActivatePolicyCommand { get; }

    public IAsyncRelayCommand EvaluateMappingCompletenessCommand { get; }

    public IAsyncRelayCommand ActivateReportMappingCommand { get; }

    public IAsyncRelayCommand RecordAuthorityVerificationCommand { get; }

    public IAsyncRelayCommand SaveIfrs18AssessmentCommand { get; }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalPositiveId(FiscalYearIdInput, out var fiscalYearId))
        {
            SetStatus("IfrsReadinessFiscalYearIdInvalid");
            return;
        }

        if (!TryParseOptionalDate(AsOfDateInput, out var asOfDate))
        {
            SetStatus("IfrsReadinessAsOfDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var summary = await _client.GetWorkspaceAsync(fiscalYearId, asOfDate, cancellationToken);
            ApplyWorkspaceSummary(summary);
            SetStatus(
                "IfrsReadinessWorkspaceLoaded",
                summary.ProductionActivationGate.Status,
                summary.Policies.Count,
                summary.ReportMappings.Count);
        });
    }

    public async Task EvaluateGateAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParseOptionalDate(AsOfDateInput, out var asOfDate))
        {
            SetStatus("IfrsReadinessAsOfDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var gate = await _client.EvaluateProductionActivationGateAsync(asOfDate, cancellationToken);
            ApplyGate(gate);
            SetStatus(
                "IfrsReadinessGateEvaluated",
                gate.Status,
                gate.BlockingReasons.Count);
        });
    }

    public async Task CreatePolicyDraftAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(PolicyCodeInput) ||
            string.IsNullOrWhiteSpace(PolicyTitleInput) ||
            string.IsNullOrWhiteSpace(PolicyStandardReferenceInput) ||
            string.IsNullOrWhiteSpace(PolicyStandardVersionInput) ||
            string.IsNullOrWhiteSpace(PolicyApprovedTreatmentInput) ||
            string.IsNullOrWhiteSpace(PolicyReportMappingImpactInput))
        {
            SetStatus("IfrsReadinessPolicyFieldsRequired");
            return;
        }

        if (!TryParseRequiredDate(PolicyEffectiveFromInput, out var effectiveFrom))
        {
            SetStatus("IfrsReadinessPolicyEffectiveFromInvalid");
            return;
        }

        if (!TryParseOptionalDate(PolicyEffectiveToInput, out var effectiveTo))
        {
            SetStatus("IfrsReadinessPolicyEffectiveToInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreatePolicyVersionDraftAsync(
                new CreateAccountingPolicyVersionRequest(
                    Guid.NewGuid(),
                    PolicyCodeInput.Trim(),
                    PolicyTitleInput.Trim(),
                    PolicyScopeInput.Trim(),
                    PolicyEntityProfileInput.Trim(),
                    PolicyStandardReferenceInput.Trim(),
                    PolicyStandardVersionInput.Trim(),
                    effectiveFrom,
                    effectiveTo,
                    PolicyApprovedTreatmentInput.Trim(),
                    PolicyReportMappingImpactInput.Trim(),
                    TrimToNull(PolicyReviewerReferenceInput)),
                cancellationToken);

            await ReloadCurrentWorkspaceAsync(created.Id, SelectedReportMapping?.Id, cancellationToken);
            SetStatus("IfrsReadinessPolicyDraftCreated", created.PolicyCode, created.VersionNumber);
        });
    }

    public async Task ActivatePolicyAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedPolicy;
        if (selected is null)
        {
            SetStatus("IfrsReadinessSelectPolicyFirst");
            return;
        }

        if (!TryParseOptionalPositiveId(PolicyWorkflowApprovalRequestIdInput, out var workflowRequestId))
        {
            SetStatus("IfrsReadinessWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var activated = await _client.ActivatePolicyVersionAsync(
                selected.Id,
                new ActivateAccountingPolicyVersionRequest(
                    Guid.NewGuid(),
                    selected.RowVersion,
                    SupersedePriorActiveVersion: true,
                    ReviewerReference: TrimToNull(PolicyReviewerReferenceInput),
                    WorkflowApprovalRequestId: workflowRequestId),
                cancellationToken);

            await ReloadCurrentWorkspaceAsync(activated.Id, SelectedReportMapping?.Id, cancellationToken);
            SetStatus("IfrsReadinessPolicyActivated", activated.PolicyCode, activated.VersionNumber);
        });
    }

    public async Task EvaluateMappingCompletenessAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedReportMapping;
        if (selected is null)
        {
            SetStatus("IfrsReadinessSelectMappingFirst");
            return;
        }

        if (!TryResolveRequiredFiscalYearId(out var fiscalYearId))
        {
            SetStatus("IfrsReadinessFiscalYearIdRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var completeness = await _client.EvaluateMappingCompletenessAsync(
                selected.Id,
                fiscalYearId,
                cancellationToken);
            ApplyCompleteness(completeness);
            SetStatus(
                "IfrsReadinessCompletenessEvaluated",
                completeness.MappingCode,
                completeness.MappedAccountCount,
                completeness.UnmappedNonZeroAccountCount);
        });
    }

    public async Task ActivateReportMappingAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedReportMapping;
        if (selected is null)
        {
            SetStatus("IfrsReadinessSelectMappingFirst");
            return;
        }

        if (!TryResolveRequiredFiscalYearId(out var fiscalYearId))
        {
            SetStatus("IfrsReadinessFiscalYearIdRequired");
            return;
        }

        if (!TryParseOptionalPositiveId(MappingWorkflowApprovalRequestIdInput, out var workflowRequestId))
        {
            SetStatus("IfrsReadinessWorkflowRequestIdInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var activated = await _client.ActivateReportMappingVersionAsync(
                selected.Id,
                new ActivateReportMappingVersionRequest(
                    fiscalYearId,
                    Guid.NewGuid(),
                    selected.RowVersion,
                    SupersedePriorActiveVersion: true,
                    ReviewerReference: TrimToNull(MappingReviewerReferenceInput),
                    WorkflowApprovalRequestId: workflowRequestId),
                cancellationToken);

            await ReloadCurrentWorkspaceAsync(SelectedPolicy?.Id, activated.Id, cancellationToken);
            SetStatus("IfrsReadinessMappingActivated", activated.MappingCode, activated.VersionNumber);
        });
    }

    public async Task RecordAuthorityVerificationAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(AuthorityCodeInput) ||
            string.IsNullOrWhiteSpace(AuthoritySourceTitleInput) ||
            string.IsNullOrWhiteSpace(AuthoritySourceReferenceInput) ||
            string.IsNullOrWhiteSpace(AuthorityEvidenceReferenceInput))
        {
            SetStatus("IfrsReadinessAuthorityFieldsRequired");
            return;
        }

        if (!TryParseRequiredDate(AuthorityNextReviewDueDateInput, out var nextReviewDueDate))
        {
            SetStatus("IfrsReadinessAuthorityDueDateInvalid");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var recorded = await _client.RecordAuthorityVerificationAsync(
                new RecordIfrsAuthorityVerificationRequest(
                    Guid.NewGuid(),
                    AuthorityCodeInput.Trim(),
                    AuthoritySourceTitleInput.Trim(),
                    AuthoritySourceReferenceInput.Trim(),
                    DateTimeOffset.UtcNow,
                    nextReviewDueDate,
                    AuthorityHasConflict,
                    AuthorityEvidenceReferenceInput.Trim(),
                    AuthorityPrIfrsApproved,
                    TrimToNull(AuthorityPrIfrsReviewerReferenceInput)),
                cancellationToken);

            await ReloadCurrentWorkspaceAsync(SelectedPolicy?.Id, SelectedReportMapping?.Id, cancellationToken);
            SetStatus("IfrsReadinessAuthorityRecorded", recorded.AuthorityCode, recorded.EvaluatedStatus);
        });
    }

    public async Task SaveIfrs18AssessmentAsync(CancellationToken cancellationToken = default)
    {
        if (!TryResolveRequiredFiscalYearId(out var fiscalYearId))
        {
            SetStatus("IfrsReadinessFiscalYearIdRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var saved = await _client.SaveIfrs18ReadinessAssessmentAsync(
                new SaveIfrs18ReadinessAssessmentRequest(
                    fiscalYearId,
                    Guid.NewGuid(),
                    Ifrs18EntityProfileInput.Trim(),
                    Ifrs18PresentationStructureReviewed,
                    Ifrs18MpmInventoryReviewed,
                    Ifrs18MappingDeltaReviewed,
                    Ifrs18ComparativeImpactReviewed,
                    Ifrs18TransitionPlanReviewed,
                    TrimToNull(Ifrs18ReviewerReferenceInput),
                    TrimToNull(Ifrs18NotesInput),
                    _ifrs18RowVersion),
                cancellationToken);

            ApplyIfrs18Assessment(saved);
            await ReloadCurrentWorkspaceAsync(SelectedPolicy?.Id, SelectedReportMapping?.Id, cancellationToken);
            SetStatus(
                "IfrsReadinessIfrs18Saved",
                saved.Status,
                saved.Evaluation.CompletedDimensions,
                saved.Evaluation.TotalDimensions);
        });
    }

    private async Task ReloadCurrentWorkspaceAsync(
        long? preferredPolicyId,
        long? preferredMappingId,
        CancellationToken cancellationToken)
    {
        long? targetFiscalYearId = FiscalYearId;
        if (!targetFiscalYearId.HasValue && TryParseOptionalPositiveId(FiscalYearIdInput, out var inputFiscalYearId))
        {
            targetFiscalYearId = inputFiscalYearId;
        }

        DateOnly? asOfDate = null;
        if (TryParseOptionalDate(AsOfDateInput, out var parsedAsOfDate))
        {
            asOfDate = parsedAsOfDate;
        }

        var summary = await _client.GetWorkspaceAsync(targetFiscalYearId, asOfDate, cancellationToken);
        ApplyWorkspaceSummary(summary, preferredPolicyId, preferredMappingId);
    }

    private void ApplyWorkspaceSummary(
        IfrsWorkspaceSummaryResponse summary,
        long? preferredPolicyId = null,
        long? preferredMappingId = null)
    {
        var previousPolicyId = preferredPolicyId ?? SelectedPolicy?.Id;
        var previousMappingId = preferredMappingId ?? SelectedReportMapping?.Id;

        FiscalYearId = summary.FiscalYearId;
        FiscalYearCode = summary.FiscalYearCode ?? string.Empty;
        AsOfDate = summary.AsOfDate;
        LegalClaimDisclaimer = summary.LegalClaimDisclaimer;

        Policies.Clear();
        foreach (var policy in summary.Policies)
        {
            Policies.Add(policy);
        }

        SelectedPolicy = previousPolicyId.HasValue
            ? Policies.FirstOrDefault(p => p.Id == previousPolicyId.Value) ?? Policies.FirstOrDefault()
            : Policies.FirstOrDefault();

        ReportMappings.Clear();
        foreach (var mapping in summary.ReportMappings)
        {
            ReportMappings.Add(mapping);
        }

        SelectedReportMapping = previousMappingId.HasValue
            ? ReportMappings.FirstOrDefault(m => m.Id == previousMappingId.Value) ?? ReportMappings.FirstOrDefault()
            : ReportMappings.FirstOrDefault();

        LatestAuthorityVerifications.Clear();
        foreach (var verification in summary.LatestAuthorityVerifications)
        {
            LatestAuthorityVerifications.Add(verification);
        }

        ApplyGate(summary.ProductionActivationGate);
        ApplyIfrs18Assessment(summary.Ifrs18Assessment);
    }

    private void ApplyGate(ProductionActivationGateResponse gate)
    {
        GateStatus = gate.Status;
        HasPrIfrsSignOff = gate.HasPrIfrsSignOff;
        PrIfrsReviewerReference = gate.PrIfrsReviewerReference ?? string.Empty;
        HasActivePolicies = gate.HasActivePolicies;
        HasCompleteActiveMapping = gate.HasCompleteActiveMapping;

        StaleOrMissingAuthorities.Clear();
        foreach (var authority in gate.StaleOrMissingAuthorities)
        {
            StaleOrMissingAuthorities.Add(authority);
        }

        BlockingReasons.Clear();
        foreach (var reason in gate.BlockingReasons)
        {
            BlockingReasons.Add(reason);
        }
    }

    private void ApplyCompleteness(ReportMappingCompletenessResponse completeness)
    {
        CompletenessIsComplete = completeness.IsComplete;
        CompletenessMappedAccountCount = completeness.MappedAccountCount;
        CompletenessUnmappedNonZeroCount = completeness.UnmappedNonZeroAccountCount;
        CompletenessDuplicateAccountCount = completeness.DuplicateAccountCount;
        CompletenessTotalMappedDebit = completeness.TotalMappedDebit;
        CompletenessTotalMappedCredit = completeness.TotalMappedCredit;
        CompletenessContentSha256 = completeness.ContentSha256;

        CompletenessIssues.Clear();
        foreach (var issue in completeness.Issues)
        {
            CompletenessIssues.Add(issue);
        }
    }

    private void ApplyIfrs18Assessment(Ifrs18ReadinessAssessmentResponse? assessment)
    {
        if (assessment is null)
        {
            Ifrs18Status = "NotStarted";
            Ifrs18IsEffectiveForPeriod = false;
            Ifrs18CompletedDimensions = 0;
            Ifrs18TotalDimensions = 5;
            _ifrs18RowVersion = null;
            Ifrs18MissingItems.Clear();
            return;
        }

        Ifrs18EntityProfileInput = assessment.EntityProfile;
        Ifrs18Status = assessment.Status;
        Ifrs18IsEffectiveForPeriod = assessment.Evaluation.IsIfrs18EffectiveForPeriod;
        Ifrs18CompletedDimensions = assessment.Evaluation.CompletedDimensions;
        Ifrs18TotalDimensions = assessment.Evaluation.TotalDimensions;
        Ifrs18PresentationStructureReviewed = assessment.PresentationStructureReviewed;
        Ifrs18MpmInventoryReviewed = assessment.MpmInventoryReviewed;
        Ifrs18MappingDeltaReviewed = assessment.MappingDeltaReviewed;
        Ifrs18ComparativeImpactReviewed = assessment.ComparativeImpactReviewed;
        Ifrs18TransitionPlanReviewed = assessment.TransitionPlanReviewed;
        Ifrs18ReviewerReferenceInput = assessment.ReviewerReference ?? string.Empty;
        Ifrs18NotesInput = assessment.Notes ?? string.Empty;
        _ifrs18RowVersion = assessment.RowVersion;

        Ifrs18MissingItems.Clear();
        foreach (var item in assessment.Evaluation.MissingItems)
        {
            Ifrs18MissingItems.Add(item);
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
        catch (IfrsReadinessApiException exception)
        {
            SetStatus(
                "IfrsReadinessServerRejected",
                (int)exception.StatusCode,
                exception.ProblemCode ?? "-");
        }
        catch (IfrsReadinessOutcomeUnknownException exception)
        {
            SetStatus("IfrsReadinessOutcomeUnknown", exception.CommandId);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            SetStatus("IfrsReadinessOperationFailed");
        }
        finally
        {
            IsBusy = false;
        }
    }

    private bool TryResolveRequiredFiscalYearId(out long fiscalYearId)
    {
        if (FiscalYearId.HasValue && FiscalYearId.Value > 0)
        {
            fiscalYearId = FiscalYearId.Value;
            return true;
        }

        return TryParsePositiveId(FiscalYearIdInput, out fiscalYearId);
    }

    private static bool TryParsePositiveId(string? value, out long id) =>
        long.TryParse(value?.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out id) &&
        id > 0;

    private static bool TryParseOptionalPositiveId(string? value, out long? id)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            id = null;
            return true;
        }

        if (TryParsePositiveId(value, out var parsed))
        {
            id = parsed;
            return true;
        }

        id = null;
        return false;
    }

    private bool TryParseRequiredDate(string? value, out DateOnly date)
    {
        date = default;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var trimmed = value.Trim();
        return DateOnly.TryParseExact(trimmed, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out date) ||
               Localization.TryParseDate(trimmed, out date);
    }

    private bool TryParseOptionalDate(string? value, out DateOnly? date)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            date = null;
            return true;
        }

        if (TryParseRequiredDate(value, out var parsed))
        {
            date = parsed;
            return true;
        }

        date = null;
        return false;
    }

    private static string? TrimToNull(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
