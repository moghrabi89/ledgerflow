using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FiscalPeriods;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PeriodCloseEndpointsTests
{
    [Fact]
    public async Task ClosingRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PeriodCloseTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        var unauthenticatedResponses = new List<HttpResponseMessage>
        {
            await anonymous.GetAsync("/api/v1/closing/workspace?fiscalYearId=1", cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/periods/1/checklist", cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/periods/1/runs", cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/runs/1/evidence", cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/closing/periods/1/soft-close",
                new SoftClosePeriodRequest(Guid.NewGuid(), "Soft close"),
                cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/closing/periods/1/hard-close",
                new HardClosePeriodRequest(Guid.NewGuid(), "Hard close"),
                cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/closing/periods/1/reopen",
                new ReopenPeriodRequest(Guid.NewGuid(), "Audit adjustment required"),
                cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/year-end/runs?fiscalYearId=1", cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/year-end/runs/1/opening-snapshot", cancellationToken),
            await anonymous.GetAsync("/api/v1/closing/year-end/runs/1/evidence", cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/closing/year-end/close",
                new ExecuteYearEndCloseRequest(Guid.NewGuid(), 1, 3100, "Year-end close"),
                cancellationToken),
            await anonymous.PostAsJsonAsync(
                "/api/v1/closing/year-end/runs/1/reverse",
                new ReverseYearEndCloseRequest(Guid.NewGuid(), "Reverse year-end close"),
                cancellationToken)
        };

        try
        {
            Assert.Equal(12, unauthenticatedResponses.Count);
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/closing/workspace?fiscalYearId=1", cancellationToken),
            await accountant.GetAsync("/api/v1/closing/periods/1/checklist", cancellationToken),
            await accountant.GetAsync("/api/v1/closing/periods/1/runs", cancellationToken),
            await accountant.GetAsync("/api/v1/closing/runs/1/evidence", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/closing/periods/1/soft-close",
                new SoftClosePeriodRequest(Guid.NewGuid(), "Soft close"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/closing/periods/1/hard-close",
                new HardClosePeriodRequest(Guid.NewGuid(), "Hard close"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/closing/periods/1/reopen",
                new ReopenPeriodRequest(Guid.NewGuid(), "Audit adjustment required"),
                cancellationToken),
            await accountant.GetAsync("/api/v1/closing/year-end/runs?fiscalYearId=1", cancellationToken),
            await accountant.GetAsync("/api/v1/closing/year-end/runs/1/opening-snapshot", cancellationToken),
            await accountant.GetAsync("/api/v1/closing/year-end/runs/1/evidence", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/closing/year-end/close",
                new ExecuteYearEndCloseRequest(Guid.NewGuid(), 1, 3100, "Year-end close"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/closing/year-end/runs/1/reverse",
                new ReverseYearEndCloseRequest(Guid.NewGuid(), "Reverse year-end close"),
                cancellationToken)
        };

        try
        {
            Assert.Equal(12, forbidden.Count);
            Assert.All(forbidden, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbidden)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksMutatingClosingRoutesWith503WhileKeepingReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PeriodCloseTestWebApplicationFactory(maintenanceModeEnabled: true);
        using var admin = await AuthenticatedAsync(factory, "closing-admin", "Closing-Admin-2026!", cancellationToken);

        var blockedWrites = new List<HttpResponseMessage>
        {
            await admin.PostAsJsonAsync(
                "/api/v1/closing/periods/1/soft-close",
                new SoftClosePeriodRequest(Guid.NewGuid(), "Blocked soft close"),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/closing/periods/1/hard-close",
                new HardClosePeriodRequest(Guid.NewGuid(), "Blocked hard close"),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/closing/periods/1/reopen",
                new ReopenPeriodRequest(Guid.NewGuid(), "Blocked reopen reason"),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/closing/year-end/close",
                new ExecuteYearEndCloseRequest(Guid.NewGuid(), 1, 3100, "Blocked year-end close"),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/closing/year-end/runs/1/reverse",
                new ReverseYearEndCloseRequest(Guid.NewGuid(), "Blocked reversal"),
                cancellationToken)
        };

        try
        {
            Assert.Equal(5, blockedWrites.Count);
            foreach (var response in blockedWrites)
            {
                await AssertProblemAsync(
                    response,
                    HttpStatusCode.ServiceUnavailable,
                    "MAINTENANCE_MODE_ACTIVE",
                    cancellationToken);
            }
        }
        finally
        {
            foreach (var response in blockedWrites)
            {
                response.Dispose();
            }
        }

        using (var workspace = await admin.GetAsync("/api/v1/closing/workspace?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);
        }

        using (var checklist = await admin.GetAsync("/api/v1/closing/periods/1/checklist", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, checklist.StatusCode);
        }

        using (var yearEndRuns = await admin.GetAsync("/api/v1/closing/year-end/runs?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, yearEndRuns.StatusCode);
        }
    }

    [Fact]
    public async Task EndToEndPeriodAndYearEndClosingWorkflowAndProblemDetailsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PeriodCloseTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "closing-admin", "Closing-Admin-2026!", cancellationToken);

        // 400 when fiscalYearId is missing
        using (var missingFy = await admin.GetAsync("/api/v1/closing/workspace", cancellationToken))
        {
            await AssertProblemAsync(
                missingFy,
                HttpStatusCode.BadRequest,
                PeriodCloseService.InvalidCommandErrorCode,
                cancellationToken);
        }

        // 404 when fiscalYearId does not exist
        using (var unknownFy = await admin.GetAsync("/api/v1/closing/workspace?fiscalYearId=999", cancellationToken))
        {
            await AssertProblemAsync(
                unknownFy,
                HttpStatusCode.NotFound,
                PeriodCloseService.ResourceNotFoundErrorCode,
                cancellationToken);
        }

        // 1. GET workspace
        using (var workspaceResp = await admin.GetAsync("/api/v1/closing/workspace?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, workspaceResp.StatusCode);
            var workspace = await workspaceResp.Content.ReadFromJsonAsync<ClosingWorkspaceSummaryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(workspace);
            Assert.Equal(1, workspace.FiscalYearId);
            Assert.Equal("FY2026", workspace.FiscalYearCode);
            Assert.Single(workspace.Periods);
            Assert.False(workspace.HasActiveYearEndClose);
        }

        // 2. GET live checklist
        using (var checklistResp = await admin.GetAsync("/api/v1/closing/periods/1/checklist", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, checklistResp.StatusCode);
            var checklist = await checklistResp.Content.ReadFromJsonAsync<PeriodCloseChecklistResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(checklist);
            Assert.True(checklist.CanSoftClose);
            Assert.True(checklist.CanHardClose);
            Assert.Equal(0, checklist.BlockingCount);
            Assert.NotEmpty(checklist.Items);
        }

        // 3. POST soft-close
        PeriodCloseRunResponse softCloseRun;
        using (var softResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/soft-close",
                   new SoftClosePeriodRequest(Guid.NewGuid(), "Month-end soft close"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, softResp.StatusCode);
            softCloseRun = await softResp.Content.ReadFromJsonAsync<PeriodCloseRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Soft-close response was empty.");
        }

        Assert.Equal("SoftClose", softCloseRun.Mode);
        Assert.Equal("Completed", softCloseRun.Status);

        // 4. POST hard-close
        PeriodCloseRunResponse hardCloseRun;
        using (var hardResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/hard-close",
                   new HardClosePeriodRequest(Guid.NewGuid(), "Month-end hard close"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, hardResp.StatusCode);
            hardCloseRun = await hardResp.Content.ReadFromJsonAsync<PeriodCloseRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Hard-close response was empty.");
        }

        Assert.Equal("HardClose", hardCloseRun.Mode);
        Assert.Equal("Completed", hardCloseRun.Status);

        // 5. GET period close runs and evidence
        using (var runsResp = await admin.GetAsync("/api/v1/closing/periods/1/runs", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, runsResp.StatusCode);
            var runs = await runsResp.Content.ReadFromJsonAsync<PeriodCloseRunResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(runs);
            Assert.Equal(2, runs.Length);
        }

        using (var evidenceResp = await admin.GetAsync($"/api/v1/closing/runs/{hardCloseRun.Id}/evidence", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, evidenceResp.StatusCode);
            var evidence = await evidenceResp.Content.ReadFromJsonAsync<PeriodCloseAuditEvidenceResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(evidence);
            Assert.NotEmpty(evidence);
            Assert.All(evidence, item => Assert.Equal(hardCloseRun.Id, item.PeriodCloseRunId));
        }

        // 6. POST reopen validation: short reason -> 400, missing approval -> 409, approved -> 200
        using (var shortReasonResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/reopen",
                   new ReopenPeriodRequest(Guid.NewGuid(), "short"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                shortReasonResp,
                HttpStatusCode.BadRequest,
                PeriodCloseRules.ReopenReasonRequiredErrorCode,
                cancellationToken);
        }

        using (var noApprovalResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/reopen",
                   new ReopenPeriodRequest(Guid.NewGuid(), "Auditor requested late accrual adjustment"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                noApprovalResp,
                HttpStatusCode.Conflict,
                PeriodCloseRules.ReopenApprovalRequiredErrorCode,
                cancellationToken);
        }

        using (var approvedReopenResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/reopen",
                   new ReopenPeriodRequest(Guid.NewGuid(), "Auditor requested late accrual adjustment", WorkflowApprovalRequestId: 777),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, approvedReopenResp.StatusCode);
            var reopened = await approvedReopenResp.Content.ReadFromJsonAsync<PeriodCloseRunResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reopened);
            Assert.Equal("Reopened", reopened.Status);
            Assert.Equal(777, reopened.ReopenWorkflowRequestId);
        }

        // Year-end close while period is Open -> 409 CLOSE_YEAR_END_NOT_ELIGIBLE
        using (var notEligibleResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/year-end/close",
                   new ExecuteYearEndCloseRequest(Guid.NewGuid(), 1, 3100, "Too early"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                notEligibleResp,
                HttpStatusCode.Conflict,
                PeriodCloseRules.YearEndEligibilityErrorCode,
                cancellationToken);
        }

        // Re-hard-close period 1 so year-end close is eligible
        using (var recloseResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/periods/1/hard-close",
                   new HardClosePeriodRequest(Guid.NewGuid(), "Final hard close after adjustment"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, recloseResp.StatusCode);
        }

        // 7. POST year-end/close
        YearEndCloseRunResponse yearEndRun;
        using (var yeResp = await admin.PostAsJsonAsync(
                   "/api/v1/closing/year-end/close",
                   new ExecuteYearEndCloseRequest(Guid.NewGuid(), 1, 3100, "FY2026 year-end close"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, yeResp.StatusCode);
            yearEndRun = await yeResp.Content.ReadFromJsonAsync<YearEndCloseRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Year-end close response was empty.");
        }

        Assert.Equal("Completed", yearEndRun.Status);
        Assert.Equal(1500.000m, yearEndRun.NetIncome);
        Assert.Equal("YEC-2026-0001", yearEndRun.ClosingJournalNo);

        // 8. GET year-end runs, opening-snapshot, and evidence
        using (var yeListResp = await admin.GetAsync("/api/v1/closing/year-end/runs?fiscalYearId=1", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, yeListResp.StatusCode);
            var list = await yeListResp.Content.ReadFromJsonAsync<YearEndCloseRunResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(list);
            Assert.Single(list);
        }

        using (var snapshotResp = await admin.GetAsync($"/api/v1/closing/year-end/runs/{yearEndRun.Id}/opening-snapshot", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, snapshotResp.StatusCode);
            var snapshot = await snapshotResp.Content.ReadFromJsonAsync<OpeningBalanceSnapshotResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(snapshot);
            Assert.Equal(yearEndRun.Id, snapshot.YearEndCloseRunId);
            Assert.Equal(snapshot.TotalOpeningDebit, snapshot.TotalOpeningCredit);
            Assert.Equal(2, snapshot.AccountCount);
        }

        using (var yeEvidenceResp = await admin.GetAsync($"/api/v1/closing/year-end/runs/{yearEndRun.Id}/evidence", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, yeEvidenceResp.StatusCode);
            var evidence = await yeEvidenceResp.Content.ReadFromJsonAsync<PeriodCloseAuditEvidenceResponse[]>(cancellationToken: cancellationToken);
            Assert.NotNull(evidence);
            Assert.NotEmpty(evidence);
            Assert.All(evidence, item => Assert.Equal(yearEndRun.Id, item.YearEndCloseRunId));
        }

        // 9. POST year-end/runs/{id}/reverse
        using (var reverseResp = await admin.PostAsJsonAsync(
                   $"/api/v1/closing/year-end/runs/{yearEndRun.Id}/reverse",
                   new ReverseYearEndCloseRequest(Guid.NewGuid(), "External audit adjustment required"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reverseResp.StatusCode);
            var reversed = await reverseResp.Content.ReadFromJsonAsync<YearEndCloseRunResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversed);
            Assert.Equal("Reversed", reversed.Status);
            Assert.Equal("External audit adjustment required", reversed.ReversalReason);
            Assert.NotNull(reversed.ReversalJournalEntryId);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllPeriodClosingRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PeriodCloseTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        string[] expectedPaths =
        [
            "/api/v1/closing/workspace",
            "/api/v1/closing/periods/{periodId}/checklist",
            "/api/v1/closing/periods/{periodId}/runs",
            "/api/v1/closing/runs/{runId}/evidence",
            "/api/v1/closing/periods/{periodId}/soft-close",
            "/api/v1/closing/periods/{periodId}/hard-close",
            "/api/v1/closing/periods/{periodId}/reopen",
            "/api/v1/closing/year-end/runs",
            "/api/v1/closing/year-end/runs/{yearEndCloseRunId}/opening-snapshot",
            "/api/v1/closing/year-end/runs/{yearEndCloseRunId}/evidence",
            "/api/v1/closing/year-end/close",
            "/api/v1/closing/year-end/runs/{yearEndCloseRunId}/reverse"
        ];

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing path '{path}'.");
        }
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        PeriodCloseTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "closing-integration-test"),
            cancellationToken);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var payload = await login.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", payload.AccessToken);
        return client;
    }

    private static async Task AssertProblemAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCode,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        Assert.Equal(expectedCode, document.RootElement.GetProperty("code").GetString());
    }

    private sealed class PeriodCloseTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public PeriodCloseTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new ClosingTestSecurityIdentityStore(Store, passwordHasher);
        }

        public ClosingTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryPeriodCloseStore ClosingStore { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            if (_enableOpenApi)
            {
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["OpenApi:Enabled"] = "true"
                    });
                });
            }

            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<IPeriodCloseStore>();
                services.AddSingleton<IPeriodCloseStore>(ClosingStore);
                services.RemoveAll<IPeriodCloseService>();
                services.AddScoped<IPeriodCloseService>(sp =>
                    new PeriodCloseService(ClosingStore, workflowApprovalGate: null, sp.GetService<TimeProvider>()));

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class ClosingTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public ClosingTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [601] = new(
                    601,
                    1,
                    "closing-admin",
                    "Period Closing Administrator",
                    passwordHasher.HashPassword("Closing-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.ClosingView,
                        PermissionKeys.ClosingManage,
                        PermissionKeys.ClosingReopen,
                        PermissionKeys.ClosingYearEnd
                    ])
            };
        }

        public Task<SecurityUser?> FindByUsernameAsync(string username, CancellationToken cancellationToken)
        {
            var local = _users.Values.SingleOrDefault(
                user => string.Equals(user.Username, username, StringComparison.Ordinal));
            return local is not null
                ? Task.FromResult<SecurityUser?>(local)
                : _inner.FindByUsernameAsync(username, cancellationToken);
        }

        public Task<SecurityUser?> FindByIdAsync(long userId, CancellationToken cancellationToken) =>
            _users.TryGetValue(userId, out var user)
                ? Task.FromResult<SecurityUser?>(user)
                : _inner.FindByIdAsync(userId, cancellationToken);

        public Task<AuthenticationFailureState> RecordFailedLoginAsync(
            long userId,
            int maxFailedAccessAttempts,
            TimeSpan lockoutDuration,
            DateTime nowUtc,
            CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.FromResult(new AuthenticationFailureState(1, null, false))
                : _inner.RecordFailedLoginAsync(userId, maxFailedAccessAttempts, lockoutDuration, nowUtc, cancellationToken);

        public Task RecordSuccessfulLoginAsync(long userId, DateTime nowUtc, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.RecordSuccessfulLoginAsync(userId, nowUtc, cancellationToken);

        public Task UpdatePasswordHashAsync(long userId, string passwordHash, CancellationToken cancellationToken) =>
            _users.ContainsKey(userId)
                ? Task.CompletedTask
                : _inner.UpdatePasswordHashAsync(userId, passwordHash, cancellationToken);

        public Task WriteSecurityAuditAsync(SecurityAuditEntry auditEntry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(auditEntry, cancellationToken);
    }

    private sealed class InMemoryPeriodCloseStore : IPeriodCloseStore
    {
        private readonly object _gate = new();
        private readonly List<PeriodCloseRunSummary> _periodRuns = [];
        private readonly List<YearEndCloseRunSummary> _yearEndRuns = [];
        private readonly List<PeriodCloseEvidenceView> _evidence = [];
        private readonly Dictionary<long, OpeningBalanceSnapshotView> _snapshots = [];
        private AccountingPeriodStatus _periodStatus = AccountingPeriodStatus.Open;
        private FiscalYearStatus _fiscalYearStatus = FiscalYearStatus.Open;
        private DateTime? _fiscalYearClosedAtUtc;
        private long? _fiscalYearClosedByUserId;
        private long _nextPeriodRunId = 100;
        private long _nextYearEndRunId = 200;
        private long _nextEvidenceId = 300;
        private long _rowVersionCounter = 1;

        public Task<PeriodCloseChecklistResult> EvaluateChecklistAsync(
            long companyId,
            EvaluatePeriodCloseChecklistQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1 || query.AccountingPeriodId != 1)
                {
                    throw new PeriodCloseDomainException(
                        PeriodCloseService.ResourceNotFoundErrorCode,
                        $"Accounting period {query.AccountingPeriodId} was not found.");
                }

                var items = new List<PeriodCloseChecklistItemView>
                {
                    new(
                        CloseChecklistCategory.TrialBalance,
                        "TB_BALANCED",
                        "Trial Balance Parity",
                        true,
                        0m,
                        0,
                        true,
                        CloseChecklistItemStatus.Passed,
                        "Trial balance is in balance.")
                };

                return Task.FromResult(new PeriodCloseChecklistResult(
                    FiscalYearId: 1,
                    FiscalYearCode: "FY2026",
                    FiscalYearStatus: _fiscalYearStatus,
                    IsFiscalYearClosed: _fiscalYearStatus == FiscalYearStatus.Closed,
                    AccountingPeriodId: 1,
                    PeriodNumber: 1,
                    PeriodName: "Period 1",
                    PeriodStartDate: new DateOnly(2026, 1, 1),
                    PeriodEndDate: new DateOnly(2026, 12, 31),
                    PeriodStatus: _periodStatus,
                    AllowSoftClose: true,
                    CanSoftClose: true,
                    CanHardClose: true,
                    BlockingCount: 0,
                    WarningCount: 0,
                    Items: items));
            }
        }

        public Task<ClosingWorkspaceSummary?> GetWorkspaceSummaryAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1 || fiscalYearId != 1)
                {
                    return Task.FromResult<ClosingWorkspaceSummary?>(null);
                }

                var latestRun = _periodRuns.LastOrDefault();
                var activeYearEnd = _yearEndRuns.LastOrDefault(r => r.Status == YearEndCloseStatus.Completed);

                var summary = new ClosingWorkspaceSummary(
                    FiscalYearId: 1,
                    FiscalYearCode: "FY2026",
                    StartDate: new DateOnly(2026, 1, 1),
                    EndDate: new DateOnly(2026, 12, 31),
                    FiscalYearStatus: _fiscalYearStatus,
                    ClosedAtUtc: _fiscalYearClosedAtUtc,
                    ClosedByUserId: _fiscalYearClosedByUserId,
                    AllowSoftClose: true,
                    HasActiveYearEndClose: activeYearEnd is not null,
                    ActiveYearEndClose: activeYearEnd,
                    Periods:
                    [
                        new ClosingPeriodOverviewItem(
                            PeriodId: 1,
                            PeriodNumber: 1,
                            PeriodName: "Period 1",
                            StartDate: new DateOnly(2026, 1, 1),
                            EndDate: new DateOnly(2026, 12, 31),
                            Status: _periodStatus,
                            LockedAtUtc: null,
                            LockedByUserId: null,
                            LockReason: null,
                            LatestCloseRunId: latestRun?.Id,
                            LatestCloseMode: latestRun?.Mode,
                            LatestCloseStatus: latestRun?.Status,
                            RowVersion: NextRowVersionString())
                    ],
                    RecentCloseRuns: _periodRuns.ToArray(),
                    YearEndCloseRuns: _yearEndRuns.ToArray());

                return Task.FromResult<ClosingWorkspaceSummary?>(summary);
            }
        }

        public Task<IReadOnlyList<PeriodCloseRunSummary>> ListPeriodCloseRunsAsync(
            long companyId,
            long? fiscalYearId,
            long? accountingPeriodId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PeriodCloseRunSummary> result = _periodRuns
                    .Where(run =>
                        run.CompanyId == companyId &&
                        (!fiscalYearId.HasValue || run.FiscalYearId == fiscalYearId.Value) &&
                        (!accountingPeriodId.HasValue || run.AccountingPeriodId == accountingPeriodId.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PeriodCloseRunSummary?> GetPeriodCloseRunAsync(
            long companyId,
            long periodCloseRunId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _periodRuns.SingleOrDefault(run => run.CompanyId == companyId && run.Id == periodCloseRunId));
            }
        }

        public Task<IReadOnlyList<YearEndCloseRunSummary>> ListYearEndCloseRunsAsync(
            long companyId,
            long? fiscalYearId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<YearEndCloseRunSummary> result = _yearEndRuns
                    .Where(run =>
                        run.CompanyId == companyId &&
                        (!fiscalYearId.HasValue || run.FiscalYearId == fiscalYearId.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<OpeningBalanceSnapshotView?> GetOpeningBalanceSnapshotAsync(
            long companyId,
            long yearEndCloseRunId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1)
                {
                    return Task.FromResult<OpeningBalanceSnapshotView?>(null);
                }

                return Task.FromResult(_snapshots.GetValueOrDefault(yearEndCloseRunId));
            }
        }

        public Task<IReadOnlyList<PeriodCloseEvidenceView>> ListAuditEvidenceAsync(
            long companyId,
            long? periodCloseRunId,
            long? yearEndCloseRunId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PeriodCloseEvidenceView> result = _evidence
                    .Where(item =>
                        (!periodCloseRunId.HasValue || item.PeriodCloseRunId == periodCloseRunId.Value) &&
                        (!yearEndCloseRunId.HasValue || item.YearEndCloseRunId == yearEndCloseRunId.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PeriodReopenContext?> GetPeriodReopenContextAsync(
            long companyId,
            long accountingPeriodId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1 || accountingPeriodId != 1)
                {
                    return Task.FromResult<PeriodReopenContext?>(null);
                }

                return Task.FromResult<PeriodReopenContext?>(new PeriodReopenContext(
                    FiscalYearId: 1,
                    AccountingPeriodId: 1,
                    PeriodNumber: 1,
                    Status: _periodStatus,
                    RowVersion: BitConverter.GetBytes(_rowVersionCounter)));
            }
        }

        public Task<PeriodCloseRunSummary> SoftClosePeriodAsync(
            long companyId,
            SoftClosePeriodCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                EnsurePeriodExists(companyId, command.AccountingPeriodId);
                PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                    TargetPeriodId: 1,
                    TargetMode: PeriodCloseMode.SoftClose,
                    AllowSoftClose: true,
                    ChecklistEvaluation: new CloseChecklistEvaluationResult(true, true, 0, 0, []),
                    FiscalYearPeriods: [CurrentPeriodSnapshot()]));

                _periodStatus = AccountingPeriodStatus.SoftClosed;
                var run = CreatePeriodRun(PeriodCloseMode.SoftClose, PeriodCloseRunStatus.Completed, command.CommandId, userId, occurredAtUtc, command.Notes);
                _periodRuns.Add(run);
                AddEvidence(run.Id, null, CloseEvidenceType.ChecklistSummary, "Soft close checklist evidence", userId, occurredAtUtc);
                return Task.FromResult(run);
            }
        }

        public Task<PeriodCloseRunSummary> HardClosePeriodAsync(
            long companyId,
            HardClosePeriodCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                EnsurePeriodExists(companyId, command.AccountingPeriodId);
                PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                    TargetPeriodId: 1,
                    TargetMode: PeriodCloseMode.HardClose,
                    AllowSoftClose: true,
                    ChecklistEvaluation: new CloseChecklistEvaluationResult(true, true, 0, 0, []),
                    FiscalYearPeriods: [CurrentPeriodSnapshot()]));

                _periodStatus = AccountingPeriodStatus.Locked;
                var run = CreatePeriodRun(PeriodCloseMode.HardClose, PeriodCloseRunStatus.Completed, command.CommandId, userId, occurredAtUtc, command.Notes);
                _periodRuns.Add(run);
                AddEvidence(run.Id, null, CloseEvidenceType.ChecklistSummary, "Hard close checklist evidence", userId, occurredAtUtc);
                return Task.FromResult(run);
            }
        }

        public Task<PeriodCloseRunSummary> ReopenPeriodAsync(
            long companyId,
            ReopenPeriodCommand command,
            bool hasApprovedReopenWorkflow,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            byte[]? expectedRowVersion = null)
        {
            lock (_gate)
            {
                EnsurePeriodExists(companyId, command.AccountingPeriodId);
                var approved = hasApprovedReopenWorkflow || resolvedWorkflowRequestId.HasValue;
                PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                    TargetPeriodId: 1,
                    ReopenReason: command.Reason,
                    HasApprovedReopenWorkflow: approved,
                    FiscalYearPeriods: [CurrentPeriodSnapshot()]));

                _periodStatus = AccountingPeriodStatus.Open;
                var run = new PeriodCloseRunSummary(
                    Id: ++_nextPeriodRunId,
                    CompanyId: companyId,
                    FiscalYearId: 1,
                    AccountingPeriodId: 1,
                    Mode: PeriodCloseMode.HardClose,
                    Status: PeriodCloseRunStatus.Reopened,
                    CommandId: command.CommandId,
                    BlockingCount: 0,
                    WarningCount: 0,
                    InitiatedByUserId: userId,
                    InitiatedAtUtc: occurredAtUtc,
                    CompletedByUserId: null,
                    CompletedAtUtc: null,
                    ReopenedByUserId: userId,
                    ReopenedAtUtc: occurredAtUtc,
                    ReopenReason: command.Reason.Trim(),
                    ReopenWorkflowRequestId: resolvedWorkflowRequestId,
                    Notes: null,
                    RowVersion: NextRowVersionString(),
                    Items: []);
                _periodRuns.Add(run);
                AddEvidence(run.Id, null, CloseEvidenceType.ReopenAuthorization, "Period reopen authorization evidence", userId, occurredAtUtc);
                return Task.FromResult(run);
            }
        }

        public Task<YearEndCloseRunSummary> ExecuteYearEndCloseAsync(
            long companyId,
            ExecuteYearEndCloseCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != 1 || command.FiscalYearId != 1)
                {
                    throw new PeriodCloseDomainException(
                        PeriodCloseService.ResourceNotFoundErrorCode,
                        $"Fiscal year {command.FiscalYearId} was not found.");
                }

                PeriodCloseRules.ValidateYearEndCloseEligibility([CurrentPeriodSnapshot()]);

                var runId = ++_nextYearEndRunId;
                var sha = ComputeSha256($"FY1-RUN-{runId}");
                var run = new YearEndCloseRunSummary(
                    Id: runId,
                    CompanyId: companyId,
                    FiscalYearId: command.FiscalYearId,
                    RetainedEarningsAccountId: command.RetainedEarningsAccountId,
                    ClosingJournalEntryId: 9001,
                    ClosingJournalNo: "YEC-2026-0001",
                    ReversalJournalEntryId: null,
                    ReversalJournalNo: null,
                    Status: YearEndCloseStatus.Completed,
                    NetIncome: 1500.000m,
                    TotalDebit: 1500.000m,
                    TotalCredit: 1500.000m,
                    SnapshotSha256: sha,
                    CommandId: command.CommandId,
                    ClosedByUserId: userId,
                    ClosedAtUtc: occurredAtUtc,
                    ReversedByUserId: null,
                    ReversedAtUtc: null,
                    ReversalReason: null,
                    OpeningBalanceAccountCount: 2,
                    RowVersion: NextRowVersionString());

                _fiscalYearStatus = FiscalYearStatus.Closed;
                _fiscalYearClosedAtUtc = occurredAtUtc.UtcDateTime;
                _fiscalYearClosedByUserId = userId;
                _yearEndRuns.Add(run);

                _snapshots[runId] = new OpeningBalanceSnapshotView(
                    YearEndCloseRunId: runId,
                    FiscalYearId: command.FiscalYearId,
                    SnapshotSha256: sha,
                    TotalOpeningDebit: 1500.000m,
                    TotalOpeningCredit: 1500.000m,
                    AccountCount: 2,
                    Lines:
                    [
                        new OpeningBalanceSnapshotLineView(1, 1110, "1110", "Cash", AccountClass.Asset, 1500.000m, 0m),
                        new OpeningBalanceSnapshotLineView(2, 3100, "3100", "Retained Earnings", AccountClass.Equity, 0m, 1500.000m)
                    ]);

                AddEvidence(null, runId, CloseEvidenceType.YearEndClosingJournal, "Year-end closing journal evidence", userId, occurredAtUtc);
                AddEvidence(null, runId, CloseEvidenceType.OpeningBalanceSnapshot, "Opening balance snapshot evidence", userId, occurredAtUtc);
                return Task.FromResult(run);
            }
        }

        public Task<YearEndCloseRunSummary> ReverseYearEndCloseAsync(
            long companyId,
            ReverseYearEndCloseCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _yearEndRuns.FindIndex(r => r.CompanyId == companyId && r.Id == command.YearEndCloseRunId);
                if (index < 0)
                {
                    throw new PeriodCloseDomainException(
                        PeriodCloseService.ResourceNotFoundErrorCode,
                        $"Year-end close run {command.YearEndCloseRunId} was not found.");
                }

                var existing = _yearEndRuns[index];
                if (existing.Status == YearEndCloseStatus.Reversed)
                {
                    throw new PeriodCloseDomainException(
                        PeriodCloseRules.InvalidTransitionErrorCode,
                        "Year-end close run is already reversed.");
                }

                var reversed = existing with
                {
                    Status = YearEndCloseStatus.Reversed,
                    ReversalJournalEntryId = 9002,
                    ReversalJournalNo = "YEC-2026-0001-REV",
                    ReversedByUserId = userId,
                    ReversedAtUtc = occurredAtUtc,
                    ReversalReason = command.Reason.Trim(),
                    RowVersion = NextRowVersionString()
                };

                _yearEndRuns[index] = reversed;
                _fiscalYearStatus = FiscalYearStatus.Open;
                _fiscalYearClosedAtUtc = null;
                _fiscalYearClosedByUserId = null;

                return Task.FromResult(reversed);
            }
        }

        private PeriodSequenceSnapshot CurrentPeriodSnapshot() =>
            new(
                PeriodId: 1,
                PeriodNumber: 1,
                Status: _periodStatus,
                IsYearClosed: _fiscalYearStatus == FiscalYearStatus.Closed,
                HasActiveYearEndClose: _yearEndRuns.Any(r => r.Status == YearEndCloseStatus.Completed));

        private static void EnsurePeriodExists(long companyId, long periodId)
        {
            if (companyId != 1 || periodId != 1)
            {
                throw new PeriodCloseDomainException(
                    PeriodCloseService.ResourceNotFoundErrorCode,
                    $"Accounting period {periodId} was not found.");
            }
        }

        private PeriodCloseRunSummary CreatePeriodRun(
            PeriodCloseMode mode,
            PeriodCloseRunStatus status,
            Guid commandId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? notes) =>
            new(
                Id: ++_nextPeriodRunId,
                CompanyId: 1,
                FiscalYearId: 1,
                AccountingPeriodId: 1,
                Mode: mode,
                Status: status,
                CommandId: commandId,
                BlockingCount: 0,
                WarningCount: 0,
                InitiatedByUserId: userId,
                InitiatedAtUtc: occurredAtUtc,
                CompletedByUserId: userId,
                CompletedAtUtc: occurredAtUtc,
                ReopenedByUserId: null,
                ReopenedAtUtc: null,
                ReopenReason: null,
                ReopenWorkflowRequestId: null,
                Notes: notes,
                RowVersion: NextRowVersionString(),
                Items: []);

        private void AddEvidence(
            long? periodCloseRunId,
            long? yearEndCloseRunId,
            CloseEvidenceType type,
            string summary,
            long userId,
            DateTimeOffset capturedAtUtc)
        {
            var payload = $"{{\"summary\":\"{summary}\"}}";
            _evidence.Add(new PeriodCloseEvidenceView(
                Id: ++_nextEvidenceId,
                PeriodCloseRunId: periodCloseRunId,
                YearEndCloseRunId: yearEndCloseRunId,
                EvidenceType: type,
                Summary: summary,
                ContentSha256: ComputeSha256(payload),
                PayloadJson: payload,
                CapturedByUserId: userId,
                CapturedAtUtc: capturedAtUtc));
        }

        private string NextRowVersionString() =>
            Convert.ToBase64String(BitConverter.GetBytes(++_rowVersionCounter));

        private static string ComputeSha256(string input) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }
}
