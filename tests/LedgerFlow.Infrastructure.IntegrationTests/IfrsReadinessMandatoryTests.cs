using LedgerFlow.Application.Closing;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Closing;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Ifrs;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Workflow;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class IfrsReadinessMandatoryTests
{
    private static readonly IReadOnlySet<string> FullIfrsPermissions = new HashSet<string>(
        [
            PermissionKeys.IfrsView,
            PermissionKeys.IfrsManagePolicies,
            PermissionKeys.IfrsManageMappings,
            PermissionKeys.IfrsActivate,
            PermissionKeys.ClosingView,
            PermissionKeys.ClosingManage,
            PermissionKeys.ClosingReopen,
            PermissionKeys.ClosingYearEnd,
            PermissionKeys.JournalView,
            PermissionKeys.JournalCreate,
            PermissionKeys.JournalEditDraft,
            PermissionKeys.JournalPost,
            PermissionKeys.ReportsView,
            PermissionKeys.WorkflowView,
            PermissionKeys.WorkflowSubmit,
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowManagePolicies,
            PermissionKeys.WorkflowApproveSupervisor
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task EffectiveDateBoundariesAndHistoricalPolicyReproducibility()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsPolicy_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = CreateIfrsService(connectionString);
            var actor = IfrsActor(env.CompanyId, env.AdminUserId);

            // 1. Create & activate Policy v1 (EffectiveFrom = 2026-01-01, EffectiveTo = 2026-12-31).
            var v1Draft = await ifrsService.CreatePolicyVersionDraftAsync(
                actor,
                new CreatePolicyVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "POL-IAS16-PPE",
                    Title: "Property, Plant and Equipment Measurement Policy",
                    Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference: "IAS 16",
                    StandardVersion: "2026",
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: new DateOnly(2026, 12, 31),
                    ApprovedTreatment: "Cost Model with straight-line depreciation and IAS 36 impairment.",
                    ReportMappingImpact: "Maps PPE cost and accumulated depreciation to BS-PPE-NET.",
                    ReviewerReference: "PR-IFRS-2026-01"),
                ct);

            var v1Active = await ifrsService.ActivatePolicyVersionAsync(
                actor,
                new ActivatePolicyVersionCommand(v1Draft.Id, Guid.NewGuid(), v1Draft.RowVersion),
                ct);
            Assert.Equal(PolicyVersionStatus.Active, v1Active.Status);
            Assert.Equal(1, v1Active.VersionNumber);

            // 2. Attempt to create overlapping draft Policy v2 (EffectiveFrom = 2026-06-01) -> rejected!
            var overlapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.CreatePolicyVersionDraftAsync(
                    actor,
                    new CreatePolicyVersionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        PolicyCode: "POL-IAS16-PPE",
                        Title: "Overlapping PPE Policy v2",
                        Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                        EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                        StandardReference: "IAS 16",
                        StandardVersion: "2026",
                        EffectiveFrom: new DateOnly(2026, 6, 1),
                        EffectiveTo: null,
                        ApprovedTreatment: "Cost Model with component depreciation.",
                        ReportMappingImpact: "No change to BS-PPE-NET."),
                    ct));
            Assert.Equal(IfrsReadinessRules.OverlappingPolicyEffectiveRangeErrorCode, overlapEx.ErrorCode);

            // 3. Create & activate Policy v2 (EffectiveFrom = 2027-01-01) -> cleanly supersedes v1.
            var v2Draft = await ifrsService.CreatePolicyVersionDraftAsync(
                actor,
                new CreatePolicyVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "POL-IAS16-PPE",
                    Title: "Property, Plant and Equipment Measurement Policy 2027",
                    Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference: "IAS 16",
                    StandardVersion: "2027",
                    EffectiveFrom: new DateOnly(2027, 1, 1),
                    EffectiveTo: null,
                    ApprovedTreatment: "Cost Model with annual useful-life review and IAS 36 impairment.",
                    ReportMappingImpact: "Maps PPE to BS-PPE-NET under IFRS 18 presentation.",
                    ReviewerReference: "PR-IFRS-2027-01"),
                ct);
            Assert.Equal(2, v2Draft.VersionNumber);

            var v2Active = await ifrsService.ActivatePolicyVersionAsync(
                actor,
                new ActivatePolicyVersionCommand(v2Draft.Id, Guid.NewGuid(), v2Draft.RowVersion, SupersedePriorActiveVersion: true),
                ct);
            Assert.Equal(PolicyVersionStatus.Active, v2Active.Status);

            var reloadedV1 = await ifrsService.GetPolicyVersionAsync(actor, v1Active.Id, ct);
            Assert.NotNull(reloadedV1);
            Assert.Equal(PolicyVersionStatus.Superseded, reloadedV1.Status);
            Assert.Equal(new DateOnly(2026, 12, 31), reloadedV1.EffectiveTo);

            // 4. Historical reproducibility: 2026-06-15 -> v1; 2027-02-01 -> v2.
            var resolved2026 = await ifrsService.ResolveEffectivePolicyAsync(
                actor,
                "POL-IAS16-PPE",
                IfrsEntityReportingProfile.GeneralCommercialSme,
                new DateOnly(2026, 6, 15),
                ct);
            Assert.NotNull(resolved2026);
            Assert.Equal(v1Active.Id, resolved2026.Id);
            Assert.Equal(1, resolved2026.VersionNumber);

            var resolved2027 = await ifrsService.ResolveEffectivePolicyAsync(
                actor,
                "POL-IAS16-PPE",
                IfrsEntityReportingProfile.GeneralCommercialSme,
                new DateOnly(2027, 2, 1),
                ct);
            Assert.NotNull(resolved2027);
            Assert.Equal(v2Active.Id, resolved2027.Id);
            Assert.Equal(2, resolved2027.VersionNumber);

            // 5. Subledger truthfulness guard rejects PPE RevaluationModel and Inventory LIFO.
            var ppeRevalEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.CreatePolicyVersionDraftAsync(
                    actor,
                    new CreatePolicyVersionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        PolicyCode: "POL-IAS16-REVAL",
                        Title: "Unsupported Revaluation Policy",
                        Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                        EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                        StandardReference: "IAS 16",
                        StandardVersion: "2026",
                        EffectiveFrom: new DateOnly(2026, 1, 1),
                        EffectiveTo: null,
                        ApprovedTreatment: "Subsequent measurement uses RevaluationModel.",
                        ReportMappingImpact: "Maps revaluation surplus to OCI."),
                    ct));
            Assert.Equal(IfrsReadinessRules.UnsupportedSubledgerTreatmentErrorCode, ppeRevalEx.ErrorCode);

            var invLifoEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.CreatePolicyVersionDraftAsync(
                    actor,
                    new CreatePolicyVersionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        PolicyCode: "POL-IAS2-LIFO",
                        Title: "Unsupported Inventory LIFO Policy",
                        Scope: AccountingPolicyScope.Inventories,
                        EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                        StandardReference: "IAS 2",
                        StandardVersion: "2026",
                        EffectiveFrom: new DateOnly(2026, 1, 1),
                        EffectiveTo: null,
                        ApprovedTreatment: "Inventories are costed using LIFO formula.",
                        ReportMappingImpact: "Maps inventory to BS-INV."),
                    ct));
            Assert.Equal(IfrsReadinessRules.UnsupportedSubledgerTreatmentErrorCode, invLifoEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task RetroactiveMutationOfApprovedVersionsIsBlocked()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsImmut_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = CreateIfrsService(connectionString);
            var actor = IfrsActor(env.CompanyId, env.AdminUserId);

            // Create & activate Policy v1.
            var policyDraft = await ifrsService.CreatePolicyVersionDraftAsync(
                actor,
                new CreatePolicyVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "POL-IAS1-PRES",
                    Title: "Presentation Policy",
                    Scope: AccountingPolicyScope.PresentationOfFinancialStatements,
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference: "IAS 1",
                    StandardVersion: "2026",
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    ApprovedTreatment: "Classified statement of financial position and nature-of-expense P&L.",
                    ReportMappingImpact: "Governs all statement lines."),
                ct);
            var activePolicy = await ifrsService.ActivatePolicyVersionAsync(
                actor,
                new ActivatePolicyVersionCommand(policyDraft.Id, Guid.NewGuid(), policyDraft.RowVersion),
                ct);

            // Application guard blocks UpdatePolicyVersionDraftAsync on Active policy.
            var updateActiveEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.UpdatePolicyVersionDraftAsync(
                    actor,
                    new UpdatePolicyVersionDraftCommand(
                        activePolicy.Id,
                        Guid.NewGuid(),
                        activePolicy.RowVersion,
                        "Tampered Title",
                        AccountingPolicyScope.PresentationOfFinancialStatements,
                        IfrsEntityReportingProfile.GeneralCommercialSme,
                        "IAS 1",
                        "2026",
                        new DateOnly(2026, 1, 1),
                        null,
                        "Tampered treatment",
                        "Tampered impact"),
                    ct));
            Assert.Equal(EfIfrsReadinessStore.InvalidStateTransitionErrorCode, updateActiveEx.ErrorCode);

            // Create & activate ReportMappingVersion v1 (no journals posted so completeness passes cleanly).
            var mappingDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                actor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-MAP-2026",
                    NameEn: "IFRS 2026 Mapping",
                    NameAr: "ربط القوائم المالية 2026",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, "POL-IAS1-PRES")
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH")
                    ]),
                ct);
            var activeMapping = await ifrsService.ActivateReportMappingVersionAsync(
                actor,
                new ActivateReportMappingVersionCommand(mappingDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), mappingDraft.RowVersion),
                ct);

            // Seed a childless Active ReportMappingVersion so SQL DELETE reaches trigger 51023 directly (not FK 547).
            long childlessActiveMappingId;
            await using (var context = CreateContext(connectionString))
            {
                var childless = new ReportMappingVersionRecord
                {
                    CompanyId = env.CompanyId,
                    MappingCode = "IFRS-MAP-DELETE-GUARD",
                    NameEn = "Delete Guard Mapping",
                    NameAr = "ربط حماية الحذف",
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber = 1,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    EffectiveTo = null,
                    Status = (byte)ReportMappingVersionStatus.Active,
                    CompletenessSha256 = new string('c', 64),
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    ActivatedByUserId = env.AdminUserId,
                    ActivatedAtUtc = DateTimeOffset.UtcNow
                };
                context.ReportMappingVersions.Add(childless);
                await context.SaveChangesAsync(ct);
                childlessActiveMappingId = childless.Id;
            }

            // Record an authority verification.
            var authority = await ifrsService.RecordAuthorityVerificationAsync(
                actor,
                new RecordAuthorityVerificationCommand(
                    CommandId: Guid.NewGuid(),
                    AuthorityCode: "IFRS-2026",
                    SourceTitle: "IFRS Accounting Standards 2026",
                    SourceReference: "https://www.ifrs.org",
                    VerifiedAtUtc: new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero),
                    NextReviewDueDate: new DateOnly(2026, 12, 31),
                    HasConflict: false,
                    EvidenceReference: "EV-IFRS-2026-01"),
                ct);

            // Trigger 51022: blocks direct SQL UPDATE and DELETE on Active AccountingPolicyVersion.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[AccountingPolicyVersion] SET [ApprovedTreatment] = N'Tampered' WHERE [Id] = @Id;",
                activePolicy.Id,
                51022);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[AccountingPolicyVersion] WHERE [Id] = @Id;",
                activePolicy.Id,
                51022);

            // Trigger 51023: blocks direct SQL UPDATE and DELETE on Active ReportMappingVersion.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[ReportMappingVersion] SET [NameEn] = N'Tampered' WHERE [Id] = @Id;",
                activeMapping.Id,
                51023);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[ReportMappingVersion] WHERE [Id] = @Id;",
                childlessActiveMappingId,
                51023);

            // Trigger 51024: blocks direct SQL UPDATE and DELETE on IfrsAuthorityVerification.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[IfrsAuthorityVerification] SET [EvidenceReference] = N'Tampered' WHERE [Id] = @Id;",
                authority.Id,
                51024);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[IfrsAuthorityVerification] WHERE [Id] = @Id;",
                authority.Id,
                51024);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task FailClosedProductionActivationBlocksWhenAuthorityOrPrIfrsMissingOrStale()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsGate_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = CreateIfrsService(connectionString);
            var actor = IfrsActor(env.CompanyId, env.AdminUserId);

            // 1. With no authorities recorded -> Blocked listing all 3 mandatory authorities and PR-IFRS.
            var initialGate = await ifrsService.EvaluateProductionActivationGateAsync(
                actor,
                new DateOnly(2026, 6, 15),
                ct);
            Assert.Equal(ProductionActivationGateStatus.Blocked, initialGate.Status);
            Assert.False(initialGate.HasPrIfrsSignOff);
            Assert.Contains("IFRS-2026", initialGate.StaleOrMissingAuthorities);
            Assert.Contains("IFRS-JORDAN", initialGate.StaleOrMissingAuthorities);
            Assert.Contains("JO-JSC-IFRS18", initialGate.StaleOrMissingAuthorities);
            Assert.Contains(initialGate.BlockingReasons, r => r.Contains("PR-IFRS", StringComparison.Ordinal));

            // 2. Record all 3 authorities with NextReviewDueDate = 2026-12-31, PrIfrsApproved = false -> still Blocked (missing PR-IFRS).
            var verified2026 = new DateTimeOffset(2026, 2, 1, 9, 0, 0, TimeSpan.Zero);
            foreach (var code in IfrsReadinessRules.MandatoryAuthorityCodes)
            {
                await ifrsService.RecordAuthorityVerificationAsync(
                    actor,
                    new RecordAuthorityVerificationCommand(
                        CommandId: Guid.NewGuid(),
                        AuthorityCode: code,
                        SourceTitle: $"Authority {code}",
                        SourceReference: $"https://example.org/{code}",
                        VerifiedAtUtc: verified2026,
                        NextReviewDueDate: new DateOnly(2026, 12, 31),
                        HasConflict: false,
                        EvidenceReference: $"EV-{code}-2026",
                        PrIfrsApproved: false,
                        PrIfrsReviewerReference: null),
                    ct);
            }

            var noPrIfrsGate = await ifrsService.EvaluateProductionActivationGateAsync(
                actor,
                new DateOnly(2026, 6, 15),
                ct);
            Assert.Equal(ProductionActivationGateStatus.Blocked, noPrIfrsGate.Status);
            Assert.Empty(noPrIfrsGate.StaleOrMissingAuthorities);
            Assert.False(noPrIfrsGate.HasPrIfrsSignOff);
            Assert.Contains(noPrIfrsGate.BlockingReasons, r => r.Contains("PR-IFRS", StringComparison.Ordinal));

            // 3. Record PR-IFRS approval on 2026-12-31 due-date authority, evaluate as of 2027-01-02 -> Blocked (stale authorities!).
            await ifrsService.RecordAuthorityVerificationAsync(
                actor,
                new RecordAuthorityVerificationCommand(
                    CommandId: Guid.NewGuid(),
                    AuthorityCode: "IFRS-2026",
                    SourceTitle: "Authority IFRS-2026 with PR-IFRS",
                    SourceReference: "https://example.org/IFRS-2026",
                    VerifiedAtUtc: new DateTimeOffset(2026, 3, 1, 9, 0, 0, TimeSpan.Zero),
                    NextReviewDueDate: new DateOnly(2026, 12, 31),
                    HasConflict: false,
                    EvidenceReference: "EV-IFRS-2026-PR",
                    PrIfrsApproved: true,
                    PrIfrsReviewerReference: "CPA-JO-2026-88"),
                ct);

            var staleGate = await ifrsService.EvaluateProductionActivationGateAsync(
                actor,
                new DateOnly(2027, 1, 2),
                ct);
            Assert.Equal(ProductionActivationGateStatus.Blocked, staleGate.Status);
            Assert.True(staleGate.HasPrIfrsSignOff);
            Assert.Contains("IFRS-2026", staleGate.StaleOrMissingAuthorities);
            Assert.Contains("IFRS-JORDAN", staleGate.StaleOrMissingAuthorities);
            Assert.Contains("JO-JSC-IFRS18", staleGate.StaleOrMissingAuthorities);

            // 4. Record fresh authorities (NextReviewDueDate = 2027-12-31) with PR-IFRS + active policy + complete active mapping -> EligibleForProduction!
            var verified2027 = new DateTimeOffset(2027, 1, 2, 8, 0, 0, TimeSpan.Zero);
            foreach (var code in IfrsReadinessRules.MandatoryAuthorityCodes)
            {
                await ifrsService.RecordAuthorityVerificationAsync(
                    actor,
                    new RecordAuthorityVerificationCommand(
                        CommandId: Guid.NewGuid(),
                        AuthorityCode: code,
                        SourceTitle: $"Fresh Authority {code}",
                        SourceReference: $"https://example.org/{code}/2027",
                        VerifiedAtUtc: verified2027,
                        NextReviewDueDate: new DateOnly(2027, 12, 31),
                        HasConflict: false,
                        EvidenceReference: $"EV-{code}-2027",
                        PrIfrsApproved: code == "IFRS-2026",
                        PrIfrsReviewerReference: code == "IFRS-2026" ? "CPA-JO-2027-99" : null),
                    ct);
            }

            var policyDraft = await ifrsService.CreatePolicyVersionDraftAsync(
                actor,
                new CreatePolicyVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "POL-IAS1-PRES",
                    Title: "Presentation Policy",
                    Scope: AccountingPolicyScope.PresentationOfFinancialStatements,
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    StandardReference: "IAS 1",
                    StandardVersion: "2026",
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    ApprovedTreatment: "Classified balance sheet and P&L presentation.",
                    ReportMappingImpact: "Covers all financial statement lines.",
                    ReviewerReference: "CPA-JO-2027-99"),
                ct);
            await ifrsService.ActivatePolicyVersionAsync(
                actor,
                new ActivatePolicyVersionCommand(policyDraft.Id, Guid.NewGuid(), policyDraft.RowVersion),
                ct);

            var mappingDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                actor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-MAP-PROD",
                    NameEn: "Production IFRS Mapping",
                    NameAr: "ربط القوائم المالية للإنتاج",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, "POL-IAS1-PRES")
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH")
                    ],
                    ReviewerReference: "CPA-JO-2027-99"),
                ct);
            await ifrsService.ActivateReportMappingVersionAsync(
                actor,
                new ActivateReportMappingVersionCommand(mappingDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), mappingDraft.RowVersion),
                ct);

            var eligibleGate = await ifrsService.EvaluateProductionActivationGateAsync(
                actor,
                new DateOnly(2027, 1, 2),
                ct);
            Assert.Equal(ProductionActivationGateStatus.EligibleForProduction, eligibleGate.Status);
            Assert.True(eligibleGate.HasPrIfrsSignOff);
            Assert.Equal("CPA-JO-2027-99", eligibleGate.PrIfrsReviewerReference);
            Assert.True(eligibleGate.HasActivePolicies);
            Assert.True(eligibleGate.HasCompleteActiveMapping);
            Assert.Empty(eligibleGate.StaleOrMissingAuthorities);
            Assert.Empty(eligibleGate.BlockingReasons);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReportMappingCompletenessDetectsUnmappedClosedYearRevenueAndPreventsDoubleMapping()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsMap_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);
            var ifrsActor = IfrsActor(env.CompanyId, env.AdminUserId);

            // 1. Post Cash/Capital, Revenue, and Expense journals in Year 1.
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 10),
                "Initial share capital",
                [(env.CashAccountId, 10000.000m, 0m), (env.CapitalAccountId, 0m, 10000.000m)],
                ct);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 15),
                "Sales revenue",
                [(env.CashAccountId, 4000.000m, 0m), (env.RevenueAccountId, 0m, 4000.000m)],
                ct);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 20),
                "Operating expense",
                [(env.ExpenseAccountId, 1500.000m, 0m), (env.CashAccountId, 0m, 1500.000m)],
                ct);

            // 2. Post and immediately reverse a journal on ReversedExpenseAccount -> Status == Reversed + Posted reversal cancel to zero.
            var reversedJournalId = await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 22),
                "Erroneous expense to reverse",
                [(env.ReversedExpenseAccountId, 750.000m, 0m), (env.CashAccountId, 0m, 750.000m)],
                ct);

            var reverseResult = await journalService.ReverseAsync(
                new JournalActor(env.CompanyId, env.AdminUserId, FullIfrsPermissions, Guid.NewGuid(), DateTime.UtcNow),
                reversedJournalId,
                new ReverseJournalCommand(
                    CommandId: Guid.NewGuid(),
                    PostingDate: new DateOnly(2026, 3, 23),
                    Reason: "Entered in error"),
                ct);
            Assert.Equal(JournalOperationStatus.Success, reverseResult.Status);

            // 3. Hard-close all Year 1 periods and execute Year-End Close (posts JournalType.YearEndClose (19) zeroing P&L).
            await LockAllPeriodsAsync(closeService, closeActor, env.Year1Periods, ct);
            var yeRun = await closeService.ExecuteYearEndCloseAsync(
                closeActor,
                new ExecuteYearEndCloseCommand(
                    env.FiscalYear1Id,
                    env.RetainedEarningsAccountId,
                    Guid.NewGuid(),
                    "Close FY2026"),
                ct);
            Assert.Equal(YearEndCloseStatus.Completed, yeRun.Status);

            // 4. Create draft mapping that maps Cash, Capital, RetainedEarnings, Expense, but OMITS Revenue (and omits ReversedExpense).
            var incompleteDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                ifrsActor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-FY2026-MAP",
                    NameEn: "FY2026 Incomplete Mapping",
                    NameAr: "ربط غير مكتمل 2026",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, null),
                        new ReportMappingLineInput("BS-EQUITY", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 2, "Equity", "حقوق الملكية", AccountClass.Equity, false, null),
                        new ReportMappingLineInput("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 3, "Revenue", "الإيرادات", AccountClass.Revenue, false, null),
                        new ReportMappingLineInput("PL-EXP", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 4, "Expenses", "المصاريف", AccountClass.Expense, false, null)
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH"),
                        new ReportAccountMappingInput(env.CapitalAccountId, "BS-EQUITY"),
                        new ReportAccountMappingInput(env.RetainedEarningsAccountId, "BS-EQUITY"),
                        new ReportAccountMappingInput(env.ExpenseAccountId, "PL-EXP")
                    ]),
                ct);

            var incompleteEval = await ifrsService.EvaluateReportMappingCompletenessAsync(
                ifrsActor,
                incompleteDraft.Id,
                env.FiscalYear1Id,
                ct);

            // Must detect Revenue (proving YearEndClose was excluded from P&L check) and NOT ReversedExpense (proving Reversed + reversal cancelled to 0).
            Assert.False(incompleteEval.IsComplete);
            Assert.Equal(1, incompleteEval.UnmappedNonZeroAccountCount);
            var unmappedIssue = Assert.Single(incompleteEval.Issues);
            Assert.Equal(IfrsReadinessRules.UnmappedActiveAccountIssueCode, unmappedIssue.Code);
            Assert.Equal(env.RevenueAccountId, unmappedIssue.AccountId);

            // Activating incomplete mapping MUST fail!
            var activateIncompleteEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.ActivateReportMappingVersionAsync(
                    ifrsActor,
                    new ActivateReportMappingVersionCommand(incompleteDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), incompleteDraft.RowVersion),
                    ct));
            Assert.Equal(EfIfrsReadinessStore.MappingIncompleteErrorCode, activateIncompleteEx.ErrorCode);

            // 5. Create complete draft mapping adding Revenue -> completeness passes & activation succeeds!
            var completeDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                ifrsActor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-FY2026-MAP",
                    NameEn: "FY2026 Complete Mapping",
                    NameAr: "ربط مكتمل 2026",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, null),
                        new ReportMappingLineInput("BS-EQUITY", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 2, "Equity", "حقوق الملكية", AccountClass.Equity, false, null),
                        new ReportMappingLineInput("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 3, "Revenue", "الإيرادات", AccountClass.Revenue, false, null),
                        new ReportMappingLineInput("PL-EXP", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 4, "Expenses", "المصاريف", AccountClass.Expense, false, null)
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH"),
                        new ReportAccountMappingInput(env.CapitalAccountId, "BS-EQUITY"),
                        new ReportAccountMappingInput(env.RetainedEarningsAccountId, "BS-EQUITY"),
                        new ReportAccountMappingInput(env.RevenueAccountId, "PL-REV"),
                        new ReportAccountMappingInput(env.ExpenseAccountId, "PL-EXP")
                    ]),
                ct);

            var completeEval = await ifrsService.EvaluateReportMappingCompletenessAsync(
                ifrsActor,
                completeDraft.Id,
                env.FiscalYear1Id,
                ct);
            Assert.True(completeEval.IsComplete);
            Assert.Equal(0, completeEval.UnmappedNonZeroAccountCount);
            Assert.Equal(64, completeEval.ContentSha256.Length);
            Assert.Equal(4000.000m, completeEval.LineSignedBalances["PL-REV"]);
            Assert.Equal(1500.000m, completeEval.LineSignedBalances["PL-EXP"]);
            Assert.Equal(12500.000m, completeEval.LineSignedBalances["BS-CASH"]);
            Assert.Equal(12500.000m, completeEval.LineSignedBalances["BS-EQUITY"]);

            var activatedMapping = await ifrsService.ActivateReportMappingVersionAsync(
                ifrsActor,
                new ActivateReportMappingVersionCommand(completeDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), completeDraft.RowVersion),
                ct);
            Assert.Equal(ReportMappingVersionStatus.Active, activatedMapping.Status);
            Assert.Equal(completeEval.ContentSha256, activatedMapping.CompletenessSha256);

            // 6. Duplicate AccountId mapping is rejected!
            var duplicateEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.CreateReportMappingVersionDraftAsync(
                    ifrsActor,
                    new CreateReportMappingVersionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        MappingCode: "IFRS-FY2026-DUP",
                        NameEn: "Duplicate Mapping Test",
                        NameAr: "اختبار التكرار",
                        EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                        EffectiveFrom: new DateOnly(2026, 1, 1),
                        EffectiveTo: null,
                        Lines:
                        [
                            new ReportMappingLineInput("BS-CASH-1", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash 1", "النقد 1", AccountClass.Asset, false, null),
                            new ReportMappingLineInput("BS-CASH-2", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 2, "Cash 2", "النقد 2", AccountClass.Asset, false, null)
                        ],
                        AccountMappings:
                        [
                            new ReportAccountMappingInput(env.CashAccountId, "BS-CASH-1"),
                            new ReportAccountMappingInput(env.CashAccountId, "BS-CASH-2")
                        ]),
                    ct));
            Assert.Equal(IfrsReadinessRules.DuplicateAccountMappingIssueCode, duplicateEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task Ifrs18ReadinessSeamRespectsEffectiveBoundaryAndEntityProfile()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrs18_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = CreateIfrsService(connectionString);
            var actor = IfrsActor(env.CompanyId, env.AdminUserId);

            // 1. Assess FY2026 for GeneralCommercialSme -> not yet effective, not JSC-supervised.
            var fy2026Assessment = await ifrsService.SaveIfrs18ReadinessAssessmentAsync(
                actor,
                new SaveIfrs18ReadinessAssessmentCommand(
                    FiscalYearId: env.FiscalYear1Id,
                    CommandId: Guid.NewGuid(),
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    PresentationStructureReviewed: true,
                    MpmInventoryReviewed: false,
                    MappingDeltaReviewed: false,
                    ComparativeImpactReviewed: false,
                    TransitionPlanReviewed: false,
                    Notes: "2026 SME baseline"),
                ct);

            Assert.False(fy2026Assessment.Evaluation.IsIfrs18EffectiveForPeriod);
            Assert.False(fy2026Assessment.Evaluation.IsJscSupervisedProfile);
            Assert.Equal(Ifrs18ReadinessStatus.InAssessment, fy2026Assessment.Status);
            Assert.Equal(1, fy2026Assessment.Evaluation.CompletedDimensions);
            Assert.Equal(4, fy2026Assessment.Evaluation.MissingItems.Count);

            // 2. Assess FY2027 for PublicShareholdingJsc with partial dimensions -> effective, JSC-supervised, InAssessment with missing items.
            var fy2027Partial = await ifrsService.SaveIfrs18ReadinessAssessmentAsync(
                actor,
                new SaveIfrs18ReadinessAssessmentCommand(
                    FiscalYearId: env.FiscalYear2Id,
                    CommandId: Guid.NewGuid(),
                    EntityProfile: IfrsEntityReportingProfile.PublicShareholdingJsc,
                    PresentationStructureReviewed: true,
                    MpmInventoryReviewed: true,
                    MappingDeltaReviewed: false,
                    ComparativeImpactReviewed: false,
                    TransitionPlanReviewed: false,
                    Notes: "2027 JSC initial review"),
                ct);

            Assert.True(fy2027Partial.Evaluation.IsIfrs18EffectiveForPeriod);
            Assert.True(fy2027Partial.Evaluation.IsJscSupervisedProfile);
            Assert.Equal(Ifrs18ReadinessStatus.InAssessment, fy2027Partial.Status);
            Assert.Equal(2, fy2027Partial.Evaluation.CompletedDimensions);
            Assert.Equal(3, fy2027Partial.Evaluation.MissingItems.Count);

            // 3. Complete all 5 dimensions + ReviewerReference -> ProfessionallyReviewed.
            var fy2027Complete = await ifrsService.SaveIfrs18ReadinessAssessmentAsync(
                actor,
                new SaveIfrs18ReadinessAssessmentCommand(
                    FiscalYearId: env.FiscalYear2Id,
                    CommandId: Guid.NewGuid(),
                    EntityProfile: IfrsEntityReportingProfile.PublicShareholdingJsc,
                    PresentationStructureReviewed: true,
                    MpmInventoryReviewed: true,
                    MappingDeltaReviewed: true,
                    ComparativeImpactReviewed: true,
                    TransitionPlanReviewed: true,
                    ReviewerReference: "CPA-JO-IFRS18-2027",
                    Notes: "All 5 IFRS 18 dimensions completed and reviewed",
                    RowVersion: fy2027Partial.RowVersion),
                ct);

            Assert.Equal(Ifrs18ReadinessStatus.ProfessionallyReviewed, fy2027Complete.Status);
            Assert.Equal(5, fy2027Complete.Evaluation.CompletedDimensions);
            Assert.Empty(fy2027Complete.Evaluation.MissingItems);
            Assert.Equal("CPA-JO-IFRS18-2027", fy2027Complete.ReviewerReference);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AuditAttributionWorkflowApprovalAndIdempotencyAreEnforced()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsAudit_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var workflowStore = new EfWorkflowStore(connectionString);
            var workflowAdmin = new WorkflowAdministrationService(workflowStore);
            var workflowRuntime = new WorkflowService(workflowStore);
            var ifrsStore = new EfIfrsReadinessStore(connectionString);
            var ifrsService = new IfrsReadinessService(ifrsStore, new WorkflowApprovalGate(workflowStore));

            var makerActor = IfrsActor(env.CompanyId, env.MakerUserId);
            var adminActor = IfrsActor(env.CompanyId, env.AdminUserId);
            var now = DateTime.UtcNow;

            // 1. Configure active ifrs-policy-activate workflow approval policy.
            var policyConfig = await workflowAdmin.CreatePolicyAsync(
                new WorkflowActor(env.CompanyId, env.AdminUserId, FullIfrsPermissions, Guid.NewGuid(), now),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        IfrsReadinessService.PolicyActivateWorkflowPolicyKey,
                        IfrsReadinessService.PolicyActivateWorkflowSubjectType,
                        RequireMakerCheckerSeparation: true,
                        [
                            new WorkflowThresholdRoute(
                                0m,
                                null,
                                [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
                        ]),
                    now.AddDays(-1),
                    null),
                ct);
            Assert.Equal(WorkflowAdministrationOperationStatus.Success, policyConfig.Status);

            // 2. Create draft policy with CommandId -> replay with same CommandId returns identical DTO with zero duplicates.
            var createPolicyCommandId = Guid.NewGuid();
            var createPolicyCmd = new CreatePolicyVersionDraftCommand(
                CommandId: createPolicyCommandId,
                PolicyCode: "POL-IAS2-INV",
                Title: "Inventory Measurement Policy",
                Scope: AccountingPolicyScope.Inventories,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                StandardReference: "IAS 2",
                StandardVersion: "2026",
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                ApprovedTreatment: "Weighted Average at lower of cost and NRV.",
                ReportMappingImpact: "Maps inventory accounts to BS-INV.");

            var createdPolicy1 = await ifrsService.CreatePolicyVersionDraftAsync(makerActor, createPolicyCmd, ct);
            var createdPolicy2 = await ifrsService.CreatePolicyVersionDraftAsync(makerActor, createPolicyCmd, ct);
            Assert.Equal(createdPolicy1.Id, createdPolicy2.Id);
            Assert.Equal(createdPolicy1.VersionNumber, createdPolicy2.VersionNumber);

            await using (var verifyCount = CreateContext(connectionString))
            {
                var policyCount = await verifyCount.AccountingPolicyVersions
                    .CountAsync(p => p.CompanyId == env.CompanyId && p.PolicyCode == "POL-IAS2-INV", ct);
                Assert.Equal(1, policyCount);
            }

            // 3. Activating policy without approved workflow fails!
            var blockedActivateEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.ActivatePolicyVersionAsync(
                    adminActor,
                    new ActivatePolicyVersionCommand(createdPolicy1.Id, Guid.NewGuid(), createdPolicy1.RowVersion),
                    ct));
            Assert.Equal(IfrsReadinessService.WorkflowApprovalRequiredErrorCode, blockedActivateEx.ErrorCode);

            // 4. Submit & approve workflow bound to policy RowVersion -> activation succeeds!
            var wfContext = await ifrsStore.GetPolicyActivationWorkflowContextAsync(env.CompanyId, createdPolicy1.Id, ct);
            Assert.NotNull(wfContext);
            var binding = IfrsReadinessService.BuildPolicyActivationWorkflowBinding(wfContext);

            var submitResult = await workflowRuntime.SubmitAsync(
                new WorkflowActor(env.CompanyId, env.MakerUserId, FullIfrsPermissions, Guid.NewGuid(), now),
                new SubmitWorkflowCommand(
                    IfrsReadinessService.PolicyActivateWorkflowPolicyKey,
                    IfrsReadinessService.PolicyActivateWorkflowSubjectType,
                    createdPolicy1.Id,
                    Amount: 0m,
                    PayloadVersion: binding.PayloadVersion,
                    PayloadHash: binding.PayloadHash),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, submitResult.Status);
            var workflow = submitResult.Workflow!;

            var approveResult = await workflowRuntime.DecideAsync(
                new WorkflowActor(env.CompanyId, env.CheckerUserId, FullIfrsPermissions, Guid.NewGuid(), now.AddMinutes(1)),
                workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    workflow.PayloadVersion,
                    workflow.PayloadHash,
                    workflow.RowVersion,
                    "Approved for activation"),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, approveResult.Status);
            Assert.Equal(WorkflowState.Approved, approveResult.Workflow?.State);

            var activatedPolicy = await ifrsService.ActivatePolicyVersionAsync(
                adminActor,
                new ActivatePolicyVersionCommand(createdPolicy1.Id, Guid.NewGuid(), createdPolicy1.RowVersion),
                ct);
            Assert.Equal(PolicyVersionStatus.Active, activatedPolicy.Status);
            Assert.Equal(workflow.Id, activatedPolicy.WorkflowApprovalRequestId);

            // 5. Replay RecordAuthorityVerificationAsync with same CommandId -> identical result, zero duplicates.
            var authCommandId = Guid.NewGuid();
            var authCmd = new RecordAuthorityVerificationCommand(
                CommandId: authCommandId,
                AuthorityCode: "IFRS-2026",
                SourceTitle: "IFRS Accounting Standards 2026",
                SourceReference: "https://www.ifrs.org",
                VerifiedAtUtc: new DateTimeOffset(2026, 4, 1, 10, 0, 0, TimeSpan.Zero),
                NextReviewDueDate: new DateOnly(2026, 12, 31),
                HasConflict: false,
                EvidenceReference: "EV-IFRS-2026-IDEM");

            var auth1 = await ifrsService.RecordAuthorityVerificationAsync(adminActor, authCmd, ct);
            var auth2 = await ifrsService.RecordAuthorityVerificationAsync(adminActor, authCmd, ct);
            Assert.Equal(auth1.Id, auth2.Id);

            await using (var verifyAuthCount = CreateContext(connectionString))
            {
                var authCount = await verifyAuthCount.IfrsAuthorityVerifications
                    .CountAsync(a => a.CompanyId == env.CompanyId && a.AuthorityCode == "IFRS-2026", ct);
                Assert.Equal(1, authCount);
            }

            // 6. Create & activate report mapping and save IFRS 18 assessment so all 6 audit event types are emitted.
            var mappingDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                makerActor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-AUDIT-MAP",
                    NameEn: "Audit Test Mapping",
                    NameAr: "ربط اختبار التدقيق",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, "POL-IAS2-INV")
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH")
                    ]),
                ct);
            await ifrsService.ActivateReportMappingVersionAsync(
                adminActor,
                new ActivateReportMappingVersionCommand(mappingDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), mappingDraft.RowVersion),
                ct);

            await ifrsService.SaveIfrs18ReadinessAssessmentAsync(
                adminActor,
                new SaveIfrs18ReadinessAssessmentCommand(
                    FiscalYearId: env.FiscalYear2Id,
                    CommandId: Guid.NewGuid(),
                    EntityProfile: IfrsEntityReportingProfile.PublicShareholdingJsc,
                    PresentationStructureReviewed: true,
                    MpmInventoryReviewed: false,
                    MappingDeltaReviewed: false,
                    ComparativeImpactReviewed: false,
                    TransitionPlanReviewed: false),
                ct);

            // 7. Verify all 6 AuditEvent rows are persisted with exact actor attribution.
            await using var auditContext = CreateContext(connectionString);
            var auditEvents = await auditContext.AuditEvents
                .AsNoTracking()
                .Where(e => e.CompanyId == env.CompanyId)
                .ToArrayAsync(ct);

            Assert.Contains(auditEvents, e => e.EventType == "IFRS_POLICY_CREATED" && e.UserId == env.MakerUserId);
            Assert.Contains(auditEvents, e => e.EventType == "IFRS_POLICY_ACTIVATED" && e.UserId == env.AdminUserId);
            Assert.Contains(auditEvents, e => e.EventType == "IFRS_MAPPING_CREATED" && e.UserId == env.MakerUserId);
            Assert.Contains(auditEvents, e => e.EventType == "IFRS_MAPPING_ACTIVATED" && e.UserId == env.AdminUserId);
            Assert.Contains(auditEvents, e => e.EventType == "IFRS_AUTHORITY_VERIFIED" && e.UserId == env.AdminUserId);
            Assert.Contains(auditEvents, e => e.EventType == "IFRS_18_ASSESSED" && e.UserId == env.AdminUserId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReportMappingCompletenessExcludesReversedYearEndCloseEntries()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsYecRev_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var ifrsService = new IfrsReadinessService(new EfIfrsReadinessStore(connectionString));

            var closeActor = new PeriodCloseActor(env.AdminUserId, env.CompanyId, FullIfrsPermissions, "integration-test-host");
            var ifrsActor = IfrsActor(env.CompanyId, env.AdminUserId);

            // Post 1,000 revenue and 400 expense in FY2026.
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Revenue recognition",
                [(env.CashAccountId, 1000.000m, 0m), (env.RevenueAccountId, 0m, 1000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Operating expense",
                [(env.ExpenseAccountId, 400.000m, 0m), (env.CashAccountId, 0m, 400.000m)],
                ct);

            var mappingDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
                ifrsActor,
                new CreateReportMappingVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    MappingCode: "IFRS-YEC-REV",
                    NameEn: "YEC Reversal Completeness Mapping",
                    NameAr: "ربط عكس إقفال السنة",
                    EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                    EffectiveFrom: new DateOnly(2026, 1, 1),
                    EffectiveTo: null,
                    Lines:
                    [
                        new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, null),
                        new ReportMappingLineInput("BS-RE", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 2, "Retained Earnings", "الأرباح المحتجزة", AccountClass.Equity, false, null),
                        new ReportMappingLineInput("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 3, "Revenue", "الإيرادات", AccountClass.Revenue, false, null),
                        new ReportMappingLineInput("PL-EXP", ReportStatementKind.StatementOfProfitOrLossAndOci, "OPERATING_EXPENSES", 4, "Operating Expenses", "المصاريف التشغيلية", AccountClass.Expense, false, null)
                    ],
                    AccountMappings:
                    [
                        new ReportAccountMappingInput(env.CashAccountId, "BS-CASH"),
                        new ReportAccountMappingInput(env.RetainedEarningsAccountId, "BS-RE"),
                        new ReportAccountMappingInput(env.RevenueAccountId, "PL-REV"),
                        new ReportAccountMappingInput(env.ExpenseAccountId, "PL-EXP")
                    ]),
                ct);

            var beforeClose = await ifrsService.EvaluateReportMappingCompletenessAsync(
                ifrsActor,
                mappingDraft.Id,
                env.FiscalYear1Id,
                ct);
            Assert.True(beforeClose.IsComplete);

            // Hard close all periods, execute YEC, then reverse YEC.
            foreach (var period in env.Year1Periods.OrderBy(p => p.PeriodNo))
            {
                await closeService.HardClosePeriodAsync(
                    closeActor,
                    new HardClosePeriodCommand(period.Id, Guid.NewGuid(), $"Close P{period.PeriodNo}"),
                    ct);
            }

            var yecRun = await closeService.ExecuteYearEndCloseAsync(
                closeActor,
                new ExecuteYearEndCloseCommand(
                    env.FiscalYear1Id,
                    env.RetainedEarningsAccountId,
                    Guid.NewGuid(),
                    "FY2026 year-end close"),
                ct);

            await closeService.ReverseYearEndCloseAsync(
                closeActor,
                new ReverseYearEndCloseCommand(
                    yecRun.Id,
                    Guid.NewGuid(),
                    "External audit adjustment requires reversing year-end close"),
                ct);

            var afterReverseYec = await ifrsService.EvaluateReportMappingCompletenessAsync(
                ifrsActor,
                mappingDraft.Id,
                env.FiscalYear1Id,
                ct);

            Assert.True(afterReverseYec.IsComplete);
            // ContentSha256 is computed over active account balances — must match exact 1x P&L (not 2x).
            Assert.Equal(beforeClose.ContentSha256, afterReverseYec.ContentSha256);
            Assert.Equal(beforeClose.MappedAccountCount, afterReverseYec.MappedAccountCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ReportMappingActivationRejectsOverlappingEffectiveDateRange()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowIfrsMapOverlap_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = new IfrsReadinessService(new EfIfrsReadinessStore(connectionString));
            var actor = IfrsActor(env.CompanyId, env.AdminUserId);

            ReportMappingLineInput[] lines =
            [
                new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash", "النقد", AccountClass.Asset, false, null)
            ];
            ReportAccountMappingInput[] mappings =
            [
                new ReportAccountMappingInput(env.CashAccountId, "BS-CASH")
            ];

            // 1. Activate v1 (2026-01-01..open).
            var v1 = await ifrsService.CreateReportMappingVersionDraftAsync(
                actor,
                new CreateReportMappingVersionDraftCommand(
                    Guid.NewGuid(),
                    "IFRS-OVERLAP",
                    "Mapping v1",
                    "ربط 1",
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    new DateOnly(2026, 1, 1),
                    null,
                    lines,
                    mappings),
                ct);
            await ifrsService.ActivateReportMappingVersionAsync(
                actor,
                new ActivateReportMappingVersionCommand(v1.Id, env.FiscalYear1Id, Guid.NewGuid(), v1.RowVersion),
                ct);

            // 2. Draft v2 (2026-06-01..open) with SupersedePriorActiveVersion = false overlaps active v1 -> rejected!
            var v2 = await ifrsService.CreateReportMappingVersionDraftAsync(
                actor,
                new CreateReportMappingVersionDraftCommand(
                    Guid.NewGuid(),
                    "IFRS-OVERLAP",
                    "Mapping v2",
                    "ربط 2",
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    new DateOnly(2026, 6, 1),
                    null,
                    lines,
                    mappings),
                ct);

            var activeOverlapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.ActivateReportMappingVersionAsync(
                    actor,
                    new ActivateReportMappingVersionCommand(
                        v2.Id,
                        env.FiscalYear1Id,
                        Guid.NewGuid(),
                        v2.RowVersion,
                        SupersedePriorActiveVersion: false),
                    ct));
            Assert.Equal(EfIfrsReadinessStore.MappingDateOverlapErrorCode, activeOverlapEx.ErrorCode);

            // 3. Activate v2 with SupersedePriorActiveVersion = true -> v1 becomes Superseded (2026-01-01..2026-05-31).
            var v2Active = await ifrsService.ActivateReportMappingVersionAsync(
                actor,
                new ActivateReportMappingVersionCommand(
                    v2.Id,
                    env.FiscalYear1Id,
                    Guid.NewGuid(),
                    v2.RowVersion,
                    SupersedePriorActiveVersion: true),
                ct);
            Assert.Equal(ReportMappingVersionStatus.Active, v2Active.Status);

            // 4. Draft v3 (2026-03-01..2026-04-30) overlaps superseded v1 -> rejected with IFRS_MAPPING_DATE_OVERLAP!
            var v3 = await ifrsService.CreateReportMappingVersionDraftAsync(
                actor,
                new CreateReportMappingVersionDraftCommand(
                    Guid.NewGuid(),
                    "IFRS-OVERLAP",
                    "Mapping v3",
                    "ربط 3",
                    IfrsEntityReportingProfile.GeneralCommercialSme,
                    new DateOnly(2026, 3, 1),
                    new DateOnly(2026, 4, 30),
                    lines,
                    mappings),
                ct);

            var supersededOverlapEx = await Assert.ThrowsAsync<IfrsDomainException>(() =>
                ifrsService.ActivateReportMappingVersionAsync(
                    actor,
                    new ActivateReportMappingVersionCommand(
                        v3.Id,
                        env.FiscalYear1Id,
                        Guid.NewGuid(),
                        v3.RowVersion,
                        SupersedePriorActiveVersion: false),
                    ct));
            Assert.Equal(EfIfrsReadinessStore.MappingDateOverlapErrorCode, supersededOverlapEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnvironment(
        long CompanyId,
        long AdminUserId,
        long MakerUserId,
        long CheckerUserId,
        long FiscalYear1Id,
        long FiscalYear2Id,
        AccountingPeriod[] Year1Periods,
        long CashAccountId,
        long CapitalAccountId,
        long RetainedEarningsAccountId,
        long RevenueAccountId,
        long ExpenseAccountId,
        long ReversedExpenseAccountId);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "IFRS")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Companies.Add(company);
        await context.SaveChangesAsync(ct);

        context.CompanySettings.Add(new CompanySettings
        {
            CompanyId = company.Id,
            DefaultFiscalStartMonth = 1,
            DefaultFiscalStartDay = 1,
            RetentionYears = 5,
            AllowSoftClose = true,
            RequireReversalReason = true,
            TimeZoneId = "Asia/Amman",
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        });

        var admin = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-admin",
            DisplayName = "IFRS Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var maker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-maker",
            DisplayName = "IFRS Maker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "IFRS Checker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.AddRange(admin, maker, checker);
        await context.SaveChangesAsync(ct);

        var fy1 = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = true,
            CreatedAtUtc = now
        };
        var fy2 = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2027",
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = false,
            CreatedAtUtc = now
        };
        context.FiscalYears.AddRange(fy1, fy2);
        await context.SaveChangesAsync(ct);

        var fy1Periods = new[]
        {
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 1,
                Name = "2026-01",
                StartDate = new DateOnly(2026, 1, 1),
                EndDate = new DateOnly(2026, 1, 31),
                Status = (byte)AccountingPeriodStatus.Open
            },
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 2,
                Name = "2026-02",
                StartDate = new DateOnly(2026, 2, 1),
                EndDate = new DateOnly(2026, 2, 28),
                Status = (byte)AccountingPeriodStatus.Open
            },
            new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy1.Id,
                PeriodNo = 3,
                Name = "2026-Q2-Q4",
                StartDate = new DateOnly(2026, 3, 1),
                EndDate = new DateOnly(2026, 12, 31),
                Status = (byte)AccountingPeriodStatus.Open
            }
        };
        var fy2Period = new AccountingPeriod
        {
            CompanyId = company.Id,
            FiscalYearId = fy2.Id,
            PeriodNo = 1,
            Name = "2027-FY",
            StartDate = new DateOnly(2027, 1, 1),
            EndDate = new DateOnly(2027, 12, 31),
            Status = (byte)AccountingPeriodStatus.Open
        };
        context.AccountingPeriods.AddRange(fy1Periods);
        context.AccountingPeriods.Add(fy2Period);

        var cash = NewAccount(company.Id, "1010-CASH", "Cash", AccountClass.Asset, "D");
        var capital = NewAccount(company.Id, "3100-CAP", "Share Capital", AccountClass.Equity, "C");
        var retainedEarnings = NewAccount(company.Id, "3200-RE", "Retained Earnings", AccountClass.Equity, "C");
        var revenue = NewAccount(company.Id, "4100-REV", "Sales Revenue", AccountClass.Revenue, "C");
        var expense = NewAccount(company.Id, "5100-EXP", "Operating Expense", AccountClass.Expense, "D");
        var reversedExpense = NewAccount(company.Id, "5200-REVEXP", "Reversed Expense", AccountClass.Expense, "D");
        context.Accounts.AddRange(cash, capital, retainedEarnings, revenue, expense, reversedExpense);

        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            maker.Id,
            checker.Id,
            fy1.Id,
            fy2.Id,
            fy1Periods,
            cash.Id,
            capital.Id,
            retainedEarnings.Id,
            revenue.Id,
            expense.Id,
            reversedExpense.Id);
    }

    private static async Task<long> PostManualJournalAsync(
        JournalService journalService,
        long companyId,
        long userId,
        DateOnly postingDate,
        string description,
        IReadOnlyList<(long AccountId, decimal Debit, decimal Credit)> lines,
        CancellationToken ct)
    {
        var actor = new JournalActor(companyId, userId, FullIfrsPermissions, Guid.NewGuid(), DateTime.UtcNow);
        var draft = await journalService.CreateDraftAsync(
            actor,
            new CreateJournalDraftCommand(
                JournalType.General,
                postingDate,
                postingDate,
                null,
                description,
                lines.Select((l, idx) => new JournalLineCommand(idx + 1, l.AccountId, null, l.Debit, l.Credit, description, null)).ToArray()),
            ct);
        Assert.Equal(JournalOperationStatus.Success, draft.Status);

        var posted = await journalService.PostAsync(
            actor,
            draft.Value!.Id,
            Guid.NewGuid(),
            draft.Value.RowVersion,
            ct);
        Assert.Equal(JournalOperationStatus.Success, posted.Status);
        return draft.Value.Id;
    }

    private static async Task LockAllPeriodsAsync(
        PeriodCloseService closeService,
        PeriodCloseActor actor,
        IEnumerable<AccountingPeriod> periods,
        CancellationToken ct)
    {
        foreach (var period in periods.OrderBy(p => p.PeriodNo))
        {
            await closeService.HardClosePeriodAsync(
                actor,
                new HardClosePeriodCommand(period.Id, Guid.NewGuid(), $"Hard close period {period.PeriodNo}"),
                ct);
        }
    }

    private static IfrsReadinessService CreateIfrsService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new IfrsReadinessService(
            new EfIfrsReadinessStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
    }

    private static PeriodCloseService CreateCloseService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new PeriodCloseService(
            new EfPeriodCloseStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
    }

    private static JournalService CreateJournalService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new JournalService(
            new EfJournalStore(connectionString),
            new EfAccountStore(connectionString),
            new EfPartyStore(connectionString),
            new FiscalPeriodService(new EfFiscalPeriodStore(connectionString)),
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore));
    }

    private static IfrsReadinessActor IfrsActor(long companyId, long userId) =>
        new(userId, companyId, FullIfrsPermissions, "integration-test-host");

    private static PeriodCloseActor CloseActor(long companyId, long userId) =>
        new(userId, companyId, FullIfrsPermissions, "integration-test-host");

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        AccountClass accountClass,
        string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            RequiresParty = false,
            ControlAccountType = (byte)ControlAccountType.None,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertSqlError(
        string connectionString,
        string sql,
        long id,
        int expectedErrorNumber)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        command.Parameters.AddWithValue("@Id", id);

        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

    private static LedgerFlowDbContext CreateContext(string connectionString)
    {
        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static string RequiredTestConnectionString()
    {
        var value = Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION");
        return string.IsNullOrWhiteSpace(value)
            ? throw new InvalidOperationException(
                "LEDGERFLOW_TEST_CONNECTION is required for SQL Server integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString)
        {
            InitialCatalog = databaseName
        };
        return builder.ConnectionString;
    }

    private static void DropDatabase(string masterConnectionString, string databaseName)
    {
        SqlConnection.ClearAllPools();
        using var connection = new SqlConnection(masterConnectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            IF DB_ID(@DatabaseName) IS NOT NULL
            BEGIN
                DECLARE @QuotedDatabaseName nvarchar(258) = QUOTENAME(@DatabaseName);
                EXEC(N'ALTER DATABASE ' + @QuotedDatabaseName + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE;');
                EXEC(N'DROP DATABASE ' + @QuotedDatabaseName + N';');
            END;
            """,
            connection);
        command.Parameters.AddWithValue("@DatabaseName", databaseName);
        command.ExecuteNonQuery();
    }
}
