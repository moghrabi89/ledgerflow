using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.EInvoicing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class EInvoicingEndpointsTests
{
    [Fact]
    public async Task EInvoicingRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new EInvoicingTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        using (var unauthenticated = await anonymous.GetAsync("/api/v1/einvoicing/config", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticated.StatusCode);
        }

        using (var unauthenticatedList = await anonymous.GetAsync("/api/v1/einvoicing/submissions", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, unauthenticatedList.StatusCode);
        }

        var forbidden = new List<HttpResponseMessage>
        {
            await accountant.GetAsync("/api/v1/einvoicing/config", cancellationToken),
            await accountant.PutAsJsonAsync(
                "/api/v1/einvoicing/config",
                new UpsertEInvoiceCompanyConfigRequest("Sandbox", "https://sandbox.jofotara.gov.jo/api/v1/invoices", "jofotara-sandbox", true, true),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/einvoicing/config/activate-production",
                new ActivateEInvoiceProductionRequest("Production", "ISTD-GUIDE-2026", "CPA-REVIEW-2026"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/einvoicing/submissions",
                new SubmitEInvoiceRequest(501, null, "Sandbox"),
                cancellationToken),
            await accountant.GetAsync("/api/v1/einvoicing/submissions", cancellationToken),
            await accountant.GetAsync("/api/v1/einvoicing/submissions/1", cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/einvoicing/submissions/1/readback",
                new ReconcileEInvoiceReadbackRequest("Sandbox"),
                cancellationToken),
            await accountant.PostAsJsonAsync(
                "/api/v1/einvoicing/submissions/1/resubmit",
                new ResubmitEInvoiceRequest(null, "Sandbox"),
                cancellationToken)
        };

        try
        {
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
    public async Task ConfigUpsertAndFailClosedProductionActivationReturnProblemDetails()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new EInvoicingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "einv-admin", "EInv-Admin-2026!", cancellationToken);

        using (var missing = await admin.GetAsync("/api/v1/einvoicing/config", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "EINV_CONFIG_NOT_FOUND", cancellationToken);
        }

        using (var upserted = await admin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Sandbox",
                       "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                       "jofotara-sandbox",
                       IsEnabled: true,
                       IsSandboxVerified: false),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, upserted.StatusCode);
            var config = await upserted.Content.ReadFromJsonAsync<EInvoiceCompanyConfigResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(config);
            Assert.Equal("Disabled", config.ActivationState);
            Assert.False(config.IsSandboxVerified);
        }

        using (var denied = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/config/activate-production",
                   new ActivateEInvoiceProductionRequest("Production", "ISTD-GUIDE-2026", "CPA-REVIEW-2026"),
                   cancellationToken))
        {
            var code = await AssertProblemPrefixAsync(denied, HttpStatusCode.UnprocessableEntity, "EINV_ACTIVATION_", cancellationToken);
            Assert.Equal("EINV_ACTIVATION_SANDBOX_NOT_VERIFIED", code);
        }

        using (var verified = await admin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Production",
                       "https://backend.jofotara.gov.jo/core/invoices/",
                       "jofotara-prod",
                       IsEnabled: true,
                       IsSandboxVerified: true),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, verified.StatusCode);
            var config = await verified.Content.ReadFromJsonAsync<EInvoiceCompanyConfigResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(config);
            Assert.Equal("SandboxReady", config.ActivationState);
        }

        using (var activated = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/config/activate-production",
                   new ActivateEInvoiceProductionRequest("Production", "ISTD-GUIDE-2026", "CPA-REVIEW-2026"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
            var config = await activated.Content.ReadFromJsonAsync<EInvoiceCompanyConfigResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(config);
            Assert.Equal("ProductionActivated", config.ActivationState);
            Assert.Equal("ISTD-GUIDE-2026", config.IstdGuideReference);
            Assert.Equal("CPA-REVIEW-2026", config.ProfessionalReviewReference);
        }
    }

    [Fact]
    public async Task ProductionSubmissionFailsClosedUntilProductionActivated()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new EInvoicingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "einv-admin", "EInv-Admin-2026!", cancellationToken);

        using (var upserted = await admin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Production",
                       "https://backend.jofotara.gov.jo/core/invoices/",
                       "jofotara-prod",
                       IsEnabled: true,
                       IsSandboxVerified: true),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, upserted.StatusCode);
        }

        using (var blocked = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions",
                   new SubmitEInvoiceRequest(501, null, "Production"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                blocked,
                HttpStatusCode.UnprocessableEntity,
                EInvoicingService.ProductionGateBlockedErrorCode,
                cancellationToken);
        }

        using (var activated = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/config/activate-production",
                   new ActivateEInvoiceProductionRequest("Production", "ISTD-GUIDE-2026", "PR-EINV-2026-01"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, activated.StatusCode);
        }

        using (var submitted = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions",
                   new SubmitEInvoiceRequest(501, null, "Production"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, submitted.StatusCode);
            var payload = await submitted.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(
                cancellationToken: cancellationToken);
            Assert.NotNull(payload);
            Assert.Equal("Accepted", payload.Status);
        }
    }

    [Fact]
    public async Task SubmitQueueAndGetSubmissionEndpointsWorkEndToEnd()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new EInvoicingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "einv-admin", "EInv-Admin-2026!", cancellationToken);

        using (var configResponse = await admin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Sandbox",
                       "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                       "jofotara-sandbox",
                       IsEnabled: true,
                       IsSandboxVerified: true),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, configResponse.StatusCode);
        }

        EInvoiceSubmissionResponse submitted;
        using (var submitResponse = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions",
                   new SubmitEInvoiceRequest(501, null, "Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, submitResponse.StatusCode);
            submitted = await submitResponse.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Submission response was empty.");
        }

        Assert.Equal(501, submitted.CustomerDocumentId);
        Assert.Equal("Accepted", submitted.Status);
        Assert.False(string.IsNullOrWhiteSpace(submitted.QrCode));
        Assert.Equal(1, submitted.AttemptCount);

        using (var queueResponse = await admin.GetAsync("/api/v1/einvoicing/submissions?status=Accepted&page=1&pageSize=10", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, queueResponse.StatusCode);
            var page = await queueResponse.Content.ReadFromJsonAsync<EInvoiceSubmissionPageResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(page);
            Assert.Equal(1, page.TotalCount);
            var item = Assert.Single(page.Items);
            Assert.Equal(submitted.Id, item.Id);
            Assert.Equal(submitted.InvoiceUuid, item.InvoiceUuid);
        }

        using (var getResponse = await admin.GetAsync($"/api/v1/einvoicing/submissions/{submitted.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getResponse.StatusCode);
            var fetched = await getResponse.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(submitted.Id, fetched.Id);
            Assert.Equal("Accepted", fetched.Status);
        }

        using (var missing = await admin.GetAsync("/api/v1/einvoicing/submissions/99999", cancellationToken))
        {
            await AssertProblemAsync(missing, HttpStatusCode.NotFound, "EINV_SUBMISSION_NOT_FOUND", cancellationToken);
        }

        // GET /config returns the persisted configuration when present
        using (var getConfig = await admin.GetAsync("/api/v1/einvoicing/config", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getConfig.StatusCode);
            var config = await getConfig.Content.ReadFromJsonAsync<EInvoiceCompanyConfigResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(config);
            Assert.Equal("Sandbox", config.EnvironmentKey);
            Assert.Equal("SandboxReady", config.ActivationState);
        }

        // Invalid status filter returns 400 BadRequest
        using (var badStatus = await admin.GetAsync("/api/v1/einvoicing/submissions?status=NotAStatus", cancellationToken))
        {
            await AssertProblemAsync(badStatus, HttpStatusCode.BadRequest, "EINV_INVALID_STATUS_FILTER", cancellationToken);
        }

        // Filter by customerDocumentId
        using (var byDoc = await admin.GetAsync("/api/v1/einvoicing/submissions?customerDocumentId=501", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, byDoc.StatusCode);
            var page = await byDoc.Content.ReadFromJsonAsync<EInvoiceSubmissionPageResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(page);
            Assert.Equal(1, page.TotalCount);
        }

        // Idempotent readback on already-accepted submission
        using (var idempotentReadback = await admin.PostAsJsonAsync(
                   $"/api/v1/einvoicing/submissions/{submitted.Id}/readback",
                   new ReconcileEInvoiceReadbackRequest("Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, idempotentReadback.StatusCode);
            var readback = await idempotentReadback.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(readback);
            Assert.Equal("Accepted", readback.Status);
        }

        // Resubmitting an already-accepted submission returns 409 Conflict
        using (var conflictResubmit = await admin.PostAsJsonAsync(
                   $"/api/v1/einvoicing/submissions/{submitted.Id}/resubmit",
                   new ResubmitEInvoiceRequest("Duplicate attempt", "Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Conflict, conflictResubmit.StatusCode);
            Assert.Equal("application/problem+json", conflictResubmit.Content.Headers.ContentType?.MediaType);
        }

        // Readback & resubmit on missing submission return 422 with EINV_SUBMISSION_NOT_FOUND
        using (var missingReadback = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions/99999/readback",
                   new ReconcileEInvoiceReadbackRequest("Sandbox"),
                   cancellationToken))
        {
            await AssertProblemAsync(missingReadback, HttpStatusCode.UnprocessableEntity, "EINV_SUBMISSION_NOT_FOUND", cancellationToken);
        }

        using (var missingResubmit = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions/99999/resubmit",
                   new ResubmitEInvoiceRequest(null, "Sandbox"),
                   cancellationToken))
        {
            await AssertProblemAsync(missingResubmit, HttpStatusCode.UnprocessableEntity, "EINV_SUBMISSION_NOT_FOUND", cancellationToken);
        }
    }

    [Fact]
    public async Task ReadbackAndResubmitEndpointsRecoverRetryAndRejectedSubmissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new EInvoicingTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "einv-admin", "EInv-Admin-2026!", cancellationToken);

        using (var configResponse = await admin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Sandbox",
                       "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                       "jofotara-sandbox",
                       IsEnabled: true,
                       IsSandboxVerified: true),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, configResponse.StatusCode);
        }

        // 1) Simulate transient 503 on submit -> Retry, then recover via POST /readback
        factory.GatewayClient.NextSubmitOverride = request => new JoFotaraGatewayResponse(
            HttpStatusCode: 503,
            ReportedStatus: null,
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: "GATEWAY_UNAVAILABLE",
            SafeMessage: "Temporary outage",
            IsMalformedPayload: false);

        EInvoiceSubmissionResponse retrySubmission;
        using (var submitResponse = await admin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions",
                   new SubmitEInvoiceRequest(501, null, "Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, submitResponse.StatusCode);
            retrySubmission = await submitResponse.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Submission response was empty.");
        }

        Assert.Equal("Retry", retrySubmission.Status);
        factory.GatewayClient.NextSubmitOverride = null;

        using (var readbackResponse = await admin.PostAsJsonAsync(
                   $"/api/v1/einvoicing/submissions/{retrySubmission.Id}/readback",
                   new ReconcileEInvoiceReadbackRequest("Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, readbackResponse.StatusCode);
            var reconciled = await readbackResponse.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reconciled);
            Assert.Equal("Accepted", reconciled.Status);
            Assert.False(string.IsNullOrWhiteSpace(reconciled.QrCode));
        }

        // 2) Simulate rejection on a second factory instance -> Rejected, then recover via POST /resubmit
        await using var rejectFactory = new EInvoicingTestWebApplicationFactory();
        using var rejectAdmin = await AuthenticatedAsync(rejectFactory, "einv-admin", "EInv-Admin-2026!", cancellationToken);

        using (var cfg = await rejectAdmin.PutAsJsonAsync(
                   "/api/v1/einvoicing/config",
                   new UpsertEInvoiceCompanyConfigRequest(
                       "Sandbox",
                       "https://sandbox.jofotara.gov.jo/api/v1/invoices",
                       "jofotara-sandbox",
                       IsEnabled: true,
                       IsSandboxVerified: true),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, cfg.StatusCode);
        }

        rejectFactory.GatewayClient.NextSubmitOverride = _ => new JoFotaraGatewayResponse(
            HttpStatusCode: 400,
            ReportedStatus: "REJECTED",
            ReturnedInvoiceUuid: null,
            QrCode: null,
            SignedInvoiceXmlBase64: null,
            ErrorCode: "INVALID_BUYER_TIN",
            SafeMessage: "Buyer TIN rejected.",
            IsMalformedPayload: false);

        EInvoiceSubmissionResponse rejectedSubmission;
        using (var rejectedResp = await rejectAdmin.PostAsJsonAsync(
                   "/api/v1/einvoicing/submissions",
                   new SubmitEInvoiceRequest(501, null, "Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rejectedResp.StatusCode);
            rejectedSubmission = await rejectedResp.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Rejected submission response was empty.");
        }

        Assert.Equal("Rejected", rejectedSubmission.Status);
        rejectFactory.GatewayClient.NextSubmitOverride = null;

        using (var resubmitResp = await rejectAdmin.PostAsJsonAsync(
                   $"/api/v1/einvoicing/submissions/{rejectedSubmission.Id}/resubmit",
                   new ResubmitEInvoiceRequest("Fixed buyer TIN", "Sandbox"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, resubmitResp.StatusCode);
            var resubmitted = await resubmitResp.Content.ReadFromJsonAsync<EInvoiceSubmissionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(resubmitted);
            Assert.Equal("Accepted", resubmitted.Status);
            Assert.True(resubmitted.AttemptCount >= 2);
        }
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        EInvoicingTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "integration-test"),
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

    private static async Task<string> AssertProblemPrefixAsync(
        HttpResponseMessage response,
        HttpStatusCode expectedStatus,
        string expectedCodePrefix,
        CancellationToken cancellationToken)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var code = document.RootElement.GetProperty("code").GetString() ?? string.Empty;
        Assert.StartsWith(expectedCodePrefix, code, StringComparison.Ordinal);
        return code;
    }

    private sealed class EInvoicingTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        public EInvoicingTestWebApplicationFactory()
        {
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new EInvoicingTestSecurityIdentityStore(Store, passwordHasher);
        }

        public EInvoicingTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryEInvoicingStore EInvoicingStore { get; } = new();

        public FakeJoFotaraGatewayClient GatewayClient { get; } = new();

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IUserIdentityStore>();
                services.AddSingleton<IUserIdentityStore>(IdentityStore);
                services.RemoveAll<IEInvoicingStore>();
                services.AddSingleton<IEInvoicingStore>(EInvoicingStore);
                services.RemoveAll<IJoFotaraGatewayClient>();
                services.AddSingleton<IJoFotaraGatewayClient>(GatewayClient);
            });
        }
    }

    private sealed class EInvoicingTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public EInvoicingTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [201] = new(
                    201,
                    1,
                    "einv-admin",
                    "E-Invoicing Administrator",
                    passwordHasher.HashPassword("EInv-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.EInvoicingView,
                        PermissionKeys.EInvoicingSubmit,
                        PermissionKeys.EInvoicingConfigure,
                        PermissionKeys.EInvoicingActivate,
                        PermissionKeys.EInvoicingResubmit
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

    private sealed class InMemoryEInvoicingStore : IEInvoicingStore
    {
        private readonly object _gate = new();
        private readonly Dictionary<long, EInvoiceCompanyConfigurationRecord> _configs = [];
        private readonly Dictionary<long, EInvoiceSubmissionRecord> _submissions = [];
        private long _nextConfigId = 10;
        private long _nextSubmissionId = 100;

        public Task<EInvoiceCompanyConfigurationRecord?> GetCompanyConfigAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_configs.GetValueOrDefault(companyId));
            }
        }

        public Task<EInvoiceCompanyConfigurationRecord> UpsertCompanyConfigAsync(
            EInvoiceCompanyConfigurationRecord record,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (record.Id == 0)
                {
                    record.Id = ++_nextConfigId;
                }

                _configs[record.CompanyId] = record;
                return Task.FromResult(record);
            }
        }

        public Task<EInvoiceSubmissionRecord?> GetSubmissionByIdAsync(
            long companyId,
            long submissionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _submissions.Values.SingleOrDefault(
                    item => item.CompanyId == companyId && item.Id == submissionId);
                return Task.FromResult(found);
            }
        }

        public Task<EInvoiceSubmissionRecord?> GetAcceptedSubmissionForDocumentAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _submissions.Values.FirstOrDefault(
                    item => item.CompanyId == companyId &&
                            item.CustomerDocumentId == customerDocumentId &&
                            item.Status == (int)EInvoiceSubmissionStatus.Accepted);
                return Task.FromResult(found);
            }
        }

        public Task<EInvoiceSubmissionRecord?> GetLatestSubmissionForDocumentAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var found = _submissions.Values
                    .Where(item => item.CompanyId == companyId && item.CustomerDocumentId == customerDocumentId)
                    .OrderByDescending(item => item.Id)
                    .FirstOrDefault();
                return Task.FromResult(found);
            }
        }

        public Task<(IReadOnlyList<EInvoiceSubmissionRecord> Items, int TotalCount)> GetQueuePageAsync(
            long companyId,
            EInvoiceQueueQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<EInvoiceSubmissionRecord> filtered = _submissions.Values
                    .Where(item => item.CompanyId == companyId);
                if (query.Status.HasValue)
                {
                    var statusCode = (int)query.Status.Value;
                    filtered = filtered.Where(item => item.Status == statusCode);
                }

                if (query.CustomerDocumentId.HasValue)
                {
                    filtered = filtered.Where(item => item.CustomerDocumentId == query.CustomerDocumentId.Value);
                }

                var ordered = filtered.OrderByDescending(item => item.Id).ToArray();
                var page = Math.Max(1, query.Page);
                var pageSize = Math.Clamp(query.PageSize, 1, 200);
                var items = ordered.Skip((page - 1) * pageSize).Take(pageSize).ToArray();
                return Task.FromResult<(IReadOnlyList<EInvoiceSubmissionRecord>, int)>((items, ordered.Length));
            }
        }

        public Task<IReadOnlyList<EInvoiceSubmissionRecord>> GetDueSubmissionsAsync(
            int maxBatchSize,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var due = _submissions.Values
                    .Where(item => item.Status == (int)EInvoiceSubmissionStatus.Retry)
                    .Take(maxBatchSize)
                    .ToArray();
                return Task.FromResult<IReadOnlyList<EInvoiceSubmissionRecord>>(due);
            }
        }

        public Task<EInvoiceSubmissionRecord> CreateSubmissionAsync(
            EInvoiceSubmissionRecord record,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = ++_nextSubmissionId;
                _submissions[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<EInvoiceSubmissionRecord> UpdateSubmissionAsync(
            EInvoiceSubmissionRecord record,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _submissions[record.Id] = record;
                return Task.FromResult(record);
            }
        }

        public Task<EInvoiceDocumentContext?> LoadCustomerDocumentContextAsync(
            long companyId,
            long customerDocumentId,
            CancellationToken cancellationToken)
        {
            if (companyId != 1 || customerDocumentId != 501)
            {
                return Task.FromResult<EInvoiceDocumentContext?>(null);
            }

            var context = new EInvoiceDocumentContext(
                CompanyId: 1,
                CustomerDocumentId: 501,
                DocumentNumber: "SI-2026-000501",
                DocumentDate: new DateOnly(2026, 12, 15),
                CurrencyCode: "JOD",
                DocumentKind: (byte)CustomerDocumentKind.Invoice,
                Settlement: (byte)CustomerDocumentSettlement.Credit,
                PricingBasis: (byte)TaxPricingBasis.Exclusive,
                Status: (byte)CustomerDocumentStatus.Posted,
                GrossAmount: 116.000m,
                OriginalCustomerDocumentId: null,
                OriginalDocumentNumber: null,
                OriginalInvoiceUuid: null,
                Seller: new JoFotaraSellerProfile(
                    TaxRegistrationNo: "12345678",
                    ActivityNumber: "1234567",
                    LegalName: "LedgerFlow Trading LLC",
                    City: "Amman",
                    PostalCode: "11181",
                    Governorate: "JO-AM",
                    CountryCode: "JO",
                    TaxpayerRegime: JoFotaraTaxpayerRegime.GeneralSalesTax),
                Buyer: new JoFotaraBuyerProfile(
                    Name: "Amman Retail Co",
                    IdentifierScheme: JoFotaraBuyerIdentifierScheme.TaxIdentificationNumber,
                    IdentifierValue: "98765432",
                    City: "Amman",
                    PostalCode: "11181",
                    Governorate: "JO-AM",
                    CountryCode: "JO"),
                Lines:
                [
                    new EInvoiceDocumentLineData(
                        LineNo: 1,
                        Description: "Accounting Software License",
                        Quantity: 1m,
                        UnitPrice: 100.000m,
                        Amount: 100.000m,
                        TaxCodeId: 1,
                        TaxRatePercent: 16.00m,
                        TaxCategory: JoFotaraTaxCategoryCode.Standard,
                        ExemptionReasonCode: null,
                        ExemptionReasonText: null)
                ]);
            return Task.FromResult<EInvoiceDocumentContext?>(context);
        }
    }

    private sealed class FakeJoFotaraGatewayClient : IJoFotaraGatewayClient
    {
        public Func<JoFotaraGatewayRequest, JoFotaraGatewayResponse>? NextSubmitOverride { get; set; }

        public Task<JoFotaraGatewayResponse> SubmitAsync(
            JoFotaraGatewayRequest request,
            CancellationToken cancellationToken)
        {
            if (NextSubmitOverride is not null)
            {
                return Task.FromResult(NextSubmitOverride(request));
            }

            var signedXml = $"<Invoice><UUID>{request.InvoiceUuid}</UUID></Invoice>";
            var signedXmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(signedXml));
            return Task.FromResult(new JoFotaraGatewayResponse(
                HttpStatusCode: 200,
                ReportedStatus: "REPORTED",
                ReturnedInvoiceUuid: request.InvoiceUuid.ToString(),
                QrCode: $"QR-{request.InvoiceUuid:N}",
                SignedInvoiceXmlBase64: signedXmlBase64,
                ErrorCode: null,
                SafeMessage: "Accepted by JoFotara sandbox.",
                IsMalformedPayload: false));
        }

        public Task<JoFotaraGatewayResponse> ReadbackAsync(
            JoFotaraGatewayRequest request,
            CancellationToken cancellationToken)
        {
            var signedXml = $"<Invoice><UUID>{request.InvoiceUuid}</UUID></Invoice>";
            var signedXmlBase64 = Convert.ToBase64String(Encoding.UTF8.GetBytes(signedXml));
            return Task.FromResult(new JoFotaraGatewayResponse(
                HttpStatusCode: 200,
                ReportedStatus: "REPORTED",
                ReturnedInvoiceUuid: request.InvoiceUuid.ToString(),
                QrCode: $"QR-{request.InvoiceUuid:N}",
                SignedInvoiceXmlBase64: signedXmlBase64,
                ErrorCode: null,
                SafeMessage: "Reconciled from JoFotara sandbox.",
                IsMalformedPayload: false));
        }
    }
}
