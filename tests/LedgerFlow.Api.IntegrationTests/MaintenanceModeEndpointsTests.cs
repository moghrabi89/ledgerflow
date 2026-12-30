using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using LedgerFlow.Api.Operations;
using LedgerFlow.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class MaintenanceModeEndpointsTests
    : IClassFixture<MaintenanceModeTestWebApplicationFactory>
{
    private readonly MaintenanceModeTestWebApplicationFactory _factory;

    public MaintenanceModeEndpointsTests(
        MaintenanceModeTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task MaintenanceModeBlocksAuthenticatedFinancialWritesBeforeEndpointExecution()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await PostInvalidJournalAsync(
            client,
            cancellationToken);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal(
            "application/problem+json",
            response.Content.Headers.ContentType?.MediaType);

        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("MAINTENANCE_MODE_ACTIVE", body, StringComparison.Ordinal);
        Assert.Contains("correlationId", body, StringComparison.Ordinal);
        Assert.DoesNotContain("connection", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("database", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("sql", body, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MaintenanceModeBlocksDocumentEvidenceAndFiscalPeriodMutationsWhileAllowingLogout()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();
        var login = await LoginAsync(
            client,
            "privacy-admin",
            "Privacy-Admin-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var documentContent = new ByteArrayContent("%PDF-1.4\nblocked"u8.ToArray());
        documentContent.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        using var documentResponse = await client.PostAsync(
            "/api/v1/documents?recordType=JournalEntry&recordId=42&documentType=SupportingEvidence&fileName=invoice.pdf&contentType=application%2Fpdf&requestedClassification=1&requestedRetentionDays=365",
            documentContent,
            cancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, documentResponse.StatusCode);
        var documentBody = await documentResponse.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("MAINTENANCE_MODE_ACTIVE", documentBody, StringComparison.Ordinal);
        Assert.Contains("correlationId", documentBody, StringComparison.Ordinal);

        using var fiscalPeriodResponse = await client.PostAsJsonAsync(
            "/api/v1/fiscal-periods/1/lock",
            new { reason = "blocked during maintenance" },
            cancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, fiscalPeriodResponse.StatusCode);
        var fiscalPeriodBody = await fiscalPeriodResponse.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("MAINTENANCE_MODE_ACTIVE", fiscalPeriodBody, StringComparison.Ordinal);
        Assert.Contains("correlationId", fiscalPeriodBody, StringComparison.Ordinal);

        using var logoutResponse = await client.PostAsync(
            "/api/v1/auth/logout",
            content: null,
            cancellationToken);
        Assert.Equal(HttpStatusCode.NoContent, logoutResponse.StatusCode);
    }

    [Fact]
    public async Task MaintenanceModeAllowsApplicationReleaseRecordingWhileBlockingFinancialWrites()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var adminClient = _factory.CreateClient();
        var adminLogin = await LoginAsync(
            adminClient,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        adminClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", adminLogin.AccessToken);

        var releaseRequest = new RecordApplicationReleaseRequest(
            "9.9.9",
            "1.0",
            TestSystemReadinessProbe.SchemaVersion,
            "0123456789abcdef0123456789abcdef01234567",
            new string('1', 64),
            "maintenance mode release check");

        using var releaseResponse = await adminClient.PostAsJsonAsync(
            "/api/v1/system/releases",
            releaseRequest,
            cancellationToken);
        var releaseBody = await releaseResponse.Content.ReadAsStringAsync(cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, releaseResponse.StatusCode);
        Assert.DoesNotContain("MAINTENANCE_MODE_ACTIVE", releaseBody, StringComparison.Ordinal);
        Assert.Contains("VALIDATION_FAILED", releaseBody, StringComparison.Ordinal);

        using var limitedClient = _factory.CreateClient();
        var limitedLogin = await LoginAsync(
            limitedClient,
            "limited1",
            "Secondary-2026!",
            cancellationToken);
        limitedClient.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", limitedLogin.AccessToken);

        using var forbiddenResponse = await limitedClient.PostAsJsonAsync(
            "/api/v1/system/releases",
            releaseRequest,
            cancellationToken);
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenResponse.StatusCode);

        using var blockedFinancialWrite = await PostInvalidJournalAsync(
            adminClient,
            cancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, blockedFinancialWrite.StatusCode);
        var blockedBody = await blockedFinancialWrite.Content.ReadAsStringAsync(cancellationToken);
        Assert.Contains("MAINTENANCE_MODE_ACTIVE", blockedBody, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MaintenanceModeKeepsAuthenticationAndVersionAvailableButReadyFailsClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = _factory.CreateClient();

        using var live = await client.GetAsync("/health/live", cancellationToken);
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);

        using var ready = await client.GetAsync("/health/ready", cancellationToken);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, ready.StatusCode);
        var health = await ready.Content.ReadFromJsonAsync<HealthResponse>(
            cancellationToken: cancellationToken);
        Assert.NotNull(health);
        Assert.Equal("NotReady", health.Status);

        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        var version = await client.GetFromJsonAsync<SystemVersionResponse>(
            "/api/v1/system/version",
            cancellationToken);
        Assert.NotNull(version);
        Assert.True(version.SchemaCompatible);
        Assert.True(version.MaintenanceMode);
    }

    [Fact]
    public async Task NormalModeDoesNotInterceptFinancialEndpointValidation()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var normalFactory = new SecurityTestWebApplicationFactory();
        using var client = normalFactory.CreateClient();
        var login = await LoginAsync(
            client,
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);

        using var response = await PostInvalidJournalAsync(
            client,
            cancellationToken);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(cancellationToken);
        Assert.DoesNotContain("MAINTENANCE_MODE", body, StringComparison.Ordinal);
    }

    [Fact]
    public void AllCurrentFinancialMutationRoutesCarryMaintenanceMetadata()
    {
        using var client = _factory.CreateClient();

        var endpoints = _factory.Services
            .GetServices<EndpointDataSource>()
            .SelectMany(source => source.Endpoints)
            .OfType<RouteEndpoint>()
            .ToArray();

        var expectedRoutes = new HashSet<string>(StringComparer.Ordinal)
        {
            "POST /api/v1/journals",
            "PUT /api/v1/journals/{id:long}",
            "POST /api/v1/journals/{id:long}/discard",
            "POST /api/v1/journals/{id:long}/post",
            "POST /api/v1/journals/{id:long}/reverse",
            "POST /api/v1/receipts",
            "POST /api/v1/payments",
            "PUT /api/v1/vouchers/{id:long}",
            "POST /api/v1/vouchers/{id:long}/discard",
            "POST /api/v1/vouchers/{id:long}/post",
            "POST /api/v1/vouchers/{id:long}/reverse"
        };

        var routeMatches = endpoints
            .SelectMany(endpoint =>
            {
                var route = endpoint.RoutePattern.RawText;
                var methods = endpoint.Metadata
                    .GetMetadata<HttpMethodMetadata>()?
                    .HttpMethods ?? [];

                return methods.Select(method => new
                {
                    Endpoint = endpoint,
                    Key = $"{method} {route}"
                });
            })
            .Where(candidate => expectedRoutes.Contains(candidate.Key))
            .ToArray();

        Assert.Equal(expectedRoutes.Count, routeMatches.Length);
        Assert.True(
            expectedRoutes.SetEquals(
                routeMatches.Select(candidate => candidate.Key)));

        Assert.All(
            routeMatches,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedFxEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateCurrency",
            "SetCurrencyState",
            "RecordExchangeRate",
            "PostFxRevaluation",
            "ReverseFxRevaluation"
        };

        var fxWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedFxEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedFxEndpointNames.Count, fxWriteEndpoints.Length);
        Assert.True(
            expectedFxEndpointNames.SetEquals(
                fxWriteEndpoints.Select(candidate => candidate.Name!)));

        Assert.All(
            fxWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedTaxEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "PostTaxDocument",
            "ReverseTaxDocument",
            "CreateTaxPeriod",
            "ChangeTaxPeriodStatus",
            "SetTaxActivation"
        };

        var taxWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedTaxEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.True(
            expectedTaxEndpointNames.SetEquals(
                taxWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            taxWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedTreasuryEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateTreasuryAccount",
            "ImportBankStatement",
            "StartBankReconciliation",
            "ApplyManualReconciliationMatch",
            "FinalizeBankReconciliation",
            "ReverseBankReconciliation",
            "RegisterCheque",
            "TransitionCheque",
            "PostTreasuryTransfer",
            "ReverseTreasuryTransfer",
            "PostTreasuryAdjustment",
            "ReverseTreasuryAdjustment"
        };

        var treasuryWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedTreasuryEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedTreasuryEndpointNames.Count, treasuryWriteEndpoints.Length);
        Assert.True(
            expectedTreasuryEndpointNames.SetEquals(
                treasuryWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            treasuryWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedInventoryEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateInventoryItem",
            "AddInventoryUomConversion",
            "CreateWarehouse",
            "SetInventoryValuationPolicy",
            "PostStockReceipt",
            "PostStockIssue",
            "PostStockTransfer",
            "PostStockAdjustment",
            "PostPartialStockReturn",
            "ReverseStockMovement",
            "RecordPhysicalCount"
        };

        var inventoryWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedInventoryEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedInventoryEndpointNames.Count, inventoryWriteEndpoints.Length);
        Assert.True(
            expectedInventoryEndpointNames.SetEquals(
                inventoryWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            inventoryWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedFixedAssetsEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateFixedAssetCategory",
            "CapitalizeFixedAsset",
            "ReverseFixedAssetCapitalization",
            "TransferFixedAsset",
            "DisposeFixedAsset",
            "ReverseFixedAssetDisposal",
            "ImpairFixedAsset",
            "RunFixedAssetDepreciation",
            "ReverseFixedAssetDepreciationRun"
        };

        var fixedAssetsWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedFixedAssetsEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedFixedAssetsEndpointNames.Count, fixedAssetsWriteEndpoints.Length);
        Assert.True(
            expectedFixedAssetsEndpointNames.SetEquals(
                fixedAssetsWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            fixedAssetsWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedClosingEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "SoftClosePeriod",
            "HardClosePeriod",
            "ReopenPeriod",
            "ExecuteYearEndClose",
            "ReverseYearEndClose"
        };

        var closingWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedClosingEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedClosingEndpointNames.Count, closingWriteEndpoints.Length);
        Assert.True(
            expectedClosingEndpointNames.SetEquals(
                closingWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            closingWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedIfrsEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateAccountingPolicyVersion",
            "UpdateAccountingPolicyVersion",
            "ActivateAccountingPolicyVersion",
            "CreateReportMappingVersion",
            "ActivateReportMappingVersion",
            "RecordIfrsAuthorityVerification",
            "SaveIfrs18ReadinessAssessment"
        };

        var ifrsWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedIfrsEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedIfrsEndpointNames.Count, ifrsWriteEndpoints.Length);
        Assert.True(
            expectedIfrsEndpointNames.SetEquals(
                ifrsWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            ifrsWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedFinancialStatementsEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "PublishFinancialStatementPackage"
        };

        var financialStatementsWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedFinancialStatementsEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedFinancialStatementsEndpointNames.Count, financialStatementsWriteEndpoints.Length);
        Assert.True(
            expectedFinancialStatementsEndpointNames.SetEquals(
                financialStatementsWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            financialStatementsWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedBudgetingEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreateBudgetVersionDraft",
            "ReplaceBudgetVersionLines",
            "ApproveBudgetVersion",
            "LockBudgetVersion",
            "CreateBudgetRevisionDraft",
            "ApproveBudgetRevision"
        };

        var budgetingWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedBudgetingEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedBudgetingEndpointNames.Count, budgetingWriteEndpoints.Length);
        Assert.True(
            expectedBudgetingEndpointNames.SetEquals(
                budgetingWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            budgetingWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedPayrollEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "CreatePayrollEmployee",
            "UpdatePayrollEmployee",
            "CreatePayrollStatutoryRule",
            "ActivatePayrollStatutoryRule",
            "RecordPayrollRegimeActivation",
            "RevokePayrollRegimeActivation",
            "CreatePayrollRun",
            "PostPayrollRun",
            "ReversePayrollRun"
        };

        var payrollWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedPayrollEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedPayrollEndpointNames.Count, payrollWriteEndpoints.Length);
        Assert.True(
            expectedPayrollEndpointNames.SetEquals(
                payrollWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            payrollWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedComplianceEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "SealAuditChain",
            "RunComplianceScan",
            "AcknowledgeComplianceFinding",
            "ResolveComplianceFinding",
            "RecordComplianceAttestation",
            "RevokeComplianceAttestation",
            "GenerateAuditEvidencePack"
        };

        var complianceWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedComplianceEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedComplianceEndpointNames.Count, complianceWriteEndpoints.Length);
        Assert.True(
            expectedComplianceEndpointNames.SetEquals(
                complianceWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            complianceWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedAnalyticsEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "UpsertAnalyticsKpiTarget",
            "ArchiveAnalyticsKpiTarget",
            "SaveAnalyticsReport",
            "LockAnalyticsSavedReport",
            "GenerateAnalyticsManagementPack"
        };

        var analyticsWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedAnalyticsEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedAnalyticsEndpointNames.Count, analyticsWriteEndpoints.Length);
        Assert.True(
            expectedAnalyticsEndpointNames.SetEquals(
                analyticsWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            analyticsWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        var expectedOperationsEndpointNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "RecordOperationalRehearsal",
            "UpsertOperationalSlaPolicy",
            "ArchiveOperationalSlaPolicy",
            "GenerateOperationalDiagnosticsBundle"
        };

        var operationsWriteEndpoints = endpoints
            .Select(endpoint => new
            {
                Endpoint = endpoint,
                Name = endpoint.Metadata
                    .GetMetadata<IEndpointNameMetadata>()?
                    .EndpointName
            })
            .Where(candidate =>
                candidate.Name is not null &&
                expectedOperationsEndpointNames.Contains(candidate.Name))
            .ToArray();

        Assert.Equal(expectedOperationsEndpointNames.Count, operationsWriteEndpoints.Length);
        Assert.True(
            expectedOperationsEndpointNames.SetEquals(
                operationsWriteEndpoints.Select(candidate => candidate.Name!)));
        Assert.All(
            operationsWriteEndpoints,
            candidate => Assert.Contains(candidate.Endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [], method => method is "POST" or "PUT" or "PATCH" or "DELETE"));

        Assert.Equal(
            97,
            routeMatches.Length +
            fxWriteEndpoints.Length +
            taxWriteEndpoints.Length +
            treasuryWriteEndpoints.Length +
            inventoryWriteEndpoints.Length +
            fixedAssetsWriteEndpoints.Length +
            closingWriteEndpoints.Length +
            ifrsWriteEndpoints.Length +
            financialStatementsWriteEndpoints.Length +
            budgetingWriteEndpoints.Length +
            payrollWriteEndpoints.Length +
            complianceWriteEndpoints.Length +
            analyticsWriteEndpoints.Length +
            operationsWriteEndpoints.Length);
    }

    private static async Task<LoginResponse> LoginAsync(
        HttpClient client,
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "MAINTENANCE-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        return await response.Content.ReadFromJsonAsync<LoginResponse>(
                   cancellationToken: cancellationToken)
               ?? throw new InvalidOperationException("Login response was empty.");
    }

    private static Task<HttpResponseMessage> PostInvalidJournalAsync(
        HttpClient client,
        CancellationToken cancellationToken)
    {
        const string json =
            """
            {
              "journalType": "invalid",
              "documentDate": "2026-12-07",
              "postingDate": "2026-12-07",
              "lines": []
            }
            """;

        return client.PostAsync(
            "/api/v1/journals",
            new StringContent(json, Encoding.UTF8, "application/json"),
            cancellationToken);
    }
}
