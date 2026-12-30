using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PeriodCloseDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task PeriodCloseApiClientCoversAllReadWriteEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var workspace = CreateWorkspaceSummary(hasActiveYearEnd: true);
        var checklist = CreateChecklistResponse(blockingCount: 1, warningCount: 2);
        var periodRun = CreatePeriodCloseRunResponse(501, 10, "SoftClose", "Completed");
        var yearEndRun = CreateYearEndCloseRunResponse(701, "Completed");
        var snapshot = CreateOpeningBalanceSnapshotResponse(701);
        var evidence = CreateEvidenceResponse(801, yearEndCloseRunId: 701);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/workspace?fiscalYearId=2026", workspace),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/periods/10/checklist", checklist),
            3 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/periods/10/runs", new[] { periodRun }),
            4 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/year-end/runs", new[] { yearEndRun }),
            5 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/year-end/runs?fiscalYearId=2026", new[] { yearEndRun }),
            6 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/year-end/runs/701/opening-snapshot", snapshot),
            7 => AssertRequestAndJsonAsync(request, HttpMethod.Get, "/api/v1/closing/year-end/runs/701/evidence", new[] { evidence }),
            8 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/closing/periods/10/soft-close", periodRun),
            9 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/closing/periods/10/hard-close", CreatePeriodCloseRunResponse(502, 10, "HardClose", "Completed")),
            10 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/closing/periods/10/reopen", CreatePeriodCloseRunResponse(503, 10, "HardClose", "Reopened")),
            11 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/closing/year-end/close", yearEndRun),
            12 => AssertRequestAndJsonAsync(request, HttpMethod.Post, "/api/v1/closing/year-end/runs/701/reverse", CreateYearEndCloseRunResponse(701, "Reversed")),
            13 => CreateProblemResponse(HttpStatusCode.Conflict, """{"code":"CLOSE_CHECKLIST_BLOCKED","correlationId":"corr-close-1"}"""),
            14 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new PeriodCloseApiClient(http);

        client.SetAccessToken("  jwt-closing-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-closing-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-closing-token");

        var loadedWorkspace = await client.GetWorkspaceAsync(2026, token);
        Assert.Equal("FY2026", loadedWorkspace.FiscalYearCode);

        var loadedChecklist = await client.EvaluateChecklistAsync(10, token);
        Assert.Equal(1, loadedChecklist.BlockingCount);

        var periodRuns = await client.GetPeriodRunsAsync(10, token);
        Assert.Single(periodRuns);

        var allYearEndRuns = await client.GetYearEndRunsAsync(cancellationToken: token);
        Assert.Single(allYearEndRuns);

        var filteredYearEndRuns = await client.GetYearEndRunsAsync(2026, token);
        Assert.Single(filteredYearEndRuns);

        var loadedSnapshot = await client.GetOpeningBalanceSnapshotAsync(701, token);
        Assert.Equal(2, loadedSnapshot.AccountCount);
        Assert.Equal("sha256-abcdef0123456789", loadedSnapshot.SnapshotSha256);

        var loadedEvidence = await client.GetYearEndEvidenceAsync(701, token);
        Assert.Single(loadedEvidence);

        var softClosed = await client.SoftClosePeriodAsync(10, new SoftClosePeriodRequest(Guid.NewGuid(), "Month end"), token);
        Assert.Equal("SoftClose", softClosed.Mode);

        var hardClosed = await client.HardClosePeriodAsync(10, new HardClosePeriodRequest(Guid.NewGuid(), "Final lock"), token);
        Assert.Equal("HardClose", hardClosed.Mode);

        var reopened = await client.ReopenPeriodAsync(10, new ReopenPeriodRequest(Guid.NewGuid(), "Audit adjustment", 900), token);
        Assert.Equal("Reopened", reopened.Status);

        var yearEndClosed = await client.ExecuteYearEndCloseAsync(new ExecuteYearEndCloseRequest(Guid.NewGuid(), 2026, 3100, "FY close"), token);
        Assert.Equal("Completed", yearEndClosed.Status);

        var yearEndReversed = await client.ReverseYearEndCloseAsync(701, new ReverseYearEndCloseRequest(Guid.NewGuid(), "Post-audit adjustment"), token);
        Assert.Equal("Reversed", yearEndReversed.Status);

        var conflict = await Assert.ThrowsAsync<PeriodCloseApiException>(() => client.GetWorkspaceAsync(2026, token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("CLOSE_CHECKLIST_BLOCKED", conflict.ProblemCode);
        Assert.Equal("corr-close-1", conflict.CorrelationId);

        await Assert.ThrowsAsync<InvalidOperationException>(() => client.GetWorkspaceAsync(2026, token));

        Assert.Null(new PeriodCloseApiException(HttpStatusCode.BadRequest, null, null, "not-json").ProblemCode);
    }

    [Fact]
    public async Task PeriodCloseApiClientRecoversAmbiguousWriteViaDurableCommandOutcome()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.NewGuid();
        var recoveredRun = CreatePeriodCloseRunResponse(610, 10, "HardClose", "Completed", commandId);
        var outcome = new FinancialCommandOutcomeResponse(
            CommandId: commandId,
            CommandType: "HardClosePeriod",
            Status: "Succeeded",
            TargetEntityType: "PeriodCloseRun",
            TargetEntityId: 610,
            Result: JsonSerializer.SerializeToElement(recoveredRun, WebJsonOptions),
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
        var client = new PeriodCloseApiClient(http);

        var result = await client.HardClosePeriodAsync(
            10,
            new HardClosePeriodRequest(commandId, "Hard close with recovery"),
            token);
        Assert.Equal(610, result.Id);
        Assert.Equal(commandId, result.CommandId);

        var unknownCommandId = Guid.NewGuid();
        var unknown = await Assert.ThrowsAsync<PeriodCloseOutcomeUnknownException>(() =>
            client.SoftClosePeriodAsync(10, new SoftClosePeriodRequest(unknownCommandId), token));
        Assert.Equal(unknownCommandId, unknown.CommandId);
    }

    [Fact]
    public async Task WorkspaceViewModelLoadsChecklistClosesReopensYearEndAndSwitchesCulture()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingPeriodCloseApiClient
        {
            Workspace = CreateWorkspaceSummary(hasActiveYearEnd: false),
            Checklist = CreateChecklistResponse(blockingCount: 1, warningCount: 2),
            Snapshot = CreateOpeningBalanceSnapshotResponse(701),
            Evidence = [CreateEvidenceResponse(801, yearEndCloseRunId: 701)]
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new PeriodCloseWorkspaceViewModel(client, localization)
        {
            FiscalYearIdInput = "2026"
        };

        await viewModel.LoadWorkspaceCommand.ExecuteAsync(null);
        Assert.Equal(2026, viewModel.FiscalYearId);
        Assert.Equal("FY2026", viewModel.FiscalYearCode);
        Assert.Equal("Open", viewModel.FiscalYearStatus);
        Assert.True(viewModel.AllowSoftClose);
        Assert.False(viewModel.HasActiveYearEndClose);
        Assert.Equal(2, viewModel.Periods.Count);
        Assert.NotNull(viewModel.SelectedPeriod);
        Assert.Equal(10, viewModel.SelectedPeriod!.PeriodId);

        // Culture switch en-US <-> ar-JO updates localized StatusMessage
        var englishStatus = viewModel.StatusMessage;
        Assert.Contains("FY2026", englishStatus, StringComparison.Ordinal);
        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);
        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Evaluate checklist
        await viewModel.EvaluateChecklistCommand.ExecuteAsync(null);
        Assert.Equal(1, viewModel.ChecklistBlockingCount);
        Assert.Equal(2, viewModel.ChecklistWarningCount);
        Assert.True(viewModel.HasChecklistBlockers);
        Assert.True(viewModel.CanSoftCloseSelected);
        Assert.False(viewModel.CanHardCloseSelected);
        Assert.Equal(2, viewModel.ChecklistItems.Count);

        // Soft Close
        viewModel.CloseNotes = "Month-end soft close";
        await viewModel.SoftClosePeriodCommand.ExecuteAsync(null);
        Assert.Equal(1, client.SoftCloseCalls);
        Assert.Equal("Month-end soft close", client.LastSoftCloseRequest?.Notes);

        // Hard Close
        viewModel.CloseNotes = "Month-end hard close";
        await viewModel.HardClosePeriodCommand.ExecuteAsync(null);
        Assert.Equal(1, client.HardCloseCalls);

        // Controlled Reopen with reason & workflow request ID
        viewModel.ReopenReason = "Audit adjustment required";
        viewModel.ReopenWorkflowRequestIdInput = "900";
        await viewModel.ReopenPeriodCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ReopenCalls);
        Assert.Equal("Audit adjustment required", client.LastReopenRequest?.Reason);
        Assert.Equal(900L, client.LastReopenRequest?.WorkflowApprovalRequestId);

        // Execute Year-End Close -> loads Opening Balance Snapshot & Evidence
        client.Workspace = CreateWorkspaceSummary(hasActiveYearEnd: true);
        viewModel.RetainedEarningsAccountIdInput = "3100";
        viewModel.YearEndNotes = "Annual close";
        await viewModel.ExecuteYearEndCloseCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ExecuteYearEndCalls);
        Assert.Equal(3100L, client.LastExecuteYearEndRequest?.RetainedEarningsAccountId);
        Assert.Equal("sha256-abcdef0123456789", viewModel.SnapshotSha256);
        Assert.Equal(2, viewModel.SnapshotAccountCount);
        Assert.Equal(2, viewModel.OpeningSnapshotLines.Count);
        Assert.Single(viewModel.YearEndEvidence);
        Assert.Equal(15000.000m, viewModel.SnapshotTotalOpeningDebit);
        Assert.Equal(15000.000m, viewModel.SnapshotTotalOpeningCredit);

        // Reverse Year-End Close
        viewModel.YearEndReversalReason = "External auditor restatement";
        await viewModel.ReverseYearEndCloseCommand.ExecuteAsync(null);
        Assert.Equal(1, client.ReverseYearEndCalls);
        Assert.Equal("External auditor restatement", client.LastReverseYearEndRequest?.Reason);
    }

    [Fact]
    public async Task WorkspaceViewModelValidatesInputsHandlesErrorsAndBusyGuards()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var token = TestContext.Current.CancellationToken;
        var client = new RecordingPeriodCloseApiClient();
        var viewModel = new PeriodCloseWorkspaceViewModel(client, new LocalizationService("en-US"));

        // Input validation guards
        viewModel.FiscalYearIdInput = "abc";
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(0, client.GetWorkspaceCalls);

        await viewModel.EvaluateChecklistAsync(token);
        Assert.Equal(0, client.EvaluateChecklistCalls);

        viewModel.FiscalYearIdInput = "2026";
        await viewModel.LoadWorkspaceAsync(token);

        viewModel.ReopenReason = "   ";
        await viewModel.ReopenPeriodAsync(token);
        Assert.Equal(0, client.ReopenCalls);

        viewModel.ReopenReason = "Valid reason";
        viewModel.ReopenWorkflowRequestIdInput = "not-a-number";
        await viewModel.ReopenPeriodAsync(token);
        Assert.Equal(0, client.ReopenCalls);

        viewModel.RetainedEarningsAccountIdInput = "0";
        await viewModel.ExecuteYearEndCloseAsync(token);
        Assert.Equal(0, client.ExecuteYearEndCalls);

        viewModel.YearEndReversalReason = string.Empty;
        await viewModel.ReverseYearEndCloseAsync(token);
        Assert.Equal(0, client.ReverseYearEndCalls);

        // API exception with problem code
        client.NextException = new PeriodCloseApiException(
            HttpStatusCode.Conflict,
            "CLOSE_LIFO_REOPEN_VIOLATION",
            "corr-2",
            """{"code":"CLOSE_LIFO_REOPEN_VIOLATION"}""");
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Contains("409", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("CLOSE_LIFO_REOPEN_VIOLATION", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);

        // Outcome unknown exception
        var unknownId = Guid.NewGuid();
        client.NextException = new PeriodCloseOutcomeUnknownException(unknownId, "Outcome unknown");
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
        Assert.False(viewModel.SoftClosePeriodCommand.CanExecute(null));
        Assert.False(viewModel.HardClosePeriodCommand.CanExecute(null));
        Assert.False(viewModel.ReopenPeriodCommand.CanExecute(null));
        Assert.False(viewModel.ExecuteYearEndCloseCommand.CanExecute(null));

        var callsBefore = client.GetWorkspaceCalls;
        await viewModel.LoadWorkspaceAsync(token);
        Assert.Equal(callsBefore, client.GetWorkspaceCalls);

        gate.SetResult();
        await inFlight;
        Assert.False(viewModel.IsBusy);
        Assert.True(viewModel.LoadWorkspaceCommand.CanExecute(null));
    }

    [Fact]
    public void MainWindowNavigationRespectsClosingViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var mainViewModel = new MainWindowViewModel(
            new ServerHealthClient(http),
            new LocalizationService("en-US"));

        Assert.False(mainViewModel.CanViewPeriodClose);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                51,
                "sales-clerk",
                "Sales Clerk",
                [PermissionKeys.SalesDocumentsView]));

        Assert.False(mainViewModel.CanViewPeriodClose);
        mainViewModel.NavigateCommand.Execute("PeriodClose");
        Assert.Equal("Home", mainViewModel.SelectedDestination);

        mainViewModel.ApplyAuthenticatedUser(
            new AuthenticatedUserResponse(
                52,
                "controller",
                "Financial Controller",
                [PermissionKeys.ClosingView]));

        Assert.True(mainViewModel.CanViewPeriodClose);
        mainViewModel.NavigateCommand.Execute("PeriodClose");
        Assert.Equal("PeriodClose", mainViewModel.SelectedDestination);
    }

    private static ClosingWorkspaceSummaryResponse CreateWorkspaceSummary(bool hasActiveYearEnd)
    {
        var activeRun = hasActiveYearEnd ? CreateYearEndCloseRunResponse(701, "Completed") : null;
        return new ClosingWorkspaceSummaryResponse(
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 12, 31),
            FiscalYearStatus: hasActiveYearEnd ? "Closed" : "Open",
            ClosedAtUtc: hasActiveYearEnd ? DateTime.UtcNow : null,
            ClosedByUserId: hasActiveYearEnd ? 1 : null,
            AllowSoftClose: true,
            HasActiveYearEndClose: hasActiveYearEnd,
            ActiveYearEndClose: activeRun,
            Periods:
            [
                new ClosingPeriodOverviewItemResponse(
                    PeriodId: 10,
                    PeriodNumber: 1,
                    PeriodName: "January 2026",
                    StartDate: new DateOnly(2026, 1, 1),
                    EndDate: new DateOnly(2026, 1, 31),
                    Status: "Open",
                    LockedAtUtc: null,
                    LockedByUserId: null,
                    LockReason: null,
                    LatestCloseRunId: null,
                    LatestCloseMode: null,
                    LatestCloseStatus: null,
                    RowVersion: RowVersion),
                new ClosingPeriodOverviewItemResponse(
                    PeriodId: 11,
                    PeriodNumber: 2,
                    PeriodName: "February 2026",
                    StartDate: new DateOnly(2026, 2, 1),
                    EndDate: new DateOnly(2026, 2, 28),
                    Status: "SoftClosed",
                    LockedAtUtc: null,
                    LockedByUserId: null,
                    LockReason: "Preliminary close",
                    LatestCloseRunId: 501,
                    LatestCloseMode: "SoftClose",
                    LatestCloseStatus: "Completed",
                    RowVersion: RowVersion)
            ],
            RecentCloseRuns: [CreatePeriodCloseRunResponse(501, 11, "SoftClose", "Completed")],
            YearEndCloseRuns: activeRun is null ? [] : [activeRun]);
    }

    private static PeriodCloseChecklistResponse CreateChecklistResponse(int blockingCount, int warningCount) =>
        new(
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            FiscalYearStatus: "Open",
            IsFiscalYearClosed: false,
            AccountingPeriodId: 10,
            PeriodNumber: 1,
            PeriodName: "January 2026",
            PeriodStartDate: new DateOnly(2026, 1, 1),
            PeriodEndDate: new DateOnly(2026, 1, 31),
            PeriodStatus: "Open",
            AllowSoftClose: true,
            CanSoftClose: true,
            CanHardClose: blockingCount == 0,
            BlockingCount: blockingCount,
            WarningCount: warningCount,
            Items:
            [
                new PeriodCloseChecklistItemResponse(
                    Category: "GeneralLedger",
                    Code: "UNPOSTED_JOURNALS",
                    Name: "Unposted Journal Entries",
                    IsMandatoryBlocker: true,
                    VarianceAmount: 0m,
                    OpenExceptionCount: blockingCount,
                    IsCompleted: blockingCount == 0,
                    Status: blockingCount == 0 ? "Passed" : "Blocked",
                    Summary: "1 draft journal entry pending."),
                new PeriodCloseChecklistItemResponse(
                    Category: "Treasury",
                    Code: "UNRECONCILED_BANK_LINES",
                    Name: "Unreconciled Bank Statement Lines",
                    IsMandatoryBlocker: false,
                    VarianceAmount: 125.000m,
                    OpenExceptionCount: warningCount,
                    IsCompleted: false,
                    Status: "Warning",
                    Summary: "2 bank lines awaiting matching.")
            ]);

    private static PeriodCloseRunResponse CreatePeriodCloseRunResponse(
        long id,
        long periodId,
        string mode,
        string status,
        Guid? commandId = null) =>
        new(
            Id: id,
            CompanyId: 1,
            FiscalYearId: 2026,
            AccountingPeriodId: periodId,
            Mode: mode,
            Status: status,
            CommandId: commandId ?? Guid.NewGuid(),
            BlockingCount: 0,
            WarningCount: 0,
            InitiatedByUserId: 1,
            InitiatedAtUtc: DateTimeOffset.UtcNow,
            CompletedByUserId: 1,
            CompletedAtUtc: DateTimeOffset.UtcNow,
            ReopenedByUserId: null,
            ReopenedAtUtc: null,
            ReopenReason: null,
            ReopenWorkflowRequestId: null,
            Notes: "Period close run",
            RowVersion: RowVersion,
            Items: []);

    private static YearEndCloseRunResponse CreateYearEndCloseRunResponse(long id, string status) =>
        new(
            Id: id,
            CompanyId: 1,
            FiscalYearId: 2026,
            RetainedEarningsAccountId: 3100,
            ClosingJournalEntryId: 9001,
            ClosingJournalNo: "JV-2026-0999",
            ReversalJournalEntryId: status == "Reversed" ? 9002 : null,
            ReversalJournalNo: status == "Reversed" ? "JV-2026-1000" : null,
            Status: status,
            NetIncome: 4250.500m,
            TotalDebit: 15000.000m,
            TotalCredit: 15000.000m,
            SnapshotSha256: "sha256-abcdef0123456789",
            CommandId: Guid.NewGuid(),
            ClosedByUserId: 1,
            ClosedAtUtc: DateTimeOffset.UtcNow,
            ReversedByUserId: status == "Reversed" ? 1 : null,
            ReversedAtUtc: status == "Reversed" ? DateTimeOffset.UtcNow : null,
            ReversalReason: status == "Reversed" ? "Post-audit adjustment" : null,
            OpeningBalanceAccountCount: 2,
            RowVersion: RowVersion);

    private static OpeningBalanceSnapshotResponse CreateOpeningBalanceSnapshotResponse(long runId) =>
        new(
            YearEndCloseRunId: runId,
            FiscalYearId: 2026,
            SnapshotSha256: "sha256-abcdef0123456789",
            TotalOpeningDebit: 15000.000m,
            TotalOpeningCredit: 15000.000m,
            AccountCount: 2,
            Lines:
            [
                new OpeningBalanceSnapshotLineResponse(1, 1100, "1100", "Cash on Hand", "Asset", 15000.000m, 0.000m),
                new OpeningBalanceSnapshotLineResponse(2, 3100, "3100", "Retained Earnings", "Equity", 0.000m, 15000.000m)
            ]);

    private static PeriodCloseAuditEvidenceResponse CreateEvidenceResponse(long id, long? yearEndCloseRunId) =>
        new(
            Id: id,
            PeriodCloseRunId: null,
            YearEndCloseRunId: yearEndCloseRunId,
            EvidenceType: "OpeningBalanceSnapshot",
            Summary: "Immutable opening balance snapshot captured.",
            ContentSha256: "sha256-abcdef0123456789",
            PayloadJson: "{}",
            CapturedByUserId: 1,
            CapturedAtUtc: DateTimeOffset.UtcNow);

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

    private sealed class RecordingPeriodCloseApiClient : IPeriodCloseApiClient
    {
        public ClosingWorkspaceSummaryResponse Workspace { get; set; } = CreateWorkspaceSummary(hasActiveYearEnd: false);
        public PeriodCloseChecklistResponse Checklist { get; set; } = CreateChecklistResponse(blockingCount: 0, warningCount: 0);
        public OpeningBalanceSnapshotResponse Snapshot { get; set; } = CreateOpeningBalanceSnapshotResponse(701);
        public IReadOnlyList<PeriodCloseAuditEvidenceResponse> Evidence { get; set; } = [];
        public Exception? NextException { get; set; }
        public TaskCompletionSource? BlockingGate { get; set; }

        public int GetWorkspaceCalls { get; private set; }
        public int EvaluateChecklistCalls { get; private set; }
        public int SoftCloseCalls { get; private set; }
        public int HardCloseCalls { get; private set; }
        public int ReopenCalls { get; private set; }
        public int ExecuteYearEndCalls { get; private set; }
        public int ReverseYearEndCalls { get; private set; }

        public SoftClosePeriodRequest? LastSoftCloseRequest { get; private set; }
        public HardClosePeriodRequest? LastHardCloseRequest { get; private set; }
        public ReopenPeriodRequest? LastReopenRequest { get; private set; }
        public ExecuteYearEndCloseRequest? LastExecuteYearEndRequest { get; private set; }
        public ReverseYearEndCloseRequest? LastReverseYearEndRequest { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public async Task<ClosingWorkspaceSummaryResponse> GetWorkspaceAsync(
            long fiscalYearId,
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

        public Task<PeriodCloseChecklistResponse> EvaluateChecklistAsync(
            long periodId,
            CancellationToken cancellationToken = default)
        {
            EvaluateChecklistCalls++;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Checklist);
        }

        public Task<IReadOnlyList<PeriodCloseRunResponse>> GetPeriodRunsAsync(
            long periodId,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult<IReadOnlyList<PeriodCloseRunResponse>>(Workspace.RecentCloseRuns);
        }

        public Task<IReadOnlyList<YearEndCloseRunResponse>> GetYearEndRunsAsync(
            long? fiscalYearId = null,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult<IReadOnlyList<YearEndCloseRunResponse>>(Workspace.YearEndCloseRuns);
        }

        public Task<OpeningBalanceSnapshotResponse> GetOpeningBalanceSnapshotAsync(
            long yearEndCloseRunId,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Snapshot);
        }

        public Task<IReadOnlyList<PeriodCloseAuditEvidenceResponse>> GetYearEndEvidenceAsync(
            long yearEndCloseRunId,
            CancellationToken cancellationToken = default)
        {
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(Evidence);
        }

        public Task<PeriodCloseRunResponse> SoftClosePeriodAsync(
            long periodId,
            SoftClosePeriodRequest request,
            CancellationToken cancellationToken = default)
        {
            SoftCloseCalls++;
            LastSoftCloseRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePeriodCloseRunResponse(510, periodId, "SoftClose", "Completed", request.CommandId));
        }

        public Task<PeriodCloseRunResponse> HardClosePeriodAsync(
            long periodId,
            HardClosePeriodRequest request,
            CancellationToken cancellationToken = default)
        {
            HardCloseCalls++;
            LastHardCloseRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePeriodCloseRunResponse(511, periodId, "HardClose", "Completed", request.CommandId));
        }

        public Task<PeriodCloseRunResponse> ReopenPeriodAsync(
            long periodId,
            ReopenPeriodRequest request,
            CancellationToken cancellationToken = default)
        {
            ReopenCalls++;
            LastReopenRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreatePeriodCloseRunResponse(512, periodId, "HardClose", "Reopened", request.CommandId));
        }

        public Task<YearEndCloseRunResponse> ExecuteYearEndCloseAsync(
            ExecuteYearEndCloseRequest request,
            CancellationToken cancellationToken = default)
        {
            ExecuteYearEndCalls++;
            LastExecuteYearEndRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreateYearEndCloseRunResponse(701, "Completed"));
        }

        public Task<YearEndCloseRunResponse> ReverseYearEndCloseAsync(
            long yearEndCloseRunId,
            ReverseYearEndCloseRequest request,
            CancellationToken cancellationToken = default)
        {
            ReverseYearEndCalls++;
            LastReverseYearEndRequest = request;
            if (NextException is not null)
            {
                throw NextException;
            }

            return Task.FromResult(CreateYearEndCloseRunResponse(yearEndCloseRunId, "Reversed"));
        }
    }
}
