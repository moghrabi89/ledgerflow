using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OperationsEndpointsTests
{
    private const string ForbiddenCode = "OPERATIONS_FORBIDDEN";
    private const string SampleGitCommitSha = "0123456789abcdef0123456789abcdef01234567";
    private const string SampleArtifactSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private static readonly string SampleRowVersionBase64 = Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });

    [Fact]
    public async Task OperationsRoutesRequireAuthenticationAndEnforceGranularPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OperationsTestWebApplicationFactory(seedData: true);

        using var anonymous = factory.CreateClient();
        using var journalOnly = await AuthenticatedAsync(factory, "ops-other", "Ops-Other-2026!", cancellationToken);
        using var viewer = await AuthenticatedAsync(factory, "ops-viewer", "Ops-Viewer-2026!", cancellationToken);
        using var manager = await AuthenticatedAsync(factory, "ops-manager", "Ops-Manager-2026!", cancellationToken);
        using var exporter = await AuthenticatedAsync(factory, "ops-exporter", "Ops-Exporter-2026!", cancellationToken);
        using var printer = await AuthenticatedAsync(factory, "ops-printer", "Ops-Printer-2026!", cancellationToken);
        using var viewAndExporter = await AuthenticatedAsync(factory, "ops-view-export", "Ops-ViewExport-2026!", cancellationToken);

        // 1. Anonymous gets 401 on all 14 routes
        var anonymousResponses = await SendAllOperationsRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(14, anonymousResponses.Count);
            Assert.All(anonymousResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in anonymousResponses)
            {
                response.Dispose();
            }
        }

        // 2. Unrelated permission (Journal.View) gets 403 on all 14 routes
        var otherResponses = await SendAllOperationsRoutesAsync(journalOnly, cancellationToken);
        try
        {
            Assert.Equal(14, otherResponses.Count);
            Assert.All(otherResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in otherResponses)
            {
                response.Dispose();
            }
        }

        // 3. Operations.View allows 8 non-print GET routes; denies print-models and all 4 writes
        foreach (var url in new[]
                 {
                     "/api/v1/operations/health-capacity",
                     "/api/v1/operations/releases",
                     "/api/v1/operations/rehearsals",
                     "/api/v1/operations/rehearsals/1",
                     "/api/v1/operations/sla-policies",
                     "/api/v1/operations/diagnostics-bundles",
                     "/api/v1/operations/diagnostics-bundles/1",
                     "/api/v1/operations/diagnostics-bundles/1/verify"
                 })
        {
            using var ok = await viewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        using (var readinessPrintDenied = await viewer.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(readinessPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        using (var rehearsalPrintDenied = await viewer.GetAsync("/api/v1/operations/rehearsals/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(rehearsalPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        var viewerWrites = await SendAllOperationsWriteRoutesAsync(viewer, cancellationToken);
        try
        {
            Assert.Equal(4, viewerWrites.Count);
            Assert.All(viewerWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in viewerWrites)
            {
                response.Dispose();
            }
        }

        // 4. Operations.Diagnostics.Export allows POST /diagnostics-bundles; denies Operations.View and Operations.Manage routes
        using (var bundleOk = await exporter.PostAsJsonAsync(
                   "/api/v1/operations/diagnostics-bundles",
                   BuildSampleDiagnosticsBundleRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, bundleOk.StatusCode);
        }

        using (var exporterDeniedHealth = await exporter.GetAsync("/api/v1/operations/health-capacity", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, exporterDeniedHealth.StatusCode);
        }

        using (var exporterDeniedRehearsal = await exporter.PostAsJsonAsync(
                   "/api/v1/operations/rehearsals",
                   BuildSampleRehearsalRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, exporterDeniedRehearsal.StatusCode);
        }

        using (var exporterDeniedSla = await exporter.PostAsJsonAsync(
                   "/api/v1/operations/sla-policies",
                   BuildSampleSlaPolicyRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, exporterDeniedSla.StatusCode);
        }

        // 5. Operations.Manage allows rehearsal & SLA writes; denies Operations.View GET routes and POST /diagnostics-bundles
        using (var rehearsalOk = await manager.PostAsJsonAsync(
                   "/api/v1/operations/rehearsals",
                   BuildSampleRehearsalRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rehearsalOk.StatusCode);
        }

        using (var slaOk = await manager.PostAsJsonAsync(
                   "/api/v1/operations/sla-policies",
                   BuildSampleSlaPolicyRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, slaOk.StatusCode);
        }

        using (var managerDeniedHealth = await manager.GetAsync("/api/v1/operations/health-capacity", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerDeniedHealth.StatusCode);
        }

        using (var managerDeniedBundle = await manager.PostAsJsonAsync(
                   "/api/v1/operations/diagnostics-bundles",
                   BuildSampleDiagnosticsBundleRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerDeniedBundle.StatusCode);
        }

        // 6. Print vs Export permission gating on print-models
        using (var readinessPrintOk = await printer.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, readinessPrintOk.StatusCode);
        }

        using (var rehearsalPrintOk = await printer.GetAsync("/api/v1/operations/rehearsals/1/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rehearsalPrintOk.StatusCode);
        }

        using (var readinessExportDenied = await printer.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(readinessExportDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        using (var readinessExportOk = await viewAndExporter.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, readinessExportOk.StatusCode);
        }

        using (var rehearsalExportOk = await viewAndExporter.GetAsync("/api/v1/operations/rehearsals/1/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rehearsalExportOk.StatusCode);
        }

        using (var rehearsalPrintDeniedForExporter = await viewAndExporter.GetAsync("/api/v1/operations/rehearsals/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(rehearsalPrintDeniedForExporter, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksAllFourOperationsWritesWith503WhileKeepingAllTenReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OperationsTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedData: true);
        using var admin = await AuthenticatedAsync(factory, "ops-admin", "Ops-Admin-2026!", cancellationToken);

        var blockedWrites = await SendAllOperationsWriteRoutesAsync(admin, cancellationToken);
        try
        {
            Assert.Equal(4, blockedWrites.Count);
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

        var allowedReads = new List<HttpResponseMessage>
        {
            await admin.GetAsync("/api/v1/operations/health-capacity", cancellationToken),
            await admin.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/operations/releases", cancellationToken),
            await admin.GetAsync("/api/v1/operations/rehearsals", cancellationToken),
            await admin.GetAsync("/api/v1/operations/rehearsals/1", cancellationToken),
            await admin.GetAsync("/api/v1/operations/rehearsals/1/print-model?purpose=Export", cancellationToken),
            await admin.GetAsync("/api/v1/operations/sla-policies", cancellationToken),
            await admin.GetAsync("/api/v1/operations/diagnostics-bundles", cancellationToken),
            await admin.GetAsync("/api/v1/operations/diagnostics-bundles/1", cancellationToken),
            await admin.GetAsync("/api/v1/operations/diagnostics-bundles/1/verify", cancellationToken)
        };

        try
        {
            Assert.Equal(10, allowedReads.Count);
            Assert.All(allowedReads, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        }
        finally
        {
            foreach (var response in allowedReads)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task EndToEndOperationsLifecycleHealthReleasesRehearsalsSlaDiagnosticsAndPrintModelsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OperationsTestWebApplicationFactory(seedData: false);
        using var admin = await AuthenticatedAsync(factory, "ops-admin", "Ops-Admin-2026!", cancellationToken);

        // 1. Live health & capacity
        using (var healthResp = await admin.GetAsync("/api/v1/operations/health-capacity", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, healthResp.StatusCode);
            var health = await healthResp.Content.ReadFromJsonAsync<EnterpriseHealthCapacityResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(health);
            Assert.True(health.DatabaseReachable);
            Assert.True(health.SchemaCompatible);
            Assert.False(health.MaintenanceModeEnabled);
            Assert.False(health.ProductionDeploymentClaim);
            Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerEn, health.DisclaimerEn);
        }

        // 2. Release history
        using (var releasesResp = await admin.GetAsync("/api/v1/operations/releases", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, releasesResp.StatusCode);
            var releases = await releasesResp.Content.ReadFromJsonAsync<IReadOnlyList<OperationalReleaseHistoryItemResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(releases);
            Assert.NotEmpty(releases);
        }

        // 3. Health & capacity readiness summary print-model
        using (var readinessPrintResp = await admin.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, readinessPrintResp.StatusCode);
            var model = await readinessPrintResp.Content.ReadFromJsonAsync<OperationsReadinessSummaryPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Print", model.Purpose);
            Assert.Equal(OperationsPrintDocumentTypes.ReadinessSummary, model.Context.DocumentType);
            Assert.False(model.Context.ProductionDeploymentClaim);
            Assert.NotEmpty(model.RecentReleases);
        }

        // 4. Rehearsals: Record, List, Get, Print-Model
        OperationalRehearsalRunResponse rehearsal;
        using (var recordResp = await admin.PostAsJsonAsync(
                   "/api/v1/operations/rehearsals",
                   BuildSampleRehearsalRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, recordResp.StatusCode);
            rehearsal = await recordResp.Content.ReadFromJsonAsync<OperationalRehearsalRunResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Rehearsal response was empty.");
        }

        Assert.Equal("BackupRestore", rehearsal.Kind);
        Assert.Equal("Passed", rehearsal.Outcome);
        Assert.Equal(64, rehearsal.EvidenceSha256Hex.Length);

        using (var listRehearsalsResp = await admin.GetAsync(
                   "/api/v1/operations/rehearsals?kind=BackupRestore&outcome=Passed",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listRehearsalsResp.StatusCode);
            var rehearsals = await listRehearsalsResp.Content.ReadFromJsonAsync<IReadOnlyList<OperationalRehearsalRunResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(rehearsals);
            Assert.Single(rehearsals);
        }

        using (var getRehearsalResp = await admin.GetAsync($"/api/v1/operations/rehearsals/{rehearsal.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getRehearsalResp.StatusCode);
            var fetched = await getRehearsalResp.Content.ReadFromJsonAsync<OperationalRehearsalRunResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(rehearsal.RunCode, fetched.RunCode);
        }

        using (var rehearsalPrintResp = await admin.GetAsync(
                   $"/api/v1/operations/rehearsals/{rehearsal.Id}/print-model?purpose=Export",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, rehearsalPrintResp.StatusCode);
            var model = await rehearsalPrintResp.Content.ReadFromJsonAsync<OperationsRehearsalCertificatePrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Export", model.Purpose);
            Assert.Equal(OperationsPrintDocumentTypes.RehearsalCertificate, model.Context.DocumentType);
            Assert.False(model.Context.ProductionDeploymentClaim);
            Assert.Equal(rehearsal.RunCode, model.Rehearsal.RunCode);
        }

        // 5. SLA Policies: Upsert, List, Archive
        OperationalSlaPolicyResponse policy;
        using (var upsertResp = await admin.PostAsJsonAsync(
                   "/api/v1/operations/sla-policies",
                   BuildSampleSlaPolicyRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, upsertResp.StatusCode);
            policy = await upsertResp.Content.ReadFromJsonAsync<OperationalSlaPolicyResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("SLA policy response was empty.");
        }

        Assert.Equal("Active", policy.Status);
        Assert.Equal("SLA-2026-STD", policy.PolicyCode);

        using (var listPoliciesResp = await admin.GetAsync("/api/v1/operations/sla-policies?status=Active", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listPoliciesResp.StatusCode);
            var policies = await listPoliciesResp.Content.ReadFromJsonAsync<IReadOnlyList<OperationalSlaPolicyResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(policies);
            Assert.Single(policies);
        }

        using (var archiveResp = await admin.PostAsJsonAsync(
                   $"/api/v1/operations/sla-policies/{policy.Id}/archive",
                   new ArchiveOperationalSlaPolicyRequest(policy.RowVersionBase64, "Superseded by updated SLA"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, archiveResp.StatusCode);
            var archived = await archiveResp.Content.ReadFromJsonAsync<OperationalSlaPolicyResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(archived);
            Assert.Equal("Archived", archived.Status);
        }

        // 6. Diagnostics Bundles: Generate, List, Get, Verify
        OperationalDiagnosticsBundleDetailResponse bundle;
        using (var genResp = await admin.PostAsJsonAsync(
                   "/api/v1/operations/diagnostics-bundles",
                   BuildSampleDiagnosticsBundleRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, genResp.StatusCode);
            bundle = await genResp.Content.ReadFromJsonAsync<OperationalDiagnosticsBundleDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Diagnostics bundle response was empty.");
        }

        Assert.Equal(64, bundle.Summary.ManifestSha256Hex.Length);
        Assert.False(string.IsNullOrWhiteSpace(bundle.ManifestJson));

        using (var listBundlesResp = await admin.GetAsync("/api/v1/operations/diagnostics-bundles", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listBundlesResp.StatusCode);
            var bundles = await listBundlesResp.Content.ReadFromJsonAsync<IReadOnlyList<OperationalDiagnosticsBundleSummaryResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(bundles);
            Assert.Single(bundles);
        }

        using (var getBundleResp = await admin.GetAsync($"/api/v1/operations/diagnostics-bundles/{bundle.Summary.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getBundleResp.StatusCode);
            var fetched = await getBundleResp.Content.ReadFromJsonAsync<OperationalDiagnosticsBundleDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(bundle.Summary.BundleCode, fetched.Summary.BundleCode);
        }

        using (var verifyResp = await admin.GetAsync($"/api/v1/operations/diagnostics-bundles/{bundle.Summary.Id}/verify", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
            var verification = await verifyResp.Content.ReadFromJsonAsync<OperationalDiagnosticsBundleVerificationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(verification);
            Assert.True(verification.IsManifestHashValid);
            Assert.Equal(bundle.Summary.ManifestSha256Hex, verification.ComputedManifestSha256Hex);
        }
    }

    [Fact]
    public async Task OperationsEndpointsReturnRfc9457ProblemDetailsOnValidationNotFoundAndConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OperationsTestWebApplicationFactory(seedData: true);
        using var admin = await AuthenticatedAsync(factory, "ops-admin", "Ops-Admin-2026!", cancellationToken);

        // 400 on invalid rehearsal kind filter
        using (var invalidKind = await admin.GetAsync("/api/v1/operations/rehearsals?kind=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidKind, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid rehearsal outcome filter
        using (var invalidOutcome = await admin.GetAsync("/api/v1/operations/rehearsals?outcome=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidOutcome, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid SLA policy status filter
        using (var invalidStatus = await admin.GetAsync("/api/v1/operations/sla-policies?status=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidStatus, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid rehearsal kind in POST body
        using (var invalidPostKind = await admin.PostAsJsonAsync(
                   "/api/v1/operations/rehearsals",
                   BuildSampleRehearsalRequest() with { Kind = "UnknownDrill" },
                   cancellationToken))
        {
            await AssertProblemAsync(invalidPostKind, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on domain rule violation (invalid 40-char GitCommitSha)
        using (var invalidSha = await admin.PostAsJsonAsync(
                   "/api/v1/operations/rehearsals",
                   BuildSampleRehearsalRequest() with { GitCommitSha = "not-a-sha" },
                   cancellationToken))
        {
            await AssertProblemAsync(invalidSha, HttpStatusCode.BadRequest, OperationsIssueCodes.DomainRuleViolation, cancellationToken);
        }

        // 400 on invalid base64 row version
        using (var invalidRowVersion = await admin.PostAsJsonAsync(
                   "/api/v1/operations/sla-policies/1/archive",
                   new ArchiveOperationalSlaPolicyRequest("not-valid-base64!!!"),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidRowVersion, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid print-model purpose
        using (var invalidPurpose = await admin.GetAsync("/api/v1/operations/health-capacity/print-model?purpose=Fax", cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on empty CommandId
        using (var emptyCmd = await admin.PostAsJsonAsync(
                   "/api/v1/operations/diagnostics-bundles",
                   new GenerateOperationalDiagnosticsBundleRequest(Guid.Empty),
                   cancellationToken))
        {
            await AssertProblemAsync(emptyCmd, HttpStatusCode.BadRequest, OperationsIssueCodes.ValidationFailed, cancellationToken);
        }

        // 409 on stale row version
        var staleRowVersion = Convert.ToBase64String(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
        using (var staleResp = await admin.PostAsJsonAsync(
                   "/api/v1/operations/sla-policies/1/archive",
                   new ArchiveOperationalSlaPolicyRequest(staleRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(staleResp, HttpStatusCode.Conflict, OperationsIssueCodes.ConcurrencyConflict, cancellationToken);
        }

        // 404 on unknown rehearsal
        using (var notFoundRehearsal = await admin.GetAsync("/api/v1/operations/rehearsals/9999", cancellationToken))
        {
            await AssertProblemAsync(notFoundRehearsal, HttpStatusCode.NotFound, OperationsIssueCodes.ResourceNotFound, cancellationToken);
        }

        // 404 on unknown diagnostics bundle
        using (var notFoundBundle = await admin.GetAsync("/api/v1/operations/diagnostics-bundles/9999", cancellationToken))
        {
            await AssertProblemAsync(notFoundBundle, HttpStatusCode.NotFound, OperationsIssueCodes.ResourceNotFound, cancellationToken);
        }

        // 404 on unknown diagnostics bundle verify
        using (var notFoundVerify = await admin.GetAsync("/api/v1/operations/diagnostics-bundles/9999/verify", cancellationToken))
        {
            await AssertProblemAsync(notFoundVerify, HttpStatusCode.NotFound, OperationsIssueCodes.ResourceNotFound, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllOperationsPaths()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new OperationsTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expectedPaths = new[]
        {
            "/api/v1/operations/health-capacity",
            "/api/v1/operations/health-capacity/print-model",
            "/api/v1/operations/releases",
            "/api/v1/operations/rehearsals",
            "/api/v1/operations/rehearsals/{rehearsalId}",
            "/api/v1/operations/rehearsals/{rehearsalId}/print-model",
            "/api/v1/operations/sla-policies",
            "/api/v1/operations/sla-policies/{policyId}/archive",
            "/api/v1/operations/diagnostics-bundles",
            "/api/v1/operations/diagnostics-bundles/{bundleId}",
            "/api/v1/operations/diagnostics-bundles/{bundleId}/verify"
        };

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing path '{path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllOperationsRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var responses = new List<HttpResponseMessage>
        {
            await client.GetAsync("/api/v1/operations/health-capacity", cancellationToken),
            await client.GetAsync("/api/v1/operations/health-capacity/print-model", cancellationToken),
            await client.GetAsync("/api/v1/operations/releases", cancellationToken),
            await client.GetAsync("/api/v1/operations/rehearsals", cancellationToken),
            await client.GetAsync("/api/v1/operations/rehearsals/1", cancellationToken),
            await client.GetAsync("/api/v1/operations/rehearsals/1/print-model", cancellationToken),
            await client.GetAsync("/api/v1/operations/sla-policies", cancellationToken),
            await client.GetAsync("/api/v1/operations/diagnostics-bundles", cancellationToken),
            await client.GetAsync("/api/v1/operations/diagnostics-bundles/1", cancellationToken),
            await client.GetAsync("/api/v1/operations/diagnostics-bundles/1/verify", cancellationToken)
        };

        responses.AddRange(await SendAllOperationsWriteRoutesAsync(client, cancellationToken));
        return responses;
    }

    private static async Task<List<HttpResponseMessage>> SendAllOperationsWriteRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
        [
            await client.PostAsJsonAsync(
                "/api/v1/operations/rehearsals",
                BuildSampleRehearsalRequest(),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/operations/sla-policies",
                BuildSampleSlaPolicyRequest(),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/operations/sla-policies/1/archive",
                new ArchiveOperationalSlaPolicyRequest(SampleRowVersionBase64, "Archive test"),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/operations/diagnostics-bundles",
                BuildSampleDiagnosticsBundleRequest(),
                cancellationToken)
        ];

    private static RecordOperationalRehearsalRequest BuildSampleRehearsalRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            Kind: "BackupRestore",
            ApplicationVersion: "0.14.0",
            SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
            GitCommitSha: SampleGitCommitSha,
            ArtifactSha256: SampleArtifactSha256,
            MeasuredRpoSeconds: 300,
            MeasuredRtoSeconds: 600,
            IntegrityIssueCount: 0,
            TrialBalanceDiff: 0.000m,
            ArReconciliationDiff: 0.000m,
            ApReconciliationDiff: 0.000m,
            DocumentRecoveryPassed: true,
            PrivacyReconciliationPassed: true,
            Notes: "Controlled local LAN rehearsal");

    private static UpsertOperationalSlaPolicyRequest BuildSampleSlaPolicyRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            PolicyCode: "SLA-2026-STD",
            TargetRpoSeconds: 3600,
            TargetRtoSeconds: 7200,
            MaxBackupAgeHours: 24,
            RehearsalCadenceDays: 30,
            MaxDatabaseSizeMb: 8192,
            MaxOutboxBacklogCount: 100,
            Notes: "Standard local LAN SLA");

    private static GenerateOperationalDiagnosticsBundleRequest BuildSampleDiagnosticsBundleRequest() =>
        new(
            CommandId: Guid.NewGuid(),
            Notes: "Routine support diagnostics snapshot");

    private static async Task<HttpClient> AuthenticatedAsync(
        OperationsTestWebApplicationFactory factory,
        string username,
        string secret,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, secret, "OPERATIONS-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();
        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", login.AccessToken);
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

    private sealed class OperationsTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public OperationsTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedData = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var hasher = new AspNetPasswordHashService();
            IdentityStore = new OperationsTestIdentityStore(Store, hasher);
            OperationsStore = new InMemoryEnterpriseOperationsStore(seedData, maintenanceModeEnabled);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public OperationsTestIdentityStore IdentityStore { get; }

        public InMemoryEnterpriseOperationsStore OperationsStore { get; }

        public TestReportCompanySettingsStore CompanyStore { get; }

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
                services.RemoveAll<ICompanySettingsStore>();
                services.AddSingleton<ICompanySettingsStore>(CompanyStore);
                services.RemoveAll<IEnterpriseOperationsStore>();
                services.AddSingleton<IEnterpriseOperationsStore>(OperationsStore);

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class OperationsTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public OperationsTestIdentityStore(IUserIdentityStore inner, IPasswordHashService hasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [991] = new(
                    991,
                    1,
                    "ops-admin",
                    "Operations Administrator",
                    hasher.HashPassword("Ops-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.OperationsView,
                        PermissionKeys.OperationsManage,
                        PermissionKeys.OperationsDiagnosticsExport,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport
                    ]),
                [992] = new(
                    992,
                    1,
                    "ops-other",
                    "Journal Viewer Only",
                    hasher.HashPassword("Ops-Other-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.JournalView]),
                [993] = new(
                    993,
                    1,
                    "ops-viewer",
                    "Operations Viewer",
                    hasher.HashPassword("Ops-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.OperationsView]),
                [994] = new(
                    994,
                    1,
                    "ops-manager",
                    "Operations Manager",
                    hasher.HashPassword("Ops-Manager-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.OperationsManage]),
                [995] = new(
                    995,
                    1,
                    "ops-exporter",
                    "Operations Diagnostics Exporter",
                    hasher.HashPassword("Ops-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.OperationsDiagnosticsExport]),
                [996] = new(
                    996,
                    1,
                    "ops-printer",
                    "Operations Printer",
                    hasher.HashPassword("Ops-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.OperationsView, PermissionKeys.ReportsPrint]),
                [997] = new(
                    997,
                    1,
                    "ops-view-export",
                    "Operations View And Export",
                    hasher.HashPassword("Ops-ViewExport-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.OperationsView, PermissionKeys.OperationsDiagnosticsExport])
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

        public Task WriteSecurityAuditAsync(SecurityAuditEntry entry, CancellationToken cancellationToken) =>
            _inner.WriteSecurityAuditAsync(entry, cancellationToken);
    }

    private sealed class InMemoryEnterpriseOperationsStore : IEnterpriseOperationsStore
    {
        private readonly Lock _gate = new();
        private readonly bool _maintenanceModeEnabled;
        private readonly List<OperationalReleaseHistoryItem> _releases = [];
        private readonly List<OperationalRehearsalRunSnapshot> _rehearsals = [];
        private readonly List<OperationalSlaPolicySnapshot> _slaPolicies = [];
        private readonly List<OperationalDiagnosticsBundleDetailSnapshot> _bundles = [];
        private long _nextRehearsalId = 1;
        private long _nextPolicyId = 1;
        private long _nextBundleId = 1;

        public InMemoryEnterpriseOperationsStore(bool seedData, bool maintenanceModeEnabled)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            var now = new DateTime(2026, 12, 30, 10, 0, 0, DateTimeKind.Utc);

            _releases.Add(new OperationalReleaseHistoryItem(
                Id: 1,
                CompanyId: 1,
                ApplicationVersion: "0.14.0",
                ApiVersion: "1.0",
                SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                GitCommitSha: SampleGitCommitSha,
                ArtifactSha256Hex: SampleArtifactSha256,
                InstalledAtUtc: now,
                InstalledByUserId: 991,
                OperatorNotes: "Controlled local release"));

            if (seedData)
            {
                const string evidenceJson = "{\"kind\":\"BackupRestore\",\"outcome\":\"Passed\"}";
                var evidenceHash = Convert.ToHexString(OperationsRules.ComputeSha256(evidenceJson)).ToLowerInvariant();
                _rehearsals.Add(new OperationalRehearsalRunSnapshot(
                    Id: _nextRehearsalId++,
                    CompanyId: 1,
                    RunCode: "REH-2026-0001",
                    Kind: OperationalRehearsalKind.BackupRestore,
                    Outcome: OperationalRehearsalOutcome.Passed,
                    ApplicationVersion: "0.14.0",
                    SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                    GitCommitSha: SampleGitCommitSha,
                    ArtifactSha256: SampleArtifactSha256,
                    MeasuredRpoSeconds: 300,
                    MeasuredRtoSeconds: 600,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true,
                    EvidenceJson: evidenceJson,
                    EvidenceSha256Hex: evidenceHash,
                    Notes: "Seeded rehearsal",
                    RecordedByUserId: 991,
                    RecordedAtUtc: now,
                    CommandId: Guid.NewGuid()));

                _slaPolicies.Add(new OperationalSlaPolicySnapshot(
                    Id: _nextPolicyId++,
                    CompanyId: 1,
                    PolicyCode: "SLA-SEED-01",
                    Status: OperationalSlaPolicyStatus.Active,
                    TargetRpoSeconds: 3600,
                    TargetRtoSeconds: 7200,
                    MaxBackupAgeHours: 24,
                    RehearsalCadenceDays: 30,
                    MaxDatabaseSizeMb: 8192,
                    MaxOutboxBacklogCount: 100,
                    Notes: "Seeded SLA policy",
                    CreatedByUserId: 991,
                    CreatedAtUtc: now,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: Guid.NewGuid(),
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]));

                const string manifestJson = "{\"bundleCode\":\"DIAG-2026-0001\",\"productionDeploymentClaim\":false}";
                var manifestHash = Convert.ToHexString(OperationsRules.ComputeSha256(manifestJson)).ToLowerInvariant();
                _bundles.Add(new OperationalDiagnosticsBundleDetailSnapshot(
                    new OperationalDiagnosticsBundleSummarySnapshot(
                        Id: _nextBundleId++,
                        CompanyId: 1,
                        BundleCode: "DIAG-2026-0001",
                        ApplicationVersion: "0.14.0",
                        SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                        GitCommitSha: SampleGitCommitSha,
                        ComplianceStatus: OperationalSlaComplianceStatus.Healthy,
                        ManifestSha256Hex: manifestHash,
                        Notes: "Seeded diagnostics bundle",
                        GeneratedByUserId: 991,
                        GeneratedAtUtc: now,
                        CommandId: Guid.NewGuid()),
                    manifestJson));
            }
        }

        public Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
            long companyId,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var latestRelease = _releases.FirstOrDefault(r => r.CompanyId == companyId);
                var activePolicy = _slaPolicies.FirstOrDefault(
                    p => p.CompanyId == companyId && p.Status == OperationalSlaPolicyStatus.Active);
                var lastPassed = _rehearsals
                    .Where(r => r.CompanyId == companyId && r.Outcome == OperationalRehearsalOutcome.Passed)
                    .OrderByDescending(r => r.RecordedAtUtc)
                    .FirstOrDefault();

                var complianceStatus = activePolicy is null
                    ? OperationalSlaComplianceStatus.Unconfigured
                    : OperationalSlaComplianceStatus.Healthy;

                var snapshot = new EnterpriseHealthCapacitySnapshot(
                    CompanyId: companyId,
                    DatabaseReachable: true,
                    SchemaCompatible: true,
                    ExpectedSchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                    AppliedSchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                    MaintenanceModeEnabled: _maintenanceModeEnabled,
                    DatabaseSizeMb: 256,
                    IntegrityIssueCount: 0,
                    PendingOutboxCount: 0,
                    FailedOutboxCount: 0,
                    LatestAuditSealSequenceNo: 42,
                    LatestAuditSealUtc: generatedAtUtc,
                    LatestRelease: latestRelease,
                    ActiveSlaPolicy: activePolicy,
                    LastPassedRehearsalAgeDays: lastPassed is null ? null : 0,
                    LastMeasuredRpoSeconds: lastPassed?.MeasuredRpoSeconds,
                    LastMeasuredRtoSeconds: lastPassed?.MeasuredRtoSeconds,
                    ComplianceStatus: complianceStatus,
                    ComplianceFindings: [],
                    ProductionDeploymentClaim: false,
                    DisclaimerEn: OperationsRules.TargetEnvironmentDisclaimerEn,
                    DisclaimerAr: OperationsRules.TargetEnvironmentDisclaimerAr,
                    GeneratedAtUtc: generatedAtUtc);

                return Task.FromResult(new OperationsResult<EnterpriseHealthCapacitySnapshot>(
                    OperationsOperationStatus.Success,
                    snapshot,
                    []));
            }
        }

        public Task<IReadOnlyList<OperationalReleaseHistoryItem>> ListReleaseHistoryAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<OperationalReleaseHistoryItem>>(
                    _releases.Where(r => r.CompanyId == companyId).ToArray());
            }
        }

        public Task<IReadOnlyList<OperationalRehearsalRunSnapshot>> ListRehearsalsAsync(
            long companyId,
            OperationalRehearsalQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<OperationalRehearsalRunSnapshot> items = _rehearsals.Where(r => r.CompanyId == companyId);
                if (query.Kind.HasValue)
                {
                    items = items.Where(r => r.Kind == query.Kind.Value);
                }

                if (query.Outcome.HasValue)
                {
                    items = items.Where(r => r.Outcome == query.Outcome.Value);
                }

                return Task.FromResult<IReadOnlyList<OperationalRehearsalRunSnapshot>>(items.ToArray());
            }
        }

        public Task<OperationalRehearsalRunSnapshot?> GetRehearsalAsync(
            long companyId,
            long rehearsalId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _rehearsals.FirstOrDefault(r => r.CompanyId == companyId && r.Id == rehearsalId));
            }
        }

        public Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
            OperationsActor actor,
            RecordOperationalRehearsalCommand command,
            OperationalRehearsalEvaluationResult evaluation,
            string canonicalEvidenceJson,
            byte[] evidenceSha256,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _rehearsals.FirstOrDefault(
                    r => r.CompanyId == actor.CompanyId && r.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(new OperationsResult<OperationalRehearsalRunSnapshot>(
                        OperationsOperationStatus.Success,
                        existing,
                        []));
                }

                var id = _nextRehearsalId++;
                var created = new OperationalRehearsalRunSnapshot(
                    Id: id,
                    CompanyId: actor.CompanyId,
                    RunCode: $"REH-2026-{id:0000}",
                    Kind: command.Kind,
                    Outcome: evaluation.Outcome,
                    ApplicationVersion: command.ApplicationVersion.Trim(),
                    SchemaVersion: command.SchemaVersion.Trim(),
                    GitCommitSha: command.GitCommitSha.Trim().ToLowerInvariant(),
                    ArtifactSha256: command.ArtifactSha256.Trim().ToLowerInvariant(),
                    MeasuredRpoSeconds: command.MeasuredRpoSeconds,
                    MeasuredRtoSeconds: command.MeasuredRtoSeconds,
                    IntegrityIssueCount: command.IntegrityIssueCount,
                    TrialBalanceDiff: command.TrialBalanceDiff,
                    ArReconciliationDiff: command.ArReconciliationDiff,
                    ApReconciliationDiff: command.ApReconciliationDiff,
                    DocumentRecoveryPassed: command.DocumentRecoveryPassed,
                    PrivacyReconciliationPassed: command.PrivacyReconciliationPassed,
                    EvidenceJson: canonicalEvidenceJson,
                    EvidenceSha256Hex: Convert.ToHexString(evidenceSha256).ToLowerInvariant(),
                    Notes: command.Notes,
                    RecordedByUserId: actor.UserId,
                    RecordedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    CommandId: command.CommandId);

                _rehearsals.Add(created);
                return Task.FromResult(new OperationsResult<OperationalRehearsalRunSnapshot>(
                    OperationsOperationStatus.Success,
                    created,
                    []));
            }
        }

        public Task<IReadOnlyList<OperationalSlaPolicySnapshot>> ListSlaPoliciesAsync(
            long companyId,
            OperationalSlaPolicyQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<OperationalSlaPolicySnapshot> items = _slaPolicies.Where(p => p.CompanyId == companyId);
                if (query.Status.HasValue)
                {
                    items = items.Where(p => p.Status == query.Status.Value);
                }

                return Task.FromResult<IReadOnlyList<OperationalSlaPolicySnapshot>>(items.ToArray());
            }
        }

        public Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
            OperationsActor actor,
            UpsertOperationalSlaPolicyCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existingByCmd = _slaPolicies.FirstOrDefault(
                    p => p.CompanyId == actor.CompanyId && p.CommandId == command.CommandId);
                if (existingByCmd is not null)
                {
                    return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                        OperationsOperationStatus.Success,
                        existingByCmd,
                        []));
                }

                var activeIndex = _slaPolicies.FindIndex(
                    p => p.CompanyId == actor.CompanyId && p.Status == OperationalSlaPolicyStatus.Active);
                if (activeIndex >= 0)
                {
                    var current = _slaPolicies[activeIndex];
                    var updated = current with
                    {
                        TargetRpoSeconds = command.TargetRpoSeconds,
                        TargetRtoSeconds = command.TargetRtoSeconds,
                        MaxBackupAgeHours = command.MaxBackupAgeHours,
                        RehearsalCadenceDays = command.RehearsalCadenceDays,
                        MaxDatabaseSizeMb = command.MaxDatabaseSizeMb,
                        MaxOutboxBacklogCount = command.MaxOutboxBacklogCount,
                        Notes = command.Notes,
                        UpdatedByUserId = actor.UserId,
                        UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                        CommandId = command.CommandId,
                        RowVersion = [0, 0, 0, 0, 0, 0, 0, 2]
                    };
                    _slaPolicies[activeIndex] = updated;
                    return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                        OperationsOperationStatus.Success,
                        updated,
                        []));
                }

                var created = new OperationalSlaPolicySnapshot(
                    Id: _nextPolicyId++,
                    CompanyId: actor.CompanyId,
                    PolicyCode: command.PolicyCode.Trim(),
                    Status: OperationalSlaPolicyStatus.Active,
                    TargetRpoSeconds: command.TargetRpoSeconds,
                    TargetRtoSeconds: command.TargetRtoSeconds,
                    MaxBackupAgeHours: command.MaxBackupAgeHours,
                    RehearsalCadenceDays: command.RehearsalCadenceDays,
                    MaxDatabaseSizeMb: command.MaxDatabaseSizeMb,
                    MaxOutboxBacklogCount: command.MaxOutboxBacklogCount,
                    Notes: command.Notes,
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    CommandId: command.CommandId,
                    RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

                _slaPolicies.Add(created);
                return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                    OperationsOperationStatus.Success,
                    created,
                    []));
            }
        }

        public Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
            OperationsActor actor,
            long policyId,
            ArchiveOperationalSlaPolicyCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _slaPolicies.FindIndex(p => p.CompanyId == actor.CompanyId && p.Id == policyId);
                if (index < 0)
                {
                    return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                        OperationsOperationStatus.NotFound,
                        null,
                        [new OperationsIssue(OperationsIssueCodes.ResourceNotFound, "SLA policy not found.")]));
                }

                var current = _slaPolicies[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                        OperationsOperationStatus.ConcurrencyConflict,
                        null,
                        [new OperationsIssue(OperationsIssueCodes.ConcurrencyConflict, "SLA policy was modified concurrently.")]));
                }

                if (current.Status == OperationalSlaPolicyStatus.Archived)
                {
                    return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                        OperationsOperationStatus.Conflict,
                        null,
                        [new OperationsIssue(OperationsIssueCodes.PolicyAlreadyArchived, "SLA policy is already archived.")]));
                }

                var updated = current with
                {
                    Status = OperationalSlaPolicyStatus.Archived,
                    Notes = command.Notes ?? current.Notes,
                    UpdatedByUserId = actor.UserId,
                    UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RowVersion = [0, 0, 0, 0, 0, 0, 0, 2]
                };

                _slaPolicies[index] = updated;
                return Task.FromResult(new OperationsResult<OperationalSlaPolicySnapshot>(
                    OperationsOperationStatus.Success,
                    updated,
                    []));
            }
        }

        public Task<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>> ListDiagnosticsBundlesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>>(
                    _bundles.Where(b => b.Summary.CompanyId == companyId).Select(b => b.Summary).ToArray());
            }
        }

        public Task<OperationalDiagnosticsBundleDetailSnapshot?> GetDiagnosticsBundleAsync(
            long companyId,
            long bundleId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    _bundles.FirstOrDefault(b => b.Summary.CompanyId == companyId && b.Summary.Id == bundleId));
            }
        }

        public Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
            OperationsActor actor,
            GenerateOperationalDiagnosticsBundleCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _bundles.FirstOrDefault(
                    b => b.Summary.CompanyId == actor.CompanyId && b.Summary.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(new OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>(
                        OperationsOperationStatus.Success,
                        existing,
                        []));
                }

                var id = _nextBundleId++;
                var bundleCode = $"DIAG-2026-{id:0000}";
                var manifestJson = OperationsRules.SanitizeDiagnosticsJson(JsonSerializer.Serialize(new
                {
                    bundleCode,
                    applicationVersion = "0.14.0",
                    schemaVersion = "20261230080905_AddEnterpriseOperationsPersistence",
                    gitCommitSha = SampleGitCommitSha,
                    productionDeploymentClaim = false
                }));
                var hashHex = Convert.ToHexString(OperationsRules.ComputeSha256(manifestJson)).ToLowerInvariant();

                var detail = new OperationalDiagnosticsBundleDetailSnapshot(
                    new OperationalDiagnosticsBundleSummarySnapshot(
                        Id: id,
                        CompanyId: actor.CompanyId,
                        BundleCode: bundleCode,
                        ApplicationVersion: "0.14.0",
                        SchemaVersion: "20261230080905_AddEnterpriseOperationsPersistence",
                        GitCommitSha: SampleGitCommitSha,
                        ComplianceStatus: OperationalSlaComplianceStatus.Healthy,
                        ManifestSha256Hex: hashHex,
                        Notes: command.Notes,
                        GeneratedByUserId: actor.UserId,
                        GeneratedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                        CommandId: command.CommandId),
                    manifestJson);

                _bundles.Add(detail);
                return Task.FromResult(new OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>(
                    OperationsOperationStatus.Success,
                    detail,
                    []));
            }
        }

        public Task<OperationalDiagnosticsBundleVerificationSnapshot?> VerifyDiagnosticsBundleAsync(
            long companyId,
            long bundleId,
            DateTime verifiedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var bundle = _bundles.FirstOrDefault(
                    b => b.Summary.CompanyId == companyId && b.Summary.Id == bundleId);
                if (bundle is null)
                {
                    return Task.FromResult<OperationalDiagnosticsBundleVerificationSnapshot?>(null);
                }

                var computedHex = Convert.ToHexString(OperationsRules.ComputeSha256(bundle.ManifestJson)).ToLowerInvariant();
                var isValid = string.Equals(bundle.Summary.ManifestSha256Hex, computedHex, StringComparison.OrdinalIgnoreCase);

                return Task.FromResult<OperationalDiagnosticsBundleVerificationSnapshot?>(
                    new OperationalDiagnosticsBundleVerificationSnapshot(
                        BundleId: bundle.Summary.Id,
                        CompanyId: bundle.Summary.CompanyId,
                        BundleCode: bundle.Summary.BundleCode,
                        IsManifestHashValid: isValid,
                        ExpectedManifestSha256Hex: bundle.Summary.ManifestSha256Hex,
                        ComputedManifestSha256Hex: computedHex,
                        VerifiedAtUtc: verifiedAtUtc,
                        FailureReason: isValid ? null : "Manifest hash mismatch."));
            }
        }
    }
}
