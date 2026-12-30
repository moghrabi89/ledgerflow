using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Windows;
using LedgerFlow.Application.Security;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FinancialStatementsDesktopViewModelTests
{
    private static readonly JsonSerializerOptions WebJsonOptions = new(JsonSerializerDefaults.Web);
    private static readonly string RowVersion = Convert.ToBase64String(BitConverter.GetBytes(1L));

    [Fact]
    public async Task FinancialStatementsApiClientCoversAllReadWriteEndpointsAndErrors()
    {
        var token = TestContext.Current.CancellationToken;
        var package = CreatePackageResponse(hasComparative: true);
        var drilldown = CreateDrilldownResponse();
        var printModel = CreatePrintModelResponse(package);
        var publishedSummary = CreatePublishedSummaryResponse(501, "FS-ANNUAL", 1);
        var publishedDetail = new PublishedFinancialStatementPackageDetailResponse(
            publishedSummary,
            [new PublishedFinancialStatementPackageLineResponse(
                1, "StatementOfFinancialPosition", "ASSETS_CURRENT", "BS-CASH", 1,
                "Cash and Bank", "النقد والبنوك", "POL-CASH-01", 15000m, 12000m, 3000m, 25m, false)],
            package,
            "{}");

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/financial-statements/package?fiscalYearId=2026&fromDate=2026-01-01&toDate=2026-12-31&comparativeFiscalYearId=2025&dimensionKind=Branch&dimensionId=7&includeNotes=true",
                package),
            2 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/financial-statements/drilldown?reportMappingVersionId=301&lineCode=BS-CASH&fromDate=2026-01-01&toDate=2026-12-31&dimensionKind=Branch&dimensionId=7",
                drilldown),
            3 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/financial-statements/package/print-model?fiscalYearId=2026&includeNotes=true&purpose=Print",
                printModel),
            4 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/financial-statements/packages?packageCode=FS-ANNUAL&fiscalYearId=2026",
                new[] { publishedSummary }),
            5 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Get,
                "/api/v1/financial-statements/packages/501",
                publishedDetail),
            6 => AssertRequestAndJsonAsync(
                request,
                HttpMethod.Post,
                "/api/v1/financial-statements/packages/publish",
                publishedDetail),
            7 => CreateProblemResponse(
                HttpStatusCode.Conflict,
                """{"code":"FS_WORKFLOW_APPROVAL_REQUIRED","correlationId":"corr-fs-1"}"""),
            8 => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent("null", Encoding.UTF8, "application/json")
            }),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new FinancialStatementsApiClient(http);

        client.SetAccessToken("  jwt-fs-token  ");
        Assert.Equal("Bearer", http.DefaultRequestHeaders.Authorization?.Scheme);
        Assert.Equal("jwt-fs-token", http.DefaultRequestHeaders.Authorization?.Parameter);

        client.SetAccessToken(null);
        Assert.Null(http.DefaultRequestHeaders.Authorization);

        client.SetAccessToken("jwt-fs-token");

        var loadedPackage = await client.GetPackageAsync(
            fiscalYearId: 2026,
            fromDate: new DateOnly(2026, 1, 1),
            toDate: new DateOnly(2026, 12, 31),
            comparativeFiscalYearId: 2025,
            dimensionKind: "Branch",
            dimensionId: 7,
            includeNotes: true,
            cancellationToken: token);
        Assert.Equal("FY2026", loadedPackage.FiscalYearCode);
        Assert.True(loadedPackage.Sofp.IsBalanced);

        var loadedDrilldown = await client.GetLineDrilldownAsync(
            301,
            "BS-CASH",
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31),
            "Branch",
            7,
            token);
        Assert.Equal("BS-CASH", loadedDrilldown.LineCode);
        Assert.Single(loadedDrilldown.Entries);

        var loadedPrintModel = await client.GetPackagePrintModelAsync(
            fiscalYearId: 2026,
            includeNotes: true,
            purpose: "Print",
            cancellationToken: token);
        Assert.Equal("Print", loadedPrintModel.Purpose);

        var list = await client.ListPublishedPackagesAsync("FS-ANNUAL", 2026, token);
        Assert.Single(list);

        var detail = await client.GetPublishedPackageAsync(501, token);
        Assert.Equal("FS-ANNUAL", detail.Summary.PackageCode);

        var published = await client.PublishPackageAsync(
            new PublishFinancialStatementPackageRequest(
                Guid.NewGuid(),
                "FS-ANNUAL",
                FiscalYearId: 2026),
            token);
        Assert.Equal(501, published.Summary.Id);

        var conflict = await Assert.ThrowsAsync<FinancialStatementsApiException>(
            () => client.GetPackageAsync(2026, cancellationToken: token));
        Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
        Assert.Equal("FS_WORKFLOW_APPROVAL_REQUIRED", conflict.ProblemCode);
        Assert.Equal("corr-fs-1", conflict.CorrelationId);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => client.GetPackageAsync(2026, cancellationToken: token));
    }

    [Fact]
    public async Task FinancialStatementsApiClientRecoversAmbiguousPublishViaDurableCommandOutcome()
    {
        var token = TestContext.Current.CancellationToken;
        var commandId = Guid.NewGuid();
        var package = CreatePackageResponse(hasComparative: false);
        var publishedDetail = new PublishedFinancialStatementPackageDetailResponse(
            CreatePublishedSummaryResponse(502, "FS-ANNUAL", 2),
            [],
            package,
            "{}");
        var outcome = new FinancialCommandOutcomeResponse(
            CommandId: commandId,
            CommandType: "PublishFinancialStatementPackage",
            Status: "Succeeded",
            TargetEntityType: "FinancialStatementPackage",
            TargetEntityId: 502,
            Result: JsonSerializer.SerializeToElement(publishedDetail, WebJsonOptions),
            CompletedAtUtc: DateTime.UtcNow);

        var handler = new ScriptedHttpMessageHandler((request, call, _) => call switch
        {
            1 => throw new HttpRequestException("Simulated network interruption after commit."),
            2 => AssertRequestAndJsonAsync(request, HttpMethod.Get, $"/api/v1/commands/{commandId}", outcome),
            3 => throw new HttpRequestException("Simulated network interruption #2."),
            4 => throw new HttpRequestException("Recovery endpoint unreachable."),
            _ => throw new InvalidOperationException($"Unexpected HTTP call #{call}.")
        });

        using var http = new HttpClient(handler) { BaseAddress = new Uri("https://ledgerflow.local") };
        var client = new FinancialStatementsApiClient(http);

        var recovered = await client.PublishPackageAsync(
            new PublishFinancialStatementPackageRequest(commandId, "FS-ANNUAL", FiscalYearId: 2026),
            token);
        Assert.Equal(502, recovered.Summary.Id);
        Assert.Equal(2, recovered.Summary.VersionNumber);

        var unknownCommandId = Guid.NewGuid();
        var unknown = await Assert.ThrowsAsync<FinancialStatementsOutcomeUnknownException>(() =>
            client.PublishPackageAsync(
                new PublishFinancialStatementPackageRequest(unknownCommandId, "FS-ANNUAL", FiscalYearId: 2026),
                token));
        Assert.Equal(unknownCommandId, unknown.CommandId);
    }

    [Fact]
    public async Task WorkspaceViewModelExecutesEndToEndOperationsAndSwitchesCulture()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var package = CreatePackageResponse(hasComparative: true);
        var client = new RecordingFinancialStatementsApiClient
        {
            Package = package,
            Drilldown = CreateDrilldownResponse(),
            PrintModel = CreatePrintModelResponse(package),
            PublishedSummaries = [CreatePublishedSummaryResponse(501, "FS-ANNUAL", 1)],
            PublishedDetail = new PublishedFinancialStatementPackageDetailResponse(
                CreatePublishedSummaryResponse(501, "FS-ANNUAL", 1),
                [],
                package,
                "{}")
        };

        var localization = new LocalizationService("en-US");
        var viewModel = new FinancialStatementsWorkspaceViewModel(client, localization)
        {
            FiscalYearIdInput = "2026",
            FromDateInput = "2026-01-01",
            ToDateInput = "2026-12-31",
            ComparativeFiscalYearIdInput = "2025",
            IncludeNotes = true
        };

        // Load Package
        await viewModel.LoadPackageCommand.ExecuteAsync(null);
        Assert.Equal("FY2026", viewModel.FiscalYearCode);
        Assert.True(viewModel.SofpIsBalanced);
        Assert.True(viewModel.SoceIsReconciled);
        Assert.True(viewModel.CashFlowIsReconciled);
        Assert.Equal(15000.000m, viewModel.TotalAssets);
        Assert.Equal(4000.000m, viewModel.NetIncome);
        Assert.Equal(10000.000m, viewModel.SoceClosingEquity);
        Assert.Equal(15000.000m, viewModel.ClosingCash);
        Assert.Contains("disclaimer", viewModel.LegalClaimDisclaimer, StringComparison.OrdinalIgnoreCase);
        Assert.Single(viewModel.Warnings);
        Assert.Single(viewModel.ActivePolicies);
        Assert.Equal(8000.000m, viewModel.PpeNetBookValueBase);
        Assert.Equal(3500.000m, viewModel.InventoryTotalCarryingValueBase);
        Assert.Equal("WeightedAverage", viewModel.InventoryValuationMethod);

        // Culture switch en-US <-> ar-JO updates localized StatusMessage
        var englishStatus = viewModel.StatusMessage;
        Assert.Contains("FY2026", englishStatus, StringComparison.Ordinal);
        localization.SetCulture("ar-JO");
        var arabicStatus = viewModel.StatusMessage;
        Assert.NotEqual(englishStatus, arabicStatus);
        localization.SetCulture("en-US");
        Assert.Equal(englishStatus, viewModel.StatusMessage);

        // Line Drill-Down
        viewModel.SelectedStatementLine = viewModel.SofpLines[0];
        await viewModel.DrilldownLineCommand.ExecuteAsync(null);
        Assert.Equal(1, client.DrilldownCalls);
        Assert.Single(viewModel.DrilldownEntries);
        Assert.Contains("BS-CASH", viewModel.DrilldownHeader, StringComparison.Ordinal);

        // Publish Package
        viewModel.PackageCodeInput = "FS-ANNUAL";
        viewModel.WorkflowApprovalRequestIdInput = "910";
        await viewModel.PublishPackageCommand.ExecuteAsync(null);
        Assert.Equal(1, client.PublishCalls);
        Assert.Equal("FS-ANNUAL", client.LastPublishRequest?.PackageCode);
        Assert.Equal(910L, client.LastPublishRequest?.WorkflowApprovalRequestId);
        Assert.Single(viewModel.PublishedPackages);

        // Load Published Packages & Snapshot Detail
        await viewModel.LoadPublishedPackagesCommand.ExecuteAsync(null);
        Assert.NotNull(viewModel.SelectedPublishedPackage);
        await viewModel.LoadPublishedPackageDetailCommand.ExecuteAsync(null);
        Assert.Equal(1, client.GetPublishedDetailCalls);

        // Prepare Print Document
        await viewModel.PreparePrintDocumentCommand.ExecuteAsync(null);
        Assert.NotNull(viewModel.LastPrintDocument);
        Assert.Equal("en-US", viewModel.LastPrintDocument.CultureName);
        Assert.Equal(FlowDirection.LeftToRight, viewModel.LastPrintDocument.ContentFlowDirection);
    }

    [Fact]
    public async Task WorkspaceViewModelHandlesValidationGuardsAndErrors()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingFinancialStatementsApiClient();
        var localization = new LocalizationService("en-US");
        var viewModel = new FinancialStatementsWorkspaceViewModel(client, localization);

        // Invalid fiscal year ID
        viewModel.FiscalYearIdInput = "-5";
        await viewModel.LoadPackageCommand.ExecuteAsync(null);
        Assert.Equal(0, client.GetPackageCalls);
        Assert.Contains("positive", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);

        // Invalid date format
        viewModel.FiscalYearIdInput = "2026";
        viewModel.FromDateInput = "not-a-date";
        await viewModel.LoadPackageCommand.ExecuteAsync(null);
        Assert.Equal(0, client.GetPackageCalls);
        Assert.Contains("YYYY-MM-DD", viewModel.StatusMessage, StringComparison.Ordinal);

        // Drilldown before package loaded
        viewModel.FromDateInput = string.Empty;
        await viewModel.DrilldownLineCommand.ExecuteAsync(null);
        Assert.Contains("Load", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);

        // Missing package code on publish
        viewModel.PackageCodeInput = "   ";
        await viewModel.PublishPackageCommand.ExecuteAsync(null);
        Assert.Equal(0, client.PublishCalls);

        // API exception mapped to localized status
        client.NextException = new FinancialStatementsApiException(
            HttpStatusCode.UnprocessableEntity,
            "FS_MAPPING_INCOMPLETE",
            "corr-fs-2",
            "{}");
        await viewModel.LoadPackageCommand.ExecuteAsync(null);
        Assert.Contains("422", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains("FS_MAPPING_INCOMPLETE", viewModel.StatusMessage, StringComparison.Ordinal);

        // Ambiguous publish outcome mapped to localized status
        var ambiguousId = Guid.NewGuid();
        viewModel.PackageCodeInput = "FS-ANNUAL";
        client.NextException = new FinancialStatementsOutcomeUnknownException(ambiguousId, "Ambiguous");
        await viewModel.PublishPackageCommand.ExecuteAsync(null);
        Assert.Contains(ambiguousId.ToString(), viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public void FinancialStatementPrintTemplatesProduceBilingualDocumentsWithDisclaimer()
    {
        var package = CreatePackageResponse(hasComparative: true);
        var model = CreatePrintModelResponse(package);

        var englishDoc = FinancialStatementPrintTemplates.Package(model, "1.0.0", "en-US");
        Assert.Equal("en-US", englishDoc.CultureName);
        Assert.Equal(FlowDirection.LeftToRight, englishDoc.ContentFlowDirection);
        Assert.Equal(PrintPageProfiles.A4Landscape, englishDoc.PageProfile);
        Assert.Equal("Financial Statements Package", englishDoc.Title);
        Assert.Contains(
            englishDoc.Blocks.OfType<PrintParagraphBlock>(),
            block => block.Text.Contains(model.LegalClaimDisclaimer, StringComparison.Ordinal));
        Assert.True(englishDoc.Blocks.OfType<PrintTableBlock>().Count() >= 4);

        var arabicDoc = FinancialStatementPrintTemplates.Package(model, "1.0.0", "ar-JO");
        Assert.Equal("ar-JO", arabicDoc.CultureName);
        Assert.Equal(FlowDirection.RightToLeft, arabicDoc.ContentFlowDirection);
        Assert.Equal("حزمة القوائم المالية", arabicDoc.Title);
        Assert.Contains(
            arabicDoc.Blocks.OfType<PrintParagraphBlock>(),
            block => block.Text.Contains(model.LegalClaimDisclaimer, StringComparison.Ordinal));
        Assert.Contains(
            arabicDoc.Blocks.OfType<PrintTableBlock>().SelectMany(t => t.Rows).SelectMany(r => r),
            cell => cell.Contains("النقد والبنوك", StringComparison.Ordinal));

        var singlePeriodPackage = CreatePackageResponse(hasComparative: false);
        var portraitDoc = FinancialStatementPrintTemplates.Package(
            CreatePrintModelResponse(singlePeriodPackage),
            "1.0.0",
            "en-US");
        Assert.Equal(PrintPageProfiles.A4Portrait, portraitDoc.PageProfile);
    }

    [Fact]
    public void MainWindowViewModelGatesFinancialStatementsByReportsViewPermission()
    {
        using var http = new HttpClient(new ScriptedHttpMessageHandler((_, _, _) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK))))
        {
            BaseAddress = new Uri("https://ledgerflow.local")
        };
        var healthClient = new ServerHealthClient(http);
        var viewModel = new MainWindowViewModel(healthClient, new LocalizationService("en-US"));

        Assert.False(viewModel.CanViewFinancialStatements);

        viewModel.ApplyAuthenticatedUser(new AuthenticatedUserResponse(
            10,
            "clerk",
            "Clerk User",
            [PermissionKeys.JournalView]));
        Assert.False(viewModel.CanViewFinancialStatements);
        viewModel.NavigateCommand.Execute("FinancialStatements");
        Assert.Equal("Home", viewModel.SelectedDestination);

        viewModel.ApplyAuthenticatedUser(new AuthenticatedUserResponse(
            11,
            "accountant",
            "Accountant User",
            [PermissionKeys.ReportsView]));
        Assert.True(viewModel.CanViewFinancialStatements);
        viewModel.NavigateCommand.Execute("FinancialStatements");
        Assert.Equal("FinancialStatements", viewModel.SelectedDestination);
    }

    private static FinancialStatementPackageResponse CreatePackageResponse(bool hasComparative) =>
        new(
            CompanyId: 1,
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            ComparativeFiscalYearId: hasComparative ? 2025 : null,
            ComparativeFiscalYearCode: hasComparative ? "FY2025" : null,
            ComparativeFromDate: hasComparative ? new DateOnly(2025, 1, 1) : null,
            ComparativeToDate: hasComparative ? new DateOnly(2025, 12, 31) : null,
            ComparativeIsYearClosed: hasComparative ? true : null,
            ReportMappingVersionId: 301,
            MappingCode: "MAP-IFRS-01",
            MappingVersionNumber: 1,
            MappingCompletenessSha256: "sha256-map-001",
            ComparativeReportMappingVersionId: hasComparative ? 301 : null,
            ComparativeMappingCode: hasComparative ? "MAP-IFRS-01" : null,
            ComparativeMappingVersionNumber: hasComparative ? 1 : null,
            ComparativeMappingDrifted: false,
            EntityProfile: "GeneralCommercialSme",
            DimensionKind: "None",
            DimensionId: null,
            DimensionLabel: null,
            IsDimensionalSubset: false,
            BaseCurrencyCode: "JOD",
            BaseCurrencyScale: 3,
            Sofp: new StatementOfFinancialPositionResponse(
                [
                    new FinancialStatementLineResponse(
                        "StatementOfFinancialPosition", "ASSETS_CURRENT", "BS-CASH", 1,
                        "Cash and Bank", "النقد والبنوك", "POL-CASH-01",
                        15000.000m, hasComparative ? 12000.000m : null, hasComparative ? 3000.000m : null, hasComparative ? 25.0m : null,
                        false, [101])
                ],
                TotalAssets: 15000.000m,
                TotalLiabilities: 5000.000m,
                MappedEquity: 6000.000m,
                PriorUnclosedEarnings: 0m,
                CurrentPeriodUnclosedEarnings: 4000.000m,
                TotalEquity: 10000.000m,
                AccountingEquationDifference: 0.000m,
                ComparativeTotalAssets: hasComparative ? 12000.000m : null,
                ComparativeTotalLiabilities: hasComparative ? 4000.000m : null,
                ComparativeTotalEquity: hasComparative ? 8000.000m : null,
                IsBalanced: true),
            Sopl: new StatementOfProfitOrLossResponse(
                [
                    new FinancialStatementLineResponse(
                        "StatementOfProfitOrLoss", "REVENUE", "PL-REV", 1,
                        "Sales Revenue", "إيرادات المبيعات", "POL-REV-01",
                        10000.000m, hasComparative ? 8000.000m : null, hasComparative ? 2000.000m : null, hasComparative ? 25.0m : null,
                        false, [401])
                ],
                TotalRevenue: 10000.000m,
                TotalExpenses: 6000.000m,
                NetIncome: 4000.000m,
                OtherComprehensiveIncome: 0.000m,
                TotalComprehensiveIncome: 4000.000m,
                ComparativeTotalRevenue: hasComparative ? 8000.000m : null,
                ComparativeTotalExpenses: hasComparative ? 5000.000m : null,
                ComparativeNetIncome: hasComparative ? 3000.000m : null),
            Soce: new StatementOfChangesInEquityResponse(
                OpeningEquity: 6000.000m,
                NetIncome: 4000.000m,
                OtherComprehensiveIncome: 0.000m,
                OtherEquityMovements: 0.000m,
                ClosingEquity: 10000.000m,
                ReconciliationDifferenceToSofp: 0.000m,
                ComparativeOpeningEquity: hasComparative ? 5000.000m : null,
                ComparativeNetIncome: hasComparative ? 3000.000m : null,
                ComparativeOtherEquityMovements: hasComparative ? 0.000m : null,
                ComparativeClosingEquity: hasComparative ? 8000.000m : null,
                IsReconciled: true),
            CashFlows: new StatementOfCashFlowsResponse(
                [
                    new CashFlowLineResponse(
                        "Operating", "CF-OP-NET", "Net Income", "صافي الدخل",
                        4000.000m, hasComparative ? 3000.000m : null, hasComparative ? 1000.000m : null, hasComparative ? 33.33m : null)
                ],
                OperatingCashFlow: 3000.000m,
                InvestingCashFlow: 0.000m,
                FinancingCashFlow: 0.000m,
                NetChangeInCash: 3000.000m,
                OpeningCash: 12000.000m,
                ClosingCash: 15000.000m,
                ReconciliationDifference: 0.000m,
                SofpCashAndBankTotal: 15000.000m,
                CashToSofpDifference: 0.000m,
                ComparativeOperatingCashFlow: hasComparative ? 2000.000m : null,
                ComparativeInvestingCashFlow: hasComparative ? 0.000m : null,
                ComparativeFinancingCashFlow: hasComparative ? 0.000m : null,
                ComparativeOpeningCash: hasComparative ? 10000.000m : null,
                ComparativeClosingCash: hasComparative ? 12000.000m : null,
                IsReconciled: true),
            HasComparative: hasComparative,
            Warnings: ["UNCLOSED_PERIOD: Fiscal year FY2026 is not yet hard-closed."],
            ContentSha256: "sha256-pkg-001",
            LegalClaimDisclaimer: "Mandatory legal claim disclaimer: requires qualified IFRS reviewer sign-off before statutory filing.",
            Notes: new FinancialStatementNotesResponse(
                new DateOnly(2026, 12, 31),
                [
                    new FinancialStatementPolicyNoteResponse(
                        101, "POL-INV-01", "Inventory Valuation", "Inventories", "GeneralCommercialSme",
                        "IAS 2", "2026", 1, new DateOnly(2026, 1, 1), null,
                        "Weighted average cost", "Maps to BS-INV")
                ],
                new FinancialStatementActivationGateResponse("Blocked", false, ["IFRS-2026"], ["Awaiting PR-IFRS sign-off"]),
                new FinancialStatementPpeDisclosureResponse(4, 10000.000m, 2000.000m, 8000.000m),
                new FinancialStatementInventoryDisclosureResponse(12, 3500.000m, "WeightedAverage", new DateOnly(2026, 1, 1), false),
                [new FinancialStatementCashBankAccountDisclosureResponse(101, "1101", "Main Cash", "الصندوق الرئيسي", true, false, 15000.000m)],
                new FinancialStatementPeriodCloseStatusResponse(2026, "FY2026", false, null, null, 2, 4, 6)));

    private static FinancialStatementDrilldownResponse CreateDrilldownResponse() =>
        new(
            ReportMappingVersionId: 301,
            MappingCode: "MAP-IFRS-01",
            StatementKind: "StatementOfFinancialPosition",
            SectionCode: "ASSETS_CURRENT",
            LineCode: "BS-CASH",
            NameEn: "Cash and Bank",
            NameAr: "النقد والبنوك",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            DimensionKind: "None",
            DimensionId: null,
            DimensionLabel: null,
            TotalDebit: 15000.000m,
            TotalCredit: 0.000m,
            SignedLineAmount: 15000.000m,
            Entries:
            [
                new FinancialStatementDrilldownEntryResponse(
                    9001, "JV-2026-0001", new DateOnly(2026, 1, 15), "ManualJournal", "Posted",
                    90011, 1, 101, "1101", "Main Cash", "الصندوق الرئيسي", 15000.000m, 0.000m, "Opening cash", "REF-1")
            ]);

    private static FinancialStatementPrintModelResponse CreatePrintModelResponse(FinancialStatementPackageResponse package) =>
        new(
            new ReportPrintContextResponse(
                CompanyId: 1,
                CompanyCode: "ACME",
                CompanyNameEn: "Acme Trading Co.",
                CompanyNameAr: "شركة أكمي للتجارة",
                BaseCurrencyCode: "JOD",
                CurrencyScale: 3,
                ReportType: "FinancialStatementPackage",
                GeneratedAtUtc: new DateTime(2026, 12, 31, 10, 0, 0, DateTimeKind.Utc),
                GeneratedByUserId: 7,
                TaxRegistrationNo: "TAX-12345",
                NationalOrCompanyNo: "NAT-67890",
                ReportHeaderEn: "Acme Trading Co. — Financial Reporting",
                ReportHeaderAr: "شركة أكمي للتجارة — التقارير المالية",
                ReportLogoAssetName: null),
            Purpose: "Print",
            LegalClaimDisclaimer: package.LegalClaimDisclaimer,
            Package: package);

    private static PublishedFinancialStatementPackageSummaryResponse CreatePublishedSummaryResponse(
        long id,
        string code,
        int version) =>
        new(
            Id: id,
            CompanyId: 1,
            PackageCode: code,
            VersionNumber: version,
            FiscalYearId: 2026,
            FiscalYearCode: "FY2026",
            ComparativeFiscalYearId: 2025,
            ComparativeFiscalYearCode: "FY2025",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            ComparativeFromDate: new DateOnly(2025, 1, 1),
            ComparativeToDate: new DateOnly(2025, 12, 31),
            ReportMappingVersionId: 301,
            MappingCompletenessSha256: "sha256-map-001",
            EntityProfile: "GeneralCommercialSme",
            DimensionKind: "None",
            DimensionId: null,
            Status: "Published",
            IsYearClosed: false,
            TotalAssets: 15000.000m,
            TotalLiabilities: 5000.000m,
            TotalEquity: 10000.000m,
            NetIncome: 4000.000m,
            ClosingCash: 15000.000m,
            ContentSha256: "sha256-pkg-001",
            LegalClaimDisclaimer: "Mandatory legal claim disclaimer.",
            WorkflowApprovalRequestId: 910,
            CommandId: Guid.NewGuid(),
            PublishedByUserId: 7,
            PublishedAtUtc: DateTimeOffset.UtcNow,
            SupersededAtUtc: null,
            RowVersion: RowVersion);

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

    private static Task<HttpResponseMessage> CreateProblemResponse(HttpStatusCode statusCode, string body) =>
        Task.FromResult(new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/problem+json")
        });

    private sealed class ScriptedHttpMessageHandler(
        Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> responder)
        : HttpMessageHandler
    {
        private int _calls;

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            responder(request, Interlocked.Increment(ref _calls), cancellationToken);
    }

    private sealed class RecordingFinancialStatementsApiClient : IFinancialStatementsApiClient
    {
        public FinancialStatementPackageResponse Package { get; set; } = CreatePackageResponse(false);

        public FinancialStatementDrilldownResponse Drilldown { get; set; } = CreateDrilldownResponse();

        public FinancialStatementPrintModelResponse PrintModel { get; set; } = CreatePrintModelResponse(CreatePackageResponse(false));

        public IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse> PublishedSummaries { get; set; } = [];

        public PublishedFinancialStatementPackageDetailResponse PublishedDetail { get; set; } =
            new(CreatePublishedSummaryResponse(501, "FS-ANNUAL", 1), [], CreatePackageResponse(false), "{}");

        public Exception? NextException { get; set; }

        public int GetPackageCalls { get; private set; }

        public int DrilldownCalls { get; private set; }

        public int PublishCalls { get; private set; }

        public int GetPublishedDetailCalls { get; private set; }

        public PublishFinancialStatementPackageRequest? LastPublishRequest { get; private set; }

        public void SetAccessToken(string? token)
        {
        }

        public Task<FinancialStatementPackageResponse> GetPackageAsync(
            long? fiscalYearId = null,
            DateOnly? fromDate = null,
            DateOnly? toDate = null,
            long? comparativeFiscalYearId = null,
            DateOnly? comparativeFromDate = null,
            DateOnly? comparativeToDate = null,
            long? reportMappingVersionId = null,
            string? dimensionKind = null,
            long? dimensionId = null,
            bool includeNotes = true,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            GetPackageCalls++;
            return Task.FromResult(Package);
        }

        public Task<FinancialStatementDrilldownResponse> GetLineDrilldownAsync(
            long reportMappingVersionId,
            string lineCode,
            DateOnly fromDate,
            DateOnly toDate,
            string? dimensionKind = null,
            long? dimensionId = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            DrilldownCalls++;
            return Task.FromResult(Drilldown);
        }

        public Task<FinancialStatementPrintModelResponse> GetPackagePrintModelAsync(
            long? fiscalYearId = null,
            DateOnly? fromDate = null,
            DateOnly? toDate = null,
            long? comparativeFiscalYearId = null,
            DateOnly? comparativeFromDate = null,
            DateOnly? comparativeToDate = null,
            long? reportMappingVersionId = null,
            string? dimensionKind = null,
            long? dimensionId = null,
            bool includeNotes = true,
            string? purpose = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(PrintModel);
        }

        public Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryResponse>> ListPublishedPackagesAsync(
            string? packageCode = null,
            long? fiscalYearId = null,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            return Task.FromResult(PublishedSummaries);
        }

        public Task<PublishedFinancialStatementPackageDetailResponse> GetPublishedPackageAsync(
            long packageId,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            GetPublishedDetailCalls++;
            return Task.FromResult(PublishedDetail);
        }

        public Task<PublishedFinancialStatementPackageDetailResponse> PublishPackageAsync(
            PublishFinancialStatementPackageRequest request,
            CancellationToken cancellationToken = default)
        {
            ThrowIfConfigured();
            PublishCalls++;
            LastPublishRequest = request;
            return Task.FromResult(PublishedDetail);
        }

        private void ThrowIfConfigured()
        {
            if (NextException is not null)
            {
                var ex = NextException;
                NextException = null;
                throw ex;
            }
        }
    }
}
