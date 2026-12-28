using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Reporting;

namespace LedgerFlow.Application.Tests.FinancialStatements;

public sealed class FinancialStatementServiceTests
{
    private static readonly string SampleSha256 = new('a', 64);

    [Fact]
    public async Task ReadOperationsRequireReportsViewPermission()
    {
        var store = new RecordingFinancialStatementStore();
        var service = new FinancialStatementService(store);
        var unauthorized = Actor(
            PermissionKeys.FinancialStatementsPublish,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport);
        var ct = TestContext.Current.CancellationToken;

        var generateEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.GeneratePackageAsync(unauthorized, new GenerateFinancialStatementQuery(FiscalYearId: 1), ct));
        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, generateEx.ErrorCode);

        var notesEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.GetNotesAsync(unauthorized, 1, new DateOnly(2026, 12, 31), ct));
        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, notesEx.ErrorCode);

        var drilldownEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.GetLineDrilldownAsync(
                unauthorized,
                new FinancialStatementDrilldownQuery(
                    ReportMappingVersionId: 1,
                    LineCode: "PL-REV",
                    FromDate: new DateOnly(2026, 1, 1),
                    ToDate: new DateOnly(2026, 12, 31)),
                ct));
        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, drilldownEx.ErrorCode);

        var listEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.ListPublishedPackagesAsync(unauthorized, null, 1, ct));
        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, listEx.ErrorCode);

        var getEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.GetPublishedPackageAsync(unauthorized, 1, ct));
        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, getEx.ErrorCode);
    }

    [Fact]
    public async Task PublishPackageRequiresFinancialStatementsPublishPermission()
    {
        var store = new RecordingFinancialStatementStore();
        var service = new FinancialStatementService(store);
        var viewOnly = Actor(
            PermissionKeys.ReportsView,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport);
        var ct = TestContext.Current.CancellationToken;

        var publishEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            service.PublishPackageAsync(
                viewOnly,
                new PublishFinancialStatementPackageCommand(
                    CommandId: Guid.NewGuid(),
                    PackageCode: "FS-2026",
                    FiscalYearId: 1),
                ct));

        Assert.Equal(FinancialStatementService.PermissionDeniedErrorCode, publishEx.ErrorCode);
    }

    [Fact]
    public async Task PublishPackageEnforcesWorkflowApprovalGateWhenPolicyIsActive()
    {
        var rowVersion = new byte[] { 0, 0, 0, 0, 0, 0, 0, 7 };
        var previewPackage = CreateSamplePackage(fiscalYearId: 42, contentSha256: SampleSha256);
        var binding = FinancialStatementService.BuildPackagePublishWorkflowBinding(previewPackage.ContentSha256);
        var policyDef = ActivePolicyDefinition(
            FinancialStatementService.PublishWorkflowPolicyKey,
            FinancialStatementService.PublishWorkflowSubjectType);
        var publisher = Actor(PermissionKeys.FinancialStatementsPublish);
        var ct = TestContext.Current.CancellationToken;

        // 1. Missing workflow -> blocked.
        var missingService = new FinancialStatementService(
            new RecordingFinancialStatementStore { PackageToReturn = previewPackage },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, null)));
        var missingEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            missingService.PublishPackageAsync(
                publisher,
                new PublishFinancialStatementPackageCommand(Guid.NewGuid(), "FS-2026", FiscalYearId: 42),
                ct));
        Assert.Equal(FinancialStatementService.WorkflowApprovalRequiredErrorCode, missingEx.ErrorCode);

        // 2. Pending (Submitted) workflow -> blocked.
        var pendingWorkflow = new WorkflowSnapshot(
            Id: 801,
            CompanyId: 1,
            PolicyKey: FinancialStatementService.PublishWorkflowPolicyKey,
            SubjectType: FinancialStatementService.PublishWorkflowSubjectType,
            SubjectId: 42,
            State: WorkflowState.Submitted,
            Amount: 0m,
            MakerUserId: 100,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: rowVersion);
        var pendingService = new FinancialStatementService(
            new RecordingFinancialStatementStore { PackageToReturn = previewPackage },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, pendingWorkflow)));
        var pendingEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            pendingService.PublishPackageAsync(
                publisher,
                new PublishFinancialStatementPackageCommand(Guid.NewGuid(), "FS-2026", FiscalYearId: 42),
                ct));
        Assert.Equal(FinancialStatementService.WorkflowApprovalRequiredErrorCode, pendingEx.ErrorCode);

        // 3. Stale workflow (mismatched ContentSha256 PayloadHash) -> blocked.
        var staleWorkflow = pendingWorkflow with
        {
            Id = 802,
            State = WorkflowState.Approved,
            PayloadHash = new string('f', 64)
        };
        var staleService = new FinancialStatementService(
            new RecordingFinancialStatementStore { PackageToReturn = previewPackage },
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, staleWorkflow)));
        var staleEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
            staleService.PublishPackageAsync(
                publisher,
                new PublishFinancialStatementPackageCommand(Guid.NewGuid(), "FS-2026", FiscalYearId: 42),
                ct));
        Assert.Equal(FinancialStatementService.WorkflowApprovalRequiredErrorCode, staleEx.ErrorCode);

        // 4. Approved workflow with matching ContentSha256 binding -> succeeds and passes workflow ID to store.
        var approvedWorkflow = pendingWorkflow with
        {
            Id = 803,
            State = WorkflowState.Approved,
            Steps =
            [
                new WorkflowStepSnapshot(
                    1,
                    PermissionKeys.WorkflowApproveSupervisor,
                    WorkflowDecisionKind.Approve,
                    200,
                    null,
                    DateTime.UtcNow,
                    "Approved for statutory publication")
            ]
        };
        var approvingStore = new RecordingFinancialStatementStore { PackageToReturn = previewPackage };
        var approvingService = new FinancialStatementService(
            approvingStore,
            new WorkflowApprovalGate(new StubWorkflowStore(policyDef, approvedWorkflow)));

        var published = await approvingService.PublishPackageAsync(
            publisher,
            new PublishFinancialStatementPackageCommand(Guid.NewGuid(), "FS-2026", FiscalYearId: 42),
            ct);

        Assert.Equal(FinancialStatementPackageStatus.Published, published.Summary.Status);
        Assert.Equal(803, approvingStore.LastPublishWorkflowRequestId);
        Assert.Equal(803, published.Summary.WorkflowApprovalRequestId);
    }

    [Fact]
    public async Task PrintModelServiceEnforcesIndependentPrintAndExportPermissionsAndEmbedsLegalDisclaimer()
    {
        var samplePackage = CreateSamplePackage(fiscalYearId: 10, contentSha256: SampleSha256);
        var store = new RecordingFinancialStatementStore { PackageToReturn = samplePackage };
        var statementService = new FinancialStatementService(store);
        var companySettingsService = new CompanySettingsService(new StubCompanySettingsStore());
        var printService = new FinancialStatementPrintModelService(
            companySettingsService,
            statementService,
            TimeProvider.System);
        var query = new GenerateFinancialStatementQuery(FiscalYearId: 10, IncludeNotes: true);
        var ct = TestContext.Current.CancellationToken;

        var printActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.ReportsView, PermissionKeys.ReportsPrint], StringComparer.Ordinal));
        var exportActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.ReportsView, PermissionKeys.ReportsExport], StringComparer.Ordinal));
        var viewOnlyActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.ReportsView], StringComparer.Ordinal));
        var printWithoutViewActor = new ReportPrintActor(
            CompanyId: 1,
            UserId: 10,
            Permissions: new HashSet<string>([PermissionKeys.ReportsPrint], StringComparer.Ordinal));

        // Print actor can print, but CANNOT export.
        var printPackageResult = await printService.PackageAsync(printActor, query, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, printPackageResult.Status);
        Assert.NotNull(printPackageResult.Value);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, printPackageResult.Value.Report.LegalClaimDisclaimer);
        Assert.Contains("PR-IFRS", printPackageResult.Value.Report.LegalClaimDisclaimer, StringComparison.Ordinal);

        var printActorExportDenied = await printService.PackageAsync(printActor, query, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Forbidden, printActorExportDenied.Status);

        // Export actor can export, but CANNOT print.
        var exportPackageResult = await printService.PackageAsync(exportActor, query, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, exportPackageResult.Status);
        Assert.NotNull(exportPackageResult.Value);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, exportPackageResult.Value.Report.LegalClaimDisclaimer);

        var exportActorPrintDenied = await printService.PackageAsync(exportActor, query, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Forbidden, exportActorPrintDenied.Status);

        // View-only actor cannot print or export; print-without-view actor is rejected by FinancialStatementService.
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.PackageAsync(viewOnlyActor, query, ct, ReportOutputPurpose.Print)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.PackageAsync(viewOnlyActor, query, ct, ReportOutputPurpose.Export)).Status);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.PackageAsync(printWithoutViewActor, query, ct, ReportOutputPurpose.Print)).Status);

        // Section print models and published package print model also enforce independent permissions & embed LegalClaimDisclaimer.
        var sofpPrint = await printService.StatementOfFinancialPositionAsync(printActor, query, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, sofpPrint.Status);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, sofpPrint.Value!.Report.LegalClaimDisclaimer);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.StatementOfFinancialPositionAsync(printActor, query, ct, ReportOutputPurpose.Export)).Status);

        var soplExport = await printService.StatementOfProfitOrLossAsync(exportActor, query, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, soplExport.Status);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, soplExport.Value!.Report.LegalClaimDisclaimer);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.StatementOfProfitOrLossAsync(exportActor, query, ct, ReportOutputPurpose.Print)).Status);

        var socePrint = await printService.StatementOfChangesInEquityAsync(printActor, query, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, socePrint.Status);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, socePrint.Value!.Report.LegalClaimDisclaimer);

        var cfExport = await printService.StatementOfCashFlowsAsync(exportActor, query, ct, ReportOutputPurpose.Export);
        Assert.Equal(ReportOperationStatus.Success, cfExport.Status);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, cfExport.Value!.Report.LegalClaimDisclaimer);

        var publishedPrint = await printService.PublishedPackageAsync(printActor, 99, ct, ReportOutputPurpose.Print);
        Assert.Equal(ReportOperationStatus.Success, publishedPrint.Status);
        Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, publishedPrint.Value!.Report.Summary.LegalClaimDisclaimer);
        Assert.Equal(
            ReportOperationStatus.Forbidden,
            (await printService.PublishedPackageAsync(printActor, 99, ct, ReportOutputPurpose.Export)).Status);
    }

    private static FinancialStatementActor Actor(params string[] permissions) =>
        new(
            UserId: 10,
            CompanyId: 1,
            Permissions: new HashSet<string>(permissions, StringComparer.Ordinal),
            ClientMachine: "unit-test-host");

    private static WorkflowPolicyDefinition ActivePolicyDefinition(string policyKey, string subjectType) =>
        new(
            policyKey,
            subjectType,
            RequireMakerCheckerSeparation: true,
            [
                new WorkflowThresholdRoute(
                    0m,
                    null,
                    [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
            ]);

    private static FinancialStatementPackageDto CreateSamplePackage(long fiscalYearId, string contentSha256) =>
        new(
            CompanyId: 1,
            FiscalYearId: fiscalYearId,
            FiscalYearCode: "FY2026",
            FromDate: new DateOnly(2026, 1, 1),
            ToDate: new DateOnly(2026, 12, 31),
            IsYearClosed: false,
            ComparativeFiscalYearId: null,
            ComparativeFiscalYearCode: null,
            ComparativeFromDate: null,
            ComparativeToDate: null,
            ComparativeIsYearClosed: null,
            ReportMappingVersionId: 5,
            MappingCode: "IFRS-2026",
            MappingVersionNumber: 1,
            MappingCompletenessSha256: new string('b', 64),
            ComparativeReportMappingVersionId: null,
            ComparativeMappingCode: null,
            ComparativeMappingVersionNumber: null,
            ComparativeMappingDrifted: false,
            EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
            DimensionKind: FinancialStatementDimensionKind.None,
            DimensionId: null,
            DimensionLabel: null,
            IsDimensionalSubset: false,
            BaseCurrencyCode: "JOD",
            BaseCurrencyScale: 3,
            Sofp: new StatementOfFinancialPositionResult(
                Lines: [],
                TotalAssets: 10000.000m,
                TotalLiabilities: 0.000m,
                MappedEquity: 8000.000m,
                PriorUnclosedEarnings: 0.000m,
                CurrentPeriodUnclosedEarnings: 2000.000m,
                TotalEquity: 10000.000m,
                AccountingEquationDifference: 0.000m,
                ComparativeTotalAssets: null,
                ComparativeTotalLiabilities: null,
                ComparativeTotalEquity: null,
                IsBalanced: true),
            Sopl: new StatementOfProfitOrLossResult(
                Lines: [],
                TotalRevenue: 5000.000m,
                TotalExpenses: 3000.000m,
                NetIncome: 2000.000m,
                OtherComprehensiveIncome: 0.000m,
                TotalComprehensiveIncome: 2000.000m,
                ComparativeTotalRevenue: null,
                ComparativeTotalExpenses: null,
                ComparativeNetIncome: null),
            Soce: new StatementOfChangesInEquityResult(
                OpeningEquity: 8000.000m,
                NetIncome: 2000.000m,
                OtherComprehensiveIncome: 0.000m,
                OtherEquityMovements: 0.000m,
                ClosingEquity: 10000.000m,
                ReconciliationDifferenceToSofp: 0.000m,
                ComparativeOpeningEquity: null,
                ComparativeNetIncome: null,
                ComparativeOtherEquityMovements: null,
                ComparativeClosingEquity: null,
                IsReconciled: true),
            CashFlows: new StatementOfCashFlowsResult(
                Lines: [],
                OperatingCashFlow: 2000.000m,
                InvestingCashFlow: 0.000m,
                FinancingCashFlow: 8000.000m,
                NetChangeInCash: 10000.000m,
                OpeningCash: 0.000m,
                ClosingCash: 10000.000m,
                ReconciliationDifference: 0.000m,
                SofpCashAndBankTotal: 10000.000m,
                CashToSofpDifference: 0.000m,
                ComparativeOperatingCashFlow: null,
                ComparativeInvestingCashFlow: null,
                ComparativeFinancingCashFlow: null,
                ComparativeOpeningCash: null,
                ComparativeClosingCash: null,
                IsReconciled: true),
            HasComparative: false,
            Warnings: [],
            ContentSha256: contentSha256,
            LegalClaimDisclaimer: FinancialStatementRules.LegalClaimDisclaimer,
            Notes: null);

    private sealed class RecordingFinancialStatementStore : IFinancialStatementStore
    {
        public FinancialStatementPackageDto PackageToReturn { get; init; } =
            CreateSamplePackage(fiscalYearId: 1, contentSha256: SampleSha256);

        public long? LastPublishWorkflowRequestId { get; private set; }

        public Task<FinancialStatementPackageDto> GeneratePackageAsync(
            long companyId,
            GenerateFinancialStatementQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(PackageToReturn);

        public Task<FinancialStatementNotesDto> GetNotesAsync(
            long companyId,
            long? fiscalYearId,
            DateOnly asOfDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinancialStatementNotesDto(
                AsOfDate: asOfDate,
                ActivePolicies: [],
                ProductionActivationGate: new ProductionActivationEvaluation(
                    ProductionActivationGateStatus.Blocked,
                    false,
                    IfrsReadinessRules.MandatoryAuthorityCodes,
                    ["Blocked"]),
                PropertyPlantAndEquipment: new FinancialStatementPpeDisclosureDto(0, 0m, 0m, 0m),
                Inventory: new FinancialStatementInventoryDisclosureDto(0, 0m, null, null, null),
                CashAndBankAccounts: [],
                PeriodCloseStatus: new FinancialStatementPeriodCloseStatusDto(
                    fiscalYearId,
                    "FY2026",
                    false,
                    null,
                    null,
                    1,
                    0,
                    0)));

        public Task<FinancialStatementDrilldownDto> GetLineDrilldownAsync(
            long companyId,
            FinancialStatementDrilldownQuery query,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FinancialStatementDrilldownDto(
                ReportMappingVersionId: query.ReportMappingVersionId,
                MappingCode: "IFRS-2026",
                StatementKind: ReportStatementKind.StatementOfProfitOrLossAndOci,
                SectionCode: "REVENUE",
                LineCode: query.LineCode,
                NameEn: "Revenue",
                NameAr: "الإيرادات",
                FromDate: query.FromDate,
                ToDate: query.ToDate,
                DimensionKind: query.DimensionKind,
                DimensionId: query.DimensionId,
                DimensionLabel: null,
                TotalDebit: 0m,
                TotalCredit: 5000.000m,
                SignedLineAmount: 5000.000m,
                Entries: []));

        public Task<PublishedFinancialStatementPackageDetailDto> PublishPackageAsync(
            long companyId,
            PublishFinancialStatementPackageCommand command,
            long? resolvedWorkflowRequestId,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            string? expectedContentSha256 = null)
        {
            LastPublishWorkflowRequestId = resolvedWorkflowRequestId;
            var summary = new PublishedFinancialStatementPackageSummaryDto(
                Id: 99,
                CompanyId: companyId,
                PackageCode: command.PackageCode,
                VersionNumber: 1,
                FiscalYearId: PackageToReturn.FiscalYearId,
                FiscalYearCode: PackageToReturn.FiscalYearCode,
                ComparativeFiscalYearId: null,
                ComparativeFiscalYearCode: null,
                FromDate: PackageToReturn.FromDate,
                ToDate: PackageToReturn.ToDate,
                ComparativeFromDate: null,
                ComparativeToDate: null,
                ReportMappingVersionId: PackageToReturn.ReportMappingVersionId,
                MappingCompletenessSha256: PackageToReturn.MappingCompletenessSha256,
                EntityProfile: PackageToReturn.EntityProfile,
                DimensionKind: FinancialStatementDimensionKind.None,
                DimensionId: null,
                Status: FinancialStatementPackageStatus.Published,
                IsYearClosed: PackageToReturn.IsYearClosed,
                TotalAssets: PackageToReturn.Sofp.TotalAssets,
                TotalLiabilities: PackageToReturn.Sofp.TotalLiabilities,
                TotalEquity: PackageToReturn.Sofp.TotalEquity,
                NetIncome: PackageToReturn.Sopl.NetIncome,
                ClosingCash: PackageToReturn.CashFlows.ClosingCash,
                ContentSha256: PackageToReturn.ContentSha256,
                LegalClaimDisclaimer: PackageToReturn.LegalClaimDisclaimer,
                WorkflowApprovalRequestId: resolvedWorkflowRequestId,
                CommandId: command.CommandId,
                PublishedByUserId: userId,
                PublishedAtUtc: occurredAtUtc,
                SupersededAtUtc: null,
                RowVersion: Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 }));

            return Task.FromResult(new PublishedFinancialStatementPackageDetailDto(
                Summary: summary,
                Lines: [],
                Package: PackageToReturn,
                PayloadJson: "{}"));
        }

        public Task<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>> ListPublishedPackagesAsync(
            long companyId,
            string? packageCode,
            long? fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PublishedFinancialStatementPackageSummaryDto>>([]);

        public Task<PublishedFinancialStatementPackageDetailDto?> GetPublishedPackageAsync(
            long companyId,
            long packageId,
            CancellationToken cancellationToken)
        {
            var summary = new PublishedFinancialStatementPackageSummaryDto(
                Id: packageId,
                CompanyId: companyId,
                PackageCode: "FS-2026",
                VersionNumber: 1,
                FiscalYearId: PackageToReturn.FiscalYearId,
                FiscalYearCode: PackageToReturn.FiscalYearCode,
                ComparativeFiscalYearId: null,
                ComparativeFiscalYearCode: null,
                FromDate: PackageToReturn.FromDate,
                ToDate: PackageToReturn.ToDate,
                ComparativeFromDate: null,
                ComparativeToDate: null,
                ReportMappingVersionId: PackageToReturn.ReportMappingVersionId,
                MappingCompletenessSha256: PackageToReturn.MappingCompletenessSha256,
                EntityProfile: PackageToReturn.EntityProfile,
                DimensionKind: FinancialStatementDimensionKind.None,
                DimensionId: null,
                Status: FinancialStatementPackageStatus.Published,
                IsYearClosed: PackageToReturn.IsYearClosed,
                TotalAssets: PackageToReturn.Sofp.TotalAssets,
                TotalLiabilities: PackageToReturn.Sofp.TotalLiabilities,
                TotalEquity: PackageToReturn.Sofp.TotalEquity,
                NetIncome: PackageToReturn.Sopl.NetIncome,
                ClosingCash: PackageToReturn.CashFlows.ClosingCash,
                ContentSha256: PackageToReturn.ContentSha256,
                LegalClaimDisclaimer: PackageToReturn.LegalClaimDisclaimer,
                WorkflowApprovalRequestId: null,
                CommandId: Guid.NewGuid(),
                PublishedByUserId: 10,
                PublishedAtUtc: DateTimeOffset.UtcNow,
                SupersededAtUtc: null,
                RowVersion: Convert.ToBase64String(new byte[] { 0, 0, 0, 0, 0, 0, 0, 1 }));

            return Task.FromResult<PublishedFinancialStatementPackageDetailDto?>(
                new PublishedFinancialStatementPackageDetailDto(
                    Summary: summary,
                    Lines: [],
                    Package: PackageToReturn,
                    PayloadJson: "{}"));
        }
    }

    private sealed class StubCompanySettingsStore : ICompanySettingsStore
    {
        public Task<CompanyProfileSnapshot?> GetCompanyAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanyProfileSnapshot?>(new CompanyProfileSnapshot(
                Id: companyId,
                Code: "FS-CO",
                NameEn: "Financial Statement Test Company",
                NameAr: "شركة اختبار القوائم المالية",
                TaxRegistrationNo: "123456789",
                NationalOrCompanyNo: "987654321",
                BaseCurrencyCode: "JOD",
                CurrencyScale: 3,
                IsActive: true,
                RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]));

        public Task<CompanySettingsSnapshot?> GetSettingsAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<CompanySettingsSnapshot?>(null);

        public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
            long companyId,
            long actorUserId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CompanySettingsMutation mutation,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class StubWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(
            long companyId,
            string policyKey,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);

        public Task<WorkflowSnapshot?> GetAsync(
            long companyId,
            long workflowId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(
            long companyId,
            string policyKey,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);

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
}
