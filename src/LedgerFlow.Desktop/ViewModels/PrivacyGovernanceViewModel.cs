using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.Input;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Desktop.ViewModels;

public sealed class PrivacyGovernanceViewModel : LocalizedViewModelBase
{
    private readonly IPrivacyGovernanceApiClient _client;

    private PrivacyRetentionPolicyResponse? _selectedRetentionPolicy;
    private PrivacyLegalHoldResponse? _selectedLegalHold;
    private PrivacySubjectRequestResponse? _selectedSubjectRequest;
    private PrivacyNoticeVersionResponse? _selectedNotice;
    private PrivacyProcessingActivityResponse? _selectedProcessingActivity;
    private PrivacyIncidentResponse? _selectedIncident;

    private int _retentionPoliciesCount;
    private int _activeLegalHoldsCount;
    private int _openSubjectRequestsCount;
    private int _openIncidentsCount;
    private int _noticesCount;
    private int _processingActivitiesCount;

    // Retention policy inputs
    private string _newPolicyKeyInput = string.Empty;
    private string _newPolicyClassificationInput = nameof(DataClassification.Confidential);
    private string _newPolicyEffectiveFromInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newPolicyEffectiveToInput = string.Empty;
    private string _newPolicyRetentionDaysInput = "1825";

    // Legal hold inputs
    private string _newHoldRecordIdInput = string.Empty;
    private string _newHoldKeyInput = string.Empty;
    private string _newHoldReasonInput = string.Empty;
    private string _releaseHoldReasonInput = string.Empty;

    // Data subject request inputs
    private string _subjectRequestStatusFilterInput = "All";
    private string _newRequestKeyInput = string.Empty;
    private string _newRequestKindInput = nameof(PrivacySubjectRequestKind.Access);
    private string _newRequestSubjectTypeInput = "Customer";
    private string _newRequestSubjectIdInput = string.Empty;
    private string _newRequestScopeInput = string.Empty;
    private string _newRequestDueAtUtcInput = DateTime.UtcNow.AddDays(30).ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    private string _newRequestTargetRecordIdsInput = string.Empty;
    private string _requestDecisionReasonInput = string.Empty;
    private string _requestCompletionReferenceInput = string.Empty;
    private string _requestCompletionArtifactHashInput = string.Empty;

    // Privacy notice inputs
    private string _newNoticeKeyInput = string.Empty;
    private string _newNoticeVersionInput = "1.0";
    private string _newNoticeContentHashInput = string.Empty;
    private string _newNoticeEffectiveFromInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newNoticeEffectiveToInput = string.Empty;

    // Processing activity inputs
    private string _newActivityKeyInput = string.Empty;
    private string _newActivityNameInput = string.Empty;
    private string _newActivityPurposeInput = string.Empty;
    private string _newActivityLegalBasisInput = "LegalObligation";
    private string _newActivityDataCategoryInput = string.Empty;
    private string _newActivityDataSubjectCategoryInput = string.Empty;
    private string _newActivitySecurityMeasureInput = string.Empty;
    private string _newActivityClassificationInput = nameof(DataClassification.Confidential);
    private string _newActivityRetentionPolicyIdInput = string.Empty;
    private string _newActivityNoticeVersionIdInput = string.Empty;
    private string _newActivityControllerNameInput = string.Empty;
    private string _newActivityControllerContactInput = string.Empty;
    private string _newActivityRiskLevelInput = nameof(PrivacyProcessingRiskLevel.Standard);
    private string _newActivityDpiaStatusInput = nameof(PrivacyDpiaStatus.NotRequired);
    private string _newActivityDpiaReferenceInput = string.Empty;
    private bool _newActivityConsentRequired;
    private bool _newActivityCrossBorderTransfer;
    private string _newActivityTransferDestinationInput = string.Empty;
    private string _newActivityEffectiveFromInput = DateOnly.FromDateTime(DateTime.UtcNow).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    private string _newActivityEffectiveToInput = string.Empty;

    // Privacy incident inputs
    private string _incidentStatusFilterInput = "All";
    private string _newIncidentKeyInput = string.Empty;
    private string _newIncidentSummaryInput = string.Empty;
    private string _newIncidentDiscoveredAtUtcInput = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
    private string _assessIncidentSeverityInput = nameof(PrivacyIncidentSeverity.Moderate);
    private bool _assessIncidentSeriousHarmLikely;
    private string _assessIncidentAffectedCountInput = "0";
    private string _assessIncidentAffectedDataInput = string.Empty;
    private string _assessIncidentMitigationInput = string.Empty;
    private string _incidentSubjectNotificationRefInput = string.Empty;
    private string _incidentAuthorityNotificationRefInput = string.Empty;
    private string _incidentClosureReferenceInput = string.Empty;

    private bool _isBusy;

    public PrivacyGovernanceViewModel(
        IPrivacyGovernanceApiClient client,
        LocalizationService? localizationService = null)
        : base(localizationService)
    {
        _client = client ?? throw new ArgumentNullException(nameof(client));

        LoadWorkspaceCommand = new AsyncRelayCommand(LoadWorkspaceAsync, () => !IsBusy);

        LoadRetentionPoliciesCommand = new AsyncRelayCommand(LoadRetentionPoliciesAsync, () => !IsBusy);
        CreateRetentionPolicyCommand = new AsyncRelayCommand(CreateRetentionPolicyAsync, () => !IsBusy);

        PlaceLegalHoldCommand = new AsyncRelayCommand(PlaceLegalHoldAsync, () => !IsBusy);
        ReleaseLegalHoldCommand = new AsyncRelayCommand(ReleaseLegalHoldAsync, () => !IsBusy);

        LoadSubjectRequestsCommand = new AsyncRelayCommand(LoadSubjectRequestsAsync, () => !IsBusy);
        CreateSubjectRequestCommand = new AsyncRelayCommand(CreateSubjectRequestAsync, () => !IsBusy);
        StartSubjectRequestReviewCommand = new AsyncRelayCommand(StartSubjectRequestReviewAsync, () => !IsBusy);
        ApproveSubjectRequestCommand = new AsyncRelayCommand(ApproveSubjectRequestAsync, () => !IsBusy);
        RejectSubjectRequestCommand = new AsyncRelayCommand(RejectSubjectRequestAsync, () => !IsBusy);
        CompleteSubjectRequestCommand = new AsyncRelayCommand(CompleteSubjectRequestAsync, () => !IsBusy);

        LoadNoticesCommand = new AsyncRelayCommand(LoadNoticesAsync, () => !IsBusy);
        CreateNoticeCommand = new AsyncRelayCommand(CreateNoticeAsync, () => !IsBusy);

        LoadProcessingActivitiesCommand = new AsyncRelayCommand(LoadProcessingActivitiesAsync, () => !IsBusy);
        CreateProcessingActivityCommand = new AsyncRelayCommand(CreateProcessingActivityAsync, () => !IsBusy);

        LoadIncidentsCommand = new AsyncRelayCommand(LoadIncidentsAsync, () => !IsBusy);
        CreateIncidentCommand = new AsyncRelayCommand(CreateIncidentAsync, () => !IsBusy);
        AssessIncidentCommand = new AsyncRelayCommand(AssessIncidentAsync, () => !IsBusy);
        RecordIncidentNotificationsCommand = new AsyncRelayCommand(RecordIncidentNotificationsAsync, () => !IsBusy);
        CloseIncidentCommand = new AsyncRelayCommand(CloseIncidentAsync, () => !IsBusy);
    }

    public IReadOnlyList<string> ClassificationOptions { get; } =
        Enum.GetNames<DataClassification>();

    public IReadOnlyList<string> SubjectRequestStatusFilterOptions { get; } =
        ["All", .. Enum.GetNames<PrivacySubjectRequestStatus>()];

    public IReadOnlyList<string> SubjectRequestKindOptions { get; } =
        Enum.GetNames<PrivacySubjectRequestKind>();

    public IReadOnlyList<string> RiskLevelOptions { get; } =
        Enum.GetNames<PrivacyProcessingRiskLevel>();

    public IReadOnlyList<string> DpiaStatusOptions { get; } =
        Enum.GetNames<PrivacyDpiaStatus>();

    public IReadOnlyList<string> IncidentStatusFilterOptions { get; } =
        ["All", .. Enum.GetNames<PrivacyIncidentStatus>()];

    public IReadOnlyList<string> IncidentSeverityOptions { get; } =
        Enum.GetNames<PrivacyIncidentSeverity>();

    public ObservableCollection<PrivacyRetentionPolicyResponse> RetentionPolicies { get; } = [];

    public ObservableCollection<PrivacyLegalHoldResponse> LegalHolds { get; } = [];

    public ObservableCollection<PrivacySubjectRequestResponse> SubjectRequests { get; } = [];

    public ObservableCollection<PrivacyNoticeVersionResponse> Notices { get; } = [];

    public ObservableCollection<PrivacyProcessingActivityResponse> ProcessingActivities { get; } = [];

    public ObservableCollection<PrivacyIncidentResponse> Incidents { get; } = [];

    public PrivacyRetentionPolicyResponse? SelectedRetentionPolicy
    {
        get => _selectedRetentionPolicy;
        set => SetProperty(ref _selectedRetentionPolicy, value);
    }

    public PrivacyLegalHoldResponse? SelectedLegalHold
    {
        get => _selectedLegalHold;
        set => SetProperty(ref _selectedLegalHold, value);
    }

    public PrivacySubjectRequestResponse? SelectedSubjectRequest
    {
        get => _selectedSubjectRequest;
        set => SetProperty(ref _selectedSubjectRequest, value);
    }

    public PrivacyNoticeVersionResponse? SelectedNotice
    {
        get => _selectedNotice;
        set => SetProperty(ref _selectedNotice, value);
    }

    public PrivacyProcessingActivityResponse? SelectedProcessingActivity
    {
        get => _selectedProcessingActivity;
        set => SetProperty(ref _selectedProcessingActivity, value);
    }

    public PrivacyIncidentResponse? SelectedIncident
    {
        get => _selectedIncident;
        set => SetProperty(ref _selectedIncident, value);
    }

    public int RetentionPoliciesCount
    {
        get => _retentionPoliciesCount;
        private set => SetProperty(ref _retentionPoliciesCount, value);
    }

    public int ActiveLegalHoldsCount
    {
        get => _activeLegalHoldsCount;
        private set => SetProperty(ref _activeLegalHoldsCount, value);
    }

    public int OpenSubjectRequestsCount
    {
        get => _openSubjectRequestsCount;
        private set => SetProperty(ref _openSubjectRequestsCount, value);
    }

    public int OpenIncidentsCount
    {
        get => _openIncidentsCount;
        private set => SetProperty(ref _openIncidentsCount, value);
    }

    public int NoticesCount
    {
        get => _noticesCount;
        private set => SetProperty(ref _noticesCount, value);
    }

    public int ProcessingActivitiesCount
    {
        get => _processingActivitiesCount;
        private set => SetProperty(ref _processingActivitiesCount, value);
    }

    public string NewPolicyKeyInput
    {
        get => _newPolicyKeyInput;
        set => SetProperty(ref _newPolicyKeyInput, value);
    }

    public string NewPolicyClassificationInput
    {
        get => _newPolicyClassificationInput;
        set => SetProperty(ref _newPolicyClassificationInput, value);
    }

    public string NewPolicyEffectiveFromInput
    {
        get => _newPolicyEffectiveFromInput;
        set => SetProperty(ref _newPolicyEffectiveFromInput, value);
    }

    public string NewPolicyEffectiveToInput
    {
        get => _newPolicyEffectiveToInput;
        set => SetProperty(ref _newPolicyEffectiveToInput, value);
    }

    public string NewPolicyRetentionDaysInput
    {
        get => _newPolicyRetentionDaysInput;
        set => SetProperty(ref _newPolicyRetentionDaysInput, value);
    }

    public string NewHoldRecordIdInput
    {
        get => _newHoldRecordIdInput;
        set => SetProperty(ref _newHoldRecordIdInput, value);
    }

    public string NewHoldKeyInput
    {
        get => _newHoldKeyInput;
        set => SetProperty(ref _newHoldKeyInput, value);
    }

    public string NewHoldReasonInput
    {
        get => _newHoldReasonInput;
        set => SetProperty(ref _newHoldReasonInput, value);
    }

    public string ReleaseHoldReasonInput
    {
        get => _releaseHoldReasonInput;
        set => SetProperty(ref _releaseHoldReasonInput, value);
    }

    public string SubjectRequestStatusFilterInput
    {
        get => _subjectRequestStatusFilterInput;
        set => SetProperty(ref _subjectRequestStatusFilterInput, value);
    }

    public string NewRequestKeyInput
    {
        get => _newRequestKeyInput;
        set => SetProperty(ref _newRequestKeyInput, value);
    }

    public string NewRequestKindInput
    {
        get => _newRequestKindInput;
        set => SetProperty(ref _newRequestKindInput, value);
    }

    public string NewRequestSubjectTypeInput
    {
        get => _newRequestSubjectTypeInput;
        set => SetProperty(ref _newRequestSubjectTypeInput, value);
    }

    public string NewRequestSubjectIdInput
    {
        get => _newRequestSubjectIdInput;
        set => SetProperty(ref _newRequestSubjectIdInput, value);
    }

    public string NewRequestScopeInput
    {
        get => _newRequestScopeInput;
        set => SetProperty(ref _newRequestScopeInput, value);
    }

    public string NewRequestDueAtUtcInput
    {
        get => _newRequestDueAtUtcInput;
        set => SetProperty(ref _newRequestDueAtUtcInput, value);
    }

    public string NewRequestTargetRecordIdsInput
    {
        get => _newRequestTargetRecordIdsInput;
        set => SetProperty(ref _newRequestTargetRecordIdsInput, value);
    }

    public string RequestDecisionReasonInput
    {
        get => _requestDecisionReasonInput;
        set => SetProperty(ref _requestDecisionReasonInput, value);
    }

    public string RequestCompletionReferenceInput
    {
        get => _requestCompletionReferenceInput;
        set => SetProperty(ref _requestCompletionReferenceInput, value);
    }

    public string RequestCompletionArtifactHashInput
    {
        get => _requestCompletionArtifactHashInput;
        set => SetProperty(ref _requestCompletionArtifactHashInput, value);
    }

    public string NewNoticeKeyInput
    {
        get => _newNoticeKeyInput;
        set => SetProperty(ref _newNoticeKeyInput, value);
    }

    public string NewNoticeVersionInput
    {
        get => _newNoticeVersionInput;
        set => SetProperty(ref _newNoticeVersionInput, value);
    }

    public string NewNoticeContentHashInput
    {
        get => _newNoticeContentHashInput;
        set => SetProperty(ref _newNoticeContentHashInput, value);
    }

    public string NewNoticeEffectiveFromInput
    {
        get => _newNoticeEffectiveFromInput;
        set => SetProperty(ref _newNoticeEffectiveFromInput, value);
    }

    public string NewNoticeEffectiveToInput
    {
        get => _newNoticeEffectiveToInput;
        set => SetProperty(ref _newNoticeEffectiveToInput, value);
    }

    public string NewActivityKeyInput
    {
        get => _newActivityKeyInput;
        set => SetProperty(ref _newActivityKeyInput, value);
    }

    public string NewActivityNameInput
    {
        get => _newActivityNameInput;
        set => SetProperty(ref _newActivityNameInput, value);
    }

    public string NewActivityPurposeInput
    {
        get => _newActivityPurposeInput;
        set => SetProperty(ref _newActivityPurposeInput, value);
    }

    public string NewActivityLegalBasisInput
    {
        get => _newActivityLegalBasisInput;
        set => SetProperty(ref _newActivityLegalBasisInput, value);
    }

    public string NewActivityDataCategoryInput
    {
        get => _newActivityDataCategoryInput;
        set => SetProperty(ref _newActivityDataCategoryInput, value);
    }

    public string NewActivityDataSubjectCategoryInput
    {
        get => _newActivityDataSubjectCategoryInput;
        set => SetProperty(ref _newActivityDataSubjectCategoryInput, value);
    }

    public string NewActivitySecurityMeasureInput
    {
        get => _newActivitySecurityMeasureInput;
        set => SetProperty(ref _newActivitySecurityMeasureInput, value);
    }

    public string NewActivityClassificationInput
    {
        get => _newActivityClassificationInput;
        set => SetProperty(ref _newActivityClassificationInput, value);
    }

    public string NewActivityRetentionPolicyIdInput
    {
        get => _newActivityRetentionPolicyIdInput;
        set => SetProperty(ref _newActivityRetentionPolicyIdInput, value);
    }

    public string NewActivityNoticeVersionIdInput
    {
        get => _newActivityNoticeVersionIdInput;
        set => SetProperty(ref _newActivityNoticeVersionIdInput, value);
    }

    public string NewActivityControllerNameInput
    {
        get => _newActivityControllerNameInput;
        set => SetProperty(ref _newActivityControllerNameInput, value);
    }

    public string NewActivityControllerContactInput
    {
        get => _newActivityControllerContactInput;
        set => SetProperty(ref _newActivityControllerContactInput, value);
    }

    public string NewActivityRiskLevelInput
    {
        get => _newActivityRiskLevelInput;
        set => SetProperty(ref _newActivityRiskLevelInput, value);
    }

    public string NewActivityDpiaStatusInput
    {
        get => _newActivityDpiaStatusInput;
        set => SetProperty(ref _newActivityDpiaStatusInput, value);
    }

    public string NewActivityDpiaReferenceInput
    {
        get => _newActivityDpiaReferenceInput;
        set => SetProperty(ref _newActivityDpiaReferenceInput, value);
    }

    public bool NewActivityConsentRequired
    {
        get => _newActivityConsentRequired;
        set => SetProperty(ref _newActivityConsentRequired, value);
    }

    public bool NewActivityCrossBorderTransfer
    {
        get => _newActivityCrossBorderTransfer;
        set => SetProperty(ref _newActivityCrossBorderTransfer, value);
    }

    public string NewActivityTransferDestinationInput
    {
        get => _newActivityTransferDestinationInput;
        set => SetProperty(ref _newActivityTransferDestinationInput, value);
    }

    public string NewActivityEffectiveFromInput
    {
        get => _newActivityEffectiveFromInput;
        set => SetProperty(ref _newActivityEffectiveFromInput, value);
    }

    public string NewActivityEffectiveToInput
    {
        get => _newActivityEffectiveToInput;
        set => SetProperty(ref _newActivityEffectiveToInput, value);
    }

    public string IncidentStatusFilterInput
    {
        get => _incidentStatusFilterInput;
        set => SetProperty(ref _incidentStatusFilterInput, value);
    }

    public string NewIncidentKeyInput
    {
        get => _newIncidentKeyInput;
        set => SetProperty(ref _newIncidentKeyInput, value);
    }

    public string NewIncidentSummaryInput
    {
        get => _newIncidentSummaryInput;
        set => SetProperty(ref _newIncidentSummaryInput, value);
    }

    public string NewIncidentDiscoveredAtUtcInput
    {
        get => _newIncidentDiscoveredAtUtcInput;
        set => SetProperty(ref _newIncidentDiscoveredAtUtcInput, value);
    }

    public string AssessIncidentSeverityInput
    {
        get => _assessIncidentSeverityInput;
        set => SetProperty(ref _assessIncidentSeverityInput, value);
    }

    public bool AssessIncidentSeriousHarmLikely
    {
        get => _assessIncidentSeriousHarmLikely;
        set => SetProperty(ref _assessIncidentSeriousHarmLikely, value);
    }

    public string AssessIncidentAffectedCountInput
    {
        get => _assessIncidentAffectedCountInput;
        set => SetProperty(ref _assessIncidentAffectedCountInput, value);
    }

    public string AssessIncidentAffectedDataInput
    {
        get => _assessIncidentAffectedDataInput;
        set => SetProperty(ref _assessIncidentAffectedDataInput, value);
    }

    public string AssessIncidentMitigationInput
    {
        get => _assessIncidentMitigationInput;
        set => SetProperty(ref _assessIncidentMitigationInput, value);
    }

    public string IncidentSubjectNotificationRefInput
    {
        get => _incidentSubjectNotificationRefInput;
        set => SetProperty(ref _incidentSubjectNotificationRefInput, value);
    }

    public string IncidentAuthorityNotificationRefInput
    {
        get => _incidentAuthorityNotificationRefInput;
        set => SetProperty(ref _incidentAuthorityNotificationRefInput, value);
    }

    public string IncidentClosureReferenceInput
    {
        get => _incidentClosureReferenceInput;
        set => SetProperty(ref _incidentClosureReferenceInput, value);
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
            {
                LoadWorkspaceCommand.NotifyCanExecuteChanged();
                LoadRetentionPoliciesCommand.NotifyCanExecuteChanged();
                CreateRetentionPolicyCommand.NotifyCanExecuteChanged();
                PlaceLegalHoldCommand.NotifyCanExecuteChanged();
                ReleaseLegalHoldCommand.NotifyCanExecuteChanged();
                LoadSubjectRequestsCommand.NotifyCanExecuteChanged();
                CreateSubjectRequestCommand.NotifyCanExecuteChanged();
                StartSubjectRequestReviewCommand.NotifyCanExecuteChanged();
                ApproveSubjectRequestCommand.NotifyCanExecuteChanged();
                RejectSubjectRequestCommand.NotifyCanExecuteChanged();
                CompleteSubjectRequestCommand.NotifyCanExecuteChanged();
                LoadNoticesCommand.NotifyCanExecuteChanged();
                CreateNoticeCommand.NotifyCanExecuteChanged();
                LoadProcessingActivitiesCommand.NotifyCanExecuteChanged();
                CreateProcessingActivityCommand.NotifyCanExecuteChanged();
                LoadIncidentsCommand.NotifyCanExecuteChanged();
                CreateIncidentCommand.NotifyCanExecuteChanged();
                AssessIncidentCommand.NotifyCanExecuteChanged();
                RecordIncidentNotificationsCommand.NotifyCanExecuteChanged();
                CloseIncidentCommand.NotifyCanExecuteChanged();
            }
        }
    }

    public IAsyncRelayCommand LoadWorkspaceCommand { get; }

    public IAsyncRelayCommand LoadRetentionPoliciesCommand { get; }

    public IAsyncRelayCommand CreateRetentionPolicyCommand { get; }

    public IAsyncRelayCommand PlaceLegalHoldCommand { get; }

    public IAsyncRelayCommand ReleaseLegalHoldCommand { get; }

    public IAsyncRelayCommand LoadSubjectRequestsCommand { get; }

    public IAsyncRelayCommand CreateSubjectRequestCommand { get; }

    public IAsyncRelayCommand StartSubjectRequestReviewCommand { get; }

    public IAsyncRelayCommand ApproveSubjectRequestCommand { get; }

    public IAsyncRelayCommand RejectSubjectRequestCommand { get; }

    public IAsyncRelayCommand CompleteSubjectRequestCommand { get; }

    public IAsyncRelayCommand LoadNoticesCommand { get; }

    public IAsyncRelayCommand CreateNoticeCommand { get; }

    public IAsyncRelayCommand LoadProcessingActivitiesCommand { get; }

    public IAsyncRelayCommand CreateProcessingActivityCommand { get; }

    public IAsyncRelayCommand LoadIncidentsCommand { get; }

    public IAsyncRelayCommand CreateIncidentCommand { get; }

    public IAsyncRelayCommand AssessIncidentCommand { get; }

    public IAsyncRelayCommand RecordIncidentNotificationsCommand { get; }

    public IAsyncRelayCommand CloseIncidentCommand { get; }

    public async Task LoadWorkspaceAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var policies = await _client.ListRetentionPoliciesAsync(cancellationToken);
            ReplaceCollection(RetentionPolicies, policies);
            SelectedRetentionPolicy = RetentionPolicies.FirstOrDefault();

            var notices = await _client.ListNoticeVersionsAsync(cancellationToken);
            ReplaceCollection(Notices, notices);
            SelectedNotice = Notices.FirstOrDefault();

            var activities = await _client.ListProcessingActivitiesAsync(cancellationToken);
            ReplaceCollection(ProcessingActivities, activities);
            SelectedProcessingActivity = ProcessingActivities.FirstOrDefault();

            var requestPage = await _client.SearchSubjectRequestsAsync(
                NormalizeFilter(SubjectRequestStatusFilterInput),
                cancellationToken: cancellationToken);
            ReplaceCollection(SubjectRequests, requestPage.Items);
            SelectedSubjectRequest = SubjectRequests.FirstOrDefault();

            var incidentPage = await _client.SearchIncidentsAsync(
                NormalizeFilter(IncidentStatusFilterInput),
                cancellationToken: cancellationToken);
            ReplaceCollection(Incidents, incidentPage.Items);
            SelectedIncident = Incidents.FirstOrDefault();

            UpdateSummaryCounts();

            SetStatus(
                "PrivacyGovWorkspaceLoaded",
                RetentionPolicies.Count,
                Notices.Count,
                ProcessingActivities.Count,
                SubjectRequests.Count,
                Incidents.Count);
        });
    }

    public async Task LoadRetentionPoliciesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var policies = await _client.ListRetentionPoliciesAsync(cancellationToken);
            ReplaceCollection(RetentionPolicies, policies);
            SelectedRetentionPolicy = RetentionPolicies.FirstOrDefault();
            UpdateSummaryCounts();
            SetStatus("PrivacyGovRetentionPoliciesLoaded", policies.Count);
        });
    }

    public async Task CreateRetentionPolicyAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewPolicyKeyInput) ||
            !Enum.TryParse<DataClassification>(NewPolicyClassificationInput, ignoreCase: true, out var classification) ||
            !TryParseDate(NewPolicyEffectiveFromInput, out var effectiveFrom) ||
            !TryParseOptionalDate(NewPolicyEffectiveToInput, out var effectiveTo) ||
            !int.TryParse(NewPolicyRetentionDaysInput?.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var retentionDays) ||
            retentionDays < 1)
        {
            SetStatus("PrivacyGovRetentionPolicyInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateRetentionPolicyAsync(
                new CreatePrivacyRetentionPolicyRequest(
                    NewPolicyKeyInput.Trim(),
                    (byte)classification,
                    effectiveFrom,
                    effectiveTo,
                    retentionDays),
                cancellationToken);

            UpsertRetentionPolicy(created);
            NewPolicyKeyInput = string.Empty;
            NewPolicyEffectiveToInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovRetentionPolicyCreated", created.PolicyKey);
        });
    }

    public async Task PlaceLegalHoldAsync(CancellationToken cancellationToken = default)
    {
        if (!TryParsePositiveLong(NewHoldRecordIdInput, out var recordId) ||
            string.IsNullOrWhiteSpace(NewHoldKeyInput) ||
            string.IsNullOrWhiteSpace(NewHoldReasonInput))
        {
            SetStatus("PrivacyGovLegalHoldInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.PlaceLegalHoldAsync(
                new PlacePrivacyLegalHoldRequest(
                    recordId,
                    NewHoldKeyInput.Trim(),
                    NewHoldReasonInput.Trim()),
                cancellationToken);

            UpsertLegalHold(created);
            NewHoldKeyInput = string.Empty;
            NewHoldReasonInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovLegalHoldPlaced", created.HoldKey);
        });
    }

    public async Task ReleaseLegalHoldAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedLegalHold;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectLegalHoldFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(ReleaseHoldReasonInput))
        {
            SetStatus("PrivacyGovLegalHoldReleaseReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var released = await _client.ReleaseLegalHoldAsync(
                selected.Id,
                new ReleasePrivacyLegalHoldRequest(
                    ReleaseHoldReasonInput.Trim(),
                    selected.RowVersion),
                cancellationToken);

            UpsertLegalHold(released);
            ReleaseHoldReasonInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovLegalHoldReleased", released.HoldKey);
        });
    }

    public async Task LoadSubjectRequestsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var page = await _client.SearchSubjectRequestsAsync(
                NormalizeFilter(SubjectRequestStatusFilterInput),
                cancellationToken: cancellationToken);
            ReplaceCollection(SubjectRequests, page.Items);
            SelectedSubjectRequest = SubjectRequests.FirstOrDefault();
            UpdateSummaryCounts();
            SetStatus("PrivacyGovSubjectRequestsLoaded", page.Items.Count);
        });
    }

    public async Task CreateSubjectRequestAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewRequestKeyInput) ||
            !Enum.TryParse<PrivacySubjectRequestKind>(NewRequestKindInput, ignoreCase: true, out var requestKind) ||
            string.IsNullOrWhiteSpace(NewRequestSubjectTypeInput) ||
            !TryParsePositiveLong(NewRequestSubjectIdInput, out var subjectId) ||
            string.IsNullOrWhiteSpace(NewRequestScopeInput) ||
            !TryParseUtcDateTime(NewRequestDueAtUtcInput, out var dueAtUtc) ||
            !TryParsePositiveLongList(NewRequestTargetRecordIdsInput, out var targetRecordIds))
        {
            SetStatus("PrivacyGovSubjectRequestInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateSubjectRequestAsync(
                new CreatePrivacySubjectRequestRequest(
                    NewRequestKeyInput.Trim(),
                    (byte)requestKind,
                    NewRequestSubjectTypeInput.Trim(),
                    subjectId,
                    NewRequestScopeInput.Trim(),
                    dueAtUtc,
                    targetRecordIds),
                cancellationToken);

            UpsertSubjectRequest(created);
            NewRequestKeyInput = string.Empty;
            NewRequestScopeInput = string.Empty;
            NewRequestTargetRecordIdsInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovSubjectRequestCreated", created.RequestKey);
        });
    }

    public async Task StartSubjectRequestReviewAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSubjectRequest;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectSubjectRequestFirst");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.StartSubjectRequestReviewAsync(
                selected.Id,
                new ReviewPrivacySubjectRequestRequest(selected.RowVersion),
                cancellationToken);

            UpsertSubjectRequest(updated);
            UpdateSummaryCounts();
            SetStatus("PrivacyGovSubjectRequestReviewStarted", updated.RequestKey);
        });
    }

    public Task ApproveSubjectRequestAsync(CancellationToken cancellationToken = default) =>
        DecideSubjectRequestCoreAsync(approve: true, cancellationToken);

    public Task RejectSubjectRequestAsync(CancellationToken cancellationToken = default) =>
        DecideSubjectRequestCoreAsync(approve: false, cancellationToken);

    public async Task CompleteSubjectRequestAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedSubjectRequest;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectSubjectRequestFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(RequestCompletionReferenceInput))
        {
            SetStatus("PrivacyGovSubjectRequestCompletionRefRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.CompleteSubjectRequestAsync(
                selected.Id,
                new CompletePrivacySubjectRequestRequest(
                    RequestCompletionReferenceInput.Trim(),
                    selected.RowVersion)
                {
                    CompletionArtifactHashSha256 = string.IsNullOrWhiteSpace(RequestCompletionArtifactHashInput)
                        ? null
                        : RequestCompletionArtifactHashInput.Trim()
                },
                cancellationToken);

            UpsertSubjectRequest(updated);
            RequestCompletionReferenceInput = string.Empty;
            RequestCompletionArtifactHashInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovSubjectRequestCompleted", updated.RequestKey);
        });
    }

    public async Task LoadNoticesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var notices = await _client.ListNoticeVersionsAsync(cancellationToken);
            ReplaceCollection(Notices, notices);
            SelectedNotice = Notices.FirstOrDefault();
            UpdateSummaryCounts();
            SetStatus("PrivacyGovNoticesLoaded", notices.Count);
        });
    }

    public async Task CreateNoticeAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewNoticeKeyInput) ||
            string.IsNullOrWhiteSpace(NewNoticeVersionInput) ||
            string.IsNullOrWhiteSpace(NewNoticeContentHashInput) ||
            !TryParseDate(NewNoticeEffectiveFromInput, out var effectiveFrom) ||
            !TryParseOptionalDate(NewNoticeEffectiveToInput, out var effectiveTo))
        {
            SetStatus("PrivacyGovNoticeInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateNoticeVersionAsync(
                new CreatePrivacyNoticeVersionRequest(
                    NewNoticeKeyInput.Trim(),
                    NewNoticeVersionInput.Trim(),
                    NewNoticeContentHashInput.Trim(),
                    effectiveFrom,
                    effectiveTo),
                cancellationToken);

            UpsertNotice(created);
            NewNoticeKeyInput = string.Empty;
            NewNoticeContentHashInput = string.Empty;
            NewNoticeEffectiveToInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovNoticeCreated", created.NoticeKey, created.Version);
        });
    }

    public async Task LoadProcessingActivitiesAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var activities = await _client.ListProcessingActivitiesAsync(cancellationToken);
            ReplaceCollection(ProcessingActivities, activities);
            SelectedProcessingActivity = ProcessingActivities.FirstOrDefault();
            UpdateSummaryCounts();
            SetStatus("PrivacyGovProcessingActivitiesLoaded", activities.Count);
        });
    }

    public async Task CreateProcessingActivityAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewActivityKeyInput) ||
            string.IsNullOrWhiteSpace(NewActivityNameInput) ||
            string.IsNullOrWhiteSpace(NewActivityPurposeInput) ||
            string.IsNullOrWhiteSpace(NewActivityLegalBasisInput) ||
            string.IsNullOrWhiteSpace(NewActivityDataCategoryInput) ||
            string.IsNullOrWhiteSpace(NewActivityDataSubjectCategoryInput) ||
            string.IsNullOrWhiteSpace(NewActivitySecurityMeasureInput) ||
            string.IsNullOrWhiteSpace(NewActivityControllerNameInput) ||
            string.IsNullOrWhiteSpace(NewActivityControllerContactInput) ||
            !Enum.TryParse<DataClassification>(NewActivityClassificationInput, ignoreCase: true, out var classification) ||
            !TryParsePositiveLong(NewActivityRetentionPolicyIdInput, out var retentionPolicyId) ||
            !TryParsePositiveLong(NewActivityNoticeVersionIdInput, out var noticeVersionId) ||
            !Enum.TryParse<PrivacyProcessingRiskLevel>(NewActivityRiskLevelInput, ignoreCase: true, out var riskLevel) ||
            !Enum.TryParse<PrivacyDpiaStatus>(NewActivityDpiaStatusInput, ignoreCase: true, out var dpiaStatus) ||
            !TryParseDate(NewActivityEffectiveFromInput, out var effectiveFrom) ||
            !TryParseOptionalDate(NewActivityEffectiveToInput, out var effectiveTo))
        {
            SetStatus("PrivacyGovProcessingActivityInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateProcessingActivityAsync(
                new CreatePrivacyProcessingActivityRequest(
                    NewActivityKeyInput.Trim(),
                    NewActivityNameInput.Trim(),
                    NewActivityPurposeInput.Trim(),
                    NewActivityLegalBasisInput.Trim(),
                    NewActivityDataCategoryInput.Trim(),
                    NewActivityDataSubjectCategoryInput.Trim(),
                    RecipientSummary: null,
                    CrossBorderTransfer: NewActivityCrossBorderTransfer,
                    TransferDestinationSummary: string.IsNullOrWhiteSpace(NewActivityTransferDestinationInput)
                        ? null
                        : NewActivityTransferDestinationInput.Trim(),
                    SecurityMeasureSummary: NewActivitySecurityMeasureInput.Trim(),
                    Classification: (byte)classification,
                    RetentionPolicyId: retentionPolicyId,
                    PrivacyNoticeVersionId: noticeVersionId,
                    ConsentRequired: NewActivityConsentRequired,
                    ControllerName: NewActivityControllerNameInput.Trim(),
                    ControllerContactReference: NewActivityControllerContactInput.Trim(),
                    ProcessorName: null,
                    ProcessorContactReference: null,
                    DpoName: null,
                    DpoContactReference: null,
                    RiskLevel: (byte)riskLevel,
                    DpiaStatus: (byte)dpiaStatus,
                    DpiaReference: string.IsNullOrWhiteSpace(NewActivityDpiaReferenceInput)
                        ? null
                        : NewActivityDpiaReferenceInput.Trim(),
                    EffectiveFrom: effectiveFrom,
                    EffectiveTo: effectiveTo),
                cancellationToken);

            UpsertProcessingActivity(created);
            NewActivityKeyInput = string.Empty;
            NewActivityNameInput = string.Empty;
            NewActivityPurposeInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovProcessingActivityCreated", created.ActivityKey);
        });
    }

    public async Task LoadIncidentsAsync(CancellationToken cancellationToken = default)
    {
        await ExecuteAsync(async () =>
        {
            var page = await _client.SearchIncidentsAsync(
                NormalizeFilter(IncidentStatusFilterInput),
                cancellationToken: cancellationToken);
            ReplaceCollection(Incidents, page.Items);
            SelectedIncident = Incidents.FirstOrDefault();
            UpdateSummaryCounts();
            SetStatus("PrivacyGovIncidentsLoaded", page.Items.Count);
        });
    }

    public async Task CreateIncidentAsync(CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(NewIncidentKeyInput) ||
            string.IsNullOrWhiteSpace(NewIncidentSummaryInput) ||
            !TryParseUtcDateTime(NewIncidentDiscoveredAtUtcInput, out var discoveredAtUtc))
        {
            SetStatus("PrivacyGovIncidentInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var created = await _client.CreateIncidentAsync(
                new CreatePrivacyIncidentRequest(
                    NewIncidentKeyInput.Trim(),
                    NewIncidentSummaryInput.Trim(),
                    discoveredAtUtc),
                cancellationToken);

            UpsertIncident(created);
            NewIncidentKeyInput = string.Empty;
            NewIncidentSummaryInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovIncidentCreated", created.IncidentKey);
        });
    }

    public async Task AssessIncidentAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedIncident;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectIncidentFirst");
            return;
        }

        if (!Enum.TryParse<PrivacyIncidentSeverity>(AssessIncidentSeverityInput, ignoreCase: true, out var severity) ||
            !TryParseOptionalNonNegativeInt(AssessIncidentAffectedCountInput, out var affectedCount) ||
            string.IsNullOrWhiteSpace(AssessIncidentAffectedDataInput) ||
            string.IsNullOrWhiteSpace(AssessIncidentMitigationInput))
        {
            SetStatus("PrivacyGovIncidentAssessmentInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.AssessIncidentAsync(
                selected.Id,
                new AssessPrivacyIncidentRequest(
                    (byte)severity,
                    AssessIncidentSeriousHarmLikely,
                    affectedCount,
                    AssessIncidentAffectedDataInput.Trim(),
                    AssessIncidentMitigationInput.Trim(),
                    selected.RowVersion),
                cancellationToken);

            UpsertIncident(updated);
            AssessIncidentAffectedDataInput = string.Empty;
            AssessIncidentMitigationInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovIncidentAssessed", updated.IncidentKey);
        });
    }

    public async Task RecordIncidentNotificationsAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedIncident;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectIncidentFirst");
            return;
        }

        var hasSubjectRef = !string.IsNullOrWhiteSpace(IncidentSubjectNotificationRefInput);
        var hasAuthorityRef = !string.IsNullOrWhiteSpace(IncidentAuthorityNotificationRefInput);
        if (!hasSubjectRef && !hasAuthorityRef)
        {
            SetStatus("PrivacyGovIncidentNotificationInvalidInput");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var nowUtc = DateTime.UtcNow;
            var updated = await _client.RecordIncidentNotificationsAsync(
                selected.Id,
                new RecordPrivacyIncidentNotificationsRequest(
                    hasSubjectRef ? nowUtc : null,
                    hasSubjectRef ? IncidentSubjectNotificationRefInput.Trim() : null,
                    hasAuthorityRef ? nowUtc : null,
                    hasAuthorityRef ? IncidentAuthorityNotificationRefInput.Trim() : null,
                    selected.RowVersion),
                cancellationToken);

            UpsertIncident(updated);
            IncidentSubjectNotificationRefInput = string.Empty;
            IncidentAuthorityNotificationRefInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovIncidentNotificationsRecorded", updated.IncidentKey);
        });
    }

    public async Task CloseIncidentAsync(CancellationToken cancellationToken = default)
    {
        var selected = SelectedIncident;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectIncidentFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(IncidentClosureReferenceInput))
        {
            SetStatus("PrivacyGovIncidentClosureRefRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.CloseIncidentAsync(
                selected.Id,
                new ClosePrivacyIncidentRequest(
                    IncidentClosureReferenceInput.Trim(),
                    selected.RowVersion),
                cancellationToken);

            UpsertIncident(updated);
            IncidentClosureReferenceInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus("PrivacyGovIncidentClosed", updated.IncidentKey);
        });
    }

    private async Task DecideSubjectRequestCoreAsync(bool approve, CancellationToken cancellationToken)
    {
        var selected = SelectedSubjectRequest;
        if (selected is null)
        {
            SetStatus("PrivacyGovSelectSubjectRequestFirst");
            return;
        }

        if (string.IsNullOrWhiteSpace(RequestDecisionReasonInput))
        {
            SetStatus("PrivacyGovSubjectRequestDecisionReasonRequired");
            return;
        }

        await ExecuteAsync(async () =>
        {
            var updated = await _client.DecideSubjectRequestAsync(
                selected.Id,
                new DecidePrivacySubjectRequestRequest(
                    approve,
                    RequestDecisionReasonInput.Trim(),
                    selected.RowVersion),
                cancellationToken);

            UpsertSubjectRequest(updated);
            RequestDecisionReasonInput = string.Empty;
            UpdateSummaryCounts();
            SetStatus(
                approve ? "PrivacyGovSubjectRequestApproved" : "PrivacyGovSubjectRequestRejected",
                updated.RequestKey);
        });
    }

    private void UpdateSummaryCounts()
    {
        RetentionPoliciesCount = RetentionPolicies.Count;
        ActiveLegalHoldsCount = LegalHolds.Count(hold => hold.ReleasedAtUtc is null);
        OpenSubjectRequestsCount = SubjectRequests.Count(request =>
            request.Status != (byte)PrivacySubjectRequestStatus.Completed &&
            request.Status != (byte)PrivacySubjectRequestStatus.Rejected);
        OpenIncidentsCount = Incidents.Count(incident =>
            incident.Status != (byte)PrivacyIncidentStatus.Closed);
        NoticesCount = Notices.Count;
        ProcessingActivitiesCount = ProcessingActivities.Count;
    }

    private void UpsertRetentionPolicy(PrivacyRetentionPolicyResponse policy)
    {
        for (var i = 0; i < RetentionPolicies.Count; i++)
        {
            if (RetentionPolicies[i].Id == policy.Id)
            {
                RetentionPolicies[i] = policy;
                SelectedRetentionPolicy = policy;
                return;
            }
        }

        RetentionPolicies.Insert(0, policy);
        SelectedRetentionPolicy = policy;
    }

    private void UpsertLegalHold(PrivacyLegalHoldResponse hold)
    {
        for (var i = 0; i < LegalHolds.Count; i++)
        {
            if (LegalHolds[i].Id == hold.Id)
            {
                LegalHolds[i] = hold;
                SelectedLegalHold = hold;
                return;
            }
        }

        LegalHolds.Insert(0, hold);
        SelectedLegalHold = hold;
    }

    private void UpsertSubjectRequest(PrivacySubjectRequestResponse request)
    {
        for (var i = 0; i < SubjectRequests.Count; i++)
        {
            if (SubjectRequests[i].Id == request.Id)
            {
                SubjectRequests[i] = request;
                SelectedSubjectRequest = request;
                return;
            }
        }

        SubjectRequests.Insert(0, request);
        SelectedSubjectRequest = request;
    }

    private void UpsertNotice(PrivacyNoticeVersionResponse notice)
    {
        for (var i = 0; i < Notices.Count; i++)
        {
            if (Notices[i].Id == notice.Id)
            {
                Notices[i] = notice;
                SelectedNotice = notice;
                return;
            }
        }

        Notices.Insert(0, notice);
        SelectedNotice = notice;
    }

    private void UpsertProcessingActivity(PrivacyProcessingActivityResponse activity)
    {
        for (var i = 0; i < ProcessingActivities.Count; i++)
        {
            if (ProcessingActivities[i].Id == activity.Id)
            {
                ProcessingActivities[i] = activity;
                SelectedProcessingActivity = activity;
                return;
            }
        }

        ProcessingActivities.Insert(0, activity);
        SelectedProcessingActivity = activity;
    }

    private void UpsertIncident(PrivacyIncidentResponse incident)
    {
        for (var i = 0; i < Incidents.Count; i++)
        {
            if (Incidents[i].Id == incident.Id)
            {
                Incidents[i] = incident;
                SelectedIncident = incident;
                return;
            }
        }

        Incidents.Insert(0, incident);
        SelectedIncident = incident;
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
        catch (PrivacyGovernanceApiException ex)
        {
            SetStatus(
                "PrivacyGovServerRejected",
                (int)ex.StatusCode,
                ex.ProblemCode ?? "UNKNOWN");
        }
        catch (Exception)
        {
            SetStatus("PrivacyGovOperationFailed");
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

    private static bool TryParsePositiveLong(string? raw, out long value)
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

    private static bool TryParsePositiveLongList(string? raw, out IReadOnlyList<long> values)
    {
        values = [];
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        var parts = raw.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length == 0)
        {
            return false;
        }

        var parsed = new List<long>(parts.Length);
        foreach (var part in parts)
        {
            if (!long.TryParse(part, NumberStyles.Integer, CultureInfo.InvariantCulture, out var id) || id <= 0)
            {
                return false;
            }

            parsed.Add(id);
        }

        values = parsed;
        return true;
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

    private static bool TryParseOptionalDate(string? raw, out DateOnly? value)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            value = null;
            return true;
        }

        if (TryParseDate(raw, out var parsed))
        {
            value = parsed;
            return true;
        }

        value = null;
        return false;
    }

    private static bool TryParseUtcDateTime(string? raw, out DateTime value)
    {
        if (!string.IsNullOrWhiteSpace(raw) &&
            DateTimeOffset.TryParse(
                raw.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var parsed))
        {
            value = parsed.UtcDateTime;
            return true;
        }

        value = default;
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
