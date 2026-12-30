using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Contracts.Privacy;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacyGovernanceViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));
    private static readonly string ValidSha256 = new('a', 64);

    [Fact]
    public async Task PrivacyGovernanceApiClientCoversAllEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var policy = CreatePolicy(10, "RET-FIN-01");
        var hold = CreateLegalHold(20, 500, "HOLD-LIT-01", releasedAtUtc: null);
        var releasedHold = CreateLegalHold(20, 500, "HOLD-LIT-01", releasedAtUtc: DateTime.UtcNow, releaseReason: "Case closed");
        var notice = CreateNotice(30, "PRIV-NOTICE-01", "1.0");
        var activity = CreateProcessingActivity(40, "ACT-BILLING-01");
        var consent = CreateConsent(50, 40, 30, "Customer", 700, withdrawnAtUtc: null);
        var withdrawnConsent = CreateConsent(50, 40, 30, "Customer", 700, withdrawnAtUtc: DateTime.UtcNow);
        var subjectRequest = CreateSubjectRequest(60, "DSR-001", PrivacySubjectRequestStatus.Open);
        var reviewedRequest = CreateSubjectRequest(60, "DSR-001", PrivacySubjectRequestStatus.InReview);
        var approvedRequest = CreateSubjectRequest(60, "DSR-001", PrivacySubjectRequestStatus.Approved);
        var completedRequest = CreateSubjectRequest(60, "DSR-001", PrivacySubjectRequestStatus.Completed);
        var incident = CreateIncident(70, "INC-001", PrivacyIncidentStatus.Open);
        var assessedIncident = CreateIncident(70, "INC-001", PrivacyIncidentStatus.Assessed);
        var notifiedIncident = CreateIncident(70, "INC-001", PrivacyIncidentStatus.NotificationsRecorded);
        var closedIncident = CreateIncident(70, "INC-001", PrivacyIncidentStatus.Closed);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/governance/retention-policies", new[] { policy }),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/retention-policies", policy),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/legal-holds", hold),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/legal-holds/20/release", releasedHold),
            5 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/governance/notices", new[] { notice }),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/notices", notice),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/governance/processing-activities", new[] { activity }),
            8 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/processing-activities", activity),
            9 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/governance/consents?subjectType=Customer&subjectId=700", new[] { consent }),
            10 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/consents", consent),
            11 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/governance/consents/50/withdraw", withdrawnConsent),
            12 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/subject-requests?status=Open&page=1&pageSize=50", new PrivacySubjectRequestPageResponse([subjectRequest], 1, 50, 1)),
            13 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/subject-requests/60", subjectRequest),
            14 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/subject-requests", subjectRequest),
            15 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/subject-requests/60/review", reviewedRequest),
            16 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/subject-requests/60/decision", approvedRequest),
            17 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/subject-requests/60/complete", completedRequest),
            18 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/incidents?status=Open&page=1&pageSize=50", new PrivacyIncidentPageResponse([incident], 1, 50, 1)),
            19 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/privacy/incidents/70", incident),
            20 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/incidents", incident),
            21 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/incidents/70/assessment", assessedIncident),
            22 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/incidents/70/notifications", notifiedIncident),
            23 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/privacy/incidents/70/close", closedIncident),
            24 => CreateProblemResponse(HttpStatusCode.Conflict, """{"code":"PRIVACY_GOVERNANCE_CONFLICT","correlationId":"corr-priv-1"}"""),
            25 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new PrivacyGovernanceApiClient(http);

        client.SetAccessToken("  jwt-privacy-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-privacy-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-privacy-token");

        Assert.Single(await client.ListRetentionPoliciesAsync(token));
        Assert.Equal("RET-FIN-01", (await client.CreateRetentionPolicyAsync(
            new CreatePrivacyRetentionPolicyRequest("RET-FIN-01", (byte)DataClassification.Confidential, new DateOnly(2026, 1, 1), null, 1825), token)).PolicyKey);

        Assert.Equal("HOLD-LIT-01", (await client.PlaceLegalHoldAsync(
            new PlacePrivacyLegalHoldRequest(500, "HOLD-LIT-01", "Litigation"), token)).HoldKey);
        Assert.NotNull((await client.ReleaseLegalHoldAsync(
            20, new ReleasePrivacyLegalHoldRequest("Case closed", RowVersion), token)).ReleasedAtUtc);

        Assert.Single(await client.ListNoticeVersionsAsync(token));
        Assert.Equal("PRIV-NOTICE-01", (await client.CreateNoticeVersionAsync(
            new CreatePrivacyNoticeVersionRequest("PRIV-NOTICE-01", "1.0", ValidSha256, new DateOnly(2026, 1, 1), null), token)).NoticeKey);

        Assert.Single(await client.ListProcessingActivitiesAsync(token));
        Assert.Equal("ACT-BILLING-01", (await client.CreateProcessingActivityAsync(
            new CreatePrivacyProcessingActivityRequest(
                "ACT-BILLING-01", "Billing", "Invoicing", "LegalObligation",
                "Financial", "Customers", null, false, null, "Encryption",
                (byte)DataClassification.Confidential, 10, 30, false,
                "LedgerFlow LLC", "dpo@ledgerflow.local", null, null, null, null,
                (byte)PrivacyProcessingRiskLevel.Standard, (byte)PrivacyDpiaStatus.NotRequired,
                null, new DateOnly(2026, 1, 1), null), token)).ActivityKey);

        Assert.Single(await client.ListConsentsAsync("Customer", 700, token));
        Assert.Equal(50, (await client.GrantConsentAsync(
            new GrantPrivacyConsentRequest(40, 30, "Customer", 700, "EV-CONSENT-1"), token)).Id);
        Assert.NotNull((await client.WithdrawConsentAsync(
            50, new WithdrawPrivacyConsentRequest("Customer request", RowVersion), token)).WithdrawnAtUtc);

        Assert.Single((await client.SearchSubjectRequestsAsync("Open", 1, 50, token)).Items);
        Assert.Equal(60, (await client.GetSubjectRequestAsync(60, token)).Id);
        Assert.Equal("DSR-001", (await client.CreateSubjectRequestAsync(
            new CreatePrivacySubjectRequestRequest("DSR-001", (byte)PrivacySubjectRequestKind.Access, "Customer", 700, "All records", DateTime.UtcNow.AddDays(30), [500]), token)).RequestKey);
        Assert.Equal((byte)PrivacySubjectRequestStatus.InReview, (await client.StartSubjectRequestReviewAsync(60, new ReviewPrivacySubjectRequestRequest(RowVersion), token)).Status);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Approved, (await client.DecideSubjectRequestAsync(60, new DecidePrivacySubjectRequestRequest(true, "Verified", RowVersion), token)).Status);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Completed, (await client.CompleteSubjectRequestAsync(60, new CompletePrivacySubjectRequestRequest("COMP-1", RowVersion) { CompletionArtifactHashSha256 = ValidSha256 }, token)).Status);

        Assert.Single((await client.SearchIncidentsAsync("Open", 1, 50, token)).Items);
        Assert.Equal(70, (await client.GetIncidentAsync(70, token)).Id);
        Assert.Equal("INC-001", (await client.CreateIncidentAsync(
            new CreatePrivacyIncidentRequest("INC-001", "Export leak", DateTime.UtcNow.AddHours(-1)), token)).IncidentKey);
        Assert.Equal((byte)PrivacyIncidentStatus.Assessed, (await client.AssessIncidentAsync(70, new AssessPrivacyIncidentRequest((byte)PrivacyIncidentSeverity.High, true, 5, "Emails", "Revoked tokens", RowVersion), token)).Status);
        Assert.Equal((byte)PrivacyIncidentStatus.NotificationsRecorded, (await client.RecordIncidentNotificationsAsync(70, new RecordPrivacyIncidentNotificationsRequest(DateTime.UtcNow, "SUBJ-1", DateTime.UtcNow, "AUTH-1", RowVersion), token)).Status);
        Assert.Equal((byte)PrivacyIncidentStatus.Closed, (await client.CloseIncidentAsync(70, new ClosePrivacyIncidentRequest("CLOSE-1", RowVersion), token)).Status);

        var conflict = await Assert.ThrowsAsync<PrivacyGovernanceApiException>(() => client.ListRetentionPoliciesAsync(token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("PRIVACY_GOVERNANCE_CONFLICT", conflict.ProblemCode);
        Assert.Equal("corr-priv-1", conflict.CorrelationId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.ListRetentionPoliciesAsync(token));
    }

    [Fact]
    public async Task LoadWorkspacePopulatesAllGovernanceSectionsAndUpdatesKpis()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        var statusNotifications = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PrivacyGovernanceViewModel.StatusMessage))
            {
                statusNotifications++;
            }
        };

        await viewModel.LoadWorkspaceCommand.ExecuteAsync(null);

        Assert.Equal(1, client.ListPoliciesCalls);
        Assert.Equal(1, client.ListNoticesCalls);
        Assert.Equal(1, client.ListActivitiesCalls);
        Assert.Equal(1, client.SearchRequestsCalls);
        Assert.Equal(1, client.SearchIncidentsCalls);

        Assert.Single(viewModel.RetentionPolicies);
        Assert.Single(viewModel.Notices);
        Assert.Single(viewModel.ProcessingActivities);
        Assert.Single(viewModel.SubjectRequests);
        Assert.Single(viewModel.Incidents);

        Assert.Equal(1, viewModel.RetentionPoliciesCount);
        Assert.Equal(1, viewModel.NoticesCount);
        Assert.Equal(1, viewModel.ProcessingActivitiesCount);
        Assert.Equal(1, viewModel.OpenSubjectRequestsCount);
        Assert.Equal(1, viewModel.OpenIncidentsCount);
        Assert.True(statusNotifications > 0);
    }

    [Fact]
    public async Task CreateRetentionPolicyValidatesAndCreatesPolicy()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        // Invalid input (empty policy key) is rejected without hitting API
        viewModel.NewPolicyKeyInput = "";
        await viewModel.CreateRetentionPolicyAsync(token);
        Assert.Equal(0, client.CreatePolicyCalls);

        // Invalid retention days
        viewModel.NewPolicyKeyInput = "RET-TAX-10Y";
        viewModel.NewPolicyRetentionDaysInput = "0";
        await viewModel.CreateRetentionPolicyAsync(token);
        Assert.Equal(0, client.CreatePolicyCalls);

        // Valid creation
        viewModel.NewPolicyKeyInput = "RET-TAX-10Y";
        viewModel.NewPolicyClassificationInput = nameof(DataClassification.Restricted);
        viewModel.NewPolicyEffectiveFromInput = "2026-01-01";
        viewModel.NewPolicyEffectiveToInput = "";
        viewModel.NewPolicyRetentionDaysInput = "3650";

        await viewModel.CreateRetentionPolicyCommand.ExecuteAsync(null);

        Assert.Equal(1, client.CreatePolicyCalls);
        Assert.Equal("RET-TAX-10Y", client.LastCreatePolicyRequest?.PolicyKey);
        Assert.Equal((byte)DataClassification.Restricted, client.LastCreatePolicyRequest?.MinimumClassification);
        Assert.Equal(3650, client.LastCreatePolicyRequest?.RetentionDays);
        Assert.Single(viewModel.RetentionPolicies);
        Assert.Equal("RET-TAX-10Y", viewModel.SelectedRetentionPolicy?.PolicyKey);
        Assert.Equal(1, viewModel.RetentionPoliciesCount);
    }

    [Fact]
    public async Task PlaceAndReleaseLegalHoldWorkflowUpdatesCollectionAndCounts()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        // Validation guards
        await viewModel.PlaceLegalHoldAsync(token);
        Assert.Equal(0, client.PlaceHoldCalls);

        await viewModel.ReleaseLegalHoldAsync(token);
        Assert.Equal(0, client.ReleaseHoldCalls);

        // Place legal hold
        viewModel.NewHoldRecordIdInput = "500";
        viewModel.NewHoldKeyInput = "HOLD-AUDIT-2026";
        viewModel.NewHoldReasonInput = "External tax audit preservation";
        await viewModel.PlaceLegalHoldCommand.ExecuteAsync(null);

        Assert.Equal(1, client.PlaceHoldCalls);
        Assert.Equal(500L, client.LastPlaceHoldRequest?.PrivacyGovernedRecordId);
        Assert.Single(viewModel.LegalHolds);
        Assert.Equal(1, viewModel.ActiveLegalHoldsCount);
        Assert.Null(viewModel.SelectedLegalHold?.ReleasedAtUtc);

        // Missing release reason guard
        viewModel.ReleaseHoldReasonInput = "";
        await viewModel.ReleaseLegalHoldAsync(token);
        Assert.Equal(0, client.ReleaseHoldCalls);

        // Release legal hold
        viewModel.ReleaseHoldReasonInput = "Audit completed and signed off";
        await viewModel.ReleaseLegalHoldCommand.ExecuteAsync(null);

        Assert.Equal(1, client.ReleaseHoldCalls);
        Assert.Equal("Audit completed and signed off", client.LastReleaseHoldRequest?.Reason);
        Assert.NotNull(viewModel.SelectedLegalHold?.ReleasedAtUtc);
        Assert.Equal(0, viewModel.ActiveLegalHoldsCount);
    }

    [Fact]
    public async Task DataSubjectRequestWorkflowCoversCreateReviewApproveRejectAndComplete()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        // Validation guards when unselected or invalid input
        await viewModel.CreateSubjectRequestAsync(token);
        Assert.Equal(0, client.CreateRequestCalls);

        await viewModel.StartSubjectRequestReviewAsync(token);
        await viewModel.ApproveSubjectRequestAsync(token);
        await viewModel.RejectSubjectRequestAsync(token);
        await viewModel.CompleteSubjectRequestAsync(token);
        Assert.Equal(0, client.ReviewRequestCalls);
        Assert.Equal(0, client.DecideRequestCalls);
        Assert.Equal(0, client.CompleteRequestCalls);

        // Create DSR
        viewModel.NewRequestKeyInput = "DSR-2026-001";
        viewModel.NewRequestKindInput = nameof(PrivacySubjectRequestKind.Access);
        viewModel.NewRequestSubjectTypeInput = "Customer";
        viewModel.NewRequestSubjectIdInput = "700";
        viewModel.NewRequestScopeInput = "Export customer billing history";
        viewModel.NewRequestDueAtUtcInput = "2026-07-30T12:00:00Z";
        viewModel.NewRequestTargetRecordIdsInput = "500, 501";
        await viewModel.CreateSubjectRequestCommand.ExecuteAsync(null);

        Assert.Equal(1, client.CreateRequestCalls);
        Assert.Equal([500L, 501L], client.LastCreateRequest?.TargetGovernedRecordIds);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Open, viewModel.SelectedSubjectRequest?.Status);
        Assert.Equal(1, viewModel.OpenSubjectRequestsCount);

        // Start Review
        await viewModel.StartSubjectRequestReviewCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ReviewRequestCalls);
        Assert.Equal((byte)PrivacySubjectRequestStatus.InReview, viewModel.SelectedSubjectRequest?.Status);

        // Missing decision reason guard
        viewModel.RequestDecisionReasonInput = "";
        await viewModel.ApproveSubjectRequestAsync(token);
        Assert.Equal(0, client.DecideRequestCalls);

        // Approve
        viewModel.RequestDecisionReasonInput = "Identity verified and no retention conflict";
        await viewModel.ApproveSubjectRequestCommand.ExecuteAsync(null);
        Assert.Equal(1, client.DecideRequestCalls);
        Assert.True(client.LastDecideRequest?.Approve);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Approved, viewModel.SelectedSubjectRequest?.Status);

        // Complete
        viewModel.RequestCompletionReferenceInput = "EXPORT-PKG-2026-01";
        viewModel.RequestCompletionArtifactHashInput = ValidSha256;
        await viewModel.CompleteSubjectRequestCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CompleteRequestCalls);
        Assert.Equal(ValidSha256, client.LastCompleteRequest?.CompletionArtifactHashSha256);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Completed, viewModel.SelectedSubjectRequest?.Status);
        Assert.Equal(0, viewModel.OpenSubjectRequestsCount);

        // Reject path on a second request
        viewModel.NewRequestKeyInput = "DSR-2026-002";
        viewModel.NewRequestScopeInput = "Erasure under active statutory retention";
        viewModel.NewRequestTargetRecordIdsInput = "502";
        await viewModel.CreateSubjectRequestCommand.ExecuteAsync(null);
        viewModel.RequestDecisionReasonInput = "Statutory retention applies";
        await viewModel.RejectSubjectRequestCommand.ExecuteAsync(null);
        Assert.Equal(2, client.DecideRequestCalls);
        Assert.False(client.LastDecideRequest?.Approve);
        Assert.Equal((byte)PrivacySubjectRequestStatus.Rejected, viewModel.SelectedSubjectRequest?.Status);
    }

    [Fact]
    public async Task NoticesProcessingActivitiesAndIncidentsWorkflowsSucceed()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        // Notice
        viewModel.NewNoticeKeyInput = "NOTICE-CUSTOMER";
        viewModel.NewNoticeVersionInput = "2.0";
        viewModel.NewNoticeContentHashInput = ValidSha256;
        viewModel.NewNoticeEffectiveFromInput = "2026-01-01";
        await viewModel.CreateNoticeCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreateNoticeCalls);
        Assert.Single(viewModel.Notices);

        // Processing Activity
        viewModel.NewActivityKeyInput = "ACT-PAYROLL";
        viewModel.NewActivityNameInput = "Payroll Processing";
        viewModel.NewActivityPurposeInput = "Employee compensation and statutory filing";
        viewModel.NewActivityLegalBasisInput = "LegalObligation";
        viewModel.NewActivityDataCategoryInput = "Compensation, tax IDs";
        viewModel.NewActivityDataSubjectCategoryInput = "Employees";
        viewModel.NewActivitySecurityMeasureInput = "Encryption at rest and RBAC";
        viewModel.NewActivityRetentionPolicyIdInput = "10";
        viewModel.NewActivityNoticeVersionIdInput = "30";
        viewModel.NewActivityControllerNameInput = "LedgerFlow LLC";
        viewModel.NewActivityControllerContactInput = "dpo@ledgerflow.local";
        viewModel.NewActivityEffectiveFromInput = "2026-01-01";
        await viewModel.CreateProcessingActivityCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreateActivityCalls);
        Assert.Single(viewModel.ProcessingActivities);

        // Incident full lifecycle: create -> assess -> notify -> close
        viewModel.NewIncidentKeyInput = "INC-2026-009";
        viewModel.NewIncidentSummaryInput = "Unauthorized export attempt";
        viewModel.NewIncidentDiscoveredAtUtcInput = "2026-06-15T08:30:00Z";
        await viewModel.CreateIncidentCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreateIncidentCalls);
        Assert.Equal(1, viewModel.OpenIncidentsCount);

        viewModel.AssessIncidentSeverityInput = nameof(PrivacyIncidentSeverity.High);
        viewModel.AssessIncidentSeriousHarmLikely = true;
        viewModel.AssessIncidentAffectedCountInput = "12";
        viewModel.AssessIncidentAffectedDataInput = "Customer invoice emails";
        viewModel.AssessIncidentMitigationInput = "Revoked API key and rotated credentials";
        await viewModel.AssessIncidentCommand.ExecuteAsync(null);
        Assert.Equal(1, client.AssessIncidentCalls);
        Assert.Equal((byte)PrivacyIncidentStatus.Assessed, viewModel.SelectedIncident?.Status);

        viewModel.IncidentSubjectNotificationRefInput = "SUBJ-NOTIF-2026-09";
        viewModel.IncidentAuthorityNotificationRefInput = "AUTH-NOTIF-2026-09";
        await viewModel.RecordIncidentNotificationsCommand.ExecuteAsync(null);
        Assert.Equal(1, client.NotifyIncidentCalls);
        Assert.Equal((byte)PrivacyIncidentStatus.NotificationsRecorded, viewModel.SelectedIncident?.Status);

        viewModel.IncidentClosureReferenceInput = "CLOSE-REF-2026-09";
        await viewModel.CloseIncidentCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CloseIncidentCalls);
        Assert.Equal((byte)PrivacyIncidentStatus.Closed, viewModel.SelectedIncident?.Status);
        Assert.Equal(0, viewModel.OpenIncidentsCount);
    }

    [Fact]
    public async Task ViewModelHandlesApiErrorsUnexpectedErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingPrivacyGovernanceApiClient();
        var viewModel = new PrivacyGovernanceViewModel(client, new LocalizationService("en-US"));

        var statusChangeCount = 0;
        viewModel.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(PrivacyGovernanceViewModel.StatusMessage))
            {
                statusChangeCount++;
            }
        };

        // API exception
        client.NextException = new PrivacyGovernanceApiException(
            HttpStatusCode.Conflict,
            "PRIVACY_GOVERNANCE_CONFLICT",
            "corr-priv-err",
            """{"code":"PRIVACY_GOVERNANCE_CONFLICT"}""");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(1, statusChangeCount);

        // Unexpected exception
        client.NextException = new InvalidOperationException("Boom");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.False(viewModel.IsBusy);
        Assert.Equal(2, statusChangeCount);

        // Busy guard blocks re-entrant commands
        client.NextException = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BlockingGate = gate;

        var inFlight = viewModel.LoadWorkspaceAsync(token);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.LoadWorkspaceCommand.CanExecute(null));
        Assert.False(viewModel.CreateRetentionPolicyCommand.CanExecute(null));
        Assert.False(viewModel.PlaceLegalHoldCommand.CanExecute(null));
        Assert.False(viewModel.ReleaseLegalHoldCommand.CanExecute(null));
        Assert.False(viewModel.CreateSubjectRequestCommand.CanExecute(null));
        Assert.False(viewModel.CreateIncidentCommand.CanExecute(null));

        var callsBefore = client.ListPoliciesCalls;
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(callsBefore, client.ListPoliciesCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.LoadWorkspaceCommand.CanExecute(null));
    }

    private static PrivacyRetentionPolicyResponse CreatePolicy(long id, string key) =>
        new(id, key, (byte)DataClassification.Confidential, new DateOnly(2026, 1, 1), null, 1825, true, RowVersion);

    private static PrivacyLegalHoldResponse CreateLegalHold(
        long id,
        long recordId,
        string holdKey,
        DateTime? releasedAtUtc,
        string? releaseReason = null) =>
        new(id, recordId, holdKey, "Litigation hold", DateTime.UtcNow, releasedAtUtc, releaseReason, RowVersion);

    private static PrivacyNoticeVersionResponse CreateNotice(long id, string noticeKey, string version) =>
        new(id, noticeKey, version, ValidSha256, DateTime.UtcNow, new DateOnly(2026, 1, 1), null, RowVersion);

    private static PrivacyProcessingActivityResponse CreateProcessingActivity(long id, string activityKey) =>
        new(
            id, activityKey, "Billing Activity", "Invoicing", "LegalObligation",
            "Financial data", "Customers", null, false, null, "Encryption",
            (byte)DataClassification.Confidential, 10, 30, false,
            "LedgerFlow LLC", "dpo@ledgerflow.local", null, null, null, null,
            (byte)PrivacyProcessingRiskLevel.Standard, (byte)PrivacyDpiaStatus.NotRequired,
            null, new DateOnly(2026, 1, 1), null, RowVersion);

    private static PrivacyConsentResponse CreateConsent(
        long id,
        long activityId,
        long noticeId,
        string subjectType,
        long subjectId,
        DateTime? withdrawnAtUtc) =>
        new(id, activityId, noticeId, subjectType, subjectId, "EV-1", DateTime.UtcNow, withdrawnAtUtc, withdrawnAtUtc is null ? null : "Withdrawn", RowVersion);

    private static PrivacySubjectRequestResponse CreateSubjectRequest(
        long id,
        string key,
        PrivacySubjectRequestStatus status) =>
        new(
            id, key, (byte)PrivacySubjectRequestKind.Access, "Customer", 700,
            "Customer data export", DateTime.UtcNow, DateTime.UtcNow.AddDays(30),
            (byte)status, null, null, null, null, [500], RowVersion);

    private static PrivacyIncidentResponse CreateIncident(
        long id,
        string key,
        PrivacyIncidentStatus status) =>
        new(
            id, key, "Privacy incident summary", DateTime.UtcNow.AddHours(-1),
            (byte)status, status >= PrivacyIncidentStatus.Assessed ? (byte)PrivacyIncidentSeverity.High : null,
            status >= PrivacyIncidentStatus.Assessed, 5, "Emails", "Revoked keys",
            null, null, null, null, null, null, null,
            status == PrivacyIncidentStatus.Closed ? DateTime.UtcNow : null,
            status == PrivacyIncidentStatus.Closed ? "CLOSE-1" : null,
            RowVersion);

    private static Task<HttpResponseMessage> AssertRequestAndJsonAsync<T>(
        HttpRequestMessage request,
        HttpMethod expectedMethod,
        string expectedPathAndQuery,
        T payload)
    {
        Assert.Equal(expectedMethod, request.Method);
        Assert.Equal(expectedPathAndQuery, request.RequestUri?.PathAndQuery);
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = JsonContent.Create(payload, options: WebJsonOptions)
        });
    }

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string json) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder) : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            var call = Interlocked.Increment(ref _calls);
            return responder(request, call, cancellationToken);
        }
    }

    private sealed class RecordingPrivacyGovernanceApiClient : IPrivacyGovernanceApiClient
    {
        private long _nextId = 100;

        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int ListPoliciesCalls { get; private set; }
        public int CreatePolicyCalls { get; private set; }
        public int PlaceHoldCalls { get; private set; }
        public int ReleaseHoldCalls { get; private set; }
        public int ListNoticesCalls { get; private set; }
        public int CreateNoticeCalls { get; private set; }
        public int ListActivitiesCalls { get; private set; }
        public int CreateActivityCalls { get; private set; }
        public int SearchRequestsCalls { get; private set; }
        public int CreateRequestCalls { get; private set; }
        public int ReviewRequestCalls { get; private set; }
        public int DecideRequestCalls { get; private set; }
        public int CompleteRequestCalls { get; private set; }
        public int SearchIncidentsCalls { get; private set; }
        public int CreateIncidentCalls { get; private set; }
        public int AssessIncidentCalls { get; private set; }
        public int NotifyIncidentCalls { get; private set; }
        public int CloseIncidentCalls { get; private set; }

        public CreatePrivacyRetentionPolicyRequest? LastCreatePolicyRequest { get; private set; }
        public PlacePrivacyLegalHoldRequest? LastPlaceHoldRequest { get; private set; }
        public ReleasePrivacyLegalHoldRequest? LastReleaseHoldRequest { get; private set; }
        public CreatePrivacySubjectRequestRequest? LastCreateRequest { get; private set; }
        public DecidePrivacySubjectRequestRequest? LastDecideRequest { get; private set; }
        public CompletePrivacySubjectRequestRequest? LastCompleteRequest { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<IReadOnlyList<PrivacyRetentionPolicyResponse>> ListRetentionPoliciesAsync(
            CancellationToken cancellationToken = default)
        {
            ListPoliciesCalls++;
            await GateAndThrowAsync();
            return [CreatePolicy(10, "RET-FIN-01")];
        }

        public async Task<PrivacyRetentionPolicyResponse> CreateRetentionPolicyAsync(
            CreatePrivacyRetentionPolicyRequest request,
            CancellationToken cancellationToken = default)
        {
            CreatePolicyCalls++;
            LastCreatePolicyRequest = request;
            await GateAndThrowAsync();
            return new PrivacyRetentionPolicyResponse(
                ++_nextId,
                request.PolicyKey,
                request.MinimumClassification,
                request.EffectiveFrom,
                request.EffectiveTo,
                request.RetentionDays,
                true,
                RowVersion);
        }

        public async Task<PrivacyLegalHoldResponse> PlaceLegalHoldAsync(
            PlacePrivacyLegalHoldRequest request,
            CancellationToken cancellationToken = default)
        {
            PlaceHoldCalls++;
            LastPlaceHoldRequest = request;
            await GateAndThrowAsync();
            return CreateLegalHold(++_nextId, request.PrivacyGovernedRecordId, request.HoldKey, null);
        }

        public async Task<PrivacyLegalHoldResponse> ReleaseLegalHoldAsync(
            long legalHoldId,
            ReleasePrivacyLegalHoldRequest request,
            CancellationToken cancellationToken = default)
        {
            ReleaseHoldCalls++;
            LastReleaseHoldRequest = request;
            await GateAndThrowAsync();
            return CreateLegalHold(legalHoldId, 500, "HOLD-AUDIT-2026", DateTime.UtcNow, request.Reason);
        }

        public async Task<IReadOnlyList<PrivacyNoticeVersionResponse>> ListNoticeVersionsAsync(
            CancellationToken cancellationToken = default)
        {
            ListNoticesCalls++;
            await GateAndThrowAsync();
            return [CreateNotice(30, "PRIV-NOTICE-01", "1.0")];
        }

        public async Task<PrivacyNoticeVersionResponse> CreateNoticeVersionAsync(
            CreatePrivacyNoticeVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateNoticeCalls++;
            await GateAndThrowAsync();
            return CreateNotice(++_nextId, request.NoticeKey, request.Version);
        }

        public async Task<IReadOnlyList<PrivacyProcessingActivityResponse>> ListProcessingActivitiesAsync(
            CancellationToken cancellationToken = default)
        {
            ListActivitiesCalls++;
            await GateAndThrowAsync();
            return [CreateProcessingActivity(40, "ACT-BILLING-01")];
        }

        public async Task<PrivacyProcessingActivityResponse> CreateProcessingActivityAsync(
            CreatePrivacyProcessingActivityRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateActivityCalls++;
            await GateAndThrowAsync();
            return CreateProcessingActivity(++_nextId, request.ActivityKey);
        }

        public Task<IReadOnlyList<PrivacyConsentResponse>> ListConsentsAsync(
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PrivacyConsentResponse>>([]);

        public Task<PrivacyConsentResponse> GrantConsentAsync(
            GrantPrivacyConsentRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateConsent(++_nextId, request.ProcessingActivityId, request.PrivacyNoticeVersionId, request.SubjectType, request.SubjectId, null));

        public Task<PrivacyConsentResponse> WithdrawConsentAsync(
            long consentId,
            WithdrawPrivacyConsentRequest request,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateConsent(consentId, 40, 30, "Customer", 700, DateTime.UtcNow));

        public async Task<PrivacySubjectRequestPageResponse> SearchSubjectRequestsAsync(
            string? status = null,
            int page = 1,
            int pageSize = 100,
            CancellationToken cancellationToken = default)
        {
            SearchRequestsCalls++;
            await GateAndThrowAsync();
            return new PrivacySubjectRequestPageResponse(
                [CreateSubjectRequest(60, "DSR-001", PrivacySubjectRequestStatus.Open)],
                page,
                pageSize,
                1);
        }

        public Task<PrivacySubjectRequestResponse> GetSubjectRequestAsync(
            long requestId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateSubjectRequest(requestId, "DSR-001", PrivacySubjectRequestStatus.Open));

        public async Task<PrivacySubjectRequestResponse> CreateSubjectRequestAsync(
            CreatePrivacySubjectRequestRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateRequestCalls++;
            LastCreateRequest = request;
            await GateAndThrowAsync();
            return CreateSubjectRequest(++_nextId, request.RequestKey, PrivacySubjectRequestStatus.Open);
        }

        public async Task<PrivacySubjectRequestResponse> StartSubjectRequestReviewAsync(
            long requestId,
            ReviewPrivacySubjectRequestRequest request,
            CancellationToken cancellationToken = default)
        {
            ReviewRequestCalls++;
            await GateAndThrowAsync();
            return CreateSubjectRequest(requestId, "DSR-2026-001", PrivacySubjectRequestStatus.InReview);
        }

        public async Task<PrivacySubjectRequestResponse> DecideSubjectRequestAsync(
            long requestId,
            DecidePrivacySubjectRequestRequest request,
            CancellationToken cancellationToken = default)
        {
            DecideRequestCalls++;
            LastDecideRequest = request;
            await GateAndThrowAsync();
            return CreateSubjectRequest(
                requestId,
                "DSR-2026-001",
                request.Approve ? PrivacySubjectRequestStatus.Approved : PrivacySubjectRequestStatus.Rejected);
        }

        public async Task<PrivacySubjectRequestResponse> CompleteSubjectRequestAsync(
            long requestId,
            CompletePrivacySubjectRequestRequest request,
            CancellationToken cancellationToken = default)
        {
            CompleteRequestCalls++;
            LastCompleteRequest = request;
            await GateAndThrowAsync();
            return CreateSubjectRequest(requestId, "DSR-2026-001", PrivacySubjectRequestStatus.Completed);
        }

        public async Task<PrivacyIncidentPageResponse> SearchIncidentsAsync(
            string? status = null,
            int page = 1,
            int pageSize = 100,
            CancellationToken cancellationToken = default)
        {
            SearchIncidentsCalls++;
            await GateAndThrowAsync();
            return new PrivacyIncidentPageResponse(
                [CreateIncident(70, "INC-001", PrivacyIncidentStatus.Open)],
                page,
                pageSize,
                1);
        }

        public Task<PrivacyIncidentResponse> GetIncidentAsync(
            long incidentId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(CreateIncident(incidentId, "INC-001", PrivacyIncidentStatus.Open));

        public async Task<PrivacyIncidentResponse> CreateIncidentAsync(
            CreatePrivacyIncidentRequest request,
            CancellationToken cancellationToken = default)
        {
            CreateIncidentCalls++;
            await GateAndThrowAsync();
            return CreateIncident(++_nextId, request.IncidentKey, PrivacyIncidentStatus.Open);
        }

        public async Task<PrivacyIncidentResponse> AssessIncidentAsync(
            long incidentId,
            AssessPrivacyIncidentRequest request,
            CancellationToken cancellationToken = default)
        {
            AssessIncidentCalls++;
            await GateAndThrowAsync();
            return CreateIncident(incidentId, "INC-2026-009", PrivacyIncidentStatus.Assessed);
        }

        public async Task<PrivacyIncidentResponse> RecordIncidentNotificationsAsync(
            long incidentId,
            RecordPrivacyIncidentNotificationsRequest request,
            CancellationToken cancellationToken = default)
        {
            NotifyIncidentCalls++;
            await GateAndThrowAsync();
            return CreateIncident(incidentId, "INC-2026-009", PrivacyIncidentStatus.NotificationsRecorded);
        }

        public async Task<PrivacyIncidentResponse> CloseIncidentAsync(
            long incidentId,
            ClosePrivacyIncidentRequest request,
            CancellationToken cancellationToken = default)
        {
            CloseIncidentCalls++;
            await GateAndThrowAsync();
            return CreateIncident(incidentId, "INC-2026-009", PrivacyIncidentStatus.Closed);
        }

        private async Task GateAndThrowAsync()
        {
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }
        }
    }
}
