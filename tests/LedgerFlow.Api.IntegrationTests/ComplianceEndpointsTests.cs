using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Compliance;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ComplianceEndpointsTests
{
    private const string ForbiddenCode = "COMPLIANCE_FORBIDDEN";
    private static readonly string SampleRowVersionBase64 = Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });

    [Fact]
    public async Task ComplianceRoutesRequireAuthenticationAndEnforceGranularPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new ComplianceTestWebApplicationFactory(seedData: true);

        using var anonymous = factory.CreateClient();
        using var journalOnly = await AuthenticatedAsync(factory, "comp-other", "Comp-Other-2026!", cancellationToken);
        using var complianceViewer = await AuthenticatedAsync(factory, "comp-viewer", "Comp-Viewer-2026!", cancellationToken);
        using var auditViewer = await AuthenticatedAsync(factory, "comp-audit-viewer", "Comp-AuditView-2026!", cancellationToken);
        using var auditSealer = await AuthenticatedAsync(factory, "comp-sealer", "Comp-Sealer-2026!", cancellationToken);
        using var complianceManager = await AuthenticatedAsync(factory, "comp-manager", "Comp-Manager-2026!", cancellationToken);
        using var complianceAttester = await AuthenticatedAsync(factory, "comp-attester", "Comp-Attester-2026!", cancellationToken);
        using var auditExporter = await AuthenticatedAsync(factory, "comp-exporter", "Comp-Exporter-2026!", cancellationToken);
        using var printer = await AuthenticatedAsync(factory, "comp-printer", "Comp-Printer-2026!", cancellationToken);
        using var reportExporter = await AuthenticatedAsync(factory, "comp-report-exporter", "Comp-RepExport-2026!", cancellationToken);

        // 1. Anonymous gets 401 on all 17 routes
        var anonymousResponses = await SendAllComplianceRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(17, anonymousResponses.Count);
            Assert.All(anonymousResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in anonymousResponses)
            {
                response.Dispose();
            }
        }

        // 2. Unrelated permission (Journal.View) gets 403 on all 17 routes
        var otherResponses = await SendAllComplianceRoutesAsync(journalOnly, cancellationToken);
        try
        {
            Assert.Equal(17, otherResponses.Count);
            Assert.All(otherResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in otherResponses)
            {
                response.Dispose();
            }
        }

        // 3. Compliance.View allows dashboard, findings, attestations; denies Audit.View routes, print-models, and all 7 writes
        foreach (var url in new[]
                 {
                     "/api/v1/compliance/dashboard",
                     "/api/v1/compliance/findings",
                     "/api/v1/compliance/attestations"
                 })
        {
            using var ok = await complianceViewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var url in new[]
                 {
                     "/api/v1/compliance/seals",
                     "/api/v1/compliance/seals/verify",
                     "/api/v1/compliance/evidence-packs",
                     "/api/v1/compliance/evidence-packs/1",
                     "/api/v1/compliance/evidence-packs/1/verify",
                     "/api/v1/compliance/evidence-packs/1/print-model?purpose=Print"
                 })
        {
            using var denied = await complianceViewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using (var dashboardPrintDenied = await complianceViewer.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(dashboardPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        var compViewerWrites = await SendAllComplianceWriteRoutesAsync(complianceViewer, cancellationToken);
        try
        {
            Assert.Equal(7, compViewerWrites.Count);
            Assert.All(compViewerWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in compViewerWrites)
            {
                response.Dispose();
            }
        }

        // 4. Audit.View allows seals, seals/verify, evidence-packs, pack detail, pack verify; denies Compliance.View routes, print-models, and all 7 writes
        foreach (var url in new[]
                 {
                     "/api/v1/compliance/seals",
                     "/api/v1/compliance/seals/verify",
                     "/api/v1/compliance/evidence-packs",
                     "/api/v1/compliance/evidence-packs/1",
                     "/api/v1/compliance/evidence-packs/1/verify"
                 })
        {
            using var ok = await auditViewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var url in new[]
                 {
                     "/api/v1/compliance/dashboard",
                     "/api/v1/compliance/findings",
                     "/api/v1/compliance/attestations"
                 })
        {
            using var denied = await auditViewer.GetAsync(url, cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        }

        using (var packPrintDenied = await auditViewer.GetAsync("/api/v1/compliance/evidence-packs/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(packPrintDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        // 5. Granular write permissions: Audit.Seal, Compliance.Manage, Compliance.Attest, Audit.Export
        using (var sealAllowed = await auditSealer.PostAsJsonAsync(
                   "/api/v1/compliance/seals",
                   new SealAuditChainRequest(Guid.NewGuid(), "Granular seal test"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, sealAllowed.StatusCode);
        }

        using (var sealerCannotScan = await auditSealer.PostAsJsonAsync(
                   "/api/v1/compliance/scans",
                   new RunComplianceScanRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, sealerCannotScan.StatusCode);
        }

        using (var sealerCannotExport = await auditSealer.PostAsJsonAsync(
                   "/api/v1/compliance/evidence-packs",
                   BuildSamplePackRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, sealerCannotExport.StatusCode);
        }

        using (var managerCanScan = await complianceManager.PostAsJsonAsync(
                   "/api/v1/compliance/scans",
                   new RunComplianceScanRequest(Notes: "Manager scan"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, managerCanScan.StatusCode);
        }

        using (var managerCannotAttest = await complianceManager.PostAsJsonAsync(
                   "/api/v1/compliance/attestations",
                   BuildSampleAttestationRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, managerCannotAttest.StatusCode);
        }

        using (var attesterCanRecord = await complianceAttester.PostAsJsonAsync(
                   "/api/v1/compliance/attestations",
                   BuildSampleAttestationRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, attesterCanRecord.StatusCode);
        }

        using (var attesterCannotSeal = await complianceAttester.PostAsJsonAsync(
                   "/api/v1/compliance/seals",
                   new SealAuditChainRequest(Guid.NewGuid()),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, attesterCannotSeal.StatusCode);
        }

        using (var exporterCanGenerate = await auditExporter.PostAsJsonAsync(
                   "/api/v1/compliance/evidence-packs",
                   BuildSamplePackRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, exporterCanGenerate.StatusCode);
        }

        using (var exporterCannotAttest = await auditExporter.PostAsJsonAsync(
                   "/api/v1/compliance/attestations",
                   BuildSampleAttestationRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.Forbidden, exporterCannotAttest.StatusCode);
        }

        // 6. Print vs Export permission gating on print-models
        using (var execPrintOk = await printer.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, execPrintOk.StatusCode);
        }

        using (var packPrintOk = await printer.GetAsync("/api/v1/compliance/evidence-packs/1/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packPrintOk.StatusCode);
        }

        using (var execExportDenied = await printer.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(execExportDenied, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }

        using (var execExportOk = await reportExporter.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, execExportOk.StatusCode);
        }

        using (var packExportOk = await reportExporter.GetAsync("/api/v1/compliance/evidence-packs/1/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packExportOk.StatusCode);
        }

        using (var packPrintDeniedForExporter = await reportExporter.GetAsync("/api/v1/compliance/evidence-packs/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(packPrintDeniedForExporter, HttpStatusCode.Forbidden, ForbiddenCode, cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksAllSevenComplianceWritesWith503WhileKeepingAllTenReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new ComplianceTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedData: true);
        using var admin = await AuthenticatedAsync(factory, "comp-admin", "Comp-Admin-2026!", cancellationToken);

        var blockedWrites = await SendAllComplianceWriteRoutesAsync(admin, cancellationToken);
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

        var allowedReads = new List<HttpResponseMessage>
        {
            await admin.GetAsync("/api/v1/compliance/dashboard", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/seals", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/seals/verify", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/findings", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/attestations", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/evidence-packs", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/evidence-packs/1", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/evidence-packs/1/verify", cancellationToken),
            await admin.GetAsync("/api/v1/compliance/evidence-packs/1/print-model?purpose=Export", cancellationToken)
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
    public async Task EndToEndComplianceLifecycleSealsScansFindingsAttestationsEvidencePacksAndPrintModelsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new ComplianceTestWebApplicationFactory(seedData: false);
        using var admin = await AuthenticatedAsync(factory, "comp-admin", "Comp-Admin-2026!", cancellationToken);

        // 1. Seal audit chain
        AuditChainSealResponse seal;
        using (var sealResp = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/seals",
                   new SealAuditChainRequest(Guid.NewGuid(), "Month-end audit chain seal"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, sealResp.StatusCode);
            seal = await sealResp.Content.ReadFromJsonAsync<AuditChainSealResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Seal response was empty.");
        }

        Assert.Equal(1, seal.SequenceNo);
        Assert.Equal(64, seal.SealHashSha256Hex.Length);

        // List seals
        using (var listSealsResp = await admin.GetAsync("/api/v1/compliance/seals", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listSealsResp.StatusCode);
            var seals = await listSealsResp.Content.ReadFromJsonAsync<IReadOnlyList<AuditChainSealResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(seals);
            Assert.Single(seals);
        }

        // Verify audit chain
        using (var verifyResp = await admin.GetAsync("/api/v1/compliance/seals/verify", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, verifyResp.StatusCode);
            var verification = await verifyResp.Content.ReadFromJsonAsync<AuditChainVerificationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(verification);
            Assert.True(verification.IsValid);
            Assert.Equal(1, verification.VerifiedSealCount);
        }

        // 2. Run compliance scan
        ComplianceScanSummaryResponse scan;
        using (var scanResp = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/scans",
                   new RunComplianceScanRequest(Notes: "Quarterly compliance scan"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, scanResp.StatusCode);
            scan = await scanResp.Content.ReadFromJsonAsync<ComplianceScanSummaryResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Scan response was empty.");
        }

        Assert.Equal(1, scan.NewFindingsCreated);
        var finding = Assert.Single(scan.Findings);
        Assert.Equal("Open", finding.Status);

        // List findings with filters
        using (var listFindingsResp = await admin.GetAsync(
                   "/api/v1/compliance/findings?category=SegregationOfDuties&severity=High&status=Open",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listFindingsResp.StatusCode);
            var findings = await listFindingsResp.Content.ReadFromJsonAsync<IReadOnlyList<ComplianceFindingResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(findings);
            var listed = Assert.Single(findings);
            Assert.Equal(finding.Id, listed.Id);
        }

        // Acknowledge finding
        ComplianceFindingResponse acknowledged;
        using (var ackResp = await admin.PostAsJsonAsync(
                   $"/api/v1/compliance/findings/{finding.Id}/acknowledge",
                   new AcknowledgeComplianceFindingRequest("Assigned to security lead", finding.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, ackResp.StatusCode);
            acknowledged = await ackResp.Content.ReadFromJsonAsync<ComplianceFindingResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Acknowledge response was empty.");
        }

        Assert.Equal("Acknowledged", acknowledged.Status);
        Assert.NotNull(acknowledged.AcknowledgedAtUtc);

        // Resolve finding
        ComplianceFindingResponse resolved;
        using (var resolveResp = await admin.PostAsJsonAsync(
                   $"/api/v1/compliance/findings/{finding.Id}/resolve",
                   new ResolveComplianceFindingRequest("Removed conflicting role assignment", acknowledged.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, resolveResp.StatusCode);
            resolved = await resolveResp.Content.ReadFromJsonAsync<ComplianceFindingResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Resolve response was empty.");
        }

        Assert.Equal("Resolved", resolved.Status);
        Assert.Equal("Removed conflicting role assignment", resolved.ResolutionNotes);

        // 3. Record compliance attestation
        ComplianceAttestationResponse attestation;
        using (var attestResp = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/attestations",
                   BuildSampleAttestationRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, attestResp.StatusCode);
            attestation = await attestResp.Content.ReadFromJsonAsync<ComplianceAttestationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Attestation response was empty.");
        }

        Assert.Equal("Active", attestation.Status);
        Assert.Equal("PR-MARKET", attestation.CheckpointKey);

        // List attestations
        using (var listAttResp = await admin.GetAsync(
                   "/api/v1/compliance/attestations?checkpointKey=PR-MARKET&status=Active",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listAttResp.StatusCode);
            var attestations = await listAttResp.Content.ReadFromJsonAsync<IReadOnlyList<ComplianceAttestationResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(attestations);
            Assert.Single(attestations);
        }

        // 4. Unified compliance dashboard & print-model
        using (var dashResp = await admin.GetAsync("/api/v1/compliance/dashboard", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, dashResp.StatusCode);
            var dashboard = await dashResp.Content.ReadFromJsonAsync<ComplianceDashboardResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(dashboard);
            Assert.Equal(1, dashboard.TotalAuditSeals);
            Assert.Equal(1, dashboard.ResolvedFindingsCount);
            Assert.Equal(1, dashboard.ActiveAttestationsCount);
            Assert.NotEmpty(dashboard.Checkpoints);
        }

        using (var dashPrintResp = await admin.GetAsync(
                   "/api/v1/compliance/dashboard/print-model?purpose=Print",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, dashPrintResp.StatusCode);
            var model = await dashPrintResp.Content.ReadFromJsonAsync<ComplianceExecutivePrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Print", model.Purpose);
            Assert.Equal(CompliancePrintDocumentTypes.ExecutiveComplianceSummary, model.Context.DocumentType);
            Assert.True(model.Context.IsOfficial);
            Assert.Single(model.ActiveAttestations);
        }

        // 5. Generate, list, get, verify, and print-model auditor evidence pack
        AuditEvidencePackDetailResponse pack;
        using (var genPackResp = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/evidence-packs",
                   BuildSamplePackRequest(),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, genPackResp.StatusCode);
            pack = await genPackResp.Content.ReadFromJsonAsync<AuditEvidencePackDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Evidence pack response was empty.");
        }

        Assert.Equal(64, pack.Summary.ManifestSha256Hex.Length);
        Assert.False(string.IsNullOrWhiteSpace(pack.ManifestJson));

        using (var listPacksResp = await admin.GetAsync("/api/v1/compliance/evidence-packs", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listPacksResp.StatusCode);
            var packs = await listPacksResp.Content.ReadFromJsonAsync<IReadOnlyList<AuditEvidencePackSummaryResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(packs);
            Assert.Single(packs);
        }

        using (var getPackResp = await admin.GetAsync($"/api/v1/compliance/evidence-packs/{pack.Summary.Id}", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, getPackResp.StatusCode);
            var fetched = await getPackResp.Content.ReadFromJsonAsync<AuditEvidencePackDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(fetched);
            Assert.Equal(pack.Summary.PackCode, fetched.Summary.PackCode);
        }

        using (var verifyPackResp = await admin.GetAsync($"/api/v1/compliance/evidence-packs/{pack.Summary.Id}/verify", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, verifyPackResp.StatusCode);
            var verification = await verifyPackResp.Content.ReadFromJsonAsync<AuditEvidencePackVerificationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(verification);
            Assert.True(verification.IsManifestHashValid);
            Assert.Equal(pack.Summary.ManifestSha256Hex, verification.ComputedManifestSha256Hex);
        }

        using (var packPrintResp = await admin.GetAsync(
                   $"/api/v1/compliance/evidence-packs/{pack.Summary.Id}/print-model?purpose=Export",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, packPrintResp.StatusCode);
            var model = await packPrintResp.Content.ReadFromJsonAsync<ComplianceEvidencePackPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Export", model.Purpose);
            Assert.Equal(CompliancePrintDocumentTypes.AuditEvidencePackSummary, model.Context.DocumentType);
            Assert.True(model.Context.IsOfficial);
            Assert.True(model.Verification.IsManifestHashValid);
        }

        // 6. Revoke attestation
        using (var revokeResp = await admin.PostAsJsonAsync(
                   $"/api/v1/compliance/attestations/{attestation.Id}/revoke",
                   new RevokeComplianceAttestationRequest("Superseded by annual re-attestation", attestation.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);
            var revoked = await revokeResp.Content.ReadFromJsonAsync<ComplianceAttestationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(revoked);
            Assert.Equal("Revoked", revoked.Status);
            Assert.Equal("Superseded by annual re-attestation", revoked.RevocationReason);
        }
    }

    [Fact]
    public async Task ComplianceEndpointsReturnRfc9457ProblemDetailsOnValidationNotFoundAndConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new ComplianceTestWebApplicationFactory(seedData: true);
        using var admin = await AuthenticatedAsync(factory, "comp-admin", "Comp-Admin-2026!", cancellationToken);

        // 400 on invalid finding category filter
        using (var invalidCategory = await admin.GetAsync("/api/v1/compliance/findings?category=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidCategory, HttpStatusCode.BadRequest, ComplianceIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid finding status filter
        using (var invalidStatus = await admin.GetAsync("/api/v1/compliance/findings?status=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidStatus, HttpStatusCode.BadRequest, ComplianceIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid base64 row version
        using (var invalidRowVersion = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/findings/1/acknowledge",
                   new AcknowledgeComplianceFindingRequest("Notes", "not-valid-base64!!!"),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidRowVersion, HttpStatusCode.BadRequest, ComplianceIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid print-model purpose
        using (var invalidPurpose = await admin.GetAsync("/api/v1/compliance/dashboard/print-model?purpose=Fax", cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, ComplianceIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on empty CommandId
        using (var emptyCmd = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/seals",
                   new SealAuditChainRequest(Guid.Empty, "Missing command id"),
                   cancellationToken))
        {
            await AssertProblemAsync(emptyCmd, HttpStatusCode.BadRequest, ComplianceIssueCodes.ValidationFailed, cancellationToken);
        }

        // 409 on stale row version
        var staleRowVersion = Convert.ToBase64String(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
        using (var staleResp = await admin.PostAsJsonAsync(
                   "/api/v1/compliance/findings/1/acknowledge",
                   new AcknowledgeComplianceFindingRequest("Stale", staleRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(staleResp, HttpStatusCode.Conflict, ComplianceIssueCodes.ConcurrencyConflict, cancellationToken);
        }

        // 404 on unknown evidence pack
        using (var notFoundPack = await admin.GetAsync("/api/v1/compliance/evidence-packs/9999", cancellationToken))
        {
            await AssertProblemAsync(notFoundPack, HttpStatusCode.NotFound, ComplianceIssueCodes.ResourceNotFound, cancellationToken);
        }

        // 404 on unknown evidence pack verify
        using (var notFoundVerify = await admin.GetAsync("/api/v1/compliance/evidence-packs/9999/verify", cancellationToken))
        {
            await AssertProblemAsync(notFoundVerify, HttpStatusCode.NotFound, ComplianceIssueCodes.ResourceNotFound, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllCompliancePaths()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new ComplianceTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expectedPaths = new[]
        {
            "/api/v1/compliance/dashboard",
            "/api/v1/compliance/dashboard/print-model",
            "/api/v1/compliance/seals",
            "/api/v1/compliance/seals/verify",
            "/api/v1/compliance/scans",
            "/api/v1/compliance/findings",
            "/api/v1/compliance/findings/{findingId}/acknowledge",
            "/api/v1/compliance/findings/{findingId}/resolve",
            "/api/v1/compliance/attestations",
            "/api/v1/compliance/attestations/{attestationId}/revoke",
            "/api/v1/compliance/evidence-packs",
            "/api/v1/compliance/evidence-packs/{packId}",
            "/api/v1/compliance/evidence-packs/{packId}/verify",
            "/api/v1/compliance/evidence-packs/{packId}/print-model"
        };

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing path '{path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllComplianceRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var responses = new List<HttpResponseMessage>
        {
            await client.GetAsync("/api/v1/compliance/dashboard", cancellationToken),
            await client.GetAsync("/api/v1/compliance/dashboard/print-model", cancellationToken),
            await client.GetAsync("/api/v1/compliance/seals", cancellationToken),
            await client.GetAsync("/api/v1/compliance/seals/verify", cancellationToken),
            await client.GetAsync("/api/v1/compliance/findings", cancellationToken),
            await client.GetAsync("/api/v1/compliance/attestations", cancellationToken),
            await client.GetAsync("/api/v1/compliance/evidence-packs", cancellationToken),
            await client.GetAsync("/api/v1/compliance/evidence-packs/1", cancellationToken),
            await client.GetAsync("/api/v1/compliance/evidence-packs/1/verify", cancellationToken),
            await client.GetAsync("/api/v1/compliance/evidence-packs/1/print-model", cancellationToken)
        };

        responses.AddRange(await SendAllComplianceWriteRoutesAsync(client, cancellationToken));
        return responses;
    }

    private static async Task<List<HttpResponseMessage>> SendAllComplianceWriteRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken) =>
        [
            await client.PostAsJsonAsync(
                "/api/v1/compliance/seals",
                new SealAuditChainRequest(Guid.NewGuid(), "Test seal"),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/scans",
                new RunComplianceScanRequest(Notes: "Test scan"),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/findings/1/acknowledge",
                new AcknowledgeComplianceFindingRequest("Ack", SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/findings/1/resolve",
                new ResolveComplianceFindingRequest("Resolved", SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/attestations",
                BuildSampleAttestationRequest(),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/attestations/1/revoke",
                new RevokeComplianceAttestationRequest("Revoked", SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/compliance/evidence-packs",
                BuildSamplePackRequest(),
                cancellationToken)
        ];

    private static RecordComplianceAttestationRequest BuildSampleAttestationRequest()
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return new RecordComplianceAttestationRequest(
            CheckpointKey: ComplianceRules.MarketCheckpointKey,
            ScopeDescription: "Annual Jordan market readiness review",
            AuthorityReference: "JO-CPA-REVIEW-2026-01",
            AttestedBy: "Amman Licensed Auditor",
            AttestedOn: today,
            ValidUntil: today.AddDays(180),
            IsExternalProfessionalSignOff: true,
            ResidualRisks: "None material");
    }

    private static GenerateAuditEvidencePackRequest BuildSamplePackRequest()
    {
        var now = DateTime.UtcNow;
        return new GenerateAuditEvidencePackRequest(
            CommandId: Guid.NewGuid(),
            FromUtc: now.AddDays(-30),
            ToUtc: now,
            FiscalYearId: 1,
            Notes: "External auditor pack");
    }

    private static async Task<HttpClient> AuthenticatedAsync(
        ComplianceTestWebApplicationFactory factory,
        string username,
        string secret,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, secret, "COMPLIANCE-TEST"),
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

    private sealed class ComplianceTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public ComplianceTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedData = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var hasher = new AspNetPasswordHashService();
            IdentityStore = new ComplianceTestIdentityStore(Store, hasher);
            ComplianceStore = new InMemoryAuditComplianceStore(seedData);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public ComplianceTestIdentityStore IdentityStore { get; }

        public InMemoryAuditComplianceStore ComplianceStore { get; }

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
                services.RemoveAll<IAuditComplianceStore>();
                services.AddSingleton<IAuditComplianceStore>(ComplianceStore);

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class ComplianceTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public ComplianceTestIdentityStore(IUserIdentityStore inner, IPasswordHashService hasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [971] = new(
                    971,
                    1,
                    "comp-admin",
                    "Compliance Administrator",
                    hasher.HashPassword("Comp-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.AuditView,
                        PermissionKeys.AuditSeal,
                        PermissionKeys.AuditExport,
                        PermissionKeys.ComplianceView,
                        PermissionKeys.ComplianceManage,
                        PermissionKeys.ComplianceAttest,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport
                    ]),
                [972] = new(
                    972,
                    1,
                    "comp-other",
                    "Journal Viewer Only",
                    hasher.HashPassword("Comp-Other-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.JournalView]),
                [973] = new(
                    973,
                    1,
                    "comp-viewer",
                    "Compliance Viewer",
                    hasher.HashPassword("Comp-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ComplianceView]),
                [974] = new(
                    974,
                    1,
                    "comp-audit-viewer",
                    "Audit Viewer",
                    hasher.HashPassword("Comp-AuditView-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AuditView]),
                [975] = new(
                    975,
                    1,
                    "comp-sealer",
                    "Audit Sealer",
                    hasher.HashPassword("Comp-Sealer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AuditSeal]),
                [976] = new(
                    976,
                    1,
                    "comp-manager",
                    "Compliance Manager",
                    hasher.HashPassword("Comp-Manager-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ComplianceManage]),
                [977] = new(
                    977,
                    1,
                    "comp-attester",
                    "Compliance Attester",
                    hasher.HashPassword("Comp-Attester-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ComplianceAttest]),
                [978] = new(
                    978,
                    1,
                    "comp-exporter",
                    "Audit Exporter",
                    hasher.HashPassword("Comp-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.AuditExport]),
                [979] = new(
                    979,
                    1,
                    "comp-printer",
                    "Compliance Printer",
                    hasher.HashPassword("Comp-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ComplianceView, PermissionKeys.AuditView, PermissionKeys.ReportsPrint]),
                [980] = new(
                    980,
                    1,
                    "comp-report-exporter",
                    "Compliance Report Exporter",
                    hasher.HashPassword("Comp-RepExport-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.ComplianceView, PermissionKeys.AuditView, PermissionKeys.ReportsExport])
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

    private sealed class InMemoryAuditComplianceStore : IAuditComplianceStore
    {
        private readonly object _gate = new();
        private readonly List<AuditChainSealSnapshot> _seals = [];
        private readonly List<ComplianceFindingSnapshot> _findings = [];
        private readonly List<ComplianceAttestationSnapshot> _attestations = [];
        private readonly List<AuditEvidencePackDetailSnapshot> _packs = [];
        private long _nextSealId = 1;
        private long _nextFindingId = 1;
        private long _nextAttestationId = 1;
        private long _nextPackId = 1;
        private long _rowVersionCounter = 1;

        public InMemoryAuditComplianceStore(bool seedData)
        {
            if (!seedData)
            {
                return;
            }

            var now = DateTime.UtcNow;
            var today = DateOnly.FromDateTime(now);

            _seals.Add(new AuditChainSealSnapshot(
                Id: _nextSealId++,
                CompanyId: 1,
                SequenceNo: 1,
                FromAuditEventId: 1,
                ToAuditEventId: 10,
                EventCount: 10,
                PreviousSealHashSha256Hex: new string('0', 64),
                ChainRootSha256Hex: ComputeHex("seed-chain-root-1"),
                SealHashSha256Hex: ComputeHex("seed-seal-1"),
                SealedByUserId: 971,
                SealedAtUtc: now.AddHours(-1),
                Notes: "Seed seal",
                CommandId: Guid.NewGuid()));

            _findings.Add(new ComplianceFindingSnapshot(
                Id: _nextFindingId++,
                CompanyId: 1,
                FindingCode: "FND-2026-0001",
                Category: ComplianceFindingCategory.SegregationOfDuties,
                Severity: ComplianceFindingSeverity.High,
                Status: ComplianceFindingStatus.Open,
                SubjectType: "User",
                SubjectId: 10,
                Title: "Seed SoD conflict",
                Details: "User holds both Journal.Create and Journal.Post.",
                FingerprintSha256Hex: ComputeHex("seed-finding-1"),
                DetectedAtUtc: now.AddHours(-2),
                DetectedByUserId: 971,
                AcknowledgedByUserId: null,
                AcknowledgedAtUtc: null,
                ResolutionNotes: null,
                ResolvedByUserId: null,
                ResolvedAtUtc: null,
                RowVersion: NextRowVersion()));

            _attestations.Add(new ComplianceAttestationSnapshot(
                Id: _nextAttestationId++,
                CompanyId: 1,
                AttestationCode: "ATT-2026-0001",
                CheckpointKey: ComplianceRules.MarketCheckpointKey,
                ScopeDescription: "Seed market readiness attestation",
                AuthorityReference: "JO-CPA-SEED-001",
                AttestedBy: "Seed Auditor",
                AttestedOn: today.AddDays(-5),
                ValidUntil: today.AddDays(180),
                Status: ComplianceAttestationStatus.Active,
                IsExternalProfessionalSignOff: true,
                ResidualRisks: null,
                RecordedByUserId: 971,
                RecordedAtUtc: now.AddDays(-5),
                RevokedByUserId: null,
                RevokedAtUtc: null,
                RevocationReason: null,
                RowVersion: NextRowVersion()));

            var manifestJson = """{"packCode":"PACK-2026-0001","auditEventCount":10,"sealCount":1}""";
            var manifestHash = ComputeHex(manifestJson);
            _packs.Add(new AuditEvidencePackDetailSnapshot(
                new AuditEvidencePackSummarySnapshot(
                    Id: _nextPackId++,
                    CompanyId: 1,
                    PackCode: "PACK-2026-0001",
                    FiscalYearId: 1,
                    FromUtc: now.AddDays(-30),
                    ToUtc: now,
                    AuditEventCount: 10,
                    SealCount: 1,
                    FindingCount: 1,
                    DocumentEvidenceCount: 2,
                    ManifestSha256Hex: manifestHash,
                    GeneratedByUserId: 971,
                    GeneratedAtUtc: now.AddMinutes(-30),
                    Notes: "Seed evidence pack",
                    CommandId: Guid.NewGuid()),
                manifestJson));
        }

        public Task<IReadOnlyList<AuditChainSealSnapshot>> ListSealsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<AuditChainSealSnapshot> result = _seals
                    .Where(s => s.CompanyId == companyId)
                    .OrderBy(s => s.SequenceNo)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<ComplianceResult<AuditChainSealSnapshot>> SealAuditChainAsync(
            ComplianceActor actor,
            SealAuditChainCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _seals.FirstOrDefault(s => s.CompanyId == actor.CompanyId && s.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(new ComplianceResult<AuditChainSealSnapshot>(ComplianceOperationStatus.Success, existing, []));
                }

                var previous = _seals.Where(s => s.CompanyId == actor.CompanyId).OrderByDescending(s => s.SequenceNo).FirstOrDefault();
                var seq = (previous?.SequenceNo ?? 0) + 1;
                var fromId = (previous?.ToAuditEventId ?? 0) + 1;
                var toId = fromId + 4;
                var seal = new AuditChainSealSnapshot(
                    Id: _nextSealId++,
                    CompanyId: actor.CompanyId,
                    SequenceNo: seq,
                    FromAuditEventId: fromId,
                    ToAuditEventId: toId,
                    EventCount: 5,
                    PreviousSealHashSha256Hex: previous?.SealHashSha256Hex ?? new string('0', 64),
                    ChainRootSha256Hex: ComputeHex($"chain-{seq}-{command.CommandId}"),
                    SealHashSha256Hex: ComputeHex($"seal-{seq}-{command.CommandId}"),
                    SealedByUserId: actor.UserId,
                    SealedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    Notes: command.Notes,
                    CommandId: command.CommandId);
                _seals.Add(seal);
                return Task.FromResult(new ComplianceResult<AuditChainSealSnapshot>(ComplianceOperationStatus.Success, seal, []));
            }
        }

        public Task<AuditChainVerificationSnapshot> VerifyAuditChainAsync(
            long companyId,
            DateTime verifiedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var companySeals = _seals.Where(s => s.CompanyId == companyId).OrderBy(s => s.SequenceNo).ToArray();
                var latest = companySeals.LastOrDefault();
                return Task.FromResult(new AuditChainVerificationSnapshot(
                    CompanyId: companyId,
                    IsValid: true,
                    VerifiedSealCount: companySeals.Length,
                    TotalSealCount: companySeals.Length,
                    LatestSealedAuditEventId: latest?.ToAuditEventId,
                    UnsealedAuditEventCount: 0,
                    BrokenSequenceNo: null,
                    FailureReason: null,
                    VerifiedAtUtc: verifiedAtUtc));
            }
        }

        public Task<ComplianceResult<ComplianceScanSummarySnapshot>> RunComplianceScanAsync(
            ComplianceActor actor,
            RunComplianceScanCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var now = actor.OccurredAtUtc.UtcDateTime;
                var created = new ComplianceFindingSnapshot(
                    Id: _nextFindingId++,
                    CompanyId: actor.CompanyId,
                    FindingCode: $"FND-2026-{_nextFindingId:D4}",
                    Category: ComplianceFindingCategory.SegregationOfDuties,
                    Severity: ComplianceFindingSeverity.High,
                    Status: ComplianceFindingStatus.Open,
                    SubjectType: "User",
                    SubjectId: 25,
                    Title: "Toxic permission pair SOD-004",
                    Details: "User holds Journal.Create and Journal.Post simultaneously.",
                    FingerprintSha256Hex: ComputeHex($"finding-{_nextFindingId}"),
                    DetectedAtUtc: now,
                    DetectedByUserId: actor.UserId,
                    AcknowledgedByUserId: null,
                    AcknowledgedAtUtc: null,
                    ResolutionNotes: null,
                    ResolvedByUserId: null,
                    ResolvedAtUtc: null,
                    RowVersion: NextRowVersion());
                _findings.Add(created);

                var open = _findings.Where(f => f.CompanyId == actor.CompanyId && f.Status == ComplianceFindingStatus.Open).ToArray();
                var summary = new ComplianceScanSummarySnapshot(
                    CompanyId: actor.CompanyId,
                    ScannedAtUtc: now,
                    NewFindingsCreated: 1,
                    ExistingOpenFindingsMatched: Math.Max(0, open.Length - 1),
                    TotalOpenFindings: open.Length,
                    CriticalOpenCount: open.Count(f => f.Severity == ComplianceFindingSeverity.Critical),
                    HighOpenCount: open.Count(f => f.Severity == ComplianceFindingSeverity.High),
                    WarningOpenCount: open.Count(f => f.Severity == ComplianceFindingSeverity.Warning),
                    InfoOpenCount: open.Count(f => f.Severity == ComplianceFindingSeverity.Info),
                    Findings: open);

                return Task.FromResult(new ComplianceResult<ComplianceScanSummarySnapshot>(ComplianceOperationStatus.Success, summary, []));
            }
        }

        public Task<IReadOnlyList<ComplianceFindingSnapshot>> ListFindingsAsync(
            long companyId,
            ComplianceFindingQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<ComplianceFindingSnapshot> items = _findings.Where(f => f.CompanyId == companyId);
                if (query.Category.HasValue)
                {
                    items = items.Where(f => f.Category == query.Category.Value);
                }

                if (query.Severity.HasValue)
                {
                    items = items.Where(f => f.Severity == query.Severity.Value);
                }

                if (query.Status.HasValue)
                {
                    items = items.Where(f => f.Status == query.Status.Value);
                }

                IReadOnlyList<ComplianceFindingSnapshot> result = items.ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<ComplianceResult<ComplianceFindingSnapshot>> AcknowledgeFindingAsync(
            ComplianceActor actor,
            long findingId,
            AcknowledgeComplianceFindingCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var idx = _findings.FindIndex(f => f.CompanyId == actor.CompanyId && f.Id == findingId);
                if (idx < 0)
                {
                    return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(
                        ComplianceOperationStatus.NotFound,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ResourceNotFound, "Finding not found.")]));
                }

                var current = _findings[idx];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(
                        ComplianceOperationStatus.ConcurrencyConflict,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ConcurrencyConflict, "Finding rowversion mismatch.")]));
                }

                if (current.Status == ComplianceFindingStatus.Resolved)
                {
                    return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(
                        ComplianceOperationStatus.Conflict,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.FindingAlreadyResolved, "Finding is already resolved.")]));
                }

                var updated = current with
                {
                    Status = ComplianceFindingStatus.Acknowledged,
                    AcknowledgedByUserId = actor.UserId,
                    AcknowledgedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RowVersion = NextRowVersion()
                };
                _findings[idx] = updated;
                return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(ComplianceOperationStatus.Success, updated, []));
            }
        }

        public Task<ComplianceResult<ComplianceFindingSnapshot>> ResolveFindingAsync(
            ComplianceActor actor,
            long findingId,
            ResolveComplianceFindingCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var idx = _findings.FindIndex(f => f.CompanyId == actor.CompanyId && f.Id == findingId);
                if (idx < 0)
                {
                    return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(
                        ComplianceOperationStatus.NotFound,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ResourceNotFound, "Finding not found.")]));
                }

                var current = _findings[idx];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(
                        ComplianceOperationStatus.ConcurrencyConflict,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ConcurrencyConflict, "Finding rowversion mismatch.")]));
                }

                var updated = current with
                {
                    Status = ComplianceFindingStatus.Resolved,
                    ResolutionNotes = command.ResolutionNotes.Trim(),
                    ResolvedByUserId = actor.UserId,
                    ResolvedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RowVersion = NextRowVersion()
                };
                _findings[idx] = updated;
                return Task.FromResult(new ComplianceResult<ComplianceFindingSnapshot>(ComplianceOperationStatus.Success, updated, []));
            }
        }

        public Task<ComplianceDashboardSnapshot> GetDashboardAsync(
            long companyId,
            DateTime generatedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var seals = _seals.Where(s => s.CompanyId == companyId).OrderBy(s => s.SequenceNo).ToArray();
                var latestSeal = seals.LastOrDefault();
                var findings = _findings.Where(f => f.CompanyId == companyId).ToArray();
                var attestations = _attestations.Where(a => a.CompanyId == companyId).ToArray();
                var activeAttestations = attestations.Where(a => a.Status == ComplianceAttestationStatus.Active).ToArray();
                var evalDate = DateOnly.FromDateTime(generatedAtUtc);

                var checkpoints = new[]
                {
                    new ComplianceCheckpointStatusSnapshot(
                        CheckpointKey: ComplianceRules.MarketCheckpointKey,
                        Title: "Jordan Market Readiness",
                        Readiness: activeAttestations.Any(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey)
                            ? ComplianceCheckpointReadiness.ReadyWithAttestation
                            : ComplianceCheckpointReadiness.NotConfigured,
                        IsActive: activeAttestations.Any(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey),
                        ValidUntil: activeAttestations.FirstOrDefault(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey)?.ValidUntil,
                        AuthorityReference: activeAttestations.FirstOrDefault(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey)?.AuthorityReference,
                        AttestedBy: activeAttestations.FirstOrDefault(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey)?.AttestedBy,
                        IsExternalProfessionalSignOff: activeAttestations.Any(a => a.CheckpointKey == ComplianceRules.MarketCheckpointKey && a.IsExternalProfessionalSignOff),
                        Summary: "Checkpoint evaluated")
                };

                return Task.FromResult(new ComplianceDashboardSnapshot(
                    CompanyId: companyId,
                    GeneratedAtUtc: generatedAtUtc,
                    EvaluationDate: evalDate,
                    TotalAuditSeals: seals.Length,
                    LatestSealSequenceNo: latestSeal?.SequenceNo,
                    LatestSealedAtUtc: latestSeal?.SealedAtUtc,
                    UnsealedAuditEventCount: 0,
                    OpenFindingsCount: findings.Count(f => f.Status == ComplianceFindingStatus.Open),
                    AcknowledgedFindingsCount: findings.Count(f => f.Status == ComplianceFindingStatus.Acknowledged),
                    ResolvedFindingsCount: findings.Count(f => f.Status == ComplianceFindingStatus.Resolved),
                    CriticalOpenFindingsCount: findings.Count(f => f.Status == ComplianceFindingStatus.Open && f.Severity == ComplianceFindingSeverity.Critical),
                    HighOpenFindingsCount: findings.Count(f => f.Status == ComplianceFindingStatus.Open && f.Severity == ComplianceFindingSeverity.High),
                    ActiveAttestationsCount: activeAttestations.Length,
                    ExpiringAttestationsCount: 0,
                    ExpiredAttestationsCount: 0,
                    ActiveRetentionPoliciesCount: 2,
                    ActiveLegalHoldsCount: 0,
                    EvidencePacksCount: _packs.Count(p => p.Summary.CompanyId == companyId),
                    DocumentEvidenceVersionsCount: 3,
                    Checkpoints: checkpoints));
            }
        }

        public Task<IReadOnlyList<ComplianceAttestationSnapshot>> ListAttestationsAsync(
            long companyId,
            ComplianceAttestationQuery query,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IEnumerable<ComplianceAttestationSnapshot> items = _attestations.Where(a => a.CompanyId == companyId);
                if (!string.IsNullOrWhiteSpace(query.CheckpointKey))
                {
                    items = items.Where(a => string.Equals(a.CheckpointKey, query.CheckpointKey, StringComparison.OrdinalIgnoreCase));
                }

                if (query.Status.HasValue)
                {
                    items = items.Where(a => a.Status == query.Status.Value);
                }

                IReadOnlyList<ComplianceAttestationSnapshot> result = items.ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<ComplianceResult<ComplianceAttestationSnapshot>> RecordAttestationAsync(
            ComplianceActor actor,
            RecordComplianceAttestationCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var id = _nextAttestationId++;
                var attestation = new ComplianceAttestationSnapshot(
                    Id: id,
                    CompanyId: actor.CompanyId,
                    AttestationCode: $"ATT-2026-{id:D4}",
                    CheckpointKey: command.CheckpointKey.Trim().ToUpperInvariant(),
                    ScopeDescription: command.ScopeDescription.Trim(),
                    AuthorityReference: command.AuthorityReference.Trim(),
                    AttestedBy: command.AttestedBy.Trim(),
                    AttestedOn: command.AttestedOn,
                    ValidUntil: command.ValidUntil,
                    Status: ComplianceAttestationStatus.Active,
                    IsExternalProfessionalSignOff: command.IsExternalProfessionalSignOff,
                    ResidualRisks: command.ResidualRisks,
                    RecordedByUserId: actor.UserId,
                    RecordedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                    RevokedByUserId: null,
                    RevokedAtUtc: null,
                    RevocationReason: null,
                    RowVersion: NextRowVersion());
                _attestations.Add(attestation);
                return Task.FromResult(new ComplianceResult<ComplianceAttestationSnapshot>(ComplianceOperationStatus.Success, attestation, []));
            }
        }

        public Task<ComplianceResult<ComplianceAttestationSnapshot>> RevokeAttestationAsync(
            ComplianceActor actor,
            long attestationId,
            RevokeComplianceAttestationCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var idx = _attestations.FindIndex(a => a.CompanyId == actor.CompanyId && a.Id == attestationId);
                if (idx < 0)
                {
                    return Task.FromResult(new ComplianceResult<ComplianceAttestationSnapshot>(
                        ComplianceOperationStatus.NotFound,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ResourceNotFound, "Attestation not found.")]));
                }

                var current = _attestations[idx];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new ComplianceResult<ComplianceAttestationSnapshot>(
                        ComplianceOperationStatus.ConcurrencyConflict,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.ConcurrencyConflict, "Attestation rowversion mismatch.")]));
                }

                if (current.Status == ComplianceAttestationStatus.Revoked)
                {
                    return Task.FromResult(new ComplianceResult<ComplianceAttestationSnapshot>(
                        ComplianceOperationStatus.Conflict,
                        null,
                        [new ComplianceIssue(ComplianceIssueCodes.AttestationAlreadyRevoked, "Attestation is already revoked.")]));
                }

                var updated = current with
                {
                    Status = ComplianceAttestationStatus.Revoked,
                    RevokedByUserId = actor.UserId,
                    RevokedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                    RevocationReason = command.RevocationReason.Trim(),
                    RowVersion = NextRowVersion()
                };
                _attestations[idx] = updated;
                return Task.FromResult(new ComplianceResult<ComplianceAttestationSnapshot>(ComplianceOperationStatus.Success, updated, []));
            }
        }

        public Task<IReadOnlyList<AuditEvidencePackSummarySnapshot>> ListEvidencePacksAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<AuditEvidencePackSummarySnapshot> result = _packs
                    .Where(p => p.Summary.CompanyId == companyId)
                    .Select(p => p.Summary)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<AuditEvidencePackDetailSnapshot?> GetEvidencePackAsync(
            long companyId,
            long packId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_packs.FirstOrDefault(p => p.Summary.CompanyId == companyId && p.Summary.Id == packId));
            }
        }

        public Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GenerateEvidencePackAsync(
            ComplianceActor actor,
            GenerateAuditEvidencePackCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var existing = _packs.FirstOrDefault(p => p.Summary.CompanyId == actor.CompanyId && p.Summary.CommandId == command.CommandId);
                if (existing is not null)
                {
                    return Task.FromResult(new ComplianceResult<AuditEvidencePackDetailSnapshot>(ComplianceOperationStatus.Success, existing, []));
                }

                var id = _nextPackId++;
                var packCode = $"PACK-2026-{id:D4}";
                var manifestJson = $"{{\"packCode\":\"{packCode}\",\"companyId\":{actor.CompanyId},\"sealCount\":{_seals.Count}}}";
                var manifestHash = ComputeHex(manifestJson);
                var detail = new AuditEvidencePackDetailSnapshot(
                    new AuditEvidencePackSummarySnapshot(
                        Id: id,
                        CompanyId: actor.CompanyId,
                        PackCode: packCode,
                        FiscalYearId: command.FiscalYearId,
                        FromUtc: command.FromUtc,
                        ToUtc: command.ToUtc,
                        AuditEventCount: 5,
                        SealCount: _seals.Count(s => s.CompanyId == actor.CompanyId),
                        FindingCount: _findings.Count(f => f.CompanyId == actor.CompanyId),
                        DocumentEvidenceCount: 2,
                        ManifestSha256Hex: manifestHash,
                        GeneratedByUserId: actor.UserId,
                        GeneratedAtUtc: actor.OccurredAtUtc.UtcDateTime,
                        Notes: command.Notes,
                        CommandId: command.CommandId),
                    manifestJson);
                _packs.Add(detail);
                return Task.FromResult(new ComplianceResult<AuditEvidencePackDetailSnapshot>(ComplianceOperationStatus.Success, detail, []));
            }
        }

        public Task<AuditEvidencePackVerificationSnapshot?> VerifyEvidencePackAsync(
            long companyId,
            long packId,
            DateTime verifiedAtUtc,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var pack = _packs.FirstOrDefault(p => p.Summary.CompanyId == companyId && p.Summary.Id == packId);
                if (pack is null)
                {
                    return Task.FromResult<AuditEvidencePackVerificationSnapshot?>(null);
                }

                var computed = ComputeHex(pack.ManifestJson);
                var valid = string.Equals(computed, pack.Summary.ManifestSha256Hex, StringComparison.OrdinalIgnoreCase);
                return Task.FromResult<AuditEvidencePackVerificationSnapshot?>(new AuditEvidencePackVerificationSnapshot(
                    PackId: pack.Summary.Id,
                    CompanyId: companyId,
                    PackCode: pack.Summary.PackCode,
                    IsManifestHashValid: valid,
                    ExpectedManifestSha256Hex: pack.Summary.ManifestSha256Hex,
                    ComputedManifestSha256Hex: computed,
                    VerifiedAtUtc: verifiedAtUtc,
                    FailureReason: valid ? null : "Manifest hash mismatch."));
            }
        }

        private byte[] NextRowVersion()
        {
            var value = Interlocked.Increment(ref _rowVersionCounter);
            return BitConverter.GetBytes(value);
        }

        private static string ComputeHex(string input) =>
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(input))).ToLowerInvariant();
    }
}
