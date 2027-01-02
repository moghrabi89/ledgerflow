using LedgerFlow.Application.Budgeting;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Budgeting;
using LedgerFlow.Infrastructure.Closing;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class BudgetingMandatoryTests
{
    private static readonly IReadOnlySet<string> FullPermissions = new HashSet<string>(
        [
            PermissionKeys.BudgetingView,
            PermissionKeys.BudgetingManage,
            PermissionKeys.BudgetingApprove,
            PermissionKeys.BudgetingLock,
            PermissionKeys.ClosingView,
            PermissionKeys.ClosingManage,
            PermissionKeys.ClosingReopen,
            PermissionKeys.ClosingYearEnd,
            PermissionKeys.JournalView,
            PermissionKeys.JournalCreate,
            PermissionKeys.JournalEditDraft,
            PermissionKeys.JournalPost,
            PermissionKeys.ReportsView,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport,
            PermissionKeys.DimensionsView,
            PermissionKeys.DimensionsManage,
            PermissionKeys.WorkflowView,
            PermissionKeys.WorkflowSubmit,
            PermissionKeys.WorkflowDecide,
            PermissionKeys.WorkflowManagePolicies,
            PermissionKeys.WorkflowApproveSupervisor
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task BudgetVsActualReconcilesToTrialBalanceAcrossOpenClosedAndReversedYecYears()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetRecon_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var reportingService = CreateReportingService(connectionString);
            var budgetingService = CreateBudgetingService(connectionString);

            var budgetActor = BudgetActor(env.CompanyId, env.AdminUserId);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);

            var branchASlice = new BudgetDimensionSlice(env.BranchAId, null, null, null, null);
            var branchBSlice = new BudgetDimensionSlice(env.BranchBId, null, null, null, null);
            var branchADim = new DimensionAssignment(null, null, env.BranchAId, null, null);
            var branchBDim = new DimensionAssignment(null, null, env.BranchBId, null, null);

            // Create & approve Budget Version v1 (OriginalBudget) with annual allocations across 12 periods.
            // Revenue: Branch A = 24,000 (2,000/period), Branch B = 12,000 (1,000/period)
            // Operating Expense: Branch A = 12,000 (1,000/period), Branch B = 12,000 (1,000/period)
            var draft = await budgetingService.CreateVersionDraftAsync(
                budgetActor,
                new CreateBudgetVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    BudgetCode: "OP-2026",
                    NameEn: "FY2026 Operating Budget",
                    NameAr: "الموازنة التشغيلية 2026",
                    Kind: BudgetVersionKind.OriginalBudget,
                    WarningThresholdPercent: 85.00m,
                    ExceededThresholdPercent: 100.00m,
                    Notes: "Initial approved annual budget",
                    AnnualAllocations:
                    [
                        new AnnualBudgetAllocationInput(env.RevenueAccountId, branchASlice, 24000.000m, BudgetAllocationMethod.Even),
                        new AnnualBudgetAllocationInput(env.RevenueAccountId, branchBSlice, 12000.000m, BudgetAllocationMethod.Even),
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, branchASlice, 12000.000m, BudgetAllocationMethod.Even),
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, branchBSlice, 12000.000m, BudgetAllocationMethod.Even)
                    ]),
                ct);

            var approved = await budgetingService.ApproveVersionAsync(
                budgetActor,
                new ApproveBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: draft.Summary.Id,
                    ExpectedRowVersion: draft.Summary.RowVersion,
                    Reason: "Board approved FY2026 budget"),
                ct);

            Assert.Equal(BudgetVersionStatus.Approved, approved.Summary.Status);
            Assert.Equal(60000.000m, approved.Summary.TotalPlannedAmount);

            // Post balanced journals in Period 1 & Period 2:
            // 1. Capital injection (Unassigned): Dr Cash 50,000 / Cr Share Capital 50,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 5),
                "Share capital injection",
                [(env.CashAccountId, 50000.000m, 0m), (env.ShareCapitalAccountId, 0m, 50000.000m)],
                ct);

            // 2. Period 1 Branch A Revenue: 2,500 vs 2,000 budget -> Favorable (+500)
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 10),
                "Branch A January sales",
                [(env.CashAccountId, 2500.000m, 0m), (env.RevenueAccountId, 0m, 2500.000m)],
                ct,
                branchADim);

            // 3. Period 1 Branch A Expense: 1,200 vs 1,000 budget -> Unfavorable (-200), 120% -> Exceeded
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Branch A January opex",
                [(env.OperatingExpenseAccountId, 1200.000m, 0m), (env.CashAccountId, 0m, 1200.000m)],
                ct,
                branchADim);

            // 4. Period 1 Branch B Expense: 900 vs 1,000 budget -> Favorable (+100), 90% -> Warning
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 20),
                "Branch B January opex",
                [(env.OperatingExpenseAccountId, 900.000m, 0m), (env.CashAccountId, 0m, 900.000m)],
                ct,
                branchBDim);

            // 5. Period 2 Branch B Revenue: 800 vs 1,000 budget -> Unfavorable (-200)
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Branch B February sales",
                [(env.CashAccountId, 800.000m, 0m), (env.RevenueAccountId, 0m, 800.000m)],
                ct,
                branchBDim);

            // 6. Period 2 Branch A Expense: 600 vs 1,000 budget -> Favorable (+400), 60% -> WithinBudget
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 15),
                "Branch A February opex",
                [(env.OperatingExpenseAccountId, 600.000m, 0m), (env.CashAccountId, 0m, 600.000m)],
                ct,
                branchADim);

            // 7. Period 2 Unassigned (BranchId = NULL) Operating Expense: 450 (unbudgeted!)
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 20),
                "Corporate shared opex without branch tag",
                [(env.OperatingExpenseAccountId, 450.000m, 0m), (env.CashAccountId, 0m, 450.000m)],
                ct,
                dimensions: null);

            // === OPEN YEAR CHECK ===
            var openVariance = await budgetingService.GetBudgetVarianceReportAsync(
                budgetActor,
                new BudgetVarianceQuery(BudgetVersionId: approved.Summary.Id, IncludeUnbudgeted: true),
                ct);

            Assert.True(openVariance.IsReconciled);
            Assert.Equal(0.000m, openVariance.ReconciliationDifference);
            Assert.Equal(
                openVariance.TotalGlActuals,
                openVariance.TotalBudgetedActuals + openVariance.TotalUnbudgetedActuals);

            // Revenue polarity: Actual - Budget
            var p1RevA = openVariance.Lines.Single(l =>
                l.AccountId == env.RevenueAccountId && l.PeriodNo == 1 && l.Dimensions.BranchId == env.BranchAId);
            Assert.Equal(2000.000m, p1RevA.BudgetAmount);
            Assert.Equal(2500.000m, p1RevA.ActualAmount);
            Assert.Equal(500.000m, p1RevA.FavorableVariance);
            Assert.Equal(VarianceFavorability.Favorable, p1RevA.Favorability);
            Assert.Equal(BudgetThresholdSeverity.WithinBudget, p1RevA.ThresholdSeverity);

            var p2RevB = openVariance.Lines.Single(l =>
                l.AccountId == env.RevenueAccountId && l.PeriodNo == 2 && l.Dimensions.BranchId == env.BranchBId);
            Assert.Equal(1000.000m, p2RevB.BudgetAmount);
            Assert.Equal(800.000m, p2RevB.ActualAmount);
            Assert.Equal(-200.000m, p2RevB.FavorableVariance);
            Assert.Equal(VarianceFavorability.Unfavorable, p2RevB.Favorability);
            Assert.Equal(BudgetThresholdSeverity.WithinBudget, p2RevB.ThresholdSeverity);

            // Expense polarity: Budget - Actual + Thresholds (Exceeded / Warning / WithinBudget)
            var p1ExpA = openVariance.Lines.Single(l =>
                l.AccountId == env.OperatingExpenseAccountId && l.PeriodNo == 1 && l.Dimensions.BranchId == env.BranchAId);
            Assert.Equal(1000.000m, p1ExpA.BudgetAmount);
            Assert.Equal(1200.000m, p1ExpA.ActualAmount);
            Assert.Equal(-200.000m, p1ExpA.FavorableVariance);
            Assert.Equal(VarianceFavorability.Unfavorable, p1ExpA.Favorability);
            Assert.Equal(120.00m, p1ExpA.UtilizationPercent);
            Assert.Equal(BudgetThresholdSeverity.Exceeded, p1ExpA.ThresholdSeverity);

            var p1ExpB = openVariance.Lines.Single(l =>
                l.AccountId == env.OperatingExpenseAccountId && l.PeriodNo == 1 && l.Dimensions.BranchId == env.BranchBId);
            Assert.Equal(1000.000m, p1ExpB.BudgetAmount);
            Assert.Equal(900.000m, p1ExpB.ActualAmount);
            Assert.Equal(100.000m, p1ExpB.FavorableVariance);
            Assert.Equal(VarianceFavorability.Favorable, p1ExpB.Favorability);
            Assert.Equal(90.00m, p1ExpB.UtilizationPercent);
            Assert.Equal(BudgetThresholdSeverity.Warning, p1ExpB.ThresholdSeverity);

            var p2ExpA = openVariance.Lines.Single(l =>
                l.AccountId == env.OperatingExpenseAccountId && l.PeriodNo == 2 && l.Dimensions.BranchId == env.BranchAId);
            Assert.Equal(1000.000m, p2ExpA.BudgetAmount);
            Assert.Equal(600.000m, p2ExpA.ActualAmount);
            Assert.Equal(400.000m, p2ExpA.FavorableVariance);
            Assert.Equal(VarianceFavorability.Favorable, p2ExpA.Favorability);
            Assert.Equal(60.00m, p2ExpA.UtilizationPercent);
            Assert.Equal(BudgetThresholdSeverity.WithinBudget, p2ExpA.ThresholdSeverity);

            // BranchId = NULL (Unassigned) Operating Expense actual appears explicitly as unbudgeted & unassigned.
            var p2ExpUnassigned = openVariance.Lines.Single(l =>
                l.AccountId == env.OperatingExpenseAccountId && l.PeriodNo == 2 && l.Dimensions.IsUnassigned);
            Assert.Equal(0.000m, p2ExpUnassigned.BudgetAmount);
            Assert.Equal(450.000m, p2ExpUnassigned.ActualAmount);
            Assert.True(p2ExpUnassigned.IsUnbudgetedActual);
            Assert.True(p2ExpUnassigned.IsUnassignedDimension);
            Assert.Null(p2ExpUnassigned.UtilizationPercent);
            Assert.Equal(BudgetThresholdSeverity.Unbudgeted, p2ExpUnassigned.ThresholdSeverity);

            // Reconcile Revenue & Expense actuals identically against LedgerReportingService.TrialBalanceAsync.
            var tbResult = await reportingService.TrialBalanceAsync(
                new ReportActor(env.CompanyId, FullPermissions),
                new TrialBalanceQuery(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(ReportOperationStatus.Success, tbResult.Status);
            var tbByAccount = tbResult.Value!.Rows.ToDictionary(r => r.AccountId);

            var tbRevenue = tbByAccount[env.RevenueAccountId].ClosingCredit - tbByAccount[env.RevenueAccountId].ClosingDebit;
            var tbExpense = tbByAccount[env.OperatingExpenseAccountId].ClosingDebit - tbByAccount[env.OperatingExpenseAccountId].ClosingCredit;
            var openRevenueActual = openVariance.Lines.Where(l => l.AccountId == env.RevenueAccountId).Sum(l => l.ActualAmount);
            var openExpenseActual = openVariance.Lines.Where(l => l.AccountId == env.OperatingExpenseAccountId).Sum(l => l.ActualAmount);

            Assert.Equal(3300.000m, tbRevenue);
            Assert.Equal(3150.000m, tbExpense);
            Assert.Equal(tbRevenue, openRevenueActual);
            Assert.Equal(tbExpense, openExpenseActual);

            // === CLOSED YEAR CHECK (YEC 19 MUST BE EXCLUDED) ===
            await LockAllPeriodsAsync(closeService, closeActor, env.Periods, ct);
            var yecRun = await closeService.ExecuteYearEndCloseAsync(
                closeActor,
                new ExecuteYearEndCloseCommand(
                    env.FiscalYearId,
                    env.RetainedEarningsAccountId,
                    Guid.NewGuid(),
                    "Close FY2026"),
                ct);
            Assert.Equal(YearEndCloseStatus.Completed, yecRun.Status);

            var closedVariance = await budgetingService.GetBudgetVarianceReportAsync(
                budgetActor,
                new BudgetVarianceQuery(BudgetVersionId: approved.Summary.Id, IncludeUnbudgeted: true),
                ct);

            Assert.True(closedVariance.IsReconciled);
            Assert.Equal(0.000m, closedVariance.ReconciliationDifference);
            Assert.Equal(openRevenueActual, closedVariance.Lines.Where(l => l.AccountId == env.RevenueAccountId).Sum(l => l.ActualAmount));
            Assert.Equal(openExpenseActual, closedVariance.Lines.Where(l => l.AccountId == env.OperatingExpenseAccountId).Sum(l => l.ActualAmount));
            Assert.Equal(openVariance.TotalBudgetedActuals, closedVariance.TotalBudgetedActuals);
            Assert.Equal(openVariance.TotalUnbudgetedActuals, closedVariance.TotalUnbudgetedActuals);
            Assert.Equal(openVariance.TotalGlActuals, closedVariance.TotalGlActuals);

            // === REVERSED YEC CHECK (RX(YEC) MUST BE EXCLUDED -> EXACTLY 1x, NOT 2x!) ===
            var reversedYecRun = await closeService.ReverseYearEndCloseAsync(
                closeActor,
                new ReverseYearEndCloseCommand(
                    yecRun.Id,
                    Guid.NewGuid(),
                    "Reverse FY2026 year-end close for audit adjustment"),
                ct);
            Assert.Equal(YearEndCloseStatus.Reversed, reversedYecRun.Status);

            var reversedYecVariance = await budgetingService.GetBudgetVarianceReportAsync(
                budgetActor,
                new BudgetVarianceQuery(BudgetVersionId: approved.Summary.Id, IncludeUnbudgeted: true),
                ct);

            Assert.True(reversedYecVariance.IsReconciled);
            Assert.Equal(0.000m, reversedYecVariance.ReconciliationDifference);
            Assert.Equal(openRevenueActual, reversedYecVariance.Lines.Where(l => l.AccountId == env.RevenueAccountId).Sum(l => l.ActualAmount));
            Assert.Equal(openExpenseActual, reversedYecVariance.Lines.Where(l => l.AccountId == env.OperatingExpenseAccountId).Sum(l => l.ActualAmount));
            Assert.Equal(openVariance.TotalBudgetedActuals, reversedYecVariance.TotalBudgetedActuals);
            Assert.Equal(openVariance.TotalUnbudgetedActuals, reversedYecVariance.TotalUnbudgetedActuals);
            Assert.Equal(openVariance.TotalGlActuals, reversedYecVariance.TotalGlActuals);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ApprovedBudgetRevisionsAdjustEffectiveBudgetWithoutMutatingBaseline()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetRev_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var budgetingService = CreateBudgetingService(connectionString);
            var actor = BudgetActor(env.CompanyId, env.AdminUserId);
            var branchASlice = new BudgetDimensionSlice(env.BranchAId, null, null, null, null);

            // 1. Create & approve Budget Version v1: 12,000.000 JOD even across 12 periods (1,000/period).
            var draft = await budgetingService.CreateVersionDraftAsync(
                actor,
                new CreateBudgetVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    BudgetCode: "OPEX-2026",
                    NameEn: "FY2026 OPEX Budget",
                    NameAr: "موازنة المصاريف التشغيلية 2026",
                    Kind: BudgetVersionKind.OriginalBudget,
                    AnnualAllocations:
                    [
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, branchASlice, 12000.000m, BudgetAllocationMethod.Even)
                    ]),
                ct);

            var approved = await budgetingService.ApproveVersionAsync(
                actor,
                new ApproveBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: draft.Summary.Id,
                    ExpectedRowVersion: draft.Summary.RowVersion),
                ct);

            Assert.Equal(BudgetVersionStatus.Approved, approved.Summary.Status);

            // 2. Verify SQL trigger 51034 blocks direct INSERT/UPDATE/DELETE on baseline BudgetLine rows.
            var baselineLineId = approved.Lines[0].Id;
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BudgetLine] SET [PlannedAmount] = 9999.0000 WHERE [Id] = @Id;",
                baselineLineId,
                51034);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BudgetLine] WHERE [Id] = @Id;",
                baselineLineId,
                51034);
            AssertSqlError(
                connectionString,
                $"""
                 INSERT INTO [acct].[BudgetLine]
                     ([CompanyId], [BudgetVersionId], [AccountId], [AccountingPeriodId], [DimensionKey], [PlannedAmount])
                 VALUES
                     ({env.CompanyId}, @Id, {env.RevenueAccountId}, {env.Periods[0].Id}, 'B:0|D:0|C:0|P:0|R:0', 500.0000);
                 """,
                approved.Summary.Id,
                51034);

            // 3. Create & approve a zero-sum Transfer revision moving 500.000 JOD from Period 2 to Period 1.
            var transferDraft = await budgetingService.CreateRevisionDraftAsync(
                actor,
                new CreateBudgetRevisionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: approved.Summary.Id,
                    Kind: BudgetRevisionKind.Transfer,
                    Reason: "Front-load Q1 campaign spend from Feb to Jan",
                    Lines:
                    [
                        new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[0].Id, branchASlice, +500.000m),
                        new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[1].Id, branchASlice, -500.000m)
                    ]),
                ct);

            Assert.Equal(0.000m, transferDraft.NetDeltaAmount);

            var approvedTransfer = await budgetingService.ApproveRevisionAsync(
                actor,
                new ApproveBudgetRevisionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetRevisionId: transferDraft.Id,
                    ExpectedRowVersion: transferDraft.RowVersion),
                ct);

            Assert.Equal(BudgetRevisionStatus.Approved, approvedTransfer.Status);
            Assert.Equal(0.000m, approvedTransfer.NetDeltaAmount);

            // Verify effective budget reflects transfer while original BudgetLine baseline stays unchanged.
            var detailAfterTransfer = await budgetingService.GetVersionDetailAsync(actor, approved.Summary.Id, ct);
            Assert.NotNull(detailAfterTransfer);
            Assert.Equal(12000.000m, detailAfterTransfer.Summary.TotalPlannedAmount);
            Assert.Equal(12000.000m, detailAfterTransfer.Summary.EffectiveTotalAmount);

            var p1AfterTransfer = detailAfterTransfer.Lines.Single(l => l.PeriodNo == 1);
            var p2AfterTransfer = detailAfterTransfer.Lines.Single(l => l.PeriodNo == 2);
            Assert.Equal(1000.000m, p1AfterTransfer.PlannedAmount);
            Assert.Equal(500.000m, p1AfterTransfer.ApprovedRevisionDelta);
            Assert.Equal(1500.000m, p1AfterTransfer.EffectiveAmount);
            Assert.Equal(1000.000m, p2AfterTransfer.PlannedAmount);
            Assert.Equal(-500.000m, p2AfterTransfer.ApprovedRevisionDelta);
            Assert.Equal(500.000m, p2AfterTransfer.EffectiveAmount);

            // 4. Attempt a non-balanced Transfer (NetDeltaAmount != 0.000) -> rejected with BUDGET_TRANSFER_NOT_BALANCED.
            var unbalancedEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
                budgetingService.CreateRevisionDraftAsync(
                    actor,
                    new CreateBudgetRevisionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        BudgetVersionId: approved.Summary.Id,
                        Kind: BudgetRevisionKind.Transfer,
                        Reason: "Invalid unbalanced transfer",
                        Lines:
                        [
                            new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[0].Id, branchASlice, +500.000m),
                            new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[1].Id, branchASlice, -300.000m)
                        ]),
                    ct));
            Assert.Equal(BudgetingRules.TransferNotBalancedErrorCode, unbalancedEx.ErrorCode);

            // 5. Create & approve a Supplementary revision adding 1,000.000 JOD to Period 3.
            var suppDraft = await budgetingService.CreateRevisionDraftAsync(
                actor,
                new CreateBudgetRevisionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: approved.Summary.Id,
                    Kind: BudgetRevisionKind.Supplementary,
                    Reason: "Approved Q1 supplementary budget allocation",
                    Lines:
                    [
                        new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[2].Id, branchASlice, +1000.000m)
                    ]),
                ct);

            var approvedSupp = await budgetingService.ApproveRevisionAsync(
                actor,
                new ApproveBudgetRevisionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetRevisionId: suppDraft.Id,
                    ExpectedRowVersion: suppDraft.RowVersion),
                ct);

            Assert.Equal(BudgetRevisionStatus.Approved, approvedSupp.Status);
            Assert.Equal(1000.000m, approvedSupp.NetDeltaAmount);

            var detailAfterSupp = await budgetingService.GetVersionDetailAsync(actor, approved.Summary.Id, ct);
            Assert.NotNull(detailAfterSupp);
            Assert.Equal(12000.000m, detailAfterSupp.Summary.TotalPlannedAmount);
            Assert.Equal(13000.000m, detailAfterSupp.Summary.EffectiveTotalAmount);
            var p3AfterSupp = detailAfterSupp.Lines.Single(l => l.PeriodNo == 3);
            Assert.Equal(1000.000m, p3AfterSupp.PlannedAmount);
            Assert.Equal(1000.000m, p3AfterSupp.ApprovedRevisionDelta);
            Assert.Equal(2000.000m, p3AfterSupp.EffectiveAmount);

            // Verify triggers 51035 & 51036 protect approved BudgetRevision & BudgetRevisionLine rows.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BudgetRevision] SET [Reason] = N'Tampered' WHERE [Id] = @Id;",
                approvedSupp.Id,
                51035);

            var approvedRevLineId = approvedSupp.Lines[0].Id;
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[BudgetRevisionLine] SET [DeltaAmount] = 9999.0000 WHERE [Id] = @Id;",
                approvedRevLineId,
                51036);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BudgetRevisionLine] WHERE [Id] = @Id;",
                approvedRevLineId,
                51036);
            AssertSqlError(
                connectionString,
                $"""
                 INSERT INTO [acct].[BudgetRevisionLine]
                     ([CompanyId], [BudgetRevisionId], [AccountId], [AccountingPeriodId], [DimensionKey], [PreviousAmount], [DeltaAmount], [NewAmount])
                 VALUES
                     ({env.CompanyId}, @Id, {env.OperatingExpenseAccountId}, {env.Periods[3].Id}, 'B:0|D:0|C:0|P:0|R:0', 0.0000, 100.0000, 100.0000);
                 """,
                approvedSupp.Id,
                51036);

            // Seed a childless approved revision to verify SQL DELETE hits trigger 51035 directly.
            long childlessApprovedRevId;
            await using (var seedCtx = CreateContext(connectionString))
            {
                var childlessRev = new BudgetRevisionRecord
                {
                    CompanyId = env.CompanyId,
                    BudgetVersionId = approved.Summary.Id,
                    RevisionNo = 99,
                    Kind = (byte)BudgetRevisionKind.Supplementary,
                    Status = (byte)BudgetRevisionStatus.Approved,
                    NetDeltaAmount = 100.0000m,
                    Reason = "Delete trigger guard",
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    ApprovedByUserId = env.AdminUserId,
                    ApprovedAtUtc = DateTimeOffset.UtcNow
                };
                seedCtx.BudgetRevisions.Add(childlessRev);
                await seedCtx.SaveChangesAsync(ct);
                childlessApprovedRevId = childlessRev.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[BudgetRevision] WHERE [Id] = @Id;",
                childlessApprovedRevId,
                51035);

            // 6. Lock Budget Version (Approved -> Locked) -> further revisions rejected!
            var locked = await budgetingService.LockVersionAsync(
                actor,
                new LockBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: approved.Summary.Id,
                    ExpectedRowVersion: detailAfterSupp.Summary.RowVersion,
                    Reason: "Lock FY2026 budget"),
                ct);
            Assert.Equal(BudgetVersionStatus.Locked, locked.Summary.Status);

            var lockedRevEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
                budgetingService.CreateRevisionDraftAsync(
                    actor,
                    new CreateBudgetRevisionDraftCommand(
                        CommandId: Guid.NewGuid(),
                        BudgetVersionId: approved.Summary.Id,
                        Kind: BudgetRevisionKind.Supplementary,
                        Reason: "Should fail on locked budget",
                        Lines:
                        [
                            new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[3].Id, branchASlice, +250.000m)
                        ]),
                    ct));
            Assert.Equal(EfBudgetingStore.InvalidStateErrorCode, lockedRevEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task RollingForecastCombinesClosedActualsWithRemainingBudgetedPeriods()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetForecast_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var budgetingService = CreateBudgetingService(connectionString);

            var budgetActor = BudgetActor(env.CompanyId, env.AdminUserId);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);
            var branchASlice = new BudgetDimensionSlice(env.BranchAId, null, null, null, null);
            var branchADim = new DimensionAssignment(null, null, env.BranchAId, null, null);

            // Create & approve budget: 12,000.000 JOD even across 12 periods (1,000/period) on Operating Expense, Branch A.
            var draft = await budgetingService.CreateVersionDraftAsync(
                budgetActor,
                new CreateBudgetVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    BudgetCode: "FCST-2026",
                    NameEn: "FY2026 Rolling Forecast Baseline",
                    NameAr: "خط أساس التوقعات المتجددة 2026",
                    Kind: BudgetVersionKind.OriginalBudget,
                    AnnualAllocations:
                    [
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, branchASlice, 12000.000m, BudgetAllocationMethod.Even)
                    ]),
                ct);

            var approved = await budgetingService.ApproveVersionAsync(
                budgetActor,
                new ApproveBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: draft.Summary.Id,
                    ExpectedRowVersion: draft.Summary.RowVersion),
                ct);

            // Post actuals in Period 1 (1,350) and Period 2 (850).
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 18),
                "Period 1 Branch A actual opex",
                [(env.OperatingExpenseAccountId, 1350.000m, 0m), (env.CashAccountId, 0m, 1350.000m)],
                ct,
                branchADim);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 12),
                "Period 2 Branch A actual opex",
                [(env.OperatingExpenseAccountId, 850.000m, 0m), (env.CashAccountId, 0m, 850.000m)],
                ct,
                branchADim);

            // Hard-close Period 1 (Open -> Locked); leave Periods 2-12 Open.
            await closeService.HardClosePeriodAsync(
                closeActor,
                new HardClosePeriodCommand(env.Periods[0].Id, Guid.NewGuid(), "Hard close Period 1"),
                ct);

            // Run rolling forecast (auto-detecting ClosedThroughPeriodNo from locked Period 1).
            var forecast = await budgetingService.GetRollingForecastReportAsync(
                budgetActor,
                new RollingForecastQuery(
                    BudgetVersionId: approved.Summary.Id,
                    AccountId: env.OperatingExpenseAccountId,
                    BranchId: env.BranchAId),
                ct);

            Assert.Equal(1, forecast.ClosedThroughPeriodNo);
            Assert.Equal(12, forecast.Lines.Count);

            var period1Line = forecast.Lines.Single(l => l.PeriodNo == 1);
            Assert.True(period1Line.UsesActual);
            Assert.Equal(1000.000m, period1Line.BudgetAmount);
            Assert.Equal(1350.000m, period1Line.ActualAmount);
            Assert.Equal(1350.000m, period1Line.ForecastAmount);
            Assert.Equal(350.000m, period1Line.VarianceToBudget);

            foreach (var openLine in forecast.Lines.Where(l => l.PeriodNo >= 2))
            {
                Assert.False(openLine.UsesActual);
                Assert.Equal(1000.000m, openLine.BudgetAmount);
                Assert.Equal(openLine.BudgetAmount, openLine.ForecastAmount);
                Assert.Equal(0.000m, openLine.VarianceToBudget);
            }

            var period2Line = forecast.Lines.Single(l => l.PeriodNo == 2);
            Assert.Equal(850.000m, period2Line.ActualAmount);
            Assert.Equal(1000.000m, period2Line.ForecastAmount);

            Assert.Equal(12000.000m, forecast.TotalBudget);
            Assert.Equal(1350.000m, forecast.TotalActualToDate);
            Assert.Equal(11000.000m, forecast.TotalRemainingForecast);
            Assert.Equal(12350.000m, forecast.TotalFullYearForecast);
            Assert.Equal(forecast.TotalActualToDate + forecast.TotalRemainingForecast, forecast.TotalFullYearForecast);
            Assert.Equal(350.000m, forecast.TotalVarianceToBudget);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task BudgetWorkflowApprovalIdempotencyAndAuditTrailAreEnforced()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetWf_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var workflowStore = new EfWorkflowStore(connectionString);
            var workflowAdmin = new WorkflowAdministrationService(workflowStore);
            var workflowRuntime = new WorkflowService(workflowStore);
            var budgetingStore = new EfBudgetingStore(connectionString);
            var budgetingService = new BudgetingService(budgetingStore, new WorkflowApprovalGate(workflowStore));

            var adminActor = BudgetActor(env.CompanyId, env.AdminUserId);
            var makerActor = BudgetActor(env.CompanyId, env.MakerUserId);
            var branchASlice = new BudgetDimensionSlice(env.BranchAId, null, null, null, null);
            var now = DateTime.UtcNow;

            // 1. Configure active "budget-version-approve" workflow policy.
            var policyResult = await workflowAdmin.CreatePolicyAsync(
                new WorkflowActor(env.CompanyId, env.AdminUserId, FullPermissions, Guid.NewGuid(), now),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        BudgetingService.VersionApproveWorkflowPolicyKey,
                        BudgetingService.VersionApproveWorkflowSubjectType,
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
            Assert.Equal(WorkflowAdministrationOperationStatus.Success, policyResult.Status);

            // 2. Create draft budget version & replay with same CommandId -> identical result, zero duplicates.
            var createCmd = new CreateBudgetVersionDraftCommand(
                CommandId: Guid.NewGuid(),
                FiscalYearId: env.FiscalYearId,
                BudgetCode: "WF-2026",
                NameEn: "Workflow Governed Budget",
                NameAr: "موازنة محكومة بسير العمل",
                Kind: BudgetVersionKind.OriginalBudget,
                AnnualAllocations:
                [
                    new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, branchASlice, 12000.000m, BudgetAllocationMethod.Even)
                ]);

            var draft1 = await budgetingService.CreateVersionDraftAsync(makerActor, createCmd, ct);
            var draft2 = await budgetingService.CreateVersionDraftAsync(makerActor, createCmd, ct);

            Assert.Equal(draft1.Summary.Id, draft2.Summary.Id);
            Assert.Equal(draft1.Summary.VersionNumber, draft2.Summary.VersionNumber);

            await using (var countCtx = CreateContext(connectionString))
            {
                var versionCount = await countCtx.BudgetVersions
                    .CountAsync(v => v.CompanyId == env.CompanyId && v.BudgetCode == "WF-2026", ct);
                Assert.Equal(1, versionCount);
            }

            // 3. Approving without workflow fails!
            var blockedEx = await Assert.ThrowsAsync<BudgetingDomainException>(() =>
                budgetingService.ApproveVersionAsync(
                    adminActor,
                    new ApproveBudgetVersionCommand(
                        CommandId: Guid.NewGuid(),
                        BudgetVersionId: draft1.Summary.Id,
                        ExpectedRowVersion: draft1.Summary.RowVersion),
                    ct));
            Assert.Equal(BudgetingService.WorkflowApprovalRequiredErrorCode, blockedEx.ErrorCode);

            // 4. Submit & approve via WorkflowService bound to RowVersion + ContentSha256.
            var wfContext = await budgetingStore.GetVersionApprovalWorkflowContextAsync(
                env.CompanyId,
                draft1.Summary.Id,
                ct);
            Assert.NotNull(wfContext);
            Assert.Equal(64, wfContext.ContentSha256.Length);
            var binding = BudgetingService.BuildVersionApprovalWorkflowBinding(wfContext);

            var submitResult = await workflowRuntime.SubmitAsync(
                new WorkflowActor(env.CompanyId, env.MakerUserId, FullPermissions, Guid.NewGuid(), now),
                new SubmitWorkflowCommand(
                    BudgetingService.VersionApproveWorkflowPolicyKey,
                    BudgetingService.VersionApproveWorkflowSubjectType,
                    draft1.Summary.Id,
                    Amount: 12000.000m,
                    PayloadVersion: binding.PayloadVersion,
                    PayloadHash: binding.PayloadHash),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, submitResult.Status);
            var workflow = submitResult.Workflow!;

            var decideResult = await workflowRuntime.DecideAsync(
                new WorkflowActor(env.CompanyId, env.CheckerUserId, FullPermissions, Guid.NewGuid(), now.AddMinutes(1)),
                workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    workflow.PayloadVersion,
                    workflow.PayloadHash,
                    workflow.RowVersion,
                    "Approved FY2026 operating budget"),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, decideResult.Status);
            Assert.Equal(WorkflowState.Approved, decideResult.Workflow?.State);

            // 5. Approve Budget Version & replay ApproveVersionAsync with same CommandId -> identical result!
            var approveCmd = new ApproveBudgetVersionCommand(
                CommandId: Guid.NewGuid(),
                BudgetVersionId: draft1.Summary.Id,
                ExpectedRowVersion: draft1.Summary.RowVersion,
                Reason: "Workflow-approved budget activation");

            var approved1 = await budgetingService.ApproveVersionAsync(adminActor, approveCmd, ct);
            var approved2 = await budgetingService.ApproveVersionAsync(adminActor, approveCmd, ct);

            Assert.Equal(BudgetVersionStatus.Approved, approved1.Summary.Status);
            Assert.Equal(workflow.Id, approved1.Summary.WorkflowApprovalRequestId);
            Assert.Equal(wfContext.ContentSha256, approved1.Summary.ContentSha256);
            Assert.Equal(approved1.Summary.Id, approved2.Summary.Id);
            Assert.Equal(approved1.Summary.ContentSha256, approved2.Summary.ContentSha256);
            Assert.Equal(approved1.Summary.WorkflowApprovalRequestId, approved2.Summary.WorkflowApprovalRequestId);

            // 6. Create & approve a revision, then lock the budget version to produce full audit trail.
            var revDraft = await budgetingService.CreateRevisionDraftAsync(
                makerActor,
                new CreateBudgetRevisionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: approved1.Summary.Id,
                    Kind: BudgetRevisionKind.Supplementary,
                    Reason: "Mid-year supplement",
                    Lines:
                    [
                        new BudgetRevisionLineDraftInput(env.OperatingExpenseAccountId, env.Periods[0].Id, branchASlice, +500.000m)
                    ]),
                ct);

            var revApproved = await budgetingService.ApproveRevisionAsync(
                adminActor,
                new ApproveBudgetRevisionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetRevisionId: revDraft.Id,
                    ExpectedRowVersion: revDraft.RowVersion),
                ct);
            Assert.Equal(BudgetRevisionStatus.Approved, revApproved.Status);

            var locked = await budgetingService.LockVersionAsync(
                adminActor,
                new LockBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: approved1.Summary.Id,
                    ExpectedRowVersion: approved1.Summary.RowVersion,
                    Reason: "Lock budget after Q1"),
                ct);
            Assert.Equal(BudgetVersionStatus.Locked, locked.Summary.Status);

            // 7. Verify all 5 AuditEvent rows are persisted with proper attribution.
            await using (var auditCtx = CreateContext(connectionString))
            {
                var events = await auditCtx.AuditEvents
                    .AsNoTracking()
                    .Where(e => e.CompanyId == env.CompanyId)
                    .ToArrayAsync(ct);

                var createdEvent = Assert.Single(events, e =>
                    e.EventType == "BUDGET_VERSION_CREATED" && e.EntityId == approved1.Summary.Id);
                Assert.Equal(env.MakerUserId, createdEvent.UserId);

                var approvedEvent = Assert.Single(events, e =>
                    e.EventType == "BUDGET_VERSION_APPROVED" && e.EntityId == approved1.Summary.Id);
                Assert.Equal(env.AdminUserId, approvedEvent.UserId);

                var lockedEvent = Assert.Single(events, e =>
                    e.EventType == "BUDGET_VERSION_LOCKED" && e.EntityId == approved1.Summary.Id);
                Assert.Equal(env.AdminUserId, lockedEvent.UserId);

                var revCreatedEvent = Assert.Single(events, e =>
                    e.EventType == "BUDGET_REVISION_CREATED" && e.EntityId == revApproved.Id);
                Assert.Equal(env.MakerUserId, revCreatedEvent.UserId);

                var revApprovedEvent = Assert.Single(events, e =>
                    e.EventType == "BUDGET_REVISION_APPROVED" && e.EntityId == revApproved.Id);
                Assert.Equal(env.AdminUserId, revApprovedEvent.UserId);
            }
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
        long FiscalYearId,
        AccountingPeriod[] Periods,
        long CashAccountId,
        long ShareCapitalAccountId,
        long RetainedEarningsAccountId,
        long RevenueAccountId,
        long OperatingExpenseAccountId,
        long BranchAId,
        long BranchBId);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "BUDGET")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
            NameAr = "شركة اختبار الموازنة",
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
            DisplayName = "Budget Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var maker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-maker",
            DisplayName = "Budget Maker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "Budget Checker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.AddRange(admin, maker, checker);
        await context.SaveChangesAsync(ct);

        var fy = new FiscalYear
        {
            CompanyId = company.Id,
            Code = "FY2026",
            StartDate = new DateOnly(2026, 1, 1),
            EndDate = new DateOnly(2026, 12, 31),
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = true,
            CreatedAtUtc = now
        };
        context.FiscalYears.Add(fy);
        await context.SaveChangesAsync(ct);

        var periods = Enumerable.Range(1, 12)
            .Select(month => new AccountingPeriod
            {
                CompanyId = company.Id,
                FiscalYearId = fy.Id,
                PeriodNo = (byte)month,
                Name = $"2026-{month:00}",
                StartDate = new DateOnly(2026, month, 1),
                EndDate = new DateOnly(2026, month, DateTime.DaysInMonth(2026, month)),
                Status = (byte)AccountingPeriodStatus.Open
            })
            .ToArray();
        context.AccountingPeriods.AddRange(periods);

        var cash = NewAccount(company.Id, "1010-CASH", "Cash on Hand", AccountClass.Asset, "D", isCashAccount: true);
        var shareCapital = NewAccount(company.Id, "3100-CAP", "Share Capital", AccountClass.Equity, "C");
        var retainedEarnings = NewAccount(company.Id, "3200-RE", "Retained Earnings", AccountClass.Equity, "C");
        var revenue = NewAccount(company.Id, "4100-REV", "Sales Revenue", AccountClass.Revenue, "C");
        var operatingExpense = NewAccount(company.Id, "5100-EXP", "Operating Expense", AccountClass.Expense, "D");
        context.Accounts.AddRange(cash, shareCapital, retainedEarnings, revenue, operatingExpense);

        var branchA = new Branch
        {
            CompanyId = company.Id,
            Code = "BR-A",
            NameEn = "Branch A",
            NameAr = "الفرع أ",
            EffectiveFrom = new DateOnly(2026, 1, 1),
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now
        };
        var branchB = new Branch
        {
            CompanyId = company.Id,
            Code = "BR-B",
            NameEn = "Branch B",
            NameAr = "الفرع ب",
            EffectiveFrom = new DateOnly(2026, 1, 1),
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now
        };
        context.Branches.AddRange(branchA, branchB);

        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            maker.Id,
            checker.Id,
            fy.Id,
            periods,
            cash.Id,
            shareCapital.Id,
            retainedEarnings.Id,
            revenue.Id,
            operatingExpense.Id,
            branchA.Id,
            branchB.Id);
    }

    private static async Task<long> PostManualJournalAsync(
        JournalService journalService,
        long companyId,
        long userId,
        DateOnly postingDate,
        string description,
        IReadOnlyList<(long AccountId, decimal Debit, decimal Credit)> lines,
        CancellationToken ct,
        DimensionAssignment? dimensions = null)
    {
        var actor = new JournalActor(companyId, userId, FullPermissions, Guid.NewGuid(), DateTime.UtcNow);
        var draft = await journalService.CreateDraftAsync(
            actor,
            new CreateJournalDraftCommand(
                JournalType.General,
                postingDate,
                postingDate,
                null,
                description,
                lines.Select((l, idx) => new JournalLineCommand(idx + 1, l.AccountId, null, l.Debit, l.Credit, description, null, dimensions)).ToArray()),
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

    private static BudgetingService CreateBudgetingService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new BudgetingService(
            new EfBudgetingStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
    }

    private static PeriodCloseService CreateCloseService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new PeriodCloseService(
            new EfPeriodCloseStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
    }

    private static LedgerReportingService CreateReportingService(string connectionString) =>
        new(new EfPostedJournalReadStore(connectionString));

    private static JournalService CreateJournalService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        var accountStore = new EfAccountStore(connectionString);
        return new JournalService(
            new EfJournalStore(connectionString),
            accountStore,
            new EfPartyStore(connectionString),
            new FiscalPeriodService(new EfFiscalPeriodStore(connectionString)),
            new WorkflowService(workflowStore),
            new WorkflowApprovalGate(workflowStore),
            new OrganizationalDimensionService(
                new EfOrganizationalDimensionStore(connectionString),
                accountStore));
    }

    private static BudgetingActor BudgetActor(long companyId, long userId) =>
        new(userId, companyId, FullPermissions, "integration-test-host");

    private static PeriodCloseActor CloseActor(long companyId, long userId) =>
        new(userId, companyId, FullPermissions, "integration-test-host");

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        AccountClass accountClass,
        string normalBalance,
        bool isCashAccount = false) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsCashAccount = isCashAccount,
            IsBankAccount = false,
            RequiresParty = false,
            ControlAccountType = (byte)ControlAccountType.None,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    [Fact]
    public async Task ApprovingNextFiscalYearBudgetWithSameCodeDoesNotSupersedePriorYearBudget()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetFyScope_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            long fiscalYear2027Id;

            await using (var context = CreateContext(connectionString))
            {
                var fy2027 = new FiscalYear
                {
                    CompanyId = env.CompanyId,
                    Code = "FY2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 12, 31),
                    Status = (byte)FiscalYearStatus.Open,
                    IsCurrent = false,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fy2027);
                await context.SaveChangesAsync(ct);
                fiscalYear2027Id = fy2027.Id;

                for (var month = 1; month <= 12; month++)
                {
                    var start = new DateOnly(2027, month, 1);
                    context.AccountingPeriods.Add(new AccountingPeriod
                    {
                        CompanyId = env.CompanyId,
                        FiscalYearId = fiscalYear2027Id,
                        PeriodNo = (short)month,
                        Name = $"2027-{month:D2}",
                        StartDate = start,
                        EndDate = start.AddMonths(1).AddDays(-1),
                        Status = (byte)AccountingPeriodStatus.Open
                    });
                }

                await context.SaveChangesAsync(ct);
            }

            var budgetingService = CreateBudgetingService(connectionString);
            var budgetActor = BudgetActor(env.CompanyId, env.AdminUserId);

            var draft2026 = await budgetingService.CreateVersionDraftAsync(
                budgetActor,
                new CreateBudgetVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    BudgetCode: "OPEX",
                    NameEn: "FY2026 Operating Budget",
                    NameAr: "موازنة 2026",
                    Kind: BudgetVersionKind.OriginalBudget,
                    WarningThresholdPercent: 85.00m,
                    ExceededThresholdPercent: 100.00m,
                    Notes: "FY2026",
                    AnnualAllocations:
                    [
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, BudgetDimensionSlice.Unassigned, 12000.000m, BudgetAllocationMethod.Even)
                    ]),
                ct);

            var approved2026 = await budgetingService.ApproveVersionAsync(
                budgetActor,
                new ApproveBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: draft2026.Summary.Id,
                    ExpectedRowVersion: draft2026.Summary.RowVersion,
                    Reason: "Approve FY2026"),
                ct);
            Assert.Equal(BudgetVersionStatus.Approved, approved2026.Summary.Status);

            var draft2027 = await budgetingService.CreateVersionDraftAsync(
                budgetActor,
                new CreateBudgetVersionDraftCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: fiscalYear2027Id,
                    BudgetCode: "OPEX",
                    NameEn: "FY2027 Operating Budget",
                    NameAr: "موازنة 2027",
                    Kind: BudgetVersionKind.OriginalBudget,
                    WarningThresholdPercent: 85.00m,
                    ExceededThresholdPercent: 100.00m,
                    Notes: "FY2027",
                    AnnualAllocations:
                    [
                        new AnnualBudgetAllocationInput(env.OperatingExpenseAccountId, BudgetDimensionSlice.Unassigned, 24000.000m, BudgetAllocationMethod.Even)
                    ]),
                ct);

            var approved2027 = await budgetingService.ApproveVersionAsync(
                budgetActor,
                new ApproveBudgetVersionCommand(
                    CommandId: Guid.NewGuid(),
                    BudgetVersionId: draft2027.Summary.Id,
                    ExpectedRowVersion: draft2027.Summary.RowVersion,
                    Reason: "Approve FY2027"),
                ct);
            Assert.Equal(BudgetVersionStatus.Approved, approved2027.Summary.Status);

            var reloaded2026 = await budgetingService.GetVersionDetailAsync(budgetActor, approved2026.Summary.Id, ct);
            Assert.NotNull(reloaded2026);
            Assert.Equal(BudgetVersionStatus.Approved, reloaded2026.Summary.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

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
