using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Api.Security;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Domain.Workflow;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PayrollEndpointsTests
{
    private static readonly string SampleRowVersionBase64 = Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 });

    [Fact]
    public async Task PayrollRoutesRequireAuthenticationAndDenyUsersWithoutPayrollPermissions()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PayrollTestWebApplicationFactory(seedData: true);

        using var anonymous = factory.CreateClient();
        using var journalAndAuditOnly = await AuthenticatedAsync(factory, "payroll-other", "Payroll-Other-2026!", cancellationToken);
        using var viewerOnly = await AuthenticatedAsync(factory, "payroll-viewer", "Payroll-Viewer-2026!", cancellationToken);
        using var printerOnly = await AuthenticatedAsync(factory, "payroll-printer", "Payroll-Printer-2026!", cancellationToken);
        using var exporterOnly = await AuthenticatedAsync(factory, "payroll-exporter", "Payroll-Exporter-2026!", cancellationToken);

        var anonymousResponses = await SendAllPayrollRoutesAsync(anonymous, cancellationToken);
        try
        {
            Assert.Equal(18, anonymousResponses.Count);
            Assert.All(anonymousResponses, response => Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode));
        }
        finally
        {
            foreach (var response in anonymousResponses)
            {
                response.Dispose();
            }
        }

        // User holding Journal.View + Audit.View (but no Payroll.*) must be denied on all 18 routes
        var otherUserResponses = await SendAllPayrollRoutesAsync(journalAndAuditOnly, cancellationToken);
        try
        {
            Assert.Equal(18, otherUserResponses.Count);
            Assert.All(otherUserResponses, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in otherUserResponses)
            {
                response.Dispose();
            }
        }

        // Payroll.View alone allows the 7 non-print GET routes, denies print/export and all 9 writes
        foreach (var viewUrl in new[]
                 {
                     "/api/v1/payroll/employees",
                     "/api/v1/payroll/statutory-rules",
                     "/api/v1/payroll/activations",
                     "/api/v1/payroll/runs",
                     "/api/v1/payroll/runs/1",
                     "/api/v1/payroll/runs/1/reconciliation",
                     "/api/v1/payroll/runs/1/payslips/1"
                 })
        {
            using var ok = await viewerOnly.GetAsync(viewUrl, cancellationToken);
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        foreach (var printUrl in new[]
                 {
                     "/api/v1/payroll/runs/1/print-model?purpose=Print",
                     "/api/v1/payroll/runs/1/print-model?purpose=Export",
                     "/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Print",
                     "/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Export"
                 })
        {
            using var denied = await viewerOnly.GetAsync(printUrl, cancellationToken);
            await AssertProblemAsync(denied, HttpStatusCode.Forbidden, PayrollIssueCodes.Forbidden, cancellationToken);
        }

        var viewerWrites = await SendAllPayrollWriteRoutesAsync(viewerOnly, cancellationToken);
        try
        {
            Assert.Equal(9, viewerWrites.Count);
            Assert.All(viewerWrites, response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        }
        finally
        {
            foreach (var response in viewerWrites)
            {
                response.Dispose();
            }
        }

        // Payroll.View + Reports.Print allows Print, denies Export
        using (var registerPrint = await printerOnly.GetAsync("/api/v1/payroll/runs/1/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, registerPrint.StatusCode);
        }

        using (var payslipPrint = await printerOnly.GetAsync("/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Print", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, payslipPrint.StatusCode);
        }

        using (var registerExportDenied = await printerOnly.GetAsync("/api/v1/payroll/runs/1/print-model?purpose=Export", cancellationToken))
        {
            await AssertProblemAsync(registerExportDenied, HttpStatusCode.Forbidden, PayrollIssueCodes.Forbidden, cancellationToken);
        }

        // Payroll.View + Reports.Export allows Export, denies Print
        using (var registerExport = await exporterOnly.GetAsync("/api/v1/payroll/runs/1/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, registerExport.StatusCode);
        }

        using (var payslipExport = await exporterOnly.GetAsync("/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Export", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, payslipExport.StatusCode);
        }

        using (var payslipPrintDenied = await exporterOnly.GetAsync("/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Print", cancellationToken))
        {
            await AssertProblemAsync(payslipPrintDenied, HttpStatusCode.Forbidden, PayrollIssueCodes.Forbidden, cancellationToken);
        }
    }

    [Fact]
    public async Task MaintenanceModeBlocksPayrollWritesWith503WhileKeepingReadsAvailable()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PayrollTestWebApplicationFactory(
            maintenanceModeEnabled: true,
            seedData: true);
        using var admin = await AuthenticatedAsync(factory, "payroll-admin", "Payroll-Admin-2026!", cancellationToken);

        var blockedWrites = await SendAllPayrollWriteRoutesAsync(admin, cancellationToken);
        try
        {
            Assert.Equal(9, blockedWrites.Count);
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
            await admin.GetAsync("/api/v1/payroll/employees", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/statutory-rules", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/activations", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs/1", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs/1/reconciliation", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs/1/payslips/1", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs/1/print-model?purpose=Print", cancellationToken),
            await admin.GetAsync("/api/v1/payroll/runs/1/payslips/1/print-model?purpose=Export", cancellationToken)
        };

        try
        {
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
    public async Task EndToEndPayrollLifecyclePiiMaskingGovernanceAndPrintModelsWork()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PayrollTestWebApplicationFactory(seedData: false);
        using var admin = await AuthenticatedAsync(factory, "payroll-admin", "Payroll-Admin-2026!", cancellationToken);

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var payDate = today;

        // 1. Create employee and verify PII masking
        PayrollEmployeeResponse employee;
        using (var createEmpResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/employees",
                   new CreatePayrollEmployeeRequest(
                       EmployeeCode: "EMP-001",
                       FullNameEn: "Tariq Al-Mansoor",
                       FullNameAr: "طارق المنصور",
                       NationalId: "9901054321",
                       Iban: "JO94CBJO0010000000000131000302",
                       BankName: "Arab Bank",
                       HireDate: today.AddDays(-60),
                       BaseSalary: 1200.000m,
                       HousingAllowance: 200.000m,
                       TransportAllowance: 100.000m,
                       OtherFixedAllowance: 0m,
                       IsSocialSecurityEligible: true,
                       IsIncomeTaxExempt: false,
                       AnnualPersonalExemption: 9000.000m,
                       ExpenseAccountId: 5201,
                       BranchId: 1,
                       DepartmentId: 2,
                       PrivacySubjectReference: "SUBJ-EMP-001"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createEmpResp.StatusCode);
            employee = await createEmpResp.Content.ReadFromJsonAsync<PayrollEmployeeResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Employee response was empty.");
        }

        Assert.Equal("EMP-001", employee.EmployeeCode);
        Assert.Equal("****4321", employee.NationalIdMasked);
        Assert.Equal("****0302", employee.IbanMasked);
        Assert.DoesNotContain("9901054321", employee.NationalIdMasked, StringComparison.Ordinal);
        Assert.DoesNotContain("JO94CBJO", employee.IbanMasked!, StringComparison.Ordinal);

        // List employees
        using (var listEmpResp = await admin.GetAsync("/api/v1/payroll/employees?status=Active", cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, listEmpResp.StatusCode);
            var employees = await listEmpResp.Content.ReadFromJsonAsync<IReadOnlyList<PayrollEmployeeResponse>>(cancellationToken: cancellationToken);
            Assert.NotNull(employees);
            var listed = Assert.Single(employees);
            Assert.Equal("****4321", listed.NationalIdMasked);
        }

        // Update employee
        PayrollEmployeeResponse updatedEmployee;
        using (var updateEmpResp = await admin.PutAsJsonAsync(
                   $"/api/v1/payroll/employees/{employee.Id}",
                   new UpdatePayrollEmployeeRequest(
                       FullNameEn: "Tariq Al-Mansoor",
                       FullNameAr: "طارق المنصور",
                       Iban: "JO94CBJO0010000000000131009999",
                       BankName: "Arab Bank",
                       Status: "Active",
                       TerminationDate: null,
                       BaseSalary: 1300.000m,
                       HousingAllowance: 200.000m,
                       TransportAllowance: 100.000m,
                       OtherFixedAllowance: 0m,
                       IsSocialSecurityEligible: true,
                       IsIncomeTaxExempt: false,
                       AnnualPersonalExemption: 9000.000m,
                       ExpenseAccountId: 5201,
                       RowVersionBase64: employee.RowVersionBase64,
                       BranchId: 1,
                       DepartmentId: 2,
                       PrivacySubjectReference: "SUBJ-EMP-001"),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, updateEmpResp.StatusCode);
            updatedEmployee = await updateEmpResp.Content.ReadFromJsonAsync<PayrollEmployeeResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Updated employee response was empty.");
        }

        Assert.Equal(1300.000m, updatedEmployee.BaseSalary);
        Assert.Equal("****9999", updatedEmployee.IbanMasked);

        // 2. Create & activate statutory rule version
        PayrollStatutoryRuleVersionResponse draftRule;
        using (var createRuleResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/statutory-rules",
                   BuildSampleRuleRequest(today),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createRuleResp.StatusCode);
            draftRule = await createRuleResp.Content.ReadFromJsonAsync<PayrollStatutoryRuleVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Rule response was empty.");
        }

        Assert.Equal("Draft", draftRule.Status);
        Assert.Equal(2, draftRule.TaxBrackets.Count);

        PayrollStatutoryRuleVersionResponse activeRule;
        using (var activateRuleResp = await admin.PostAsJsonAsync(
                   $"/api/v1/payroll/statutory-rules/{draftRule.Id}/activate",
                   new ActivatePayrollStatutoryRuleVersionRequest(draftRule.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, activateRuleResp.StatusCode);
            activeRule = await activateRuleResp.Content.ReadFromJsonAsync<PayrollStatutoryRuleVersionResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Active rule response was empty.");
        }

        Assert.Equal("Active", activeRule.Status);

        // 3. Attempting to create a payroll run BEFORE PR-PAYROLL activation fails closed with 409
        using (var blockedRunResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/runs",
                   BuildSampleCreateRunRequest(payDate, activeRule.Id),
                   cancellationToken))
        {
            await AssertProblemAsync(
                blockedRunResp,
                HttpStatusCode.Conflict,
                PayrollIssueCodes.ActivationRequired,
                cancellationToken);
        }

        // 4. Record PR-PAYROLL regime activation
        PayrollRegimeActivationResponse activation;
        using (var createActResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/activations",
                   BuildSampleActivationRequest(today),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createActResp.StatusCode);
            activation = await createActResp.Content.ReadFromJsonAsync<PayrollRegimeActivationResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Activation response was empty.");
        }

        Assert.Equal("Active", activation.ActivationState);

        // 5. Create & calculate payroll run
        PayrollRunDetailResponse createdRun;
        using (var createRunResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/runs",
                   BuildSampleCreateRunRequest(payDate, activeRule.Id),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, createRunResp.StatusCode);
            createdRun = await createRunResp.Content.ReadFromJsonAsync<PayrollRunDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Run response was empty.");
        }

        Assert.Equal("Calculated", createdRun.Summary.Status);
        Assert.Equal(1, createdRun.Summary.EmployeeCount);
        Assert.Equal(1600.000m, createdRun.Summary.TotalGrossSalary);
        var runLine = Assert.Single(createdRun.Lines);
        Assert.Equal(employee.Id, runLine.EmployeeId);

        // 6. Post payroll run
        PayrollRunDetailResponse postedRun;
        using (var postRunResp = await admin.PostAsJsonAsync(
                   $"/api/v1/payroll/runs/{createdRun.Summary.Id}/post",
                   new PostPayrollRunRequest(Guid.NewGuid(), createdRun.Summary.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, postRunResp.StatusCode);
            postedRun = await postRunResp.Content.ReadFromJsonAsync<PayrollRunDetailResponse>(cancellationToken: cancellationToken)
                ?? throw new InvalidOperationException("Posted run response was empty.");
        }

        Assert.Equal("Posted", postedRun.Summary.Status);
        Assert.NotNull(postedRun.Summary.JournalEntryId);

        // 7. Liability reconciliation
        using (var reconResp = await admin.GetAsync(
                   $"/api/v1/payroll/runs/{postedRun.Summary.Id}/reconciliation",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reconResp.StatusCode);
            var recon = await reconResp.Content.ReadFromJsonAsync<PayrollLiabilityReconciliationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(recon);
            Assert.True(recon.IsReconciled);
            Assert.Equal(0m, recon.TotalDifference);
            Assert.True(recon.Buckets.Count >= 3);
        }

        // 8. Payslip & print models
        using (var payslipResp = await admin.GetAsync(
                   $"/api/v1/payroll/runs/{postedRun.Summary.Id}/payslips/{employee.Id}",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, payslipResp.StatusCode);
            var payslip = await payslipResp.Content.ReadFromJsonAsync<PayrollPayslipResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(payslip);
            Assert.Equal("****4321", payslip.NationalIdMasked);
            Assert.Equal("****9999", payslip.IbanMasked);
            Assert.Equal(1600.000m, payslip.GrossSalary);
        }

        using (var regPrintResp = await admin.GetAsync(
                   $"/api/v1/payroll/runs/{postedRun.Summary.Id}/print-model?purpose=Print",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, regPrintResp.StatusCode);
            var model = await regPrintResp.Content.ReadFromJsonAsync<PayrollRegisterPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Print", model.Purpose);
            Assert.Equal(PayrollPrintDocumentTypes.PayrollRegister, model.Context.DocumentType);
            Assert.True(model.Context.IsOfficial);
        }

        using (var slipPrintResp = await admin.GetAsync(
                   $"/api/v1/payroll/runs/{postedRun.Summary.Id}/payslips/{employee.Id}/print-model?purpose=Export",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, slipPrintResp.StatusCode);
            var model = await slipPrintResp.Content.ReadFromJsonAsync<PayrollPayslipPrintModelResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(model);
            Assert.Equal("Export", model.Purpose);
            Assert.Equal(PayrollPrintDocumentTypes.EmployeePayslip, model.Context.DocumentType);
            Assert.Equal("****4321", model.Payslip.NationalIdMasked);
        }

        // 9. Reverse payroll run
        using (var reverseResp = await admin.PostAsJsonAsync(
                   $"/api/v1/payroll/runs/{postedRun.Summary.Id}/reverse",
                   new ReversePayrollRunRequest(
                       Guid.NewGuid(),
                       payDate,
                       "Correction required for overtime allowance",
                       postedRun.Summary.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, reverseResp.StatusCode);
            var reversed = await reverseResp.Content.ReadFromJsonAsync<PayrollRunDetailResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(reversed);
            Assert.Equal("Reversed", reversed.Summary.Status);
            Assert.NotNull(reversed.Summary.ReversalJournalEntryId);
        }

        // 10. Revoke PR-PAYROLL activation
        using (var revokeResp = await admin.PostAsJsonAsync(
                   $"/api/v1/payroll/activations/{activation.Id}/revoke",
                   new RevokePayrollRegimeActivationRequest("Annual review expired", activation.RowVersionBase64),
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.OK, revokeResp.StatusCode);
            var revoked = await revokeResp.Content.ReadFromJsonAsync<PayrollRegimeActivationResponse>(cancellationToken: cancellationToken);
            Assert.NotNull(revoked);
            Assert.Equal("Revoked", revoked.ActivationState);
            Assert.Equal("Annual review expired", revoked.RevocationReason);
        }
    }

    [Fact]
    public async Task PayrollEndpointsReturnRfc9457ProblemDetailsOnValidationAndConflict()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PayrollTestWebApplicationFactory(seedData: true);
        using var admin = await AuthenticatedAsync(factory, "payroll-admin", "Payroll-Admin-2026!", cancellationToken);

        // 400 on invalid status filter
        using (var invalidStatus = await admin.GetAsync("/api/v1/payroll/employees?status=Bogus", cancellationToken))
        {
            await AssertProblemAsync(invalidStatus, HttpStatusCode.BadRequest, PayrollIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid base64 row version
        using (var invalidRowVersion = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/runs/1/post",
                   new PostPayrollRunRequest(Guid.NewGuid(), "not-valid-base64!!!"),
                   cancellationToken))
        {
            await AssertProblemAsync(invalidRowVersion, HttpStatusCode.BadRequest, PayrollIssueCodes.ValidationFailed, cancellationToken);
        }

        // 400 on invalid print-model purpose
        using (var invalidPurpose = await admin.GetAsync("/api/v1/payroll/runs/1/print-model?purpose=Fax", cancellationToken))
        {
            await AssertProblemAsync(invalidPurpose, HttpStatusCode.BadRequest, PayrollIssueCodes.ValidationFailed, cancellationToken);
        }

        // 409 on stale row version
        var staleRowVersion = Convert.ToBase64String(new byte[] { 9, 9, 9, 9, 9, 9, 9, 9 });
        using (var staleResp = await admin.PostAsJsonAsync(
                   "/api/v1/payroll/runs/1/post",
                   new PostPayrollRunRequest(Guid.NewGuid(), staleRowVersion),
                   cancellationToken))
        {
            await AssertProblemAsync(staleResp, HttpStatusCode.Conflict, PayrollIssueCodes.ConcurrencyConflict, cancellationToken);
        }

        // 404 on unknown run
        using (var notFoundResp = await admin.GetAsync("/api/v1/payroll/runs/9999", cancellationToken))
        {
            await AssertProblemAsync(notFoundResp, HttpStatusCode.NotFound, PayrollIssueCodes.ResourceNotFound, cancellationToken);
        }
    }

    [Fact]
    public async Task OpenApiDocumentPublishesAllPayrollPathsAndTag()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var factory = new PayrollTestWebApplicationFactory(enableOpenApi: true);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/openapi/v1.json", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(stream, cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expectedPaths = new[]
        {
            "/api/v1/payroll/employees",
            "/api/v1/payroll/employees/{employeeId}",
            "/api/v1/payroll/statutory-rules",
            "/api/v1/payroll/statutory-rules/{ruleVersionId}/activate",
            "/api/v1/payroll/activations",
            "/api/v1/payroll/activations/{activationId}/revoke",
            "/api/v1/payroll/runs",
            "/api/v1/payroll/runs/{runId}",
            "/api/v1/payroll/runs/{runId}/post",
            "/api/v1/payroll/runs/{runId}/reverse",
            "/api/v1/payroll/runs/{runId}/reconciliation",
            "/api/v1/payroll/runs/{runId}/payslips/{employeeId}",
            "/api/v1/payroll/runs/{runId}/print-model",
            "/api/v1/payroll/runs/{runId}/payslips/{employeeId}/print-model"
        };

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out _), $"OpenAPI document is missing path '{path}'.");
        }
    }

    private static async Task<List<HttpResponseMessage>> SendAllPayrollRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var responses = new List<HttpResponseMessage>
        {
            await client.GetAsync("/api/v1/payroll/employees", cancellationToken),
            await client.GetAsync("/api/v1/payroll/statutory-rules", cancellationToken),
            await client.GetAsync("/api/v1/payroll/activations", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs/1", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs/1/reconciliation", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs/1/payslips/1", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs/1/print-model", cancellationToken),
            await client.GetAsync("/api/v1/payroll/runs/1/payslips/1/print-model", cancellationToken)
        };

        responses.AddRange(await SendAllPayrollWriteRoutesAsync(client, cancellationToken));
        return responses;
    }

    private static async Task<List<HttpResponseMessage>> SendAllPayrollWriteRoutesAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        return
        [
            await client.PostAsJsonAsync(
                "/api/v1/payroll/employees",
                new CreatePayrollEmployeeRequest(
                    "EMP-TEST",
                    "Test Employee",
                    "موظف اختبار",
                    "9900001234",
                    "JO94CBJO0010000000000131001234",
                    "Arab Bank",
                    today.AddDays(-30),
                    1000.000m,
                    0m,
                    0m,
                    0m,
                    true,
                    false,
                    9000.000m,
                    5201),
                cancellationToken),
            await client.PutAsJsonAsync(
                "/api/v1/payroll/employees/1",
                new UpdatePayrollEmployeeRequest(
                    "Test Employee",
                    "موظف اختبار",
                    null,
                    "Arab Bank",
                    "Active",
                    null,
                    1000.000m,
                    0m,
                    0m,
                    0m,
                    true,
                    false,
                    9000.000m,
                    5201,
                    SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/statutory-rules",
                BuildSampleRuleRequest(today),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/statutory-rules/1/activate",
                new ActivatePayrollStatutoryRuleVersionRequest(SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/activations",
                BuildSampleActivationRequest(today),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/activations/1/revoke",
                new RevokePayrollRegimeActivationRequest("Maintenance test", SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/runs",
                BuildSampleCreateRunRequest(today, 1),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/runs/1/post",
                new PostPayrollRunRequest(Guid.NewGuid(), SampleRowVersionBase64),
                cancellationToken),
            await client.PostAsJsonAsync(
                "/api/v1/payroll/runs/1/reverse",
                new ReversePayrollRunRequest(Guid.NewGuid(), today, "Maintenance test", SampleRowVersionBase64),
                cancellationToken)
        ];
    }

    private static CreatePayrollStatutoryRuleVersionRequest BuildSampleRuleRequest(DateOnly today) =>
        new(
            RuleCode: "JO-SSC-ITX-2026",
            EffectiveFrom: today.AddDays(-90),
            EffectiveTo: today.AddDays(365),
            EmployeeSscRate: 0.0750m,
            EmployerSscRate: 0.1425m,
            SscMonthlySalaryCeiling: 3612.000m,
            StandardAnnualExemption: 9000.000m,
            AuthorityReference: "ISTD-SSC-2026-CIRC-01",
            AuthorityVerifiedOn: today.AddDays(-10),
            Notes: "Jordan 2026 statutory payroll parameters",
            TaxBrackets:
            [
                new PayrollTaxBracketContract(1, 0m, 5000m, 0.05m),
                new PayrollTaxBracketContract(2, 5000m, null, 0.10m)
            ]);

    private static RecordPayrollRegimeActivationRequest BuildSampleActivationRequest(DateOnly today) =>
        new(
            ActivationState: "Active",
            AuthorityReference: "ISTD-SSC-2026-CIRC-01",
            AuthorityVerifiedOn: today.AddDays(-5),
            ProfessionalReviewReference: "CPA-JO-REV-2026-042",
            ReviewedBy: "Amman Licensed Payroll CPA",
            PrivacyAssessmentReference: "DPIA-PAYROLL-2026-001",
            ReviewValidUntil: today.AddDays(180),
            Notes: "Approved PR-PAYROLL activation");

    private static CreatePayrollRunRequest BuildSampleCreateRunRequest(DateOnly payDate, long? ruleVersionId) =>
        new(
            CommandId: Guid.NewGuid(),
            FiscalYearId: 1,
            AccountingPeriodId: 1,
            RunKind: "Regular",
            PayDate: payDate,
            RuleVersionId: ruleVersionId,
            Accounts: new PayrollJournalAccountMapContract(
                EmployerSscExpenseAccountId: 5202,
                NetPayrollPayableAccountId: 2101,
                SscPayableAccountId: 2102,
                IncomeTaxPayableAccountId: 2103,
                OtherDeductionsPayableAccountId: 2104),
            Notes: "Monthly regular payroll");

    private static async Task<HttpClient> AuthenticatedAsync(
        PayrollTestWebApplicationFactory factory,
        string username,
        string secret,
        CancellationToken cancellationToken)
    {
        var client = factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, secret, "PAYROLL-TEST"),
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

    private sealed class PayrollTestWebApplicationFactory : SecurityTestWebApplicationFactory
    {
        private readonly bool _maintenanceModeEnabled;
        private readonly bool _enableOpenApi;

        public PayrollTestWebApplicationFactory(
            bool maintenanceModeEnabled = false,
            bool enableOpenApi = false,
            bool seedData = false)
        {
            _maintenanceModeEnabled = maintenanceModeEnabled;
            _enableOpenApi = enableOpenApi;
            var hasher = new AspNetPasswordHashService();
            IdentityStore = new PayrollTestIdentityStore(Store, hasher);
            PayrollStore = new InMemoryPayrollStore(seedData);
            CompanyStore = new TestReportCompanySettingsStore();
        }

        public PayrollTestIdentityStore IdentityStore { get; }

        public InMemoryPayrollStore PayrollStore { get; }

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
                services.RemoveAll<IWorkflowStore>();
                services.AddSingleton<IWorkflowStore>(new NoWorkflowPolicyStore());
                services.RemoveAll<IPayrollStore>();
                services.AddSingleton<IPayrollStore>(PayrollStore);

                if (_maintenanceModeEnabled)
                {
                    services.RemoveAll<IMaintenanceModeState>();
                    services.AddSingleton<IMaintenanceModeState>(new MaintenanceModeState(true));
                }
            });
        }
    }

    private sealed class NoWorkflowPolicyStore : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowPolicyDefinition?>(null);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowSnapshot?>(null);

        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(
            long companyId,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);

        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(
            long companyId,
            long delegateUserId,
            string requiredPermission,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);

        public Task<WorkflowStoreWriteResult> SubmitAsync(
            long companyId,
            Guid correlationId,
            DateTime occurredAtUtc,
            WorkflowSubmissionMutation mutation,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> DecideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowDecisionMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<WorkflowStoreWriteResult> OverrideAsync(
            long companyId,
            long workflowId,
            Guid correlationId,
            WorkflowOverrideMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class PayrollTestIdentityStore : IUserIdentityStore
    {
        private readonly IUserIdentityStore _inner;
        private readonly Dictionary<long, SecurityUser> _users;

        public PayrollTestIdentityStore(IUserIdentityStore inner, IPasswordHashService hasher)
        {
            _inner = inner;
            _users = new Dictionary<long, SecurityUser>
            {
                [951] = new(
                    951,
                    1,
                    "payroll-admin",
                    "Payroll Administrator",
                    hasher.HashPassword("Payroll-Admin-2026!"),
                    true,
                    0,
                    null,
                    [
                        PermissionKeys.PayrollView,
                        PermissionKeys.PayrollEmployeesManage,
                        PermissionKeys.PayrollRulesManage,
                        PermissionKeys.PayrollActivationManage,
                        PermissionKeys.PayrollRunsManage,
                        PermissionKeys.PayrollRunsApprove,
                        PermissionKeys.PayrollRunsPost,
                        PermissionKeys.PayrollRunsReverse,
                        PermissionKeys.ReportsPrint,
                        PermissionKeys.ReportsExport
                    ]),
                [952] = new(
                    952,
                    1,
                    "payroll-other",
                    "Journal And Audit Viewer Only",
                    hasher.HashPassword("Payroll-Other-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.JournalView, PermissionKeys.AuditView]),
                [953] = new(
                    953,
                    1,
                    "payroll-viewer",
                    "Payroll Viewer",
                    hasher.HashPassword("Payroll-Viewer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.PayrollView]),
                [954] = new(
                    954,
                    1,
                    "payroll-printer",
                    "Payroll Printer",
                    hasher.HashPassword("Payroll-Printer-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.PayrollView, PermissionKeys.ReportsPrint]),
                [955] = new(
                    955,
                    1,
                    "payroll-exporter",
                    "Payroll Exporter",
                    hasher.HashPassword("Payroll-Exporter-2026!"),
                    true,
                    0,
                    null,
                    [PermissionKeys.PayrollView, PermissionKeys.ReportsExport])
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

    private sealed class InMemoryPayrollStore : IPayrollStore
    {
        private readonly object _gate = new();
        private readonly List<PayrollEmployeeSnapshot> _employees = [];
        private readonly List<PayrollStatutoryRuleVersionSnapshot> _rules = [];
        private readonly List<PayrollRegimeActivationSnapshot> _activations = [];
        private readonly List<PayrollRunDetailSnapshot> _runs = [];
        private long _nextEmployeeId = 1;
        private long _nextRuleId = 1;
        private long _nextActivationId = 1;
        private long _nextRunId = 1;
        private long _nextRunLineId = 1;
        private long _nextJournalId = 500;
        private long _rowVersionCounter = 1;

        public InMemoryPayrollStore(bool seedData)
        {
            if (!seedData)
            {
                return;
            }

            var today = DateOnly.FromDateTime(DateTime.UtcNow);
            var now = DateTimeOffset.UtcNow;

            var employee = new PayrollEmployeeSnapshot(
                Id: _nextEmployeeId++,
                CompanyId: 1,
                EmployeeCode: "EMP-SEED",
                FullNameEn: "Seed Employee",
                FullNameAr: "موظف تمهيدي",
                NationalIdMasked: "****8888",
                IbanMasked: "****7777",
                BankName: "Arab Bank",
                Status: PayrollEmployeeStatus.Active,
                HireDate: today.AddDays(-120),
                TerminationDate: null,
                BaseSalary: 1000.000m,
                HousingAllowance: 200.000m,
                TransportAllowance: 0m,
                OtherFixedAllowance: 0m,
                IsSocialSecurityEligible: true,
                IsIncomeTaxExempt: false,
                AnnualPersonalExemption: 9000.000m,
                ExpenseAccountId: 5201,
                Dimensions: null,
                PrivacySubjectReference: "SUBJ-SEED",
                CreatedByUserId: 951,
                CreatedAtUtc: now,
                UpdatedByUserId: null,
                UpdatedAtUtc: null,
                RowVersion: NextRowVersion());
            _employees.Add(employee);

            var rule = new PayrollStatutoryRuleVersionSnapshot(
                Id: _nextRuleId++,
                CompanyId: 1,
                RuleCode: "JO-SSC-ITX-SEED",
                VersionNumber: 1,
                Status: PayrollStatutoryRuleStatus.Active,
                EffectiveFrom: today.AddDays(-180),
                EffectiveTo: today.AddDays(365),
                EmployeeSscRate: 0.0750m,
                EmployerSscRate: 0.1425m,
                SscMonthlySalaryCeiling: 3612.000m,
                StandardAnnualExemption: 9000.000m,
                AuthorityReference: "ISTD-SEED-2026",
                AuthorityVerifiedOn: today.AddDays(-10),
                Notes: "Seed rule",
                TaxBrackets: [new PayrollTaxBracketDefinition(1, 0m, null, 0.05m)],
                CreatedByUserId: 951,
                CreatedAtUtc: now,
                ActivatedByUserId: 951,
                ActivatedAtUtc: now,
                SupersededAtUtc: null,
                RowVersion: NextRowVersion());
            _rules.Add(rule);

            var activation = new PayrollRegimeActivationSnapshot(
                Id: _nextActivationId++,
                CompanyId: 1,
                ActivationState: PayrollActivationState.Active,
                AuthorityReference: "ISTD-SEED-2026",
                AuthorityVerifiedOn: today.AddDays(-10),
                ProfessionalReviewReference: "CPA-SEED-2026",
                ReviewedBy: "Seed Reviewer",
                PrivacyAssessmentReference: "DPIA-SEED-2026",
                ReviewValidUntil: today.AddDays(180),
                Notes: "Seed activation",
                CreatedByUserId: 951,
                CreatedAtUtc: now,
                RevokedByUserId: null,
                RevokedAtUtc: null,
                RevocationReason: null,
                RowVersion: NextRowVersion());
            _activations.Add(activation);

            var calc = PayrollRules.CalculateEmployeeLine(
                new PayrollEmployeeCalculationInput(
                    employee.Id,
                    employee.EmployeeCode,
                    employee.FullNameEn,
                    employee.ExpenseAccountId,
                    employee.BaseSalary,
                    employee.HousingAllowance,
                    employee.TransportAllowance,
                    employee.OtherFixedAllowance,
                    0m,
                    employee.IsSocialSecurityEligible,
                    employee.IsIncomeTaxExempt,
                    employee.AnnualPersonalExemption),
                new PayrollStatutoryRuleDefinition(
                    rule.EmployeeSscRate,
                    rule.EmployerSscRate,
                    rule.SscMonthlySalaryCeiling,
                    rule.StandardAnnualExemption,
                    rule.TaxBrackets));

            var totals = PayrollRules.CalculateRunTotals([calc]);
            var runId = _nextRunId++;
            var summary = new PayrollRunSummarySnapshot(
                Id: runId,
                CompanyId: 1,
                RunNo: "PR-2026-0001",
                FiscalYearId: 1,
                AccountingPeriodId: 1,
                RunKind: PayrollRunKind.Regular,
                Status: PayrollRunStatus.Calculated,
                PayDate: today,
                CurrencyCode: "JOD",
                RuleVersionId: rule.Id,
                ActivationId: activation.Id,
                EmployerSscExpenseAccountId: 5202,
                NetPayrollPayableAccountId: 2101,
                SscPayableAccountId: 2102,
                IncomeTaxPayableAccountId: 2103,
                OtherDeductionsPayableAccountId: 2104,
                EmployeeCount: totals.EmployeeCount,
                TotalGrossSalary: totals.TotalGrossSalary,
                TotalEmployeeSsc: totals.TotalEmployeeSsc,
                TotalEmployerSsc: totals.TotalEmployerSsc,
                TotalIncomeTax: totals.TotalIncomeTax,
                TotalOtherDeductions: totals.TotalOtherDeductions,
                TotalNetPay: totals.TotalNetPay,
                WorkflowApprovalId: null,
                JournalEntryId: null,
                ReversalJournalEntryId: null,
                ReversalReason: null,
                Notes: "Seed run",
                CommandId: Guid.Parse("11111111-1111-1111-1111-111111111111"),
                CreatedByUserId: 951,
                CreatedAtUtc: now,
                CalculatedByUserId: 951,
                CalculatedAtUtc: now,
                ApprovedByUserId: null,
                ApprovedAtUtc: null,
                PostedByUserId: null,
                PostedAtUtc: null,
                ReversedByUserId: null,
                ReversedAtUtc: null,
                RowVersion: NextRowVersion());

            var line = new PayrollRunLineSnapshot(
                Id: _nextRunLineId++,
                PayrollRunId: runId,
                EmployeeId: employee.Id,
                EmployeeCode: employee.EmployeeCode,
                EmployeeFullNameEn: employee.FullNameEn,
                EmployeeFullNameAr: employee.FullNameAr,
                ExpenseAccountId: employee.ExpenseAccountId,
                Dimensions: employee.Dimensions,
                BaseSalary: calc.BaseSalary,
                HousingAllowance: calc.HousingAllowance,
                TransportAllowance: calc.TransportAllowance,
                OtherFixedAllowance: calc.OtherFixedAllowance,
                GrossSalary: calc.GrossSalary,
                InsurableSalary: calc.InsurableSalary,
                EmployeeSscAmount: calc.EmployeeSscAmount,
                EmployerSscAmount: calc.EmployerSscAmount,
                AnnualizedTaxableIncome: calc.AnnualizedTaxableIncome,
                IncomeTaxAmount: calc.IncomeTaxAmount,
                OtherDeductionsAmount: calc.OtherDeductionsAmount,
                NetPay: calc.NetPay);

            _runs.Add(new PayrollRunDetailSnapshot(summary, [line]));
        }

        public Task<IReadOnlyList<PayrollEmployeeSnapshot>> ListEmployeesAsync(
            long companyId,
            PayrollEmployeeStatus? status,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PayrollEmployeeSnapshot> result = _employees
                    .Where(e => e.CompanyId == companyId && (!status.HasValue || e.Status == status.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PayrollResult<PayrollEmployeeSnapshot>> CreateEmployeeAsync(
            PayrollActor actor,
            CreatePayrollEmployeeCommand command,
            string nationalIdMasked,
            byte[] nationalIdHash,
            string? ibanMasked,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (_employees.Any(e => e.CompanyId == actor.CompanyId && string.Equals(e.EmployeeCode, command.EmployeeCode.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    return Task.FromResult(new PayrollResult<PayrollEmployeeSnapshot>(
                        PayrollOperationStatus.Conflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.DuplicateEmployeeCode, "Employee code already exists.")]));
                }

                var created = new PayrollEmployeeSnapshot(
                    Id: _nextEmployeeId++,
                    CompanyId: actor.CompanyId,
                    EmployeeCode: command.EmployeeCode.Trim(),
                    FullNameEn: command.FullNameEn.Trim(),
                    FullNameAr: command.FullNameAr.Trim(),
                    NationalIdMasked: nationalIdMasked,
                    IbanMasked: ibanMasked,
                    BankName: command.BankName?.Trim(),
                    Status: PayrollEmployeeStatus.Active,
                    HireDate: command.HireDate,
                    TerminationDate: null,
                    BaseSalary: PayrollRules.RoundCurrency(command.BaseSalary),
                    HousingAllowance: PayrollRules.RoundCurrency(command.HousingAllowance),
                    TransportAllowance: PayrollRules.RoundCurrency(command.TransportAllowance),
                    OtherFixedAllowance: PayrollRules.RoundCurrency(command.OtherFixedAllowance),
                    IsSocialSecurityEligible: command.IsSocialSecurityEligible,
                    IsIncomeTaxExempt: command.IsIncomeTaxExempt,
                    AnnualPersonalExemption: PayrollRules.RoundCurrency(command.AnnualPersonalExemption),
                    ExpenseAccountId: command.ExpenseAccountId,
                    Dimensions: command.Dimensions,
                    PrivacySubjectReference: command.PrivacySubjectReference?.Trim(),
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc,
                    UpdatedByUserId: null,
                    UpdatedAtUtc: null,
                    RowVersion: NextRowVersion());
                _employees.Add(created);
                return Task.FromResult(new PayrollResult<PayrollEmployeeSnapshot>(PayrollOperationStatus.Success, created, []));
            }
        }

        public Task<PayrollResult<PayrollEmployeeSnapshot>> UpdateEmployeeAsync(
            PayrollActor actor,
            long employeeId,
            UpdatePayrollEmployeeCommand command,
            string? ibanMasked,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _employees.FindIndex(e => e.CompanyId == actor.CompanyId && e.Id == employeeId);
                if (index < 0)
                {
                    return Task.FromResult(new PayrollResult<PayrollEmployeeSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Employee not found.")]));
                }

                var current = _employees[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new PayrollResult<PayrollEmployeeSnapshot>(
                        PayrollOperationStatus.ConcurrencyConflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "Employee row version mismatch.")]));
                }

                var updated = current with
                {
                    FullNameEn = command.FullNameEn.Trim(),
                    FullNameAr = command.FullNameAr.Trim(),
                    IbanMasked = ibanMasked ?? current.IbanMasked,
                    BankName = command.BankName?.Trim(),
                    Status = command.Status,
                    TerminationDate = command.TerminationDate,
                    BaseSalary = PayrollRules.RoundCurrency(command.BaseSalary),
                    HousingAllowance = PayrollRules.RoundCurrency(command.HousingAllowance),
                    TransportAllowance = PayrollRules.RoundCurrency(command.TransportAllowance),
                    OtherFixedAllowance = PayrollRules.RoundCurrency(command.OtherFixedAllowance),
                    IsSocialSecurityEligible = command.IsSocialSecurityEligible,
                    IsIncomeTaxExempt = command.IsIncomeTaxExempt,
                    AnnualPersonalExemption = PayrollRules.RoundCurrency(command.AnnualPersonalExemption),
                    ExpenseAccountId = command.ExpenseAccountId,
                    Dimensions = command.Dimensions,
                    PrivacySubjectReference = command.PrivacySubjectReference?.Trim(),
                    UpdatedByUserId = actor.UserId,
                    UpdatedAtUtc = actor.OccurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _employees[index] = updated;
                return Task.FromResult(new PayrollResult<PayrollEmployeeSnapshot>(PayrollOperationStatus.Success, updated, []));
            }
        }

        public Task<IReadOnlyList<PayrollStatutoryRuleVersionSnapshot>> ListStatutoryRuleVersionsAsync(
            long companyId,
            string? ruleCode,
            PayrollStatutoryRuleStatus? status,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PayrollStatutoryRuleVersionSnapshot> result = _rules
                    .Where(r => r.CompanyId == companyId &&
                                (ruleCode is null || string.Equals(r.RuleCode, ruleCode, StringComparison.OrdinalIgnoreCase)) &&
                                (!status.HasValue || r.Status == status.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PayrollStatutoryRuleVersionSnapshot?> GetStatutoryRuleVersionAsync(
            long companyId,
            long ruleVersionId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_rules.FirstOrDefault(r => r.CompanyId == companyId && r.Id == ruleVersionId));
            }
        }

        public Task<PayrollStatutoryRuleVersionSnapshot?> GetActiveStatutoryRuleVersionForDateAsync(
            long companyId,
            DateOnly effectiveDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_rules.FirstOrDefault(r =>
                    r.CompanyId == companyId &&
                    r.Status == PayrollStatutoryRuleStatus.Active &&
                    r.EffectiveFrom <= effectiveDate &&
                    (!r.EffectiveTo.HasValue || r.EffectiveTo.Value >= effectiveDate)));
            }
        }

        public Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> CreateStatutoryRuleVersionAsync(
            PayrollActor actor,
            CreatePayrollStatutoryRuleVersionCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var nextVersion = _rules
                    .Where(r => r.CompanyId == actor.CompanyId && string.Equals(r.RuleCode, command.RuleCode.Trim(), StringComparison.OrdinalIgnoreCase))
                    .Select(r => r.VersionNumber)
                    .DefaultIfEmpty(0)
                    .Max() + 1;

                var created = new PayrollStatutoryRuleVersionSnapshot(
                    Id: _nextRuleId++,
                    CompanyId: actor.CompanyId,
                    RuleCode: command.RuleCode.Trim(),
                    VersionNumber: nextVersion,
                    Status: PayrollStatutoryRuleStatus.Draft,
                    EffectiveFrom: command.EffectiveFrom,
                    EffectiveTo: command.EffectiveTo,
                    EmployeeSscRate: command.EmployeeSscRate,
                    EmployerSscRate: command.EmployerSscRate,
                    SscMonthlySalaryCeiling: command.SscMonthlySalaryCeiling,
                    StandardAnnualExemption: command.StandardAnnualExemption,
                    AuthorityReference: command.AuthorityReference.Trim(),
                    AuthorityVerifiedOn: command.AuthorityVerifiedOn,
                    Notes: command.Notes?.Trim(),
                    TaxBrackets: command.TaxBrackets.ToArray(),
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc,
                    ActivatedByUserId: null,
                    ActivatedAtUtc: null,
                    SupersededAtUtc: null,
                    RowVersion: NextRowVersion());
                _rules.Add(created);
                return Task.FromResult(new PayrollResult<PayrollStatutoryRuleVersionSnapshot>(PayrollOperationStatus.Success, created, []));
            }
        }

        public Task<PayrollResult<PayrollStatutoryRuleVersionSnapshot>> ActivateStatutoryRuleVersionAsync(
            PayrollActor actor,
            long ruleVersionId,
            ActivatePayrollStatutoryRuleVersionCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _rules.FindIndex(r => r.CompanyId == actor.CompanyId && r.Id == ruleVersionId);
                if (index < 0)
                {
                    return Task.FromResult(new PayrollResult<PayrollStatutoryRuleVersionSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Rule version not found.")]));
                }

                var current = _rules[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new PayrollResult<PayrollStatutoryRuleVersionSnapshot>(
                        PayrollOperationStatus.ConcurrencyConflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "Rule version row version mismatch.")]));
                }

                var activated = current with
                {
                    Status = PayrollStatutoryRuleStatus.Active,
                    ActivatedByUserId = actor.UserId,
                    ActivatedAtUtc = actor.OccurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _rules[index] = activated;
                return Task.FromResult(new PayrollResult<PayrollStatutoryRuleVersionSnapshot>(PayrollOperationStatus.Success, activated, []));
            }
        }

        public Task<IReadOnlyList<PayrollRegimeActivationSnapshot>> ListRegimeActivationsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PayrollRegimeActivationSnapshot> result = _activations
                    .Where(a => a.CompanyId == companyId)
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PayrollRegimeActivationSnapshot?> GetLatestActiveRegimeActivationAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_activations
                    .Where(a => a.CompanyId == companyId && a.ActivationState == PayrollActivationState.Active)
                    .OrderByDescending(a => a.Id)
                    .FirstOrDefault());
            }
        }

        public Task<PayrollResult<PayrollRegimeActivationSnapshot>> RecordRegimeActivationAsync(
            PayrollActor actor,
            RecordPayrollRegimeActivationCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var created = new PayrollRegimeActivationSnapshot(
                    Id: _nextActivationId++,
                    CompanyId: actor.CompanyId,
                    ActivationState: command.ActivationState,
                    AuthorityReference: command.AuthorityReference.Trim(),
                    AuthorityVerifiedOn: command.AuthorityVerifiedOn,
                    ProfessionalReviewReference: command.ProfessionalReviewReference.Trim(),
                    ReviewedBy: command.ReviewedBy.Trim(),
                    PrivacyAssessmentReference: command.PrivacyAssessmentReference.Trim(),
                    ReviewValidUntil: command.ReviewValidUntil,
                    Notes: command.Notes?.Trim(),
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc,
                    RevokedByUserId: null,
                    RevokedAtUtc: null,
                    RevocationReason: null,
                    RowVersion: NextRowVersion());
                _activations.Add(created);
                return Task.FromResult(new PayrollResult<PayrollRegimeActivationSnapshot>(PayrollOperationStatus.Success, created, []));
            }
        }

        public Task<PayrollResult<PayrollRegimeActivationSnapshot>> RevokeRegimeActivationAsync(
            PayrollActor actor,
            long activationId,
            RevokePayrollRegimeActivationCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _activations.FindIndex(a => a.CompanyId == actor.CompanyId && a.Id == activationId);
                if (index < 0)
                {
                    return Task.FromResult(new PayrollResult<PayrollRegimeActivationSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Activation not found.")]));
                }

                var current = _activations[index];
                if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new PayrollResult<PayrollRegimeActivationSnapshot>(
                        PayrollOperationStatus.ConcurrencyConflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "Activation row version mismatch.")]));
                }

                var revoked = current with
                {
                    ActivationState = PayrollActivationState.Revoked,
                    RevokedByUserId = actor.UserId,
                    RevokedAtUtc = actor.OccurredAtUtc,
                    RevocationReason = command.Reason.Trim(),
                    RowVersion = NextRowVersion()
                };
                _activations[index] = revoked;
                return Task.FromResult(new PayrollResult<PayrollRegimeActivationSnapshot>(PayrollOperationStatus.Success, revoked, []));
            }
        }

        public Task<IReadOnlyList<PayrollRunSummarySnapshot>> ListRunsAsync(
            long companyId,
            long? fiscalYearId,
            PayrollRunStatus? status,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<PayrollRunSummarySnapshot> result = _runs
                    .Select(r => r.Summary)
                    .Where(s => s.CompanyId == companyId &&
                                (!fiscalYearId.HasValue || s.FiscalYearId == fiscalYearId.Value) &&
                                (!status.HasValue || s.Status == status.Value))
                    .ToArray();
                return Task.FromResult(result);
            }
        }

        public Task<PayrollRunDetailSnapshot?> GetRunAsync(
            long companyId,
            long payrollRunId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(_runs.FirstOrDefault(r => r.Summary.CompanyId == companyId && r.Summary.Id == payrollRunId));
            }
        }

        public Task<PayrollResult<PayrollRunDetailSnapshot>> CreateAndCalculateRunAsync(
            PayrollActor actor,
            CreateAndCalculatePayrollRunCommand command,
            long ruleVersionId,
            long activationId,
            IReadOnlyList<PayrollLineCalculationResult> calculatedLines,
            PayrollRunTotals totals,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var runId = _nextRunId++;
                var summary = new PayrollRunSummarySnapshot(
                    Id: runId,
                    CompanyId: actor.CompanyId,
                    RunNo: $"PR-2026-{runId:D4}",
                    FiscalYearId: command.FiscalYearId,
                    AccountingPeriodId: command.AccountingPeriodId,
                    RunKind: command.RunKind,
                    Status: PayrollRunStatus.Calculated,
                    PayDate: command.PayDate,
                    CurrencyCode: "JOD",
                    RuleVersionId: ruleVersionId,
                    ActivationId: activationId,
                    EmployerSscExpenseAccountId: command.Accounts.EmployerSscExpenseAccountId,
                    NetPayrollPayableAccountId: command.Accounts.NetPayrollPayableAccountId,
                    SscPayableAccountId: command.Accounts.SscPayableAccountId,
                    IncomeTaxPayableAccountId: command.Accounts.IncomeTaxPayableAccountId,
                    OtherDeductionsPayableAccountId: command.Accounts.OtherDeductionsPayableAccountId,
                    EmployeeCount: totals.EmployeeCount,
                    TotalGrossSalary: totals.TotalGrossSalary,
                    TotalEmployeeSsc: totals.TotalEmployeeSsc,
                    TotalEmployerSsc: totals.TotalEmployerSsc,
                    TotalIncomeTax: totals.TotalIncomeTax,
                    TotalOtherDeductions: totals.TotalOtherDeductions,
                    TotalNetPay: totals.TotalNetPay,
                    WorkflowApprovalId: null,
                    JournalEntryId: null,
                    ReversalJournalEntryId: null,
                    ReversalReason: null,
                    Notes: command.Notes,
                    CommandId: command.CommandId,
                    CreatedByUserId: actor.UserId,
                    CreatedAtUtc: actor.OccurredAtUtc,
                    CalculatedByUserId: actor.UserId,
                    CalculatedAtUtc: actor.OccurredAtUtc,
                    ApprovedByUserId: null,
                    ApprovedAtUtc: null,
                    PostedByUserId: null,
                    PostedAtUtc: null,
                    ReversedByUserId: null,
                    ReversedAtUtc: null,
                    RowVersion: NextRowVersion());

                var lines = calculatedLines.Select(calc =>
                {
                    var emp = _employees.First(e => e.Id == calc.EmployeeId);
                    return new PayrollRunLineSnapshot(
                        Id: _nextRunLineId++,
                        PayrollRunId: runId,
                        EmployeeId: calc.EmployeeId,
                        EmployeeCode: calc.EmployeeCode,
                        EmployeeFullNameEn: emp.FullNameEn,
                        EmployeeFullNameAr: emp.FullNameAr,
                        ExpenseAccountId: calc.ExpenseAccountId,
                        Dimensions: calc.Dimensions,
                        BaseSalary: calc.BaseSalary,
                        HousingAllowance: calc.HousingAllowance,
                        TransportAllowance: calc.TransportAllowance,
                        OtherFixedAllowance: calc.OtherFixedAllowance,
                        GrossSalary: calc.GrossSalary,
                        InsurableSalary: calc.InsurableSalary,
                        EmployeeSscAmount: calc.EmployeeSscAmount,
                        EmployerSscAmount: calc.EmployerSscAmount,
                        AnnualizedTaxableIncome: calc.AnnualizedTaxableIncome,
                        IncomeTaxAmount: calc.IncomeTaxAmount,
                        OtherDeductionsAmount: calc.OtherDeductionsAmount,
                        NetPay: calc.NetPay);
                }).ToArray();

                var detail = new PayrollRunDetailSnapshot(summary, lines);
                _runs.Add(detail);
                return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.Success, detail, []));
            }
        }

        public Task<PayrollResult<PayrollRunDetailSnapshot>> PostRunAsync(
            PayrollActor actor,
            long payrollRunId,
            PostPayrollRunCommand command,
            long? resolvedWorkflowApprovalId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _runs.FindIndex(r => r.Summary.CompanyId == actor.CompanyId && r.Summary.Id == payrollRunId);
                if (index < 0)
                {
                    return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Payroll run not found.")]));
                }

                var current = _runs[index];
                if (!current.Summary.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(
                        PayrollOperationStatus.ConcurrencyConflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "Payroll run row version mismatch.")]));
                }

                var updated = current with
                {
                    Summary = current.Summary with
                    {
                        Status = PayrollRunStatus.Posted,
                        WorkflowApprovalId = resolvedWorkflowApprovalId,
                        JournalEntryId = _nextJournalId++,
                        PostedByUserId = actor.UserId,
                        PostedAtUtc = actor.OccurredAtUtc,
                        RowVersion = NextRowVersion()
                    }
                };
                _runs[index] = updated;
                return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.Success, updated, []));
            }
        }

        public Task<PayrollResult<PayrollRunDetailSnapshot>> ReverseRunAsync(
            PayrollActor actor,
            long payrollRunId,
            ReversePayrollRunCommand command,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var index = _runs.FindIndex(r => r.Summary.CompanyId == actor.CompanyId && r.Summary.Id == payrollRunId);
                if (index < 0)
                {
                    return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Payroll run not found.")]));
                }

                var current = _runs[index];
                if (!current.Summary.RowVersion.SequenceEqual(command.ExpectedRowVersion))
                {
                    return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(
                        PayrollOperationStatus.ConcurrencyConflict,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ConcurrencyConflict, "Payroll run row version mismatch.")]));
                }

                var updated = current with
                {
                    Summary = current.Summary with
                    {
                        Status = PayrollRunStatus.Reversed,
                        ReversalJournalEntryId = _nextJournalId++,
                        ReversalReason = command.Reason.Trim(),
                        ReversedByUserId = actor.UserId,
                        ReversedAtUtc = actor.OccurredAtUtc,
                        RowVersion = NextRowVersion()
                    }
                };
                _runs[index] = updated;
                return Task.FromResult(new PayrollResult<PayrollRunDetailSnapshot>(PayrollOperationStatus.Success, updated, []));
            }
        }

        public Task<PayrollResult<PayrollLiabilityReconciliationSnapshot>> GetLiabilityReconciliationAsync(
            long companyId,
            long payrollRunId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var run = _runs.FirstOrDefault(r => r.Summary.CompanyId == companyId && r.Summary.Id == payrollRunId);
                if (run is null)
                {
                    return Task.FromResult(new PayrollResult<PayrollLiabilityReconciliationSnapshot>(
                        PayrollOperationStatus.NotFound,
                        null,
                        [new PayrollIssue(PayrollIssueCodes.ResourceNotFound, "Payroll run not found.")]));
                }

                var s = run.Summary;
                var isPosted = s.JournalEntryId.HasValue;
                var sscTotal = PayrollRules.RoundCurrency(s.TotalEmployeeSsc + s.TotalEmployerSsc);
                var buckets = new List<PayrollLiabilityBucketSnapshot>
                {
                    new("NetPayrollPayable", s.NetPayrollPayableAccountId, s.TotalNetPay, isPosted ? s.TotalNetPay : 0m, isPosted ? 0m : s.TotalNetPay),
                    new("SscPayable", s.SscPayableAccountId, sscTotal, isPosted ? sscTotal : 0m, isPosted ? 0m : sscTotal),
                    new("IncomeTaxPayable", s.IncomeTaxPayableAccountId, s.TotalIncomeTax, isPosted ? s.TotalIncomeTax : 0m, isPosted ? 0m : s.TotalIncomeTax),
                    new("OtherDeductionsPayable", s.OtherDeductionsPayableAccountId, s.TotalOtherDeductions, isPosted ? s.TotalOtherDeductions : 0m, isPosted ? 0m : s.TotalOtherDeductions)
                };

                var totalSub = PayrollRules.RoundCurrency(buckets.Sum(b => b.SubledgerLiability));
                var totalGl = PayrollRules.RoundCurrency(buckets.Sum(b => b.PostedGlCredit));
                var totalDiff = PayrollRules.RoundCurrency(totalSub - totalGl);

                var snapshot = new PayrollLiabilityReconciliationSnapshot(
                    s.Id,
                    s.RunNo,
                    s.Status,
                    s.JournalEntryId,
                    totalSub,
                    totalGl,
                    totalDiff,
                    totalDiff == 0m && isPosted,
                    buckets);

                return Task.FromResult(new PayrollResult<PayrollLiabilityReconciliationSnapshot>(PayrollOperationStatus.Success, snapshot, []));
            }
        }

        public Task<PayrollPayslipSnapshot?> GetPayslipAsync(
            long companyId,
            long payrollRunId,
            long employeeId,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var run = _runs.FirstOrDefault(r => r.Summary.CompanyId == companyId && r.Summary.Id == payrollRunId);
                var line = run?.Lines.FirstOrDefault(l => l.EmployeeId == employeeId);
                var emp = _employees.FirstOrDefault(e => e.CompanyId == companyId && e.Id == employeeId);
                if (run is null || line is null || emp is null)
                {
                    return Task.FromResult<PayrollPayslipSnapshot?>(null);
                }

                return Task.FromResult<PayrollPayslipSnapshot?>(new PayrollPayslipSnapshot(
                    run.Summary.Id,
                    run.Summary.RunNo,
                    run.Summary.PayDate,
                    run.Summary.CurrencyCode,
                    run.Summary.Status,
                    emp.Id,
                    emp.EmployeeCode,
                    emp.FullNameEn,
                    emp.FullNameAr,
                    emp.NationalIdMasked,
                    emp.IbanMasked,
                    emp.BankName,
                    line.BaseSalary,
                    line.HousingAllowance,
                    line.TransportAllowance,
                    line.OtherFixedAllowance,
                    line.GrossSalary,
                    line.InsurableSalary,
                    line.EmployeeSscAmount,
                    line.EmployerSscAmount,
                    line.AnnualizedTaxableIncome,
                    line.IncomeTaxAmount,
                    line.OtherDeductionsAmount,
                    line.NetPay));
            }
        }

        private byte[] NextRowVersion() => BitConverter.GetBytes(_rowVersionCounter++);
    }
}
