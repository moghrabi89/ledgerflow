using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class IfrsReadinessDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task IfrsReadinessApiClientCoversAllReadWriteEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var workspace = CreateWorkspaceSummary(gateEligible: false);
        var policy = CreatePolicyResponse(101, "POL-INV-01", 1, "Draft");
        var activePolicy = CreatePolicyResponse(101, "POL-INV-01", 1, "Active");
        var mapping = CreateMappingResponse(201, "MAP-IFRS-01", 1, "Draft");
        var activeMapping = CreateMappingResponse(201, "MAP-IFRS-01", 1, "Active");
        var completeness = CreateCompletenessResponse(201, isComplete: true);
        var gate = CreateGateResponse(isEligible: true);
        var authority = CreateAuthorityResponse(301, "IFRS-2026", "Verified", prIfrsApproved: true);
        var ifrs18 = CreateIfrs18Response(401, "ReadyForReview", completedDimensions: 5);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/ifrs/workspace?fiscalYearId=2026&asOfDate=2026-06-30", workspace),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/ifrs/policies/resolve?policyCode=POL-INV-01&entityProfile=GeneralCommercialSme&asOfDate=2026-06-30", activePolicy),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/ifrs/mappings/201/completeness?fiscalYearId=2026", completeness),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/ifrs/activation-gate?asOfDate=2026-06-30", gate),
            5 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/policies", policy),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Put, "/api/v1/ifrs/policies/101", policy),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/policies/101/activate", activePolicy),
            8 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/mappings", mapping),
            9 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/mappings/201/activate", activeMapping),
            10 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/authorities/verifications", authority),
            11 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/ifrs/ifrs18-assessments", ifrs18),
            12 => CreateProblemResponse(HttpStatusCode.Conflict, """{"code":"IFRS_MAPPING_INCOMPLETE","correlationId":"corr-ifrs-1"}"""),
            13 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new IfrsReadinessApiClient(http);

        client.SetAccessToken("  jwt-ifrs-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-ifrs-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-ifrs-token");

        var loadedWorkspace = await client.GetWorkspaceAsync(2026, new DateOnly(2026, 6, 30), token);
        Assert.Equal("FY2026", loadedWorkspace.FiscalYearCode);

        var resolvedPolicy = await client.ResolveEffectivePolicyAsync("POL-INV-01", "GeneralCommercialSme", new DateOnly(2026, 6, 30), token);
        Assert.Equal("Active", resolvedPolicy.Status);

        var evaluatedCompleteness = await client.EvaluateMappingCompletenessAsync(201, 2026, token);
        Assert.True(evaluatedCompleteness.IsComplete);

        var evaluatedGate = await client.EvaluateProductionActivationGateAsync(new DateOnly(2026, 6, 30), token);
        Assert.Equal("EligibleForProduction", evaluatedGate.Status);

        var createdPolicy = await client.CreatePolicyVersionDraftAsync(
            new CreateAccountingPolicyVersionRequest(
                Guid.NewGuid(),
                "POL-INV-01",
                "Inventory Valuation",
                "Inventories",
                "GeneralCommercialSme",
                "IAS 2",
                "2026",
                new DateOnly(2026, 1, 1),
                null,
                "Weighted average cost",
                "Maps to BS-INV",
                "CPA-01"),
            token);
        Assert.Equal("Draft", createdPolicy.Status);

        var updatedPolicy = await client.UpdatePolicyVersionDraftAsync(
            101,
            new UpdateAccountingPolicyVersionRequest(
                Guid.NewGuid(),
                RowVersion,
                "Inventory Valuation Updated",
                "Inventories",
                "GeneralCommercialSme",
                "IAS 2",
                "2026",
                new DateOnly(2026, 1, 1),
                null,
                "Weighted average cost",
                "Maps to BS-INV",
                "CPA-01"),
            token);
        Assert.Equal(101, updatedPolicy.Id);

        var activatedPolicy = await client.ActivatePolicyVersionAsync(
            101,
            new ActivateAccountingPolicyVersionRequest(Guid.NewGuid(), RowVersion, true, "CPA-01", 901),
            token);
        Assert.Equal("Active", activatedPolicy.Status);

        var createdMapping = await client.CreateReportMappingVersionDraftAsync(
            new CreateReportMappingVersionRequest(
                Guid.NewGuid(),
                "MAP-IFRS-01",
                "Primary IFRS Statements",
                "القوائم المالية وفق IFRS",
                "GeneralCommercialSme",
                new DateOnly(2026, 1, 1),
                null,
                [new ReportMappingLineRequest("BS-CASH", "StatementOfFinancialPosition", "ASSETS_CURRENT", 1, "Cash", "النقد", "Asset", false, "POL-INV-01")],
                [new ReportAccountMappingRequest(1100, "BS-CASH")],
                "CPA-01"),
            token);
        Assert.Equal("Draft", createdMapping.Status);

        var activatedMapping = await client.ActivateReportMappingVersionAsync(
            201,
            new ActivateReportMappingVersionRequest(2026, Guid.NewGuid(), RowVersion, true, "CPA-01", 902),
            token);
        Assert.Equal("Active", activatedMapping.Status);

        var recordedAuthority = await client.RecordAuthorityVerificationAsync(
            new RecordIfrsAuthorityVerificationRequest(
                Guid.NewGuid(),
                "IFRS-2026",
                "IFRS Foundation 2026 Bound Volume",
                "https://www.ifrs.org/",
                DateTimeOffset.UtcNow,
                new DateOnly(2027, 1, 1),
                false,
                "EV-IFRS-2026",
                true,
                "PR-IFRS-CPA-01"),
            token);
        Assert.Equal("Verified", recordedAuthority.EvaluatedStatus);

        var savedIfrs18 = await client.SaveIfrs18ReadinessAssessmentAsync(
            new SaveIfrs18ReadinessAssessmentRequest(
                2026,
                Guid.NewGuid(),
                "PublicShareholdingJsc",
                true,
                true,
                true,
                true,
                true,
                "CPA-01",
                "Ready for review"),
            token);
        Assert.Equal("ReadyForReview", savedIfrs18.Status);

        var conflict = await Assert.ThrowsAsync<IfrsReadinessApiException>(() => client.GetWorkspaceAsync(2026, cancellationToken: token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("IFRS_MAPPING_INCOMPLETE", conflict.ProblemCode);
        Assert.Equal("corr-ifrs-1", conflict.CorrelationId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetWorkspaceAsync(2026, cancellationToken: token));

        Assert.Null(new IfrsReadinessApiException(HttpStatusCode.BadRequest, null, null, "not-json").ProblemCode);
    }

    [Fact]
    public async Task IfrsReadinessApiClientRecoversAmbiguousWriteViaDurableCommandOutcome()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.NewGuid();
        var recoveredPolicy = CreatePolicyResponse(101, "POL-INV-01", 1, "Active");
        var outcome = new FinancialCommandOutcomeResponse(
            CommandId: commandId,
            CommandType: "IfrsActivatePolicyVersion",
            Status: "Succeeded",
            TargetEntityType: "AccountingPolicyVersion",
            TargetEntityId: 101,
            Result: JsonSerializer.SerializeToElement(recoveredPolicy, WebJsonOptions),
            CompletedAtUtc: DateTime.UtcNow);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => throw new HttpRequestException("Simulated connection drop after commit."),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, $"/api/v1/commands/{commandId}", outcome),
            3 => throw new HttpRequestException("Simulated drop #2."),
            4 => throw new HttpRequestException("Recovery endpoint unreachable."),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new IfrsReadinessApiClient(http);

        var result = await client.ActivatePolicyVersionAsync(
            101,
            new ActivateAccountingPolicyVersionRequest(commandId, RowVersion, true, "CPA-01"),
            token);
        Assert.Equal(101, result.Id);
        Assert.Equal("Active", result.Status);

        var unknownCommandId = Guid.NewGuid();
        var unknown = await Assert.ThrowsAsync<IfrsReadinessOutcomeUnknownException>(() =>
            client.ActivatePolicyVersionAsync(
                101,
                new ActivateAccountingPolicyVersionRequest(unknownCommandId, RowVersion, true),
                token));
        Assert.Equal(unknownCommandId, unknown.CommandId);
    }

    [Fact]
    public async Task WorkspaceViewModelExecutesEndToEndOperationsAndSwitchesCulture()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingIfrsReadinessApiClient
        {
            Workspace = CreateWorkspaceSummary(gateEligible: false),
            Gate = CreateGateResponse(isEligible: true),
            Completeness = CreateCompletenessResponse(201, isComplete: true)
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new IfrsReadinessWorkspaceViewModel(client, localization)
        {
            FiscalYearIdInput = "2026",
            AsOfDateInput = "2026-06-30"
        };

        Assert.Equal("2027-01-01", viewModel.Ifrs18EffectiveDateBoundary);

        await viewModel.LoadWorkspaceCommand.ExecuteAsync(null);
        Assert.Equal(2026, viewModel.FiscalYearId);
        Assert.Equal("FY2026", viewModel.FiscalYearCode);
        Assert.Contains("readiness", viewModel.LegalClaimDisclaimer, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Blocked", viewModel.GateStatus);
        Assert.False(viewModel.IsProductionEligible);
        Assert.Single(viewModel.BlockingReasons);
        Assert.Single(viewModel.Policies);
        Assert.Single(viewModel.ReportMappings);
        Assert.Single(viewModel.LatestAuthorityVerifications);

        // Culture switch en-US <-> ar-JO updates localized StatusMessage
        var englishStatus = viewModel.StatusMessage;
        Assert.Contains("Blocked", englishStatus, StringComparison.Ordinal);
        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);
        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Evaluate Gate
        await viewModel.EvaluateGateCommand.ExecuteAsync(null);
        Assert.Equal(1, client.EvaluateGateCalls);
        Assert.Equal("EligibleForProduction", viewModel.GateStatus);
        Assert.True(viewModel.IsProductionEligible);

        // Create Policy Draft
        viewModel.PolicyCodeInput = "POL-PPE-01";
        viewModel.PolicyTitleInput = "Property Plant and Equipment";
        viewModel.PolicyScopeInput = "PropertyPlantAndEquipment";
        viewModel.PolicyEntityProfileInput = "GeneralCommercialSme";
        viewModel.PolicyStandardReferenceInput = "IAS 16";
        viewModel.PolicyStandardVersionInput = "2026";
        viewModel.PolicyEffectiveFromInput = "2026-01-01";
        viewModel.PolicyApprovedTreatmentInput = "Cost model with straight-line depreciation";
        viewModel.PolicyReportMappingImpactInput = "Maps to BS-PPE and PL-DEPR";
        viewModel.PolicyReviewerReferenceInput = "CPA-100";
        await viewModel.CreatePolicyDraftCommand.ExecuteAsync(null);
        Assert.Equal(1, client.CreatePolicyCalls);
        Assert.Equal("POL-PPE-01", client.LastCreatePolicyRequest?.PolicyCode);

        // Activate Selected Policy
        viewModel.PolicyWorkflowApprovalRequestIdInput = "901";
        await viewModel.ActivatePolicyCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ActivatePolicyCalls);
        Assert.Equal(901L, client.LastActivatePolicyRequest?.WorkflowApprovalRequestId);

        // Evaluate Report Mapping Completeness
        await viewModel.EvaluateMappingCompletenessCommand.ExecuteAsync(null);
        Assert.Equal(1, client.EvaluateCompletenessCalls);
        Assert.True(viewModel.CompletenessIsComplete);
        Assert.Equal(12, viewModel.CompletenessMappedAccountCount);
        Assert.Equal(0, viewModel.CompletenessUnmappedNonZeroCount);
        Assert.Equal(25000.000m, viewModel.CompletenessTotalMappedDebit);
        Assert.Equal(25000.000m, viewModel.CompletenessTotalMappedCredit);
        Assert.Equal("sha256-map-001", viewModel.CompletenessContentSha256);

        // Activate Report Mapping
        viewModel.MappingReviewerReferenceInput = "CPA-100";
        viewModel.MappingWorkflowApprovalRequestIdInput = "902";
        await viewModel.ActivateReportMappingCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ActivateMappingCalls);
        Assert.Equal(2026L, client.LastActivateMappingRequest?.FiscalYearId);
        Assert.Equal(902L, client.LastActivateMappingRequest?.WorkflowApprovalRequestId);

        // Record Authority Verification with PR-IFRS evidence
        viewModel.AuthorityCodeInput = "JO-JSC-IFRS18";
        viewModel.AuthoritySourceTitleInput = "JSC IFRS 18 Circular";
        viewModel.AuthoritySourceReferenceInput = "https://www.jsc.gov.jo/";
        viewModel.AuthorityNextReviewDueDateInput = "2027-01-01";
        viewModel.AuthorityEvidenceReferenceInput = "EV-JSC-2026-01";
        viewModel.AuthorityPrIfrsApproved = true;
        viewModel.AuthorityPrIfrsReviewerReferenceInput = "PR-IFRS-CPA-01";
        await viewModel.RecordAuthorityVerificationCommand.ExecuteAsync(null);
        Assert.Equal(1, client.RecordAuthorityCalls);
        Assert.Equal("JO-JSC-IFRS18", client.LastRecordAuthorityRequest?.AuthorityCode);
        Assert.True(client.LastRecordAuthorityRequest?.PrIfrsApproved);

        // Save IFRS 18 Readiness Assessment
        viewModel.Ifrs18EntityProfileInput = "PublicShareholdingJsc";
        viewModel.Ifrs18PresentationStructureReviewed = true;
        viewModel.Ifrs18MpmInventoryReviewed = true;
        viewModel.Ifrs18MappingDeltaReviewed = true;
        viewModel.Ifrs18ComparativeImpactReviewed = true;
        viewModel.Ifrs18TransitionPlanReviewed = true;
        viewModel.Ifrs18ReviewerReferenceInput = "CPA-100";
        viewModel.Ifrs18NotesInput = "Ready for 2027-01-01 transition";
        await viewModel.SaveIfrs18AssessmentCommand.ExecuteAsync(null);
        Assert.Equal(1, client.SaveIfrs18Calls);
        Assert.Equal(5, viewModel.Ifrs18CompletedDimensions);
        Assert.Equal(5, viewModel.Ifrs18TotalDimensions);
        Assert.Equal("ReadyForReview", viewModel.Ifrs18Status);
    }

    [Fact]
    public async Task WorkspaceViewModelValidatesInputsHandlesErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingIfrsReadinessApiClient();
        var viewModel = new IfrsReadinessWorkspaceViewModel(client, new LocalizationService("en-US"));

        // Invalid fiscal year & date guards
        viewModel.FiscalYearIdInput = "not-a-number";
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(0, client.GetWorkspaceCalls);

        viewModel.FiscalYearIdInput = "2026";
        viewModel.AsOfDateInput = "not-a-date";
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(0, client.GetWorkspaceCalls);

        await viewModel.EvaluateGateAsync(token);
        Assert.Equal(0, client.EvaluateGateCalls);

        // Missing policy fields & unselected guards
        await viewModel.CreatePolicyDraftAsync(token);
        Assert.Equal(0, client.CreatePolicyCalls);

        await viewModel.ActivatePolicyAsync(token);
        Assert.Equal(0, client.ActivatePolicyCalls);

        await viewModel.EvaluateMappingCompletenessAsync(token);
        Assert.Equal(0, client.EvaluateCompletenessCalls);

        await viewModel.ActivateReportMappingAsync(token);
        Assert.Equal(0, client.ActivateMappingCalls);

        await viewModel.RecordAuthorityVerificationAsync(token);
        Assert.Equal(0, client.RecordAuthorityCalls);

        // API exception with problem code
        viewModel.AsOfDateInput = "2026-06-30";
        client.NextException = new IfrsReadinessApiException(
            HttpStatusCode.Conflict,
            "IFRS_WORKFLOW_APPROVAL_REQUIRED",
            "corr-ifrs-2",
            """{"code":"IFRS_WORKFLOW_APPROVAL_REQUIRED"}""");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("IFRS_WORKFLOW_APPROVAL_REQUIRED", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // Outcome unknown exception
        var unknownId = Guid.NewGuid();
        client.NextException = new IfrsReadinessOutcomeUnknownException(unknownId, "Outcome unknown");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Contains(unknownId.ToString(), viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // Unexpected exception
        client.NextException = new InvalidOperationException("Boom");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.False(string.IsNullOrWhiteSpace(viewModel.StatusMessage));
        Assert.False(viewModel.IsBusy);

        // Busy guard blocks re-entrant calls
        client.NextException = null;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        client.BlockingGate = gate;

        var inFlight = viewModel.LoadWorkspaceAsync(token);
        Assert.True(viewModel.IsBusy);
        Assert.False(viewModel.LoadWorkspaceCommand.CanExecute(null));
        Assert.False(viewModel.EvaluateGateCommand.CanExecute(null));
        Assert.False(viewModel.CreatePolicyDraftCommand.CanExecute(null));
        Assert.False(viewModel.ActivatePolicyCommand.CanExecute(null));
        Assert.False(viewModel.EvaluateMappingCompletenessCommand.CanExecute(null));
        Assert.False(viewModel.ActivateReportMappingCommand.CanExecute(null));
        Assert.False(viewModel.RecordAuthorityVerificationCommand.CanExecute(null));
        Assert.False(viewModel.SaveIfrs18AssessmentCommand.CanExecute(null));

        var callsBefore = client.GetWorkspaceCalls;
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(callsBefore, client.GetWorkspaceCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.LoadWorkspaceCommand.CanExecute(null));
    }

    [Fact]
    public void MainWindowNavigationRespectsIfrsViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var mainViewModel = new MainWindowViewModel(
            new ServerHealthClient(http),
            new LocalizationService("en-US"));

        Assert.False(mainViewModel.CanViewIfrsReadiness);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                61,
                "sales-clerk",
                "Sales Clerk",
                [PermissionKeys.SalesDocumentsView]));

        Assert.False(mainViewModel.CanViewIfrsReadiness);
        mainViewModel.NavigateCommand.Execute("IfrsReadiness");
        Assert.Equal("Home", mainViewModel.SelectedDestination);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                62,
                "ifrs-controller",
                "IFRS Controller",
                [PermissionKeys.IfrsView]));

        Assert.True(mainViewModel.CanViewIfrsReadiness);
        mainViewModel.NavigateCommand.Execute("IfrsReadiness");
        Assert.Equal("IfrsReadiness", mainViewModel.SelectedDestination);
    }

    private static IfrsWorkspaceSummaryResponse CreateWorkspaceSummary(bool gateEligible) =>
        new(
            CompanyId: 1,
            AsOfDate: new DateOnly(2026, 6, 30),
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            LegalClaimDisclaimer: "IFRS readiness governance tooling does not substitute for qualified IFRS/Jordanian CPA sign-off.",
            Policies: [CreatePolicyResponse(101, "POL-INV-01", 1, "Draft")],
            ReportMappings: [CreateMappingResponse(201, "MAP-IFRS-01", 1, "Draft")],
            LatestAuthorityVerifications: [CreateAuthorityResponse(301, "IFRS-2026", "Verified", prIfrsApproved: gateEligible)],
            ProductionActivationGate: CreateGateResponse(gateEligible),
            Ifrs18Assessment: CreateIfrs18Response(401, "InAssessment", completedDimensions: 2));

    private static AccountingPolicyVersionResponse CreatePolicyResponse(
        long id,
        string code,
        int version,
        string status) =>
        new(
            Id: id,
            CompanyId: 1,
            PolicyCode: code,
            Title: "Inventory Valuation Policy",
            Scope: "Inventories",
            EntityProfile: "GeneralCommercialSme",
            StandardReference: "IAS 2",
            StandardVersion: "2026",
            VersionNumber: version,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            ApprovedTreatment: "Weighted average cost",
            ReportMappingImpact: "Maps to BS-INV",
            ReviewerReference: "CPA-01",
            Status: status,
            WorkflowApprovalRequestId: status == "Active" ? 901 : null,
            CreatedByUserId: 1,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ActivatedByUserId: status == "Active" ? 1 : null,
            ActivatedAtUtc: status == "Active" ? DateTimeOffset.UtcNow : null,
            SupersededAtUtc: null,
            RowVersion: RowVersion);

    private static ReportMappingVersionResponse CreateMappingResponse(
        long id,
        string code,
        int version,
        string status) =>
        new(
            Id: id,
            CompanyId: 1,
            MappingCode: code,
            NameEn: "Primary IFRS Statements",
            NameAr: "القوائم المالية وفق IFRS",
            EntityProfile: "GeneralCommercialSme",
            VersionNumber: version,
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: null,
            Status: status,
            CompletenessSha256: "sha256-map-001",
            ReviewerReference: "CPA-01",
            WorkflowApprovalRequestId: status == "Active" ? 902 : null,
            CreatedByUserId: 1,
            CreatedAtUtc: DateTimeOffset.UtcNow,
            ActivatedByUserId: status == "Active" ? 1 : null,
            ActivatedAtUtc: status == "Active" ? DateTimeOffset.UtcNow : null,
            RowVersion: RowVersion,
            Lines: [],
            AccountMappings: []);

    private static ReportMappingCompletenessResponse CreateCompletenessResponse(long mappingVersionId, bool isComplete) =>
        new(
            ReportMappingVersionId: mappingVersionId,
            MappingCode: "MAP-IFRS-01",
            VersionNumber: 1,
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            FiscalYearStartDate: new DateOnly(2026, 1, 1),
            FiscalYearEndDate: new DateOnly(2026, 12, 31),
            IsComplete: isComplete,
            MappedAccountCount: 12,
            UnmappedNonZeroAccountCount: isComplete ? 0 : 1,
            DuplicateAccountCount: 0,
            TotalMappedDebit: 25000.000m,
            TotalMappedCredit: 25000.000m,
            ContentSha256: "sha256-map-001",
            Issues: isComplete
                ? []
                : [new ReportMappingCompletenessIssueResponse("UNMAPPED_NON_ZERO_ACCOUNT", 1200, "1200", null, "Account 1200 has a non-zero balance.", true)],
            LineSignedBalances: new Dictionary<string, decimal>(StringComparer.Ordinal) { ["BS-CASH"] = 25000.000m });

    private static IfrsAuthorityVerificationResponse CreateAuthorityResponse(
        long id,
        string authorityCode,
        string status,
        bool prIfrsApproved) =>
        new(
            Id: id,
            CompanyId: 1,
            AuthorityCode: authorityCode,
            SourceTitle: "IFRS Foundation 2026",
            SourceReference: "https://www.ifrs.org/",
            VerifiedAtUtc: DateTimeOffset.UtcNow,
            NextReviewDueDate: new DateOnly(2027, 1, 1),
            HasConflict: false,
            EvidenceReference: "EV-IFRS-2026",
            PrIfrsApproved: prIfrsApproved,
            PrIfrsReviewerReference: prIfrsApproved ? "PR-IFRS-CPA-01" : null,
            EvaluatedStatus: status,
            RecordedByUserId: 1,
            RecordedAtUtc: DateTimeOffset.UtcNow);

    private static ProductionActivationGateResponse CreateGateResponse(bool isEligible) =>
        new(
            EvaluationDate: new DateOnly(2026, 6, 30),
            Status: isEligible ? "EligibleForProduction" : "Blocked",
            HasPrIfrsSignOff: isEligible,
            PrIfrsReviewerReference: isEligible ? "PR-IFRS-CPA-01" : null,
            HasActivePolicies: isEligible,
            HasCompleteActiveMapping: isEligible,
            StaleOrMissingAuthorities: isEligible ? [] : ["IFRS-JORDAN"],
            BlockingReasons: isEligible ? [] : ["PR-IFRS sign-off is required before production activation."]);

    private static Ifrs18ReadinessAssessmentResponse CreateIfrs18Response(
        long id,
        string status,
        int completedDimensions) =>
        new(
            Id: id,
            CompanyId: 1,
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            FiscalYearStartDate: new DateOnly(2026, 1, 1),
            FiscalYearEndDate: new DateOnly(2026, 12, 31),
            EntityProfile: "PublicShareholdingJsc",
            Status: status,
            PresentationStructureReviewed: completedDimensions >= 1,
            MpmInventoryReviewed: completedDimensions >= 2,
            MappingDeltaReviewed: completedDimensions >= 3,
            ComparativeImpactReviewed: completedDimensions >= 4,
            TransitionPlanReviewed: completedDimensions >= 5,
            ReviewerReference: "CPA-01",
            Notes: "IFRS 18 transition readiness",
            AssessedByUserId: 1,
            AssessedAtUtc: DateTimeOffset.UtcNow,
            RowVersion: RowVersion,
            Evaluation: new Ifrs18ReadinessEvaluationResponse(
                IsIfrs18EffectiveForPeriod: false,
                IsJscSupervisedProfile: true,
                CompletedDimensions: completedDimensions,
                TotalDimensions: 5,
                RecommendedStatus: status,
                MissingItems: completedDimensions >= 5 ? [] : ["TransitionPlanReviewed"]));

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

    private sealed class RecordingIfrsReadinessApiClient : IIfrsReadinessApiClient
    {
        public IfrsWorkspaceSummaryResponse Workspace { get; set; } = CreateWorkspaceSummary(gateEligible: false);
        public ProductionActivationGateResponse Gate { get; set; } = CreateGateResponse(isEligible: false);
        public ReportMappingCompletenessResponse Completeness { get; set; } = CreateCompletenessResponse(201, isComplete: true);
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int GetWorkspaceCalls { get; private set; }
        public int EvaluateGateCalls { get; private set; }
        public int CreatePolicyCalls { get; private set; }
        public int ActivatePolicyCalls { get; private set; }
        public int EvaluateCompletenessCalls { get; private set; }
        public int ActivateMappingCalls { get; private set; }
        public int RecordAuthorityCalls { get; private set; }
        public int SaveIfrs18Calls { get; private set; }

        public CreateAccountingPolicyVersionRequest? LastCreatePolicyRequest { get; private set; }
        public ActivateAccountingPolicyVersionRequest? LastActivatePolicyRequest { get; private set; }
        public ActivateReportMappingVersionRequest? LastActivateMappingRequest { get; private set; }
        public RecordIfrsAuthorityVerificationRequest? LastRecordAuthorityRequest { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<IfrsWorkspaceSummaryResponse> GetWorkspaceAsync(
            long? fiscalYearId = null,
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            GetWorkspaceCalls++;
            if (BlockingGate is not null)
            {
                await BlockingGate.Task;
            }

            if (NextException is not null)
            {
                throw NextException;
            }

            return Workspace;
        }

        public Task<AccountingPolicyVersionResponse> ResolveEffectivePolicyAsync(
            string policyCode,
            string entityProfile,
            DateOnly asOfDate,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePolicyResponse(101, policyCode, 1, "Active"));
        }

        public Task<ReportMappingCompletenessResponse> EvaluateMappingCompletenessAsync(
            long mappingVersionId,
            long fiscalYearId,
            CancellationToken cancellationToken = default)
        {
            EvaluateCompletenessCalls++;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Completeness);
        }

        public Task<ProductionActivationGateResponse> EvaluateProductionActivationGateAsync(
            DateOnly? asOfDate = null,
            CancellationToken cancellationToken = default)
        {
            EvaluateGateCalls++;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Gate);
        }

        public Task<AccountingPolicyVersionResponse> CreatePolicyVersionDraftAsync(
            CreateAccountingPolicyVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            CreatePolicyCalls++;
            LastCreatePolicyRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePolicyResponse(102, request.PolicyCode, 1, "Draft"));
        }

        public Task<AccountingPolicyVersionResponse> UpdatePolicyVersionDraftAsync(
            long policyVersionId,
            UpdateAccountingPolicyVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePolicyResponse(policyVersionId, "POL-INV-01", 1, "Draft"));
        }

        public Task<AccountingPolicyVersionResponse> ActivatePolicyVersionAsync(
            long policyVersionId,
            ActivateAccountingPolicyVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            ActivatePolicyCalls++;
            LastActivatePolicyRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePolicyResponse(policyVersionId, "POL-INV-01", 1, "Active"));
        }

        public Task<ReportMappingVersionResponse> CreateReportMappingVersionDraftAsync(
            CreateReportMappingVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreateMappingResponse(202, request.MappingCode, 1, "Draft"));
        }

        public Task<ReportMappingVersionResponse> ActivateReportMappingVersionAsync(
            long mappingVersionId,
            ActivateReportMappingVersionRequest request,
            CancellationToken cancellationToken = default)
        {
            ActivateMappingCalls++;
            LastActivateMappingRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreateMappingResponse(mappingVersionId, "MAP-IFRS-01", 1, "Active"));
        }

        public Task<IfrsAuthorityVerificationResponse> RecordAuthorityVerificationAsync(
            RecordIfrsAuthorityVerificationRequest request,
            CancellationToken cancellationToken = default)
        {
            RecordAuthorityCalls++;
            LastRecordAuthorityRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreateAuthorityResponse(302, request.AuthorityCode, "Verified", request.PrIfrsApproved));
        }

        public Task<Ifrs18ReadinessAssessmentResponse> SaveIfrs18ReadinessAssessmentAsync(
            SaveIfrs18ReadinessAssessmentRequest request,
            CancellationToken cancellationToken = default)
        {
            SaveIfrs18Calls++;
            if (NextException is not null)
            {
                throw NextException;
            }

            var completed =
                (request.PresentationStructureReviewed ? 1 : 0) +
                (request.MpmInventoryReviewed ? 1 : 0) +
                (request.MappingDeltaReviewed ? 1 : 0) +
                (request.ComparativeImpactReviewed ? 1 : 0) +
                (request.TransitionPlanReviewed ? 1 : 0);

            var response = CreateIfrs18Response(401, completed == 5 ? "ReadyForReview" : "InAssessment", completed);
            Workspace = Workspace with { Ifrs18Assessment = response };
            return Task.FromResult(response);
        }
    }
}
