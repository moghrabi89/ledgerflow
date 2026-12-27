using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Ifrs;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class IfrsReadinessEndpointsTests
{
    [Fact]
    public async Task IfrsRoutesRequireAuthenticationAndDedicatedPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new IfrsTestWebApplicationFactory();
        using var anonymous = factory.CreateClient();
        using var accountant = await AuthenticatedAsync(factory, "accountant1", "Correct-Horse-2026!", cancellationToken);

        var unauthenticatedResponses = await SendAllIfrsRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(11, unauthenticatedResponses.Count);
            Assert.All(unauthenticatedResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in unauthenticatedResponses)
            {
                response.Dispose();
            }
        }

        var forbiddenResponses = await SendAllIfrsRoutesAsync(accountant, cancellationToken);
        try
        {
            Assert.Equal(11, forbiddenResponses.Count);
            Assert.All(forbiddenResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in forbiddenResponses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksMutatingIfrsRoutesWith503WhileKeepingReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new IfrsTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedReadData: true);
        using var admin = await AuthenticatedAsync(factory, "ifrs-admin", "Ifrs-Admin-2026!", cancellationToken);

        var blockedWrites = new List<HttpResponseMessage>
        {
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/policies",
                BuildSampleCreatePolicyRequest(),
                cancellationToken),
            await admin.PutAsJsonAsync(
                "/api/v1/ifrs/policies/1",
                BuildSampleUpdatePolicyRequest("AAAAAAAAAAA="),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/policies/1/activate",
                new ActivateAccountingPolicyVersionRequest(Guid.NewGuid(), "AAAAAAAAAAA="),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/mappings",
                BuildSampleCreateMappingRequest(),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/mappings/1/activate",
                new ActivateReportMappingVersionRequest(1, Guid.NewGuid(), "AAAAAAAAAAA="),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/authorities/verifications",
                BuildSampleAuthorityRequest("IFRS-2026", prIfrsApproved: true, prIfrsReviewerReference: "PR-IFRS-2026-001"),
                cancellationToken),
            await admin.PostAsJsonAsync(
                "/api/v1/ifrs/ifrs18-assessments",
                BuildSampleIfrs18Request(),
                cancellationToken)
        };

        try
        {
            Assert.Equal(7, blockedWrites.Count);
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

        using (var workspace = await admin.GetAsync("/api/v1/ifrs/workspace?fiscalYearId=1&asOfDate=2026-12-27", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, workspace.StatusCode);
        }

        using (var resolved = await admin.GetAsync(
                   "/api/v1/ifrs/policies/resolve?policyCode=IAS-2-INV&entityProfile=GeneralCommercialSme&asOfDate=2026-06-15",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, resolved.StatusCode);
        }

        using (var completeness = await admin.GetAsync(
                   "/api/v1/ifrs/mappings/1/completeness?fiscalYearId=1",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, completeness.StatusCode);
        }

        using (var gate = await admin.GetAsync(
                   "/api/v1/ifrs/activation-gate?asOfDate=2026-12-27",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, gate.StatusCode);
        }
    }

    [Fact]
    public async Task EndToEndIfrsReadinessWorkflowAndProblemDetailsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new IfrsTestWebApplicationFactory();
        using var admin = await AuthenticatedAsync(factory, "ifrs-admin", "Ifrs-Admin-2026!", cancellationToken);

        // 400 on invalid entity profile query parameter
        using (var invalidProfile = await admin.GetAsync(
                   "/api/v1/ifrs/policies/resolve?policyCode=IAS-2-INV&entityProfile=NotAProfile&asOfDate=2026-06-15",
                   cancellationToken))
        {
            await AssertProblemAsync(
                invalidProfile,
                HttpStatusCode.BadRequest,
                IfrsReadinessRules.InvalidInputErrorCode,
                cancellationToken);
        }

        // 422 on unsupported subledger treatment (LIFO for Inventory)
        using (var unsupportedTreatment = await admin.PostAsJsonAsync(
                   "/api/v1/ifrs/policies",
                   BuildSampleCreatePolicyRequest(approvedTreatment: "LIFO inventory valuation"),
                   cancellationToken))
        {
            await AssertProblemAsync(
                unsupportedTreatment,
                HttpStatusCode.UnprocessableEntity,
                IfrsReadinessRules.UnsupportedSubledgerTreatmentErrorCode,
                cancellationToken);
        }

        // 1. Create draft policy version
        AccountingPolicyVersionResponse draftPolicy;
        using (var createPolicyResp = await admin.PostAsJsonAsync(
                   "/api/v1/ifrs/policies",
                   BuildSampleCreatePolicyRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createPolicyResp.StatusCode);
            draftPolicy = await createPolicyResp.Content.ReadFromJsonAsync<AccountingPolicyVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Create policy response was empty.");
        }

        Assert.Equal("Draft", draftPolicy.Status);
        Assert.Equal("IAS-2-INV", draftPolicy.PolicyCode);

        // 2. Update draft policy version
        AccountingPolicyVersionResponse updatedPolicy;
        using (var updatePolicyResp = await admin.PutAsJsonAsync(
                   $"/api/v1/ifrs/policies/{draftPolicy.Id}",
                   BuildSampleUpdatePolicyRequest(draftPolicy.RowVersion),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, updatePolicyResp.StatusCode);
            updatedPolicy = await updatePolicyResp.Content.ReadFromJsonAsync<AccountingPolicyVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Update policy response was empty.");
        }

        Assert.Equal("Draft", updatedPolicy.Status);
        Assert.Contains("Weighted Average", updatedPolicy.ApprovedTreatment, StringComparison.Ordinal);

        // 3. Activate draft policy version
        AccountingPolicyVersionResponse activePolicy;
        using (var activatePolicyResp = await admin.PostAsJsonAsync(
                   $"/api/v1/ifrs/policies/{updatedPolicy.Id}/activate",
                   new ActivateAccountingPolicyVersionRequest(
                       Guid.NewGuid(),
                       updatedPolicy.RowVersion,
                       SupersedePriorActiveVersion: true,
                       ReviewerReference: "REV-IFRS-2026-01"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, activatePolicyResp.StatusCode);
            activePolicy = await activatePolicyResp.Content.ReadFromJsonAsync<AccountingPolicyVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Activate policy response was empty.");
        }

        Assert.Equal("Active", activePolicy.Status);
        Assert.NotNull(activePolicy.ActivatedAtUtc);

        // 4. Resolve historical effective policy
        using (var resolveResp = await admin.GetAsync(
                   "/api/v1/ifrs/policies/resolve?policyCode=IAS-2-INV&entityProfile=GeneralCommercialSme&asOfDate=2026-06-15",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
            var resolved = await resolveResp.Content.ReadFromJsonAsync<AccountingPolicyVersionResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(resolved);
            Assert.Equal(activePolicy.Id, resolved.Id);
            Assert.Equal("IAS-2-INV", resolved.PolicyCode);
        }

        // 404 when resolving before effective-from date
        using (var notFoundResolve = await admin.GetAsync(
                   "/api/v1/ifrs/policies/resolve?policyCode=IAS-2-INV&entityProfile=GeneralCommercialSme&asOfDate=2025-12-31",
                   cancellationToken))
        {
            await AssertProblemAsync(
                notFoundResolve,
                HttpStatusCode.NotFound,
                IfrsReadinessService.ResourceNotFoundErrorCode,
                cancellationToken);
        }

        // 5. Create draft report mapping version
        ReportMappingVersionResponse draftMapping;
        using (var createMappingResp = await admin.PostAsJsonAsync(
                   "/api/v1/ifrs/mappings",
                   BuildSampleCreateMappingRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createMappingResp.StatusCode);
            draftMapping = await createMappingResp.Content.ReadFromJsonAsync<ReportMappingVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Create mapping response was empty.");
        }

        Assert.Equal("Draft", draftMapping.Status);
        Assert.Equal(2, draftMapping.Lines.Count);
        Assert.Equal(2, draftMapping.AccountMappings.Count);

        // 6. Evaluate report mapping completeness
        using (var completenessResp = await admin.GetAsync(
                   $"/api/v1/ifrs/mappings/{draftMapping.Id}/completeness?fiscalYearId=1",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, completenessResp.StatusCode);
            var completeness = await completenessResp.Content.ReadFromJsonAsync<ReportMappingCompletenessResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(completeness);
            Assert.True(completeness.IsComplete);
            Assert.Equal(2, completeness.MappedAccountCount);
            Assert.Equal(0, completeness.UnmappedNonZeroAccountCount);
            Assert.False(string.IsNullOrWhiteSpace(completeness.ContentSha256));
        }

        // 7. Activate report mapping version
        ReportMappingVersionResponse activeMapping;
        using (var activateMappingResp = await admin.PostAsJsonAsync(
                   $"/api/v1/ifrs/mappings/{draftMapping.Id}/activate",
                   new ActivateReportMappingVersionRequest(
                       FiscalYearId: 1,
                       CommandId: Guid.NewGuid(),
                       RowVersion: draftMapping.RowVersion,
                       SupersedePriorActiveVersion: true,
                       ReviewerReference: "REV-MAP-2026-01"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, activateMappingResp.StatusCode);
            activeMapping = await activateMappingResp.Content.ReadFromJsonAsync<ReportMappingVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Activate mapping response was empty.");
        }

        Assert.Equal("Active", activeMapping.Status);
        Assert.False(string.IsNullOrWhiteSpace(activeMapping.CompletenessSha256));

        // 8. Production activation gate is Blocked before authority verifications & PR-IFRS sign-off
        using (var blockedGateResp = await admin.GetAsync(
                   "/api/v1/ifrs/activation-gate?asOfDate=2026-12-27",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, blockedGateResp.StatusCode);
            var blockedGate = await blockedGateResp.Content.ReadFromJsonAsync<ProductionActivationGateResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(blockedGate);
            Assert.Equal("Blocked", blockedGate.Status);
            Assert.False(blockedGate.HasPrIfrsSignOff);
            Assert.Equal(3, blockedGate.StaleOrMissingAuthorities.Count);
        }

        // 9. Record all 3 mandatory authority verifications + PR-IFRS evidence
        foreach (var authorityCode in IfrsReadinessRules.MandatoryAuthorityCodes)
        {
            var isPrIfrs = string.Equals(authorityCode, "IFRS-JORDAN", StringComparison.Ordinal);
            using var verifyResp = await admin.PostAsJsonAsync(
                "/api/v1/ifrs/authorities/verifications",
                BuildSampleAuthorityRequest(
                    authorityCode,
                    prIfrsApproved: isPrIfrs,
                    prIfrsReviewerReference: isPrIfrs ? "PR-IFRS-JO-2026-009" : null),
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
            var verified = await verifyResp.Content.ReadFromJsonAsync<IfrsAuthorityVerificationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(verified);
            Assert.Equal(authorityCode, verified.AuthorityCode);
            Assert.Equal("Verified", verified.EvaluatedStatus);
        }

        // 10. Production activation gate is now EligibleForProduction
        using (var eligibleGateResp = await admin.GetAsync(
                   "/api/v1/ifrs/activation-gate?asOfDate=2026-12-27",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, eligibleGateResp.StatusCode);
            var eligibleGate = await eligibleGateResp.Content.ReadFromJsonAsync<ProductionActivationGateResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(eligibleGate);
            Assert.Equal("EligibleForProduction", eligibleGate.Status);
            Assert.True(eligibleGate.HasPrIfrsSignOff);
            Assert.Equal("PR-IFRS-JO-2026-009", eligibleGate.PrIfrsReviewerReference);
            Assert.True(eligibleGate.HasActivePolicies);
            Assert.True(eligibleGate.HasCompleteActiveMapping);
            Assert.Empty(eligibleGate.StaleOrMissingAuthorities);
            Assert.Empty(eligibleGate.BlockingReasons);
        }

        // 11. Save IFRS 18 readiness assessment
        using (var ifrs18Resp = await admin.PostAsJsonAsync(
                   "/api/v1/ifrs/ifrs18-assessments",
                   BuildSampleIfrs18Request(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, ifrs18Resp.StatusCode);
            var assessment = await ifrs18Resp.Content.ReadFromJsonAsync<Ifrs18ReadinessAssessmentResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(assessment);
            Assert.Equal("ProfessionallyReviewed", assessment.Status);
            Assert.Equal(5, assessment.Evaluation.CompletedDimensions);
            Assert.Equal(5, assessment.Evaluation.TotalDimensions);
            Assert.Empty(assessment.Evaluation.MissingItems);
        }

        // 12. GET workspace and verify mandatory legal claim disclaimer
        using (var workspaceResp = await admin.GetAsync(
                   "/api/v1/ifrs/workspace?fiscalYearId=1&asOfDate=2026-12-27",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, workspaceResp.StatusCode);
            var workspace = await workspaceResp.Content.ReadFromJsonAsync<IfrsWorkspaceSummaryResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(workspace);
            Assert.Equal(IfrsReadinessService.LegalClaimDisclaimer, workspace.LegalClaimDisclaimer);
            Assert.Contains("PR-IFRS", workspace.LegalClaimDisclaimer, StringComparison.Ordinal);
            Assert.Contains("PR-MARKET", workspace.LegalClaimDisclaimer, StringComparison.Ordinal);
            Assert.Single(workspace.Policies);
            Assert.Single(workspace.ReportMappings);
            Assert.Equal(3, workspace.LatestAuthorityVerifications.Count);
            Assert.Equal("EligibleForProduction", workspace.ProductionActivationGate.Status);
            Assert.NotNull(workspace.Ifrs18Assessment);
            Assert.Equal("ProfessionallyReviewed", workspace.Ifrs18Assessment.Status);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllIfrsReadinessRoutes()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new IfrsTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        (string Path, string Method)[] expectedOperations =
        [
            ("/api/v1/ifrs/workspace", "get"),
            ("/api/v1/ifrs/policies/resolve", "get"),
            ("/api/v1/ifrs/mappings/{mappingVersionId}/completeness", "get"),
            ("/api/v1/ifrs/activation-gate", "get"),
            ("/api/v1/ifrs/policies", "post"),
            ("/api/v1/ifrs/policies/{policyVersionId}", "put"),
            ("/api/v1/ifrs/policies/{policyVersionId}/activate", "post"),
            ("/api/v1/ifrs/mappings", "post"),
            ("/api/v1/ifrs/mappings/{mappingVersionId}/activate", "post"),
            ("/api/v1/ifrs/authorities/verifications", "post"),
            ("/api/v1/ifrs/ifrs18-assessments", "post")
        ];

        Assert.Equal(11, expectedOperations.Length);
        foreach (var (path, method) in expectedOperations)
        {
            Assert.True(paths.TryGetProperty(path, out var pathItem), $"OpenAPI document is missing path '{path}'.");
            Assert.True(pathItem.TryGetProperty(method, out _), $"OpenAPI document is missing '{method.ToUpperInvariant()} {path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllIfrsRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
    [
        await client.GetAsync("/api/v1/ifrs/workspace?fiscalYearId=1&asOfDate=2026-12-27", cancellationToken),
        await client.GetAsync("/api/v1/ifrs/policies/resolve?policyCode=IAS-2-INV&entityProfile=GeneralCommercialSme&asOfDate=2026-06-15", cancellationToken),
        await client.GetAsync("/api/v1/ifrs/mappings/1/completeness?fiscalYearId=1", cancellationToken),
        await client.GetAsync("/api/v1/ifrs/activation-gate?asOfDate=2026-12-27", cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/policies", BuildSampleCreatePolicyRequest(), cancellationToken),
        await client.PutAsJsonAsync("/api/v1/ifrs/policies/1", BuildSampleUpdatePolicyRequest("AAAAAAAAAAA="), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/policies/1/activate", new ActivateAccountingPolicyVersionRequest(Guid.NewGuid(), "AAAAAAAAAAA="), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/mappings", BuildSampleCreateMappingRequest(), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/mappings/1/activate", new ActivateReportMappingVersionRequest(1, Guid.NewGuid(), "AAAAAAAAAAA="), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/authorities/verifications", BuildSampleAuthorityRequest("IFRS-2026", false, null), cancellationToken),
        await client.PostAsJsonAsync("/api/v1/ifrs/ifrs18-assessments", BuildSampleIfrs18Request(), cancellationToken)
    ];

    private static CreateAccountingPolicyVersionRequest BuildSampleCreatePolicyRequest(
        string approvedTreatment = "Weighted Average cost measurement at lower of cost and NRV") =>
        new(
            CommandId: Guid.NewGuid(),
            PolicyCode: "IAS-2-INV",
            Title: "Inventory Valuation Policy",
            Scope: "Inventories",
            EntityProfile: "GeneralCommercialSme",
            StandardReference: "IAS 2",
            StandardVersion: "2026",
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: new DateOnly(2026, 12, 31),
            ApprovedTreatment: approvedTreatment,
            ReportMappingImpact: "Maps inventory balances to BS-INV-01 and cost of sales to PL-COGS-01.",
            ReviewerReference: "DRAFT-REV-01");

    private static UpdateAccountingPolicyVersionRequest BuildSampleUpdatePolicyRequest(string rowVersion) =>
        new(
            CommandId: Guid.NewGuid(),
            RowVersion: rowVersion,
            Title: "Inventory Valuation Policy (Updated)",
            Scope: "Inventories",
            EntityProfile: "GeneralCommercialSme",
            StandardReference: "IAS 2",
            StandardVersion: "2026",
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: new DateOnly(2026, 12, 31),
            ApprovedTreatment: "Weighted Average cost with periodic NRV impairment review",
            ReportMappingImpact: "Maps inventory balances to BS-INV-01.",
            ReviewerReference: "DRAFT-REV-02");

    private static CreateReportMappingVersionRequest BuildSampleCreateMappingRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            MappingCode: "IFRS-BS-PL-2026",
            NameEn: "IFRS Core Financial Statements 2026",
            NameAr: "القوائم المالية وفق المعايير الدولية 2026",
            EntityProfile: "GeneralCommercialSme",
            EffectiveFrom: new DateOnly(2026, 1, 1),
            EffectiveTo: new DateOnly(2026, 12, 31),
            Lines:
            [
                new ReportMappingLineRequest(
                    LineCode: "BS-INV-01",
                    StatementKind: "StatementOfFinancialPosition",
                    SectionCode: "CURRENT_ASSETS",
                    DisplayOrder: 10,
                    NameEn: "Inventories",
                    NameAr: "المخزون",
                    ExpectedAccountClass: "Asset",
                    IsContraAllowed: false,
                    LinkedPolicyCode: "IAS-2-INV"),
                new ReportMappingLineRequest(
                    LineCode: "EQ-CAP-01",
                    StatementKind: "StatementOfFinancialPosition",
                    SectionCode: "EQUITY",
                    DisplayOrder: 20,
                    NameEn: "Share Capital",
                    NameAr: "رأس المال",
                    ExpectedAccountClass: "Equity",
                    IsContraAllowed: false,
                    LinkedPolicyCode: null)
            ],
            AccountMappings:
            [
                new ReportAccountMappingRequest(1100, "BS-INV-01"),
                new ReportAccountMappingRequest(3100, "EQ-CAP-01")
            ],
            ReviewerReference: "MAP-DRAFT-01");

    private static RecordIfrsAuthorityVerificationRequest BuildSampleAuthorityRequest(
        string authorityCode,
        bool prIfrsApproved,
        string? prIfrsReviewerReference) =>
        new(
            CommandId: Guid.NewGuid(),
            AuthorityCode: authorityCode,
            SourceTitle: $"Official {authorityCode} pronouncement",
            SourceReference: $"REF-{authorityCode}-2026",
            VerifiedAtUtc: new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero),
            NextReviewDueDate: new DateOnly(2027, 6, 30),
            HasConflict: false,
            EvidenceReference: $"EVD-{authorityCode}-2026",
            PrIfrsApproved: prIfrsApproved,
            PrIfrsReviewerReference: prIfrsReviewerReference);

    private static SaveIfrs18ReadinessAssessmentRequest BuildSampleIfrs18Request() =>
        new(
            FiscalYearId: 1,
            CommandId: Guid.NewGuid(),
            EntityProfile: "PublicShareholdingJsc",
            PresentationStructureReviewed: true,
            MpmInventoryReviewed: true,
            MappingDeltaReviewed: true,
            ComparativeImpactReviewed: true,
            TransitionPlanReviewed: true,
            ReviewerReference: "PR-IFRS-18-2026-01",
            Notes: "All five IFRS 18 transition readiness dimensions reviewed.");

    private static async Task<HttpClient> AuthenticatedAsync(
        IfrsTestWebApplicationFactory factory,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var login = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "ifrs-integration-test"),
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

    private sealed class IfrsTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public IfrsTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedReadData = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var passwordHasher = new AspNetPasswordHashService();
            IdentityStore = new IfrsTestSecurityIdentityStore(Store, passwordHasher);
            IfrsStore = new InMemoryIfrsReadinessStore(seedReadData);
        }

        public IfrsTestSecurityIdentityStore IdentityStore { get; }

        public InMemoryIfrsReadinessStore IfrsStore { get; }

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
                services.RemoveAll<IIfrsReadinessStore>();
                services.AddSingleton<IIfrsReadinessStore>(IfrsStore);
                services.RemoveAll<IIfrsReadinessService>();
                services.AddScoped<IIfrsReadinessService>(sp =>
                    new IfrsReadinessService(IfrsStore, workflowApprovalGate: null, sp.GetService<TimeProvider>()));

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class IfrsTestSecurityIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public IfrsTestSecurityIdentityStore(IUserIdentityStore inner, IPasswordHashService passwordHasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [701] = new(
                    701,
                    1,
                    "ifrs-admin",
                    "IFRS Readiness Administrator",
                    passwordHasher.HashPassword("Ifrs-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.IfrsView,
                        PermissionKeys.IfrsManagePolicies,
                        PermissionKeys.IfrsManageMappings,
                        PermissionKeys.IfrsActivate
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

    private sealed class InMemoryIfrsReadinessStore : IIfrsReadinessStore
    {
        private readonly object _gate = new();
        private readonly List<AccountingPolicyVersionDto> _policies = [];
        private readonly List<ReportMappingVersionDto> _mappings = [];
        private readonly List<IfrsAuthorityVerificationDto> _verifications = [];
        private readonly Dictionary<long, Ifrs18ReadinessAssessmentDto> _ifrs18Assessments = [];
        private readonly Dictionary<long, (string Code, string NameEn, AccountClass Class, decimal NetDebit, decimal NetCredit)> _accounts = new()
        {
            [1100] = ("1100", "Inventory", AccountClass.Asset, 5000.000m, 0m),
            [3100] = ("3100", "Share Capital", AccountClass.Equity, 0m, 5000.000m)
        };
        private long _nextPolicyId = 1;
        private long _nextMappingId = 1;
        private long _nextLineId = 100;
        private long _nextAccountMappingId = 200;
        private long _nextVerificationId = 300;
        private long _nextAssessmentId = 400;
        private long _rowVersionCounter = 1;

        public InMemoryIfrsReadinessStore(bool seedReadData)
        {
            if (seedReadData)
            {
                var now = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero);
                _policies.Add(new AccountingPolicyVersionDto(
                    Id: _nextPolicyId++,
                    CompanyId: 1,
                    PolicyCode: "IAS-2-INV",
                    Title: "Inventory Valuation Policy",
                    Scope: AccountingPolicyScope.Inventories,
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference: "IAS 2",
                    StandardVersion: "2026",
                    VersionNumber: 1,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: new DateOnly(2026, 12, 31),
                    ApprovedTreatment: "Weighted Average cost",
                    ReportMappingImpact: "Maps to BS-INV-01",
                    ReviewerReference: "REV-SEED-1",
                    Status: PolicyVersionStatus.Active,
                    WorkflowApprovalRequestId: null,
                    CreatedByUserId: 701,
                    CreatedAtUtc: now,
                    ActivatedByUserId: 701,
                    ActivatedAtUtc: now,
                    SupersededAtUtc: null,
                    RowVersion: NextRowVersion()));

                var mappingId = _nextMappingId++;
                var line1 = new ReportMappingLineDto(_nextLineId++, mappingId, "BS-INV-01", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 10, "Inventories", "المخزون", AccountClass.Asset, false, "IAS-2-INV");
                var line2 = new ReportMappingLineDto(_nextLineId++, mappingId, "EQ-CAP-01", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 20, "Share Capital", "رأس المال", AccountClass.Equity, false, string.Empty);
                _mappings.Add(new ReportMappingVersionDto(
                    Id: mappingId,
                    CompanyId: 1,
                    MappingCode: "IFRS-BS-PL-2026",
                    NameEn: "IFRS Core Financial Statements 2026",
                    NameAr: "القوائم المالية وفق المعايير الدولية 2026",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber: 1,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: new DateOnly(2026, 12, 31),
                    Status: ReportMappingVersionStatus.Active,
                    CompletenessSha256: "seeded-sha256",
                    ReviewerReference: "REV-SEED-1",
                    WorkflowApprovalRequestId: null,
                    CreatedByUserId: 701,
                    CreatedAtUtc: now,
                    ActivatedByUserId: 701,
                    ActivatedAtUtc: now,
                    RowVersion: NextRowVersion(),
                    Lines: [line1, line2],
                    AccountMappings:
                    [
                        new ReportAccountMappingDto(_nextAccountMappingId++, mappingId, line1.Id, "BS-INV-01", 1100, "1100", "Inventory", AccountClass.Asset, true, 701, now),
                        new ReportAccountMappingDto(_nextAccountMappingId++, mappingId, line2.Id, "EQ-CAP-01", 3100, "3100", "Share Capital", AccountClass.Equity, true, 701, now)
                    ]));
            }
        }

        public Task<IfrsWorkspaceSummaryDto> GetWorkspaceSummaryAsync(
            long companyId,
            long? fiscalYearId,
            DateOnly asOfDate,
            string legalClaimDisclaimer,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (fiscalYearId.HasValue && fiscalYearId.Value != 1)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        $"Fiscal year {fiscalYearId.Value} was not found.");
                }

                var latestVerifications = LatestVerificationsFor(companyId, asOfDate);
                var gate = EvaluateGateInternal(companyId, asOfDate);
                Ifrs18ReadinessAssessmentDto? assessment = null;
                if (fiscalYearId.HasValue)
                {
                    _ifrs18Assessments.TryGetValue(fiscalYearId.Value, out assessment);
                }

                return Task.FromResult(new IfrsWorkspaceSummaryDto(
                    CompanyId: companyId,
                    AsOfDate: asOfDate,
                    FiscalYearId: fiscalYearId,
                    FiscalYearCode: fiscalYearId.HasValue ? "FY2026" : null,
                    LegalClaimDisclaimer: legalClaimDisclaimer,
                    Policies: _policies.Where(p => p.CompanyId == companyId).ToArray(),
                    ReportMappings: _mappings.Where(m => m.CompanyId == companyId).ToArray(),
                    LatestAuthorityVerifications: latestVerifications,
                    ProductionActivationGate: gate,
                    Ifrs18Assessment: assessment));
            }
        }

        public Task<IReadOnlyList<AccountingPolicyVersionDto>> ListPolicyVersionsAsync(
            long companyId,
            string? policyCode,
            IfrsEntityReportingProfile? entityProfile,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<AccountingPolicyVersionDto> result = _policies
                    .Where(p => p.CompanyId == companyId &&
                                (string.IsNullOrWhiteSpace(policyCode) || string.Equals(p.PolicyCode, policyCode.Trim(), StringComparison.OrdinalIgnoreCase)) &&
                                (!entityProfile.HasValue || p.EntityProfile == entityProfile.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<AccountingPolicyVersionDto?> GetPolicyVersionAsync(
            long companyId,
            long policyVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_policies.SingleOrDefault(p => p.CompanyId == companyId && p.Id == policyVersionId));
            }
        }

        public Task<PolicyActivationWorkflowContext?> GetPolicyActivationWorkflowContextAsync(
            long companyId,
            long policyVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var policy = _policies.SingleOrDefault(p => p.CompanyId == companyId && p.Id == policyVersionId);
                return Task.FromResult(policy is null
                    ? null
                    : new PolicyActivationWorkflowContext(
                        policy.Id,
                        policy.PolicyCode,
                        policy.EntityProfile,
                        policy.VersionNumber,
                        policy.EffectiveFrom,
                        policy.EffectiveTo,
                        policy.Status,
                        Convert.FromBase64String(policy.RowVersion)));
            }
        }

        public Task<AccountingPolicyVersionDto> CreatePolicyVersionDraftAsync(
            long companyId,
            CreatePolicyVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var nextVersion = _policies
                    .Where(p => p.CompanyId == companyId &&
                                string.Equals(p.PolicyCode, command.PolicyCode.Trim(), StringComparison.OrdinalIgnoreCase) &&
                                p.EntityProfile == command.EntityProfile)
                    .Select(p => p.VersionNumber)
                    .DefaultIfEmpty(0)
                    .Max() + 1;

                IfrsReadinessRules.ValidatePolicyVersion(
                    new AccountingPolicyVersionSpec(
                        command.PolicyCode,
                        command.Title,
                        command.Scope,
                        command.EntityProfile,
                        command.StandardReference,
                        command.StandardVersion,
                        command.EffectiveFrom,
                        command.EffectiveTo,
                        command.ApprovedTreatment,
                        command.ReportMappingImpact,
                        command.ReviewerReference,
                        PolicyVersionStatus.Draft,
                        nextVersion),
                    ToIntervals(companyId));

                var created = new AccountingPolicyVersionDto(
                    Id: _nextPolicyId++,
                    CompanyId: companyId,
                    PolicyCode: command.PolicyCode.Trim(),
                    Title: command.Title.Trim(),
                    Scope: command.Scope,
                    EntityProfile: command.EntityProfile,
                    StandardReference: command.StandardReference.Trim(),
                    StandardVersion: command.StandardVersion.Trim(),
                    VersionNumber: nextVersion,
                    EffectiveFrom: command.EffectiveFrom,
                    EffectiveTo: command.EffectiveTo,
                    ApprovedTreatment: command.ApprovedTreatment.Trim(),
                    ReportMappingImpact: command.ReportMappingImpact.Trim(),
                    ReviewerReference: command.ReviewerReference,
                    Status: PolicyVersionStatus.Draft,
                    WorkflowApprovalRequestId: null,
                    CreatedByUserId: userId,
                    CreatedAtUtc: occurredAtUtc,
                    ActivatedByUserId: null,
                    ActivatedAtUtc: null,
                    SupersededAtUtc: null,
                    RowVersion: NextRowVersion());

                _policies.Add(created);
                return Task.FromResult(created);
            }
        }

        public Task<AccountingPolicyVersionDto> UpdatePolicyVersionDraftAsync(
            long companyId,
            UpdatePolicyVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _policies.FindIndex(p => p.CompanyId == companyId && p.Id == command.PolicyVersionId);
                if (index < 0)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        $"Accounting policy version {command.PolicyVersionId} was not found.");
                }

                var existing = _policies[index];
                if (existing.Status != PolicyVersionStatus.Draft)
                {
                    throw new IfrsDomainException("IFRS_INVALID_STATE_TRANSITION", "Only draft policy versions can be updated.");
                }

                if (!string.Equals(existing.RowVersion, command.RowVersion, StringComparison.Ordinal))
                {
                    throw new IfrsDomainException("IFRS_CONCURRENCY_CONFLICT", "RowVersion mismatch.");
                }

                IfrsReadinessRules.ValidatePolicyVersion(
                    new AccountingPolicyVersionSpec(
                        existing.PolicyCode,
                        command.Title,
                        command.Scope,
                        command.EntityProfile,
                        command.StandardReference,
                        command.StandardVersion,
                        command.EffectiveFrom,
                        command.EffectiveTo,
                        command.ApprovedTreatment,
                        command.ReportMappingImpact,
                        command.ReviewerReference,
                        PolicyVersionStatus.Draft,
                        existing.VersionNumber),
                    ToIntervals(companyId),
                    excludePolicyVersionId: existing.Id);

                var updated = existing with
                {
                    Title = command.Title.Trim(),
                    Scope = command.Scope,
                    EntityProfile = command.EntityProfile,
                    StandardReference = command.StandardReference.Trim(),
                    StandardVersion = command.StandardVersion.Trim(),
                    EffectiveFrom = command.EffectiveFrom,
                    EffectiveTo = command.EffectiveTo,
                    ApprovedTreatment = command.ApprovedTreatment.Trim(),
                    ReportMappingImpact = command.ReportMappingImpact.Trim(),
                    ReviewerReference = command.ReviewerReference,
                    RowVersion = NextRowVersion()
                };

                _policies[index] = updated;
                return Task.FromResult(updated);
            }
        }

        public Task<AccountingPolicyVersionDto> ActivatePolicyVersionAsync(
            long companyId,
            ActivatePolicyVersionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _policies.FindIndex(p => p.CompanyId == companyId && p.Id == command.PolicyVersionId);
                if (index < 0)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        $"Accounting policy version {command.PolicyVersionId} was not found.");
                }

                var existing = _policies[index];
                if (existing.Status != PolicyVersionStatus.Draft)
                {
                    throw new IfrsDomainException("IFRS_INVALID_STATE_TRANSITION", "Only draft policy versions can be activated.");
                }

                if (!string.Equals(existing.RowVersion, command.RowVersion, StringComparison.Ordinal))
                {
                    throw new IfrsDomainException("IFRS_CONCURRENCY_CONFLICT", "RowVersion mismatch.");
                }

                var activated = existing with
                {
                    Status = PolicyVersionStatus.Active,
                    ReviewerReference = command.ReviewerReference ?? existing.ReviewerReference,
                    WorkflowApprovalRequestId = resolvedWorkflowRequestId,
                    ActivatedByUserId = userId,
                    ActivatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                _policies[index] = activated;
                return Task.FromResult(activated);
            }
        }

        public Task<AccountingPolicyVersionDto?> ResolveEffectivePolicyAsync(
            long companyId,
            string policyCode,
            IfrsEntityReportingProfile entityProfile,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var intervals = _policies
                    .Where(p => p.CompanyId == companyId && p.EntityProfile == entityProfile)
                    .Select(p => new ExistingPolicyInterval(p.Id, p.PolicyCode, p.VersionNumber, p.EffectiveFrom, p.EffectiveTo, p.Status, p.EntityProfile))
                    .ToArray();

                var resolved = IfrsReadinessRules.ResolveEffectivePolicyVersion(policyCode, asOfDate, intervals);
                return Task.FromResult(resolved is null
                    ? null
                    : _policies.Single(p => p.Id == resolved.PolicyVersionId));
            }
        }

        public Task<IReadOnlyList<ReportMappingVersionDto>> ListReportMappingVersionsAsync(
            long companyId,
            string? mappingCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<ReportMappingVersionDto> result = _mappings
                    .Where(m => m.CompanyId == companyId &&
                                (string.IsNullOrWhiteSpace(mappingCode) || string.Equals(m.MappingCode, mappingCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<ReportMappingVersionDto?> GetReportMappingVersionAsync(
            long companyId,
            long reportMappingVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_mappings.SingleOrDefault(m => m.CompanyId == companyId && m.Id == reportMappingVersionId));
            }
        }

        public Task<MappingActivationWorkflowContext?> GetMappingActivationWorkflowContextAsync(
            long companyId,
            long reportMappingVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var mapping = _mappings.SingleOrDefault(m => m.CompanyId == companyId && m.Id == reportMappingVersionId);
                return Task.FromResult(mapping is null
                    ? null
                    : new MappingActivationWorkflowContext(
                        mapping.Id,
                        mapping.MappingCode,
                        mapping.EntityProfile,
                        mapping.VersionNumber,
                        mapping.EffectiveFrom,
                        mapping.EffectiveTo,
                        mapping.Status,
                        Convert.FromBase64String(mapping.RowVersion)));
            }
        }

        public Task<ReportMappingVersionDto> CreateReportMappingVersionDraftAsync(
            long companyId,
            CreateReportMappingVersionDraftCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var mappingId = _nextMappingId++;
                var nextVersion = _mappings
                    .Where(m => m.CompanyId == companyId && string.Equals(m.MappingCode, command.MappingCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(m => m.VersionNumber)
                    .DefaultIfEmpty(0)
                    .Max() + 1;

                var lines = command.Lines
                    .Select(line => new ReportMappingLineDto(
                        _nextLineId++,
                        mappingId,
                        line.LineCode.Trim(),
                        line.StatementKind,
                        line.SectionCode.Trim(),
                        line.DisplayOrder,
                        line.NameEn.Trim(),
                        line.NameAr?.Trim() ?? line.NameEn.Trim(),
                        line.ExpectedAccountClass,
                        line.IsContraAllowed,
                        line.LinkedPolicyCode?.Trim() ?? string.Empty))
                    .ToArray();

                var linesByCode = lines.ToDictionary(l => l.LineCode, StringComparer.OrdinalIgnoreCase);

                var accountMappings = command.AccountMappings
                    .Select(item =>
                    {
                        var account = _accounts[item.AccountId];
                        var line = linesByCode[item.LineCode.Trim()];
                        return new ReportAccountMappingDto(
                            _nextAccountMappingId++,
                            mappingId,
                            line.Id,
                            line.LineCode,
                            item.AccountId,
                            account.Code,
                            account.NameEn,
                            account.Class,
                            true,
                            userId,
                            occurredAtUtc);
                    })
                    .ToArray();

                var created = new ReportMappingVersionDto(
                    Id: mappingId,
                    CompanyId: companyId,
                    MappingCode: command.MappingCode.Trim(),
                    NameEn: command.NameEn.Trim(),
                    NameAr: command.NameAr.Trim(),
                    EntityProfile: command.EntityProfile,
                    VersionNumber: nextVersion,
                    EffectiveFrom: command.EffectiveFrom,
                    EffectiveTo: command.EffectiveTo,
                    Status: ReportMappingVersionStatus.Draft,
                    CompletenessSha256: null,
                    ReviewerReference: command.ReviewerReference,
                    WorkflowApprovalRequestId: null,
                    CreatedByUserId: userId,
                    CreatedAtUtc: occurredAtUtc,
                    ActivatedByUserId: null,
                    ActivatedAtUtc: null,
                    RowVersion: NextRowVersion(),
                    Lines: lines,
                    AccountMappings: accountMappings);

                _mappings.Add(created);
                return Task.FromResult(created);
            }
        }

        public Task<ReportMappingCompletenessResultDto> EvaluateReportMappingCompletenessAsync(
            long companyId,
            long reportMappingVersionId,
            long fiscalYearId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(EvaluateCompletenessInternal(companyId, reportMappingVersionId, fiscalYearId));
            }
        }

        public Task<ReportMappingVersionDto> ActivateReportMappingVersionAsync(
            long companyId,
            ActivateReportMappingVersionCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _mappings.FindIndex(m => m.CompanyId == companyId && m.Id == command.ReportMappingVersionId);
                if (index < 0)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        $"Report mapping version {command.ReportMappingVersionId} was not found.");
                }

                var existing = _mappings[index];
                if (existing.Status != ReportMappingVersionStatus.Draft)
                {
                    throw new IfrsDomainException("IFRS_INVALID_STATE_TRANSITION", "Only draft mapping versions can be activated.");
                }

                if (!string.Equals(existing.RowVersion, command.RowVersion, StringComparison.Ordinal))
                {
                    throw new IfrsDomainException("IFRS_CONCURRENCY_CONFLICT", "RowVersion mismatch.");
                }

                var completeness = EvaluateCompletenessInternal(companyId, existing.Id, command.FiscalYearId);
                if (!completeness.IsComplete)
                {
                    throw new IfrsDomainException("IFRS_MAPPING_INCOMPLETE", "Report mapping version has blocking completeness issues.");
                }

                var activated = existing with
                {
                    Status = ReportMappingVersionStatus.Active,
                    CompletenessSha256 = completeness.ContentSha256,
                    ReviewerReference = command.ReviewerReference ?? existing.ReviewerReference,
                    WorkflowApprovalRequestId = resolvedWorkflowRequestId,
                    ActivatedByUserId = userId,
                    ActivatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };

                _mappings[index] = activated;
                return Task.FromResult(activated);
            }
        }

        public Task<IReadOnlyList<IfrsAuthorityVerificationDto>> ListAuthorityVerificationsAsync(
            long companyId,
            DateOnly evaluationDate,
            string? authorityCode,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<IfrsAuthorityVerificationDto> result = _verifications
                    .Where(v => v.CompanyId == companyId &&
                                (string.IsNullOrWhiteSpace(authorityCode) || string.Equals(v.AuthorityCode, authorityCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<IfrsAuthorityVerificationDto> RecordAuthorityVerificationAsync(
            long companyId,
            RecordAuthorityVerificationCommand command,
            DateOnly evaluationDate,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var evaluatedStatus = IfrsReadinessRules.EvaluateAuthorityStatus(
                    new AuthorityVerificationInput(
                        command.AuthorityCode,
                        command.SourceTitle,
                        command.VerifiedAtUtc,
                        command.NextReviewDueDate,
                        command.EvidenceReference,
                        command.HasConflict),
                    evaluationDate);

                var created = new IfrsAuthorityVerificationDto(
                    Id: _nextVerificationId++,
                    CompanyId: companyId,
                    AuthorityCode: command.AuthorityCode.Trim(),
                    SourceTitle: command.SourceTitle.Trim(),
                    SourceReference: command.SourceReference.Trim(),
                    VerifiedAtUtc: command.VerifiedAtUtc,
                    NextReviewDueDate: command.NextReviewDueDate,
                    HasConflict: command.HasConflict,
                    EvidenceReference: command.EvidenceReference.Trim(),
                    PrIfrsApproved: command.PrIfrsApproved,
                    PrIfrsReviewerReference: command.PrIfrsReviewerReference,
                    EvaluatedStatus: evaluatedStatus,
                    RecordedByUserId: userId,
                    RecordedAtUtc: occurredAtUtc);

                _verifications.Add(created);
                return Task.FromResult(created);
            }
        }

        public Task<ProductionActivationGateDto> EvaluateProductionActivationGateAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(EvaluateGateInternal(companyId, asOfDate));
            }
        }

        public Task<Ifrs18ReadinessAssessmentDto?> GetIfrs18ReadinessAssessmentAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_ifrs18Assessments.GetValueOrDefault(fiscalYearId));
            }
        }

        public Task<Ifrs18ReadinessAssessmentDto> SaveIfrs18ReadinessAssessmentAsync(
            long companyId,
            SaveIfrs18ReadinessAssessmentCommand command,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (command.FiscalYearId != 1)
                {
                    throw new IfrsDomainException(
                        IfrsReadinessService.ResourceNotFoundErrorCode,
                        $"Fiscal year {command.FiscalYearId} was not found.");
                }

                var fiscalYearStart = new DateOnly(2026, 1, 1);
                var fiscalYearEnd = new DateOnly(2026, 12, 31);
                var evaluation = IfrsReadinessRules.EvaluateIfrs18Readiness(new Ifrs18ReadinessInput(
                    command.EntityProfile,
                    fiscalYearStart,
                    command.PresentationStructureReviewed,
                    command.MpmInventoryReviewed,
                    command.MappingDeltaReviewed,
                    command.ComparativeImpactReviewed,
                    command.TransitionPlanReviewed,
                    command.ReviewerReference));

                var assessment = new Ifrs18ReadinessAssessmentDto(
                    Id: _ifrs18Assessments.TryGetValue(command.FiscalYearId, out var existing) ? existing.Id : _nextAssessmentId++,
                    CompanyId: companyId,
                    FiscalYearId: command.FiscalYearId,
                    FiscalYearCode: "FY2026",
                    FiscalYearStartDate: fiscalYearStart,
                    FiscalYearEndDate: fiscalYearEnd,
                    EntityProfile: command.EntityProfile,
                    Status: evaluation.RecommendedStatus,
                    PresentationStructureReviewed: command.PresentationStructureReviewed,
                    MpmInventoryReviewed: command.MpmInventoryReviewed,
                    MappingDeltaReviewed: command.MappingDeltaReviewed,
                    ComparativeImpactReviewed: command.ComparativeImpactReviewed,
                    TransitionPlanReviewed: command.TransitionPlanReviewed,
                    ReviewerReference: command.ReviewerReference,
                    Notes: command.Notes,
                    AssessedByUserId: userId,
                    AssessedAtUtc: occurredAtUtc,
                    RowVersion: NextRowVersion(),
                    Evaluation: evaluation);

                _ifrs18Assessments[command.FiscalYearId] = assessment;
                return Task.FromResult(assessment);
            }
        }

        private ReportMappingCompletenessResultDto EvaluateCompletenessInternal(
            long companyId,
            long reportMappingVersionId,
            long fiscalYearId)
        {
            if (fiscalYearId != 1)
            {
                throw new IfrsDomainException(
                    IfrsReadinessService.ResourceNotFoundErrorCode,
                    $"Fiscal year {fiscalYearId} was not found.");
            }

            var mapping = _mappings.SingleOrDefault(m => m.CompanyId == companyId && m.Id == reportMappingVersionId)
                ?? throw new IfrsDomainException(
                    IfrsReadinessService.ResourceNotFoundErrorCode,
                    $"Report mapping version {reportMappingVersionId} was not found.");

            var approvedPolicies = _policies
                .Where(p => p.CompanyId == companyId && p.Status is PolicyVersionStatus.Active or PolicyVersionStatus.Superseded)
                .Select(p => p.PolicyCode)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();

            var lineSpecs = mapping.Lines
                .Select(l => new ReportMappingLineSpec(
                    l.LineCode,
                    l.StatementKind,
                    l.SectionCode,
                    l.DisplayOrder,
                    l.NameEn,
                    l.NameAr,
                    l.ExpectedAccountClass,
                    l.IsContraAllowed,
                    string.IsNullOrWhiteSpace(l.LinkedPolicyCode) ? null : l.LinkedPolicyCode))
                .ToArray();

            var mappingSpecs = mapping.AccountMappings
                .Select(a =>
                {
                    var bal = _accounts[a.AccountId];
                    return new ReportAccountMappingSpec(a.AccountId, a.AccountCode, a.AccountClass, a.IsPostingAccount, a.LineCode, bal.NetDebit, bal.NetCredit);
                })
                .ToArray();

            var snapshots = _accounts
                .Select(kvp => new AccountBalanceSnapshotForMapping(kvp.Key, kvp.Value.Code, kvp.Value.NameEn, kvp.Value.Class, true, kvp.Value.NetDebit, kvp.Value.NetCredit))
                .ToArray();

            var eval = IfrsReadinessRules.EvaluateReportMappingCompleteness(
                lineSpecs,
                mappingSpecs,
                snapshots,
                approvedPolicies);

            return new ReportMappingCompletenessResultDto(
                ReportMappingVersionId: mapping.Id,
                MappingCode: mapping.MappingCode,
                VersionNumber: mapping.VersionNumber,
                FiscalYearId: fiscalYearId,
                FiscalYearCode: "FY2026",
                FiscalYearStartDate: new DateOnly(2026, 1, 1),
                FiscalYearEndDate: new DateOnly(2026, 12, 31),
                IsComplete: eval.IsComplete,
                MappedAccountCount: eval.MappedAccountCount,
                UnmappedNonZeroAccountCount: eval.UnmappedNonZeroAccountCount,
                DuplicateAccountCount: eval.DuplicateAccountCount,
                TotalMappedDebit: eval.TotalMappedDebit,
                TotalMappedCredit: eval.TotalMappedCredit,
                ContentSha256: eval.ContentSha256,
                Issues: eval.Issues,
                LineSignedBalances: eval.LineSignedBalances ?? new Dictionary<string, decimal>(StringComparer.Ordinal));
        }

        private ProductionActivationGateDto EvaluateGateInternal(long companyId, DateOnly asOfDate)
        {
            var latest = LatestVerificationsFor(companyId, asOfDate);
            var inputs = latest
                .Select(v => new AuthorityVerificationInput(
                    v.AuthorityCode,
                    v.SourceTitle,
                    v.VerifiedAtUtc,
                    v.NextReviewDueDate,
                    v.EvidenceReference,
                    v.HasConflict))
                .ToArray();

            var prIfrsRecord = _verifications
                .Where(v => v.CompanyId == companyId && v.PrIfrsApproved && !string.IsNullOrWhiteSpace(v.PrIfrsReviewerReference))
                .OrderByDescending(v => v.RecordedAtUtc)
                .FirstOrDefault();

            var hasActivePolicies = _policies.Any(p => p.CompanyId == companyId && p.Status == PolicyVersionStatus.Active);
            var hasCompleteActiveMapping = _mappings.Any(m => m.CompanyId == companyId && m.Status == ReportMappingVersionStatus.Active && !string.IsNullOrWhiteSpace(m.CompletenessSha256));

            var eval = IfrsReadinessRules.EvaluateProductionActivationGate(
                asOfDate,
                inputs,
                prIfrsRecord is not null,
                prIfrsRecord?.PrIfrsReviewerReference,
                hasActivePolicies,
                hasCompleteActiveMapping);

            return new ProductionActivationGateDto(
                EvaluationDate: asOfDate,
                Status: eval.Status,
                HasPrIfrsSignOff: eval.HasPrIfrsSignOff,
                PrIfrsReviewerReference: prIfrsRecord?.PrIfrsReviewerReference,
                HasActivePolicies: hasActivePolicies,
                HasCompleteActiveMapping: hasCompleteActiveMapping,
                StaleOrMissingAuthorities: eval.StaleOrMissingAuthorities,
                BlockingReasons: eval.BlockingReasons);
        }

        private IfrsAuthorityVerificationDto[] LatestVerificationsFor(long companyId, DateOnly asOfDate) =>
            _verifications
                .Where(v => v.CompanyId == companyId)
                .GroupBy(v => v.AuthorityCode, StringComparer.OrdinalIgnoreCase)
                .Select(group =>
                {
                    var latest = group.OrderByDescending(v => v.RecordedAtUtc).ThenByDescending(v => v.Id).First();
                    var evaluated = IfrsReadinessRules.EvaluateAuthorityStatus(
                        new AuthorityVerificationInput(
                            latest.AuthorityCode,
                            latest.SourceTitle,
                            latest.VerifiedAtUtc,
                            latest.NextReviewDueDate,
                            latest.EvidenceReference,
                            latest.HasConflict),
                        asOfDate);
                    return latest with { EvaluatedStatus = evaluated };
                })
                .ToArray();

        private ExistingPolicyInterval[] ToIntervals(long companyId) =>
            _policies
                .Where(p => p.CompanyId == companyId)
                .Select(p => new ExistingPolicyInterval(p.Id, p.PolicyCode, p.VersionNumber, p.EffectiveFrom, p.EffectiveTo, p.Status, p.EntityProfile))
                .ToArray();

        private string NextRowVersion() =>
            Convert.ToBase64String(BitConverter.GetBytes(_rowVersionCounter++));
    }
}
