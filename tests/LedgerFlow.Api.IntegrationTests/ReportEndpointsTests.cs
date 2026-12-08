using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Reporting;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ReportEndpointsTests : IClassFixture<ReportTestWebApplicationFactory>
{
    private static readonly string[] ExpectedGeneralJournalLineOrder =
    [
        "1001:1",
        "1001:2",
        "1002:1",
        "1002:2",
        "1003:1",
        "1003:2"
    ];

    private static readonly ReportBalanceResponse[] ExpectedBankRunningBalances =
    [
        new(125.000m, "Debit"),
        new(165.000m, "Debit"),
        new(125.000m, "Debit")
    ];

    private static readonly string[] ExpectedTrialBalanceAccountCodes =
    [
        "11102",
        "11201",
        "3000"
    ];

    private readonly ReportTestWebApplicationFactory _factory;

    public ReportEndpointsTests(ReportTestWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task GeneralJournalUsesOfficialPostedHistoryAndStableOrdering()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var report = await client.GetFromJsonAsync<GeneralJournalReportResponse>(
            "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(report);
        Assert.Equal(180.000m, report.TotalDebit);
        Assert.Equal(180.000m, report.TotalCredit);
        Assert.Equal(6, report.Lines.Count);
        Assert.DoesNotContain(report.Lines, line => line.JournalEntryId == 999);

        Assert.Equal(
            ExpectedGeneralJournalLineOrder,
            report.Lines
                .Select(line => $"{line.JournalEntryId}:{line.LineNo}")
                .ToArray());

        Assert.Equal("ReceiptVoucher", report.Lines[0].SourceType);
        Assert.Equal("الذمم المدينة", report.Lines[1].AccountNameAr);
        Assert.Equal("شركة النور", report.Lines[1].PartyNameAr);
        Assert.All(
            report.Lines.Where(line => line.JournalEntryId == 1002),
            line => Assert.True(line.IsReversedOriginal));
        Assert.All(
            report.Lines.Where(line => line.JournalEntryId == 1003),
            line => Assert.True(line.IsReversal));
    }

    [Fact]
    public async Task GeneralLedgerCalculatesOpeningMovementRunningAndClosingBalances()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var report = await client.GetFromJsonAsync<GeneralLedgerReportResponse>(
            "/api/v1/reports/general-ledger?accountId=110&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(report);
        Assert.Equal("11102", report.AccountCode);
        Assert.Equal("Debit", report.NormalBalance);
        Assert.Equal(new ReportBalanceResponse(25.000m, "Debit"), report.OpeningBalance);
        Assert.Equal(140.000m, report.PeriodDebit);
        Assert.Equal(40.000m, report.PeriodCredit);
        Assert.Equal(new ReportBalanceResponse(125.000m, "Debit"), report.ClosingBalance);
        Assert.Equal(3, report.Lines.Count);
        Assert.Equal(
            ExpectedBankRunningBalances,
            report.Lines.Select(line => line.RunningBalance).ToArray());
    }


    [Fact]
    public async Task TrialBalanceReconcilesAndAccountStatementMatchesGeneralLedger()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var trialBalance = await client.GetFromJsonAsync<TrialBalanceReportResponse>(
            "/api/v1/reports/trial-balance?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(trialBalance);
        Assert.Equal(25.000m, trialBalance.TotalOpeningDebit);
        Assert.Equal(25.000m, trialBalance.TotalOpeningCredit);
        Assert.Equal(180.000m, trialBalance.TotalPeriodDebit);
        Assert.Equal(180.000m, trialBalance.TotalPeriodCredit);
        Assert.Equal(125.000m, trialBalance.TotalClosingDebit);
        Assert.Equal(125.000m, trialBalance.TotalClosingCredit);
        Assert.Equal(0.000m, trialBalance.Difference);
        Assert.Equal(
            ExpectedTrialBalanceAccountCodes,
            trialBalance.Rows.Select(row => row.AccountCode).ToArray());

        var bankRow = Assert.Single(
            trialBalance.Rows,
            row => row.AccountId == 110);
        Assert.Equal("Debit", bankRow.NormalBalance);
        Assert.Equal(25.000m, bankRow.OpeningDebit);
        Assert.Equal(0m, bankRow.OpeningCredit);
        Assert.Equal(140.000m, bankRow.PeriodDebit);
        Assert.Equal(40.000m, bankRow.PeriodCredit);
        Assert.Equal(125.000m, bankRow.ClosingDebit);
        Assert.Equal(0m, bankRow.ClosingCredit);

        var receivableRow = Assert.Single(
            trialBalance.Rows,
            row => row.AccountId == 120);
        Assert.Equal("الذمم المدينة", receivableRow.AccountNameAr);
        Assert.Equal(40.000m, receivableRow.PeriodDebit);
        Assert.Equal(140.000m, receivableRow.PeriodCredit);
        Assert.Equal(0m, receivableRow.ClosingDebit);
        Assert.Equal(100.000m, receivableRow.ClosingCredit);

        var ledger = await client.GetFromJsonAsync<GeneralLedgerReportResponse>(
            "/api/v1/reports/general-ledger?accountId=110&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        var statement = await client.GetFromJsonAsync<AccountStatementReportResponse>(
            "/api/v1/reports/account-statement?accountId=110&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(ledger);
        Assert.NotNull(statement);
        Assert.Equal(ledger.AccountId, statement.AccountId);
        Assert.Equal(ledger.OpeningBalance, statement.OpeningBalance);
        Assert.Equal(ledger.PeriodDebit, statement.PeriodDebit);
        Assert.Equal(ledger.PeriodCredit, statement.PeriodCredit);
        Assert.Equal(ledger.ClosingBalance, statement.ClosingBalance);
        Assert.Equal(
            ledger.Lines
                .Select(line => $"{line.JournalEntryId}:{line.LineNo}:{line.RunningBalance.Amount}:{line.RunningBalance.Side}")
                .ToArray(),
            statement.Lines
                .Select(line => $"{line.JournalEntryId}:{line.LineNo}:{line.RunningBalance.Amount}:{line.RunningBalance.Side}")
                .ToArray());
    }

    [Fact]
    public async Task TrialBalanceTreatsNonZeroDifferenceAsIntegrityFault()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var permissions = new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.ReportsView
        };
        var service = new LedgerReportingService(
            new TestPostedJournalReadStore(corruptTrialBalance: true));

        var result = await service.TrialBalanceAsync(
            new ReportActor(1, permissions),
            new TrialBalanceQuery(
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3)),
            cancellationToken);

        Assert.Equal(ReportOperationStatus.IntegrityFault, result.Status);
        Assert.Contains(
            result.Issues,
            issue => issue.Code == ReportIssueCodes.TrialBalanceOutOfBalance);
    }


    [Fact]
    public async Task CustomerAndSupplierStatementsUsePartyLinkedControlPostings()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var customer = await client.GetFromJsonAsync<PartyStatementReportResponse>(
            "/api/v1/reports/customer-statement?partyId=500&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(customer);
        Assert.Equal("Customer", customer.StatementType);
        Assert.Equal("C-500", customer.PartyCode);
        Assert.Equal("Customer", customer.PartyType);
        Assert.Equal("شركة النور", customer.PartyNameAr);
        Assert.Equal(new ReportBalanceResponse(0m, "Zero"), customer.OpeningBalance);
        Assert.Equal(40.000m, customer.PeriodDebit);
        Assert.Equal(140.000m, customer.PeriodCredit);
        Assert.Equal(new ReportBalanceResponse(100.000m, "Credit"), customer.ClosingBalance);
        Assert.Equal(3, customer.Lines.Count);
        Assert.All(customer.Lines, line => Assert.Equal(120, line.AccountId));
        Assert.All(customer.Lines, line => Assert.Equal("11201", line.AccountCode));

        var supplier = await client.GetFromJsonAsync<PartyStatementReportResponse>(
            "/api/v1/reports/supplier-statement?partyId=600&fromDate=2026-12-05&toDate=2026-12-05",
            cancellationToken);

        Assert.NotNull(supplier);
        Assert.Equal("Supplier", supplier.StatementType);
        Assert.Equal("S-600", supplier.PartyCode);
        Assert.Equal("Supplier", supplier.PartyType);
        Assert.Equal("مؤسسة الأمل", supplier.PartyNameAr);
        Assert.Equal(new ReportBalanceResponse(200.000m, "Credit"), supplier.OpeningBalance);
        Assert.Equal(75.000m, supplier.PeriodDebit);
        Assert.Equal(0m, supplier.PeriodCredit);
        Assert.Equal(new ReportBalanceResponse(125.000m, "Credit"), supplier.ClosingBalance);
        var supplierLine = Assert.Single(supplier.Lines);
        Assert.Equal("21101", supplierLine.AccountCode);
        Assert.Equal(new ReportBalanceResponse(125.000m, "Credit"), supplierLine.RunningBalance);
    }

    [Fact]
    public async Task ArAndApReconciliationReturnZeroDifference()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var ar = await client.GetFromJsonAsync<ControlAccountReconciliationReportResponse>(
            "/api/v1/reports/reconciliation/ar",
            cancellationToken);
        Assert.NotNull(ar);
        Assert.Equal("AccountsReceivable", ar.ControlAccountType);
        Assert.Equal(0.000m, ar.Difference);
        Assert.Equal(ar.GeneralLedgerBalance, ar.SubledgerBalance);
        var arRow = Assert.Single(ar.Rows);
        Assert.Equal("11201", arRow.AccountCode);
        Assert.Equal(new ReportBalanceResponse(100.000m, "Credit"), arRow.GeneralLedgerBalance);
        Assert.Equal(arRow.GeneralLedgerBalance, arRow.SubledgerBalance);
        Assert.Equal(0.000m, arRow.Difference);

        var ap = await client.GetFromJsonAsync<ControlAccountReconciliationReportResponse>(
            "/api/v1/reports/reconciliation/ap",
            cancellationToken);
        Assert.NotNull(ap);
        Assert.Equal("AccountsPayable", ap.ControlAccountType);
        Assert.Equal(0.000m, ap.Difference);
        Assert.Equal(ap.GeneralLedgerBalance, ap.SubledgerBalance);
        var apRow = Assert.Single(ap.Rows);
        Assert.Equal("21101", apRow.AccountCode);
        Assert.Equal(new ReportBalanceResponse(125.000m, "Credit"), apRow.GeneralLedgerBalance);
        Assert.Equal(apRow.GeneralLedgerBalance, apRow.SubledgerBalance);
        Assert.Equal(0.000m, apRow.Difference);
    }

    [Fact]
    public async Task PartyStatementRejectsWrongRoleAndMissingParty()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using (var wrongRole = await client.GetAsync(
                   "/api/v1/reports/customer-statement?partyId=600&fromDate=2026-12-01&toDate=2026-12-31",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, wrongRole.StatusCode);
            Assert.Contains(
                "REPORT_PARTY_ROLE_INVALID",
                await wrongRole.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        using var missing = await client.GetAsync(
            "/api/v1/reports/supplier-statement?partyId=9999&fromDate=2026-12-01&toDate=2026-12-31",
            cancellationToken);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.Contains(
            "REPORT_PARTY_NOT_FOUND",
            await missing.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ReconciliationMismatchFailsClosed()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var permissions = new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.ReportsView
        };
        var service = new LedgerReportingService(
            new TestPostedJournalReadStore(corruptReconciliation: true));

        var ar = await service.AccountsReceivableReconciliationAsync(
            new ReportActor(1, permissions),
            cancellationToken);

        Assert.Equal(ReportOperationStatus.IntegrityFault, ar.Status);
        Assert.Contains(
            ar.Issues,
            issue => issue.Code == ReportIssueCodes.ArReconciliationMismatch);
    }

    [Fact]
    public async Task OrganizationalDimensionSummaryGroupsAssignedAndHistoricalUnassignedLines()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var report = await client.GetFromJsonAsync<OrganizationalDimensionSummaryReportResponse>(
            "/api/v1/reports/organizational-dimensions?dimensionType=CostCenter&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(report);
        Assert.Equal("CostCenter", report.DimensionType);
        Assert.Equal(140.000m, report.TotalDebit);
        Assert.Equal(140.000m, report.TotalCredit);
        Assert.Equal(0m, report.Difference);
        Assert.Equal(2, report.Rows.Count);

        var assigned = Assert.Single(
            report.Rows,
            row => !row.IsUnassigned);
        Assert.Equal(700, assigned.DimensionId);
        Assert.Equal("OPS", assigned.Code);
        Assert.Equal("Operations", assigned.NameEn);
        Assert.Equal("العمليات", assigned.NameAr);
        Assert.Equal(60.000m, assigned.NetDebit);

        var unassigned = Assert.Single(
            report.Rows,
            row => row.IsUnassigned);
        Assert.Null(unassigned.DimensionId);
        Assert.Null(unassigned.Code);
        Assert.Equal(-60.000m, unassigned.NetDebit);

        using var invalid = await client.GetAsync(
            "/api/v1/reports/organizational-dimensions?dimensionType=Unknown&fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Contains(
            ReportIssueCodes.InvalidDimensionType,
            await invalid.Content.ReadAsStringAsync(cancellationToken),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task OrganizationalDimensionSummaryFailsClosedForPermissionValidationAndProjectionMismatch()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var service = new LedgerReportingService(new TestPostedJournalReadStore());

        var forbidden = await service.OrganizationalDimensionSummaryAsync(
            new ReportActor(1, new HashSet<string>(StringComparer.Ordinal)),
            new OrganizationalDimensionSummaryQuery(
                OrganizationalDimensionType.CostCenter,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3)),
            cancellationToken);
        Assert.Equal(ReportOperationStatus.Forbidden, forbidden.Status);

        var invalidType = await service.OrganizationalDimensionSummaryAsync(
            new ReportActor(
                1,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReportsView
                }),
            new OrganizationalDimensionSummaryQuery(
                (OrganizationalDimensionType)99,
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3)),
            cancellationToken);
        Assert.Equal(ReportOperationStatus.ValidationFailed, invalidType.Status);
        Assert.Contains(
            invalidType.Issues,
            issue => issue.Code == ReportIssueCodes.InvalidDimensionType);

        var invalidDates = await service.OrganizationalDimensionSummaryAsync(
            new ReportActor(
                1,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReportsView
                }),
            new OrganizationalDimensionSummaryQuery(
                OrganizationalDimensionType.CostCenter,
                new DateOnly(2026, 12, 4),
                new DateOnly(2026, 12, 3)),
            cancellationToken);
        Assert.Equal(ReportOperationStatus.ValidationFailed, invalidDates.Status);

        var corrupt = await new LedgerReportingService(
                new TestPostedJournalReadStore(corruptDimensionSummary: true))
            .OrganizationalDimensionSummaryAsync(
                new ReportActor(
                    1,
                    new HashSet<string>(StringComparer.Ordinal)
                    {
                        PermissionKeys.ReportsView
                    }),
                new OrganizationalDimensionSummaryQuery(
                    OrganizationalDimensionType.CostCenter,
                    new DateOnly(2026, 12, 1),
                    new DateOnly(2026, 12, 3)),
                cancellationToken);

        Assert.Equal(ReportOperationStatus.IntegrityFault, corrupt.Status);
        Assert.Contains(
            corrupt.Issues,
            issue => issue.Code == ReportIssueCodes.ProjectionIntegrityFault);
    }

    [Fact]
    public async Task ReportsEnforceAuthorizationValidationNotFoundAndOpenApiContract()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using (var anonymous = _factory.CreateClient())
        {
            using var response = await anonymous.GetAsync(
                "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using (var limited = await AuthenticatedClientAsync(
                   "limited1",
                   "Secondary-2026!",
                   cancellationToken))
        {
            using var response = await limited.GetAsync(
                "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);

            using var trialBalanceForbiddenResponse = await limited.GetAsync(
                "/api/v1/reports/trial-balance?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                trialBalanceForbiddenResponse.StatusCode);

            using var dimensionForbiddenResponse = await limited.GetAsync(
                "/api/v1/reports/organizational-dimensions?dimensionType=CostCenter&fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                dimensionForbiddenResponse.StatusCode);

            using var customerStatementForbiddenResponse = await limited.GetAsync(
                "/api/v1/reports/customer-statement?partyId=500&fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(
                HttpStatusCode.Forbidden,
                customerStatementForbiddenResponse.StatusCode);
        }

        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        using (var invalid = await client.GetAsync(
                   "/api/v1/reports/general-journal?fromDate=2026-12-04&toDate=2026-12-03",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            Assert.Contains(
                "REPORT_DATE_RANGE_INVALID",
                await invalid.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        using (var missing = await client.GetAsync(
                   "/api/v1/reports/general-ledger?accountId=9999&fromDate=2026-12-01&toDate=2026-12-03",
                   cancellationToken))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
            Assert.Contains(
                "REPORT_ACCOUNT_NOT_FOUND",
                await missing.Content.ReadAsStringAsync(cancellationToken),
                StringComparison.Ordinal);
        }

        using var openApi = await client.GetAsync("/openapi/v1.json", cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        Assert.True(paths.TryGetProperty("/api/v1/reports/general-journal", out var generalJournal));
        Assert.True(generalJournal.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/general-ledger", out var generalLedger));
        Assert.True(generalLedger.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/trial-balance", out var trialBalancePath));
        Assert.True(trialBalancePath.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty(
            "/api/v1/reports/organizational-dimensions",
            out var dimensionSummaryPath));
        Assert.True(dimensionSummaryPath.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/account-statement", out var accountStatement));
        Assert.True(accountStatement.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/customer-statement", out var customerStatement));
        Assert.True(customerStatement.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/supplier-statement", out var supplierStatement));
        Assert.True(supplierStatement.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/reconciliation/ar", out var arReconciliation));
        Assert.True(arReconciliation.TryGetProperty("get", out _));
        Assert.True(paths.TryGetProperty("/api/v1/reports/reconciliation/ap", out var apReconciliation));
        Assert.True(apReconciliation.TryGetProperty("get", out _));
    }

    [Fact]
    public async Task ReportPrintModelServiceEnforcesPrintPermissionAtApplicationBoundary()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        var service = new ReportPrintModelService(
            new LedgerFlow.Application.Foundation.CompanySettingsService(
                new TestReportCompanySettingsStore()),
            new LedgerReportingService(new TestPostedJournalReadStore()),
            TimeProvider.System);

        var result = await service.GeneralJournalAsync(
            new ReportPrintActor(
                1,
                1,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.ReportsView
                }),
            new GeneralJournalQuery(
                new DateOnly(2026, 12, 1),
                new DateOnly(2026, 12, 3)),
            cancellationToken);

        Assert.Equal(ReportOperationStatus.Forbidden, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task GeneralJournalPrintModelMatchesCanonicalReportAndPreservesOutputContext()
    {
        var cancellationToken = TestContext.Current.CancellationToken;
        using var client = await AuthenticatedClientAsync(
            "accountant1",
            "Correct-Horse-2026!",
            cancellationToken);

        var report = await client.GetFromJsonAsync<GeneralJournalReportResponse>(
            "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);
        var printModel = await client.GetFromJsonAsync<GeneralJournalPrintModelResponse>(
            "/api/v1/reports/general-journal/print-model?fromDate=2026-12-01&toDate=2026-12-03",
            cancellationToken);

        Assert.NotNull(report);
        Assert.NotNull(printModel);
        Assert.Equal(1, printModel.Context.CompanyId);
        Assert.Equal("LFT", printModel.Context.CompanyCode);
        Assert.Equal("LedgerFlow Test Company", printModel.Context.CompanyNameEn);
        Assert.Equal("شركة ليدجرفلو التجريبية", printModel.Context.CompanyNameAr);
        Assert.Equal("JOD", printModel.Context.BaseCurrencyCode);
        Assert.Equal(3, printModel.Context.CurrencyScale);
        Assert.Equal(ReportPrintModelTypes.GeneralJournal, printModel.Context.ReportType);
        Assert.Equal(1, printModel.Context.GeneratedByUserId);
        Assert.NotEqual(default, printModel.Context.GeneratedAtUtc);

        Assert.Equal(report.FromDate, printModel.Report.FromDate);
        Assert.Equal(report.ToDate, printModel.Report.ToDate);
        Assert.Equal(report.TotalDebit, printModel.Report.TotalDebit);
        Assert.Equal(report.TotalCredit, printModel.Report.TotalCredit);
        Assert.Equal(report.Lines.Count, printModel.Report.Lines.Count);
        Assert.Equal(report.Lines[1].AccountNameAr, printModel.Report.Lines[1].AccountNameAr);
        Assert.Equal(report.Lines[1].PartyNameAr, printModel.Report.Lines[1].PartyNameAr);
        Assert.Equal(180.000m, printModel.Report.TotalDebit);
        Assert.Equal(180.000m, printModel.Report.TotalCredit);
    }

    [Fact]
    public async Task ReportPrintPermissionIsIndependentAndPrintModelPathsAreInOpenApi()
    {
        var cancellationToken = TestContext.Current.CancellationToken;

        using (var printer = await AuthenticatedClientAsync(
                   "report-printer",
                   "Secondary-2026!",
                   cancellationToken))
        {
            using var printResponse = await printer.GetAsync(
                "/api/v1/reports/general-journal/print-model?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(HttpStatusCode.OK, printResponse.StatusCode);

            using var viewResponse = await printer.GetAsync(
                "/api/v1/reports/general-journal?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, viewResponse.StatusCode);
        }

        using (var limited = await AuthenticatedClientAsync(
                   "limited1",
                   "Secondary-2026!",
                   cancellationToken))
        {
            using var forbidden = await limited.GetAsync(
                "/api/v1/reports/general-journal/print-model?fromDate=2026-12-01&toDate=2026-12-03",
                cancellationToken);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        using var openApiClient = _factory.CreateClient();
        using var openApi = await openApiClient.GetAsync(
            "/openapi/v1.json",
            cancellationToken);
        openApi.EnsureSuccessStatusCode();
        await using var stream = await openApi.Content.ReadAsStreamAsync(cancellationToken);
        using var document = await JsonDocument.ParseAsync(
            stream,
            cancellationToken: cancellationToken);
        var paths = document.RootElement.GetProperty("paths");

        var expectedPaths = new[]
        {
            "/api/v1/reports/general-journal/print-model",
            "/api/v1/reports/general-ledger/print-model",
            "/api/v1/reports/trial-balance/print-model",
            "/api/v1/reports/account-statement/print-model",
            "/api/v1/reports/customer-statement/print-model",
            "/api/v1/reports/supplier-statement/print-model",
            "/api/v1/reports/reconciliation/ar/print-model",
            "/api/v1/reports/reconciliation/ap/print-model"
        };

        foreach (var path in expectedPaths)
        {
            Assert.True(paths.TryGetProperty(path, out var printModelPath), path);
            Assert.True(printModelPath.TryGetProperty("get", out _), path);
        }
    }

    private async Task<HttpClient> AuthenticatedClientAsync(
        string username,
        string password,
        CancellationToken cancellationToken)
    {
        var client = _factory.CreateClient();
        using var response = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest(username, password, "REPORT-TEST"),
            cancellationToken);
        response.EnsureSuccessStatusCode();

        var login = await response.Content.ReadFromJsonAsync<LoginResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Login response was empty.");
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", login.AccessToken);
        return client;
    }
}
