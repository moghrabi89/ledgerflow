using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.Analytics;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class AnalyticsMandatoryTests
{
    private static readonly IReadOnlySet<string> FullAnalyticsPermissions = new HashSet<string>(
        [
            PermissionKeys.AnalyticsView,
            PermissionKeys.AnalyticsManage,
            PermissionKeys.AnalyticsExport,
            PermissionKeys.ReportsView,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task ScorecardComputesAllElevenKpisWithExactFormulasAndZeroDriftGlReconciliation()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaScore_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 3, 31, 16, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);
            var printService = CreatePrintModelService(connectionString, service, clock);

            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;

                // JV-1 (2026-01-02): Capitalization & financing (Total Dr = Cr = 100,000.000)
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-ANA-0001",
                    postingDate: new DateOnly(2026, 1, 2),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Initial capitalization and financing",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 30_000.000m, 0m, null, null),
                        (env.InventoryAccountId, 20_000.000m, 0m, null, null),
                        (env.FixedAssetAccountId, 50_000.000m, 0m, null, null),
                        (env.PayablesAccountId, 0m, 15_000.000m, null, null),
                        (env.LongTermDebtAccountId, 0m, 25_000.000m, null, null),
                        (env.ShareCapitalAccountId, 0m, 60_000.000m, null, null)
                    ],
                    ct: ct);

                // JV-2 (2026-02-15): Sales & COGS (Total Dr = Cr = 90,000.000)
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 1,
                    journalNo: "JV-ANA-0002",
                    postingDate: new DateOnly(2026, 2, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Q1 sales and cost of goods sold",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.ReceivablesAccountId, 40_000.000m, 0m, null, null),
                        (env.CashAccountId, 20_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 60_000.000m, null, null),
                        (env.CogsAccountId, 30_000.000m, 0m, null, null),
                        (env.InventoryAccountId, 0m, 10_000.000m, null, null),
                        (env.PayablesAccountId, 0m, 20_000.000m, null, null)
                    ],
                    ct: ct);

                // JV-3 (2026-03-20): Operating expenses (Total Dr = Cr = 12,000.000)
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 2,
                    journalNo: "JV-ANA-0003",
                    postingDate: new DateOnly(2026, 3, 20),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Q1 operating expenses",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.OpExAccountId, 12_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 7_000.000m, null, null),
                        (env.PayablesAccountId, 0m, 5_000.000m, null, null)
                    ],
                    ct: ct);

                // Seed Draft BudgetVersion, add BudgetLines, then approve (respects BudgetLine immutability trigger)
                var budgetVersion = new BudgetVersionRecord
                {
                    CompanyId = env.CompanyId,
                    FiscalYearId = env.FiscalYearId,
                    BudgetCode = "BUD-FY2026-OPS",
                    NameEn = "FY2026 Operating Budget",
                    NameAr = "الموازنة التشغيلية 2026",
                    Kind = (byte)BudgetVersionKind.OriginalBudget,
                    VersionNumber = 1,
                    Status = (byte)BudgetVersionStatus.Draft,
                    TotalPlannedAmount = 15_000.000m,
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = clock.GetUtcNow()
                };
                ctx.BudgetVersions.Add(budgetVersion);
                await ctx.SaveChangesAsync(ct);

                ctx.BudgetLines.AddRange(
                    new BudgetLineRecord
                    {
                        CompanyId = env.CompanyId,
                        BudgetVersionId = budgetVersion.Id,
                        AccountId = env.OpExAccountId,
                        AccountingPeriodId = env.Periods[0].Id,
                        DimensionKey = "NONE",
                        PlannedAmount = 5_000.000m
                    },
                    new BudgetLineRecord
                    {
                        CompanyId = env.CompanyId,
                        BudgetVersionId = budgetVersion.Id,
                        AccountId = env.OpExAccountId,
                        AccountingPeriodId = env.Periods[1].Id,
                        DimensionKey = "NONE",
                        PlannedAmount = 5_000.000m
                    },
                    new BudgetLineRecord
                    {
                        CompanyId = env.CompanyId,
                        BudgetVersionId = budgetVersion.Id,
                        AccountId = env.OpExAccountId,
                        AccountingPeriodId = env.Periods[2].Id,
                        DimensionKey = "NONE",
                        PlannedAmount = 5_000.000m
                    });
                await ctx.SaveChangesAsync(ct);

                budgetVersion.Status = (byte)BudgetVersionStatus.Approved;
                budgetVersion.ApprovedByUserId = env.CheckerUserId;
                budgetVersion.ApprovedAtUtc = clock.GetUtcNow();
                await ctx.SaveChangesAsync(ct);
            }

            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var asOfDate = new DateOnly(2026, 3, 31);
            var result = await service.GetKpiScorecardAsync(
                actor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: asOfDate),
                ct);

            Assert.Equal(AnalyticsOperationStatus.Success, result.Status);
            var scorecard = Assert.IsType<AnalyticsKpiScorecardSnapshot>(result.Value);

            // Non-statutory classification & disclaimers
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, scorecard.IndicatorClassification);
            Assert.False(string.IsNullOrWhiteSpace(scorecard.DisclaimerEn));
            Assert.False(string.IsNullOrWhiteSpace(scorecard.DisclaimerAr));
            Assert.Equal(11, scorecard.Kpis.Count);
            Assert.All(scorecard.Kpis, k => Assert.Equal("OperationalIndicator", k.IndicatorClassification));

            // Verify PrintModel non-statutory flag
            var printActor = PrintActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());
            var printResult = await printService.ExecutiveScorecardAsync(
                printActor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: asOfDate),
                ct);
            Assert.Equal(AnalyticsPrintOperationStatus.Success, printResult.Status);
            Assert.NotNull(printResult.Value);
            Assert.False(printResult.Value.Context.IsStatutoryStatement);
            Assert.Equal("OperationalIndicator", printResult.Value.Context.IndicatorClassification);

            // Verify inputs & zero-drift GL reconciliation
            var inputs = scorecard.Inputs;
            Assert.Equal(93_000.000m, inputs.CurrentAssets);
            Assert.Equal(10_000.000m, inputs.Inventory);
            Assert.Equal(143_000.000m, inputs.TotalAssets);
            Assert.Equal(40_000.000m, inputs.CurrentLiabilities);
            Assert.Equal(65_000.000m, inputs.TotalLiabilities);
            Assert.Equal(78_000.000m, inputs.TotalEquity);
            Assert.Equal(60_000.000m, inputs.Revenue);
            Assert.Equal(30_000.000m, inputs.CostOfGoodsSold);
            Assert.Equal(12_000.000m, inputs.OperatingExpenses);
            Assert.Equal(18_000.000m, inputs.NetIncome);
            Assert.Equal(40_000.000m, inputs.EndingReceivables);
            Assert.Equal(40_000.000m, inputs.EndingPayables);
            Assert.Equal(10_000.000m, inputs.AverageInventory);
            Assert.Equal(90, inputs.PeriodDays);
            Assert.Equal(15_000.000m, inputs.BudgetTotal);
            Assert.Equal(12_000.000m, inputs.BudgetActualTotal);

            // Accounting identity & direct GL reconciliation (zero unexplained difference)
            Assert.Equal(0.000m, inputs.TotalAssets - (inputs.TotalLiabilities + inputs.TotalEquity));
            await using (var verifyCtx = CreateContext(connectionString))
            {
                var glTotals = await (
                    from line in verifyCtx.JournalEntryLines.AsNoTracking()
                    join entry in verifyCtx.JournalEntries.AsNoTracking()
                        on new { line.CompanyId, Id = line.JournalEntryId } equals new { entry.CompanyId, entry.Id }
                    join account in verifyCtx.Accounts.AsNoTracking()
                        on new { line.CompanyId, Id = line.AccountId } equals new { account.CompanyId, account.Id }
                    where line.CompanyId == env.CompanyId &&
                          entry.Status == (byte)JournalStatus.Posted &&
                          entry.PostingDate <= asOfDate
                    group line by account.AccountClass into g
                    select new
                    {
                        AccountClass = (AccountClass)g.Key,
                        NetDr = g.Sum(x => x.Debit - x.Credit),
                        NetCr = g.Sum(x => x.Credit - x.Debit)
                    })
                    .ToDictionaryAsync(x => x.AccountClass, ct);

                Assert.Equal(0.000m, inputs.TotalAssets - glTotals[AccountClass.Asset].NetDr);
                Assert.Equal(0.000m, inputs.TotalLiabilities - glTotals[AccountClass.Liability].NetCr);
                Assert.Equal(0.000m, inputs.Revenue - glTotals[AccountClass.Revenue].NetCr);
                Assert.Equal(0.000m, (inputs.CostOfGoodsSold + inputs.OperatingExpenses) - glTotals[AccountClass.Expense].NetDr);
            }

            // Exact mathematical verification of all 11 KPIs
            var byCode = scorecard.Kpis.ToDictionary(k => k.KpiCode, StringComparer.Ordinal);
            Assert.Equal(2.32m, byCode[AnalyticsKpiCodes.CurrentRatio].Value);           // 93,000 / 40,000 = 2.325 -> 2.32 (ToEven)
            Assert.Equal(2.08m, byCode[AnalyticsKpiCodes.QuickRatio].Value);             // (93,000 - 10,000) / 40,000 = 2.075 -> 2.08 (ToEven)
            Assert.Equal(53_000.000m, byCode[AnalyticsKpiCodes.WorkingCapital].Value);   // 93,000 - 40,000 = 53,000.000 (3dp)
            Assert.Equal(50.00m, byCode[AnalyticsKpiCodes.GrossMarginPct].Value);        // (60,000 - 30,000) / 60,000 * 100
            Assert.Equal(30.00m, byCode[AnalyticsKpiCodes.NetProfitMarginPct].Value);    // 18,000 / 60,000 * 100
            Assert.Equal(12.59m, byCode[AnalyticsKpiCodes.ReturnOnAssetsPct].Value);     // 18,000 / 143,000 * 100 = 12.5874 -> 12.59
            Assert.Equal(0.83m, byCode[AnalyticsKpiCodes.DebtToEquity].Value);           // 65,000 / 78,000 = 0.8333 -> 0.83
            Assert.Equal(60.00m, byCode[AnalyticsKpiCodes.DsoDays].Value);               // (40,000 / 60,000) * 90
            Assert.Equal(120.00m, byCode[AnalyticsKpiCodes.DpoDays].Value);              // (40,000 / 30,000) * 90
            Assert.Equal(3.00m, byCode[AnalyticsKpiCodes.InventoryTurnover].Value);      // 30,000 / 10,000
            Assert.Equal(80.00m, byCode[AnalyticsKpiCodes.BudgetUtilizationPct].Value);  // (12,000 / 15,000) * 100
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task MultiPeriodTrendExcludesBothYearEndCloseAndReversalOfYecWhileBalanceSheetRemainsAccurate()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaYec_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 31, 23, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);

            long yecJournalId;

            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;

                // Balance sheet capitalization
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-YEC-BS",
                    postingDate: new DateOnly(2026, 1, 1),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Opening capitalization",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 50_000.000m, 0m, null, null),
                        (env.PayablesAccountId, 0m, 10_000.000m, null, null),
                        (env.ShareCapitalAccountId, 0m, 40_000.000m, null, null)
                    ],
                    ct: ct);

                // Period 1 P&L: Revenue 25,000, COGS 10,000, OpEx 5,000 -> NetIncome 10,000
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-YEC-P01",
                    postingDate: new DateOnly(2026, 1, 20),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "January trading",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 25_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 25_000.000m, null, null),
                        (env.CogsAccountId, 10_000.000m, 0m, null, null),
                        (env.OpExAccountId, 5_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 15_000.000m, null, null)
                    ],
                    ct: ct);

                // Period 12 P&L: Revenue 15,000, COGS 6,000, OpEx 3,000 -> NetIncome 6,000
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 11,
                    journalNo: "JV-YEC-P12",
                    postingDate: new DateOnly(2026, 12, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "December trading",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 15_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 15_000.000m, null, null),
                        (env.CogsAccountId, 6_000.000m, 0m, null, null),
                        (env.OpExAccountId, 3_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 9_000.000m, null, null)
                    ],
                    ct: ct);

                // YearEndClose (19) journal closing full-year P&L (40k Rev, 16k COGS, 8k OpEx -> 16k Retained Earnings)
                yecJournalId = await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 11,
                    journalNo: "YEC-2026-0001",
                    postingDate: new DateOnly(2026, 12, 31),
                    journalType: JournalType.YearEndClose,
                    status: JournalStatus.Posted,
                    description: "Year-end closing entry",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.RevenueAccountId, 40_000.000m, 0m, null, null),
                        (env.CogsAccountId, 0m, 16_000.000m, null, null),
                        (env.OpExAccountId, 0m, 8_000.000m, null, null),
                        (env.RetainedEarningsAccountId, 0m, 16_000.000m, null, null)
                    ],
                    ct: ct);
            }

            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // 1. After YEC alone: Period 12 and FY totals must NOT be zeroed out.
            var trendAfterYec = await service.GetMultiPeriodTrendAsync(
                actor,
                new AnalyticsTrendQuery(env.FiscalYearId),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, trendAfterYec.Status);
            Assert.NotNull(trendAfterYec.Value);
            Assert.Equal(40_000.000m, trendAfterYec.Value.TotalRevenue);
            Assert.Equal(16_000.000m, trendAfterYec.Value.TotalCostOfGoodsSold);
            Assert.Equal(8_000.000m, trendAfterYec.Value.TotalOperatingExpenses);
            Assert.Equal(16_000.000m, trendAfterYec.Value.TotalNetIncome);
            Assert.Equal(15_000.000m, trendAfterYec.Value.Periods.Single(p => p.PeriodNo == 12).Revenue);

            // 2. Now post RX(YEC): JournalType.Reversal (5) with ReversalOfJournalEntryId == yecJournalId
            await using (var ctx = CreateContext(connectionString))
            {
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 11,
                    journalNo: "RX-YEC-2026-0001",
                    postingDate: new DateOnly(2026, 12, 31),
                    journalType: JournalType.Reversal,
                    status: JournalStatus.Posted,
                    description: "Reversal of year-end closing entry",
                    occurredAtUtc: clock.GetUtcNow().UtcDateTime,
                    lines:
                    [
                        (env.RevenueAccountId, 0m, 40_000.000m, null, null),
                        (env.CogsAccountId, 16_000.000m, 0m, null, null),
                        (env.OpExAccountId, 8_000.000m, 0m, null, null),
                        (env.RetainedEarningsAccountId, 16_000.000m, 0m, null, null)
                    ],
                    ct: ct,
                    reversalOfJournalEntryId: yecJournalId);
            }

            // Trend MUST exclude BOTH YEC and RX(YEC): no zeroing-out AND no 2x double-counting!
            var trendAfterRxYec = await service.GetMultiPeriodTrendAsync(
                actor,
                new AnalyticsTrendQuery(env.FiscalYearId),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, trendAfterRxYec.Status);
            var trend = Assert.IsType<AnalyticsMultiPeriodTrendSnapshot>(trendAfterRxYec.Value);
            Assert.Equal(40_000.000m, trend.TotalRevenue);
            Assert.Equal(16_000.000m, trend.TotalCostOfGoodsSold);
            Assert.Equal(8_000.000m, trend.TotalOperatingExpenses);
            Assert.Equal(16_000.000m, trend.TotalNetIncome);
            Assert.Equal(25_000.000m, trend.Periods.Single(p => p.PeriodNo == 1).Revenue);
            Assert.Equal(15_000.000m, trend.Periods.Single(p => p.PeriodNo == 12).Revenue);

            // Point-in-time Balance Sheet KPIs remain accurate (Cash = 50k + 10k + 6k = 66k, AP = 10k, Equity = 40k + 16k = 56k)
            var scorecardResult = await service.GetKpiScorecardAsync(
                actor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, scorecardResult.Status);
            var sc = Assert.IsType<AnalyticsKpiScorecardSnapshot>(scorecardResult.Value);
            Assert.Equal(40_000.000m, sc.Inputs.Revenue);
            Assert.Equal(16_000.000m, sc.Inputs.NetIncome);
            Assert.Equal(66_000.000m, sc.Inputs.TotalAssets);
            Assert.Equal(10_000.000m, sc.Inputs.TotalLiabilities);
            Assert.Equal(56_000.000m, sc.Inputs.TotalEquity);
            Assert.Equal(0.000m, sc.Inputs.TotalAssets - (sc.Inputs.TotalLiabilities + sc.Inputs.TotalEquity));

            var byCode = sc.Kpis.ToDictionary(k => k.KpiCode, StringComparer.Ordinal);
            Assert.Equal(6.60m, byCode[AnalyticsKpiCodes.CurrentRatio].Value);           // 66,000 / 10,000
            Assert.Equal(56_000.000m, byCode[AnalyticsKpiCodes.WorkingCapital].Value);   // 66,000 - 10,000
            Assert.Equal(0.18m, byCode[AnalyticsKpiCodes.DebtToEquity].Value);           // 10,000 / 56,000 = 0.1785 -> 0.18
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DimensionalBreakdownGroupsByExplicitDimensionTypeWithoutSwapAndIncludesUnassignedRow()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaDim_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 30, 12, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);

            long branchAmmanId;
            long branchAqabaId;
            long ccOpsId;
            long ccSalesId;

            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                var effectiveFrom = new DateOnly(2026, 1, 1);

                var branchAmman = new Branch
                {
                    CompanyId = env.CompanyId,
                    Code = "BR-AMM",
                    NameEn = "Amman Branch",
                    NameAr = "فرع عمان",
                    EffectiveFrom = effectiveFrom,
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = nowUtc
                };
                var branchAqaba = new Branch
                {
                    CompanyId = env.CompanyId,
                    Code = "BR-AQB",
                    NameEn = "Aqaba Branch",
                    NameAr = "فرع العقبة",
                    EffectiveFrom = effectiveFrom,
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = nowUtc
                };
                var ccOps = new CostCenter
                {
                    CompanyId = env.CompanyId,
                    Code = "CC-OPS",
                    NameEn = "Operations Center",
                    NameAr = "مركز العمليات",
                    EffectiveFrom = effectiveFrom,
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = nowUtc
                };
                var ccSales = new CostCenter
                {
                    CompanyId = env.CompanyId,
                    Code = "CC-SAL",
                    NameEn = "Sales Center",
                    NameAr = "مركز المبيعات",
                    EffectiveFrom = effectiveFrom,
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = nowUtc
                };

                ctx.Branches.AddRange(branchAmman, branchAqaba);
                ctx.CostCenters.AddRange(ccOps, ccSales);
                await ctx.SaveChangesAsync(ct);

                branchAmmanId = branchAmman.Id;
                branchAqabaId = branchAqaba.Id;
                ccOpsId = ccOps.Id;
                ccSalesId = ccSales.Id;

                // Journal 1: Revenue 10,000 tagged Branch=BR-AMM, CostCenter=CC-SAL
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 1,
                    journalNo: "JV-DIM-0001",
                    postingDate: new DateOnly(2026, 2, 10),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Amman sales",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 10_000.000m, 0m, branchAmmanId, ccSalesId),
                        (env.RevenueAccountId, 0m, 10_000.000m, branchAmmanId, ccSalesId)
                    ],
                    ct: ct);

                // Journal 2: Revenue 6,000 tagged Branch=BR-AQB, CostCenter=CC-OPS
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 2,
                    journalNo: "JV-DIM-0002",
                    postingDate: new DateOnly(2026, 3, 12),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Aqaba operations revenue",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 6_000.000m, 0m, branchAqabaId, ccOpsId),
                        (env.RevenueAccountId, 0m, 6_000.000m, branchAqabaId, ccOpsId)
                    ],
                    ct: ct);

                // Journal 3: Expense 4,000 tagged Branch=BR-AMM, CostCenter=CC-OPS
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 3,
                    journalNo: "JV-DIM-0003",
                    postingDate: new DateOnly(2026, 4, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Amman operations expense",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.OpExAccountId, 4_000.000m, 0m, branchAmmanId, ccOpsId),
                        (env.CashAccountId, 0m, 4_000.000m, branchAmmanId, ccOpsId)
                    ],
                    ct: ct);

                // Journal 4: Unassigned Revenue 4,000 and Expense 2,000 (no Branch, no CostCenter)
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 4,
                    journalNo: "JV-DIM-0004",
                    postingDate: new DateOnly(2026, 5, 20),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Unassigned corporate activity",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 4_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 4_000.000m, null, null),
                        (env.OpExAccountId, 2_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 2_000.000m, null, null)
                    ],
                    ct: ct);
            }

            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // Breakdown by Branch
            var branchResult = await service.GetDimensionalBreakdownAsync(
                actor,
                new AnalyticsDimensionalBreakdownQuery(OrganizationalDimensionType.Branch, env.FiscalYearId),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, branchResult.Status);
            var branchSnap = Assert.IsType<AnalyticsDimensionalBreakdownSnapshot>(branchResult.Value);
            Assert.True(branchSnap.IsDimensionalSubset);
            Assert.Equal(OrganizationalDimensionType.Branch, branchSnap.DimensionType);
            Assert.Equal(20_000.000m, branchSnap.TotalRevenue);
            Assert.Equal(6_000.000m, branchSnap.TotalExpenses);
            Assert.Equal(14_000.000m, branchSnap.TotalNetContribution);
            Assert.Equal(3, branchSnap.Slices.Count);

            var ammSlice = Assert.Single(branchSnap.Slices, s => s.DimensionCode == "BR-AMM");
            Assert.Equal(branchAmmanId, ammSlice.DimensionId);
            Assert.False(ammSlice.IsUnassigned);
            Assert.Equal(10_000.000m, ammSlice.Revenue);
            Assert.Equal(4_000.000m, ammSlice.Expenses);
            Assert.Equal(6_000.000m, ammSlice.NetContribution);
            Assert.Equal(50.00m, ammSlice.ShareOfRevenuePct);

            var aqbSlice = Assert.Single(branchSnap.Slices, s => s.DimensionCode == "BR-AQB");
            Assert.Equal(branchAqabaId, aqbSlice.DimensionId);
            Assert.Equal(6_000.000m, aqbSlice.Revenue);
            Assert.Equal(0.000m, aqbSlice.Expenses);

            var branchUnassigned = Assert.Single(branchSnap.Slices, s => s.IsUnassigned);
            Assert.Null(branchUnassigned.DimensionId);
            Assert.Equal("UNASSIGNED", branchUnassigned.DimensionCode);
            Assert.Equal(4_000.000m, branchUnassigned.Revenue);
            Assert.Equal(2_000.000m, branchUnassigned.Expenses);
            Assert.Equal(branchSnap.TotalRevenue, branchSnap.Slices.Sum(s => s.Revenue));
            Assert.Equal(branchSnap.TotalExpenses, branchSnap.Slices.Sum(s => s.Expenses));

            // Breakdown by CostCenter (distinct totals prove no Branch/CostCenter column swap)
            var ccResult = await service.GetDimensionalBreakdownAsync(
                actor,
                new AnalyticsDimensionalBreakdownQuery(OrganizationalDimensionType.CostCenter, env.FiscalYearId),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, ccResult.Status);
            var ccSnap = Assert.IsType<AnalyticsDimensionalBreakdownSnapshot>(ccResult.Value);
            Assert.True(ccSnap.IsDimensionalSubset);
            Assert.Equal(OrganizationalDimensionType.CostCenter, ccSnap.DimensionType);
            Assert.Equal(3, ccSnap.Slices.Count);

            var opsSlice = Assert.Single(ccSnap.Slices, s => s.DimensionCode == "CC-OPS");
            Assert.Equal(ccOpsId, opsSlice.DimensionId);
            Assert.Equal(6_000.000m, opsSlice.Revenue);
            Assert.Equal(4_000.000m, opsSlice.Expenses);
            Assert.Equal(2_000.000m, opsSlice.NetContribution);

            var salesSlice = Assert.Single(ccSnap.Slices, s => s.DimensionCode == "CC-SAL");
            Assert.Equal(ccSalesId, salesSlice.DimensionId);
            Assert.Equal(10_000.000m, salesSlice.Revenue);
            Assert.Equal(0.000m, salesSlice.Expenses);

            var ccUnassigned = Assert.Single(ccSnap.Slices, s => s.IsUnassigned);
            Assert.Equal("UNASSIGNED", ccUnassigned.DimensionCode);
            Assert.Equal(4_000.000m, ccUnassigned.Revenue);
            Assert.Equal(2_000.000m, ccUnassigned.Expenses);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ZeroDenominatorGuardsAndKpiTargetAlertingLifecycleEnforceConcurrencyAndTrigger51046()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaTarget_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 4, 30, 10, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);
            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // 1. Empty / zero-revenue company: all ratio KPIs must return null (NotComputable) without throwing.
            var emptyResult = await service.GetKpiScorecardAsync(
                actor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: new DateOnly(2026, 4, 30)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, emptyResult.Status);
            var emptyScorecard = Assert.IsType<AnalyticsKpiScorecardSnapshot>(emptyResult.Value);
            Assert.Equal(10, emptyScorecard.NotComputableCount);
            Assert.Equal(1, emptyScorecard.HealthyCount);

            foreach (var kpi in emptyScorecard.Kpis)
            {
                if (kpi.KpiCode == AnalyticsKpiCodes.WorkingCapital)
                {
                    Assert.Equal(0.000m, kpi.Value);
                    Assert.Equal(AnalyticsKpiAlertStatus.Healthy, kpi.AlertStatus);
                }
                else
                {
                    Assert.Null(kpi.Value);
                    Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, kpi.AlertStatus);
                }
            }

            // 2. Seed balanced journals producing GrossMargin=50%, CurrentRatio=1.20x, DebtToEquity=1.50x
            // Cash=12,000 + FixedAsset=13,000 = TotalAssets=25,000
            // AP=10,000 + LongTermDebt=5,000 = TotalLiabilities=15,000
            // ShareCapital=5,000 + NetIncome=5,000 (Rev=10,000, COGS=5,000) = TotalEquity=10,000
            // CurrentRatio = 12,000 / 10,000 = 1.20x; DebtToEquity = 15,000 / 10,000 = 1.50x; GrossMargin = 50.00%
            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-TGT-0001",
                    postingDate: new DateOnly(2026, 1, 10),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Capitalization for target evaluation",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 7_000.000m, 0m, null, null),
                        (env.FixedAssetAccountId, 13_000.000m, 0m, null, null),
                        (env.PayablesAccountId, 0m, 10_000.000m, null, null),
                        (env.LongTermDebtAccountId, 0m, 5_000.000m, null, null),
                        (env.ShareCapitalAccountId, 0m, 5_000.000m, null, null)
                    ],
                    ct: ct);

                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 1,
                    journalNo: "JV-TGT-0002",
                    postingDate: new DateOnly(2026, 2, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Sales and COGS for target evaluation",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 10_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 10_000.000m, null, null),
                        (env.CogsAccountId, 5_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 5_000.000m, null, null)
                    ],
                    ct: ct);
            }

            // 3. Upsert KPI targets to exercise Healthy, Warning, and Critical evaluations.
            var healthyTarget = await service.UpsertKpiTargetAsync(
                actor,
                new UpsertAnalyticsKpiTargetCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    KpiCode: AnalyticsKpiCodes.GrossMarginPct,
                    Direction: AnalyticsKpiDirection.HigherIsBetter,
                    TargetValue: 45.00m,
                    WarningThreshold: 40.00m,
                    CriticalThreshold: 30.00m,
                    Notes: "Gross margin floor"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, healthyTarget.Status);

            var warningTarget = await service.UpsertKpiTargetAsync(
                actor,
                new UpsertAnalyticsKpiTargetCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    KpiCode: AnalyticsKpiCodes.CurrentRatio,
                    Direction: AnalyticsKpiDirection.HigherIsBetter,
                    TargetValue: 2.00m,
                    WarningThreshold: 1.50m,
                    CriticalThreshold: 1.00m,
                    Notes: "Liquidity floor"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, warningTarget.Status);

            var criticalTarget = await service.UpsertKpiTargetAsync(
                actor,
                new UpsertAnalyticsKpiTargetCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    KpiCode: AnalyticsKpiCodes.DebtToEquity,
                    Direction: AnalyticsKpiDirection.LowerIsBetter,
                    TargetValue: 0.50m,
                    WarningThreshold: 1.00m,
                    CriticalThreshold: 1.25m,
                    Notes: "Leverage ceiling"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, criticalTarget.Status);
            var originalRowVersion = criticalTarget.Value!.RowVersion;

            var evaluatedResult = await service.GetKpiScorecardAsync(
                actor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: new DateOnly(2026, 4, 30)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, evaluatedResult.Status);
            var evaluated = Assert.IsType<AnalyticsKpiScorecardSnapshot>(evaluatedResult.Value);
            var evalByCode = evaluated.Kpis.ToDictionary(k => k.KpiCode, StringComparer.Ordinal);
            Assert.Equal(AnalyticsKpiAlertStatus.Healthy, evalByCode[AnalyticsKpiCodes.GrossMarginPct].AlertStatus);
            Assert.Equal(AnalyticsKpiAlertStatus.Warning, evalByCode[AnalyticsKpiCodes.CurrentRatio].AlertStatus);
            Assert.Equal(AnalyticsKpiAlertStatus.Critical, evalByCode[AnalyticsKpiCodes.DebtToEquity].AlertStatus);
            Assert.Equal(1, evaluated.WarningCount);
            Assert.Equal(1, evaluated.CriticalCount);

            // 4. Update target (advances RowVersion), then verify stale RowVersion is rejected on archive.
            var updatedTarget = await service.UpsertKpiTargetAsync(
                actor,
                new UpsertAnalyticsKpiTargetCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    KpiCode: AnalyticsKpiCodes.DebtToEquity,
                    Direction: AnalyticsKpiDirection.LowerIsBetter,
                    TargetValue: 0.60m,
                    WarningThreshold: 1.10m,
                    CriticalThreshold: 1.30m,
                    Notes: "Revised leverage ceiling"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, updatedTarget.Status);
            Assert.Equal(criticalTarget.Value.Id, updatedTarget.Value!.Id);

            var staleArchive = await service.ArchiveKpiTargetAsync(
                actor,
                updatedTarget.Value.Id,
                new ArchiveAnalyticsKpiTargetCommand(originalRowVersion, "Stale archive attempt"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, staleArchive.Status);

            var archived = await service.ArchiveKpiTargetAsync(
                actor,
                updatedTarget.Value.Id,
                new ArchiveAnalyticsKpiTargetCommand(updatedTarget.Value.RowVersion, "Superseded by board review"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, archived.Status);
            Assert.Equal(AnalyticsKpiTargetStatus.Archived, archived.Value!.Status);

            // 5. SQL trigger 51046 blocks direct UPDATE of archived target and DELETE of any target.
            AssertSqlError(
                connectionString,
                "UPDATE acct.AnalyticsKpiTarget SET Notes = N'tampered' WHERE Id = @Id;",
                archived.Value.Id,
                expectedErrorNumber: 51046);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.AnalyticsKpiTarget WHERE Id = @Id;",
                archived.Value.Id,
                expectedErrorNumber: 51046);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SavedReportsEnforceAllowlistedFiltersAndTrigger51047WhileCsvExportsPreventFormulaInjectionAndPiiLeakage()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaCsv_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 5, 31, 14, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);
            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            const string employeeFullName = "Tariq Al-Mansour PII Check";
            const string employeeNationalIdMasked = "987***4321";
            const string employeeIbanMasked = "JO94CBJO****9988";

            await using (var ctx = CreateContext(connectionString))
            {
                var nowUtc = clock.GetUtcNow().UtcDateTime;

                // Set Period 1 Name to a formula-injection payload to verify CSV cell neutralization.
                var period1 = await ctx.AccountingPeriods.SingleAsync(p => p.Id == env.Periods[0].Id, ct);
                period1.Name = "=CMD|' /C calc'!A0";

                // Seed a net-loss journal in Period 1 so NetIncome is negative (-2,500.000) to verify numeric negative preservation.
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-CSV-LOSS",
                    postingDate: new DateOnly(2026, 1, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Period 1 operating loss",
                    occurredAtUtc: nowUtc,
                    lines:
                    [
                        (env.CashAccountId, 1_500.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 1_500.000m, null, null),
                        (env.OpExAccountId, 4_000.000m, 0m, null, null),
                        (env.CashAccountId, 0m, 4_000.000m, null, null)
                    ],
                    ct: ct);

                // Seed a PayrollEmployee record with sensitive PII to confirm ZERO employee/PII leakage in exports.
                ctx.PayrollEmployees.Add(new PayrollEmployee
                {
                    CompanyId = env.CompanyId,
                    EmployeeCode = "EMP-PII-901",
                    FullNameEn = employeeFullName,
                    FullNameAr = "طارق المنصور",
                    NationalIdMasked = employeeNationalIdMasked,
                    NationalIdHash = SHA256.HashData("9876543210"u8),
                    IbanMasked = employeeIbanMasked,
                    BankName = "Central Test Bank",
                    Status = (byte)PayrollEmployeeStatus.Active,
                    HireDate = new DateOnly(2025, 1, 1),
                    BaseSalary = 2_400.000m,
                    HousingAllowance = 300.000m,
                    TransportAllowance = 100.000m,
                    OtherFixedAllowance = 0m,
                    ExpenseAccountId = env.OpExAccountId,
                    IsSocialSecurityEligible = true,
                    IsIncomeTaxExempt = false,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = clock.GetUtcNow()
                });
                await ctx.SaveChangesAsync(ct);
            }

            // 1. Saved Report allowlisted filter validation: reject non-allowlisted KPI code.
            var invalidReport = await service.SaveReportDefinitionAsync(
                actor,
                new SaveAnalyticsReportDefinitionCommand(
                    CommandId: Guid.NewGuid(),
                    ReportCode: "RPT-BAD-001",
                    NameEn: "Invalid KPI Filter",
                    NameAr: "تقرير غير صالح",
                    Kind: AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    Filters: new AnalyticsSavedReportFilterDefinition(
                        FiscalYearId: env.FiscalYearId,
                        KpiCodes: ["UNKNOWN_SQL_INJECTION_KPI"])),
                ct);
            Assert.Equal(AnalyticsOperationStatus.ValidationFailed, invalidReport.Status);
            Assert.Contains(invalidReport.Issues, i => i.Code == AnalyticsIssueCodes.DomainRuleViolation);

            // 2. Save valid report with deduplicated, canonically sorted allowlisted KPI codes.
            var saveCmd = new SaveAnalyticsReportDefinitionCommand(
                CommandId: Guid.NewGuid(),
                ReportCode: "RPT-EXEC-Q1",
                NameEn: "Executive Q1 Scorecard",
                NameAr: "بطاقة الأداء للربع الأول",
                Kind: AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                Filters: new AnalyticsSavedReportFilterDefinition(
                    FiscalYearId: env.FiscalYearId,
                    KpiCodes: [AnalyticsKpiCodes.NetProfitMarginPct, AnalyticsKpiCodes.CurrentRatio, AnalyticsKpiCodes.CurrentRatio]),
                IsShared: true,
                Description: "Board review scorecard");

            var saved = await service.SaveReportDefinitionAsync(actor, saveCmd, ct);
            Assert.Equal(AnalyticsOperationStatus.Success, saved.Status);
            Assert.NotNull(saved.Value);
            Assert.Equal(AnalyticsSavedReportStatus.Active, saved.Value.Status);
            Assert.Contains("\"kpiCodes\":[\"CURRENT_RATIO\",\"NET_PROFIT_MARGIN_PCT\"]", saved.Value.DefinitionJson, StringComparison.Ordinal);

            // Lock saved report with concurrency check + SQL trigger 51047.
            var staleLock = await service.LockSavedReportAsync(
                actor,
                saved.Value.Id,
                new LockAnalyticsSavedReportCommand([0, 0, 0, 0, 0, 0, 0, 1]),
                ct);
            Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, staleLock.Status);

            var locked = await service.LockSavedReportAsync(
                actor,
                saved.Value.Id,
                new LockAnalyticsSavedReportCommand(saved.Value.RowVersion),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, locked.Status);
            Assert.Equal(AnalyticsSavedReportStatus.Locked, locked.Value!.Status);

            AssertSqlError(
                connectionString,
                "UPDATE acct.AnalyticsSavedReport SET NameEn = N'tampered' WHERE Id = @Id;",
                locked.Value.Id,
                expectedErrorNumber: 51047);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.AnalyticsSavedReport WHERE Id = @Id;",
                locked.Value.Id,
                expectedErrorNumber: 51047);

            // 3. CSV Export security: UTF-8 BOM, CRLF lines, formula neutralization, numeric negative preservation, ZERO PII.
            var scorecardCsvResult = await service.ExportScorecardCsvAsync(
                actor,
                new AnalyticsScorecardQuery(FiscalYearId: env.FiscalYearId, AsOfDate: new DateOnly(2026, 5, 31)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, scorecardCsvResult.Status);
            var scorecardCsv = Assert.IsType<AnalyticsCsvExportPayload>(scorecardCsvResult.Value);
            AssertUtf8BomAndCrlf(scorecardCsv);

            var trendCsvResult = await service.ExportTrendCsvAsync(
                actor,
                new AnalyticsTrendQuery(env.FiscalYearId),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, trendCsvResult.Status);
            var trendCsv = Assert.IsType<AnalyticsCsvExportPayload>(trendCsvResult.Value);
            AssertUtf8BomAndCrlf(trendCsv);

            var scorecardText = Encoding.UTF8.GetString(scorecardCsv.ContentBytes, 3, scorecardCsv.ContentBytes.Length - 3);
            var trendText = Encoding.UTF8.GetString(trendCsv.ContentBytes, 3, trendCsv.ContentBytes.Length - 3);

            // Dangerous text cell in Period 1 name is neutralized with leading apostrophe.
            Assert.Contains("'=CMD|' /C calc'!A0", trendText, StringComparison.Ordinal);
            // Negative numeric NetIncome (-2500.000) is preserved as numeric (NOT prefixed with apostrophe).
            Assert.Contains(",-2500.000,", trendText, StringComparison.Ordinal);
            Assert.DoesNotContain(",'-2500", trendText, StringComparison.Ordinal);

            // Zero employee/PII leakage in both CSV payloads.
            foreach (var csvText in new[] { scorecardText, trendText })
            {
                Assert.DoesNotContain(employeeFullName, csvText, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(employeeNationalIdMasked, csvText, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(employeeIbanMasked, csvText, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("EMP-PII-901", csvText, StringComparison.OrdinalIgnoreCase);
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ManagementPackEnforcesIdempotencyManifestVerificationAndAppendOnlyTrigger51048()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaPack_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 30, 18, 0, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);
            var actor = AnalyticsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            await using (var ctx = CreateContext(connectionString))
            {
                await AddPostedJournalAsync(
                    ctx,
                    env,
                    periodIndex: 0,
                    journalNo: "JV-PACK-0001",
                    postingDate: new DateOnly(2026, 1, 15),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Revenue for management pack",
                    occurredAtUtc: clock.GetUtcNow().UtcDateTime,
                    lines:
                    [
                        (env.CashAccountId, 25_000.000m, 0m, null, null),
                        (env.RevenueAccountId, 0m, 25_000.000m, null, null)
                    ],
                    ct: ct);
            }

            var packCmd = new GenerateAnalyticsManagementPackCommand(
                CommandId: Guid.NewGuid(),
                FiscalYearId: env.FiscalYearId,
                AsOfDate: new DateOnly(2026, 6, 30),
                TitleEn: "H1 2026 Executive BI Pack",
                TitleAr: "حزمة التقارير الإدارية للنصف الأول 2026",
                Notes: "Sealed H1 executive pack");

            var pack1 = await service.GenerateManagementPackAsync(actor, packCmd, ct);
            Assert.Equal(AnalyticsOperationStatus.Success, pack1.Status);
            var detail1 = Assert.IsType<AnalyticsManagementPackDetailSnapshot>(pack1.Value);
            Assert.StartsWith("BIPK-20260630-", detail1.Summary.PackCode, StringComparison.Ordinal);
            Assert.Equal(11, detail1.Summary.KpiCount);
            Assert.Equal(64, detail1.Summary.ManifestSha256Hex.Length);
            Assert.Contains("\"isStatutoryStatement\":false", detail1.ManifestJson, StringComparison.Ordinal);
            Assert.Contains("\"indicatorClassification\":\"OperationalIndicator\"", detail1.ManifestJson, StringComparison.Ordinal);

            // Idempotent replay with exact same CommandId and payload.
            var packReplay = await service.GenerateManagementPackAsync(actor, packCmd, ct);
            Assert.Equal(AnalyticsOperationStatus.Success, packReplay.Status);
            Assert.NotNull(packReplay.Value);
            Assert.Equal(detail1.Summary.Id, packReplay.Value.Summary.Id);
            Assert.Equal(detail1.Summary.PackCode, packReplay.Value.Summary.PackCode);
            Assert.Equal(detail1.Summary.ManifestSha256Hex, packReplay.Value.Summary.ManifestSha256Hex);

            // Reusing CommandId with mutated payload must fail with CommandIdReuseMismatch.
            var packMismatch = await service.GenerateManagementPackAsync(
                actor,
                packCmd with { Notes = "Mutated pack notes" },
                ct);
            Assert.Equal(AnalyticsOperationStatus.Conflict, packMismatch.Status);
            Assert.Contains(packMismatch.Issues, i => i.Code == AnalyticsIssueCodes.CommandIdReuseMismatch);

            // Cryptographic manifest verification.
            var verifyResult = await service.VerifyManagementPackAsync(actor, detail1.Summary.Id, ct);
            Assert.Equal(AnalyticsOperationStatus.Success, verifyResult.Status);
            var verification = Assert.IsType<AnalyticsManagementPackVerificationSnapshot>(verifyResult.Value);
            Assert.True(verification.IsManifestHashValid);
            Assert.Equal(detail1.Summary.ManifestSha256Hex, verification.ExpectedManifestSha256Hex);
            Assert.Equal(verification.ExpectedManifestSha256Hex, verification.ComputedManifestSha256Hex);
            Assert.Null(verification.FailureReason);

            // Direct SQL UPDATE and DELETE must fail with trigger 51048.
            AssertSqlError(
                connectionString,
                "UPDATE acct.AnalyticsManagementPack SET Notes = N'tampered' WHERE Id = @Id;",
                detail1.Summary.Id,
                expectedErrorNumber: 51048);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.AnalyticsManagementPack WHERE Id = @Id;",
                detail1.Summary.Id,
                expectedErrorNumber: 51048);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CrossCompanyTenantIsolationAndDeterministicBilingualPrintModelsAreEnforced()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnaIso_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var envA = await SeedEnvironmentAsync(connectionString, ct, companyCode: "ANA-CO-A");
            var envB = await SeedAdditionalCompanyAsync(connectionString, companyCode: "ANA-CO-B", ct);

            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 9, 30, 11, 30, 0, TimeSpan.Zero));
            var service = CreateAnalyticsService(connectionString, clock);
            var printService = CreatePrintModelService(connectionString, service, clock);

            await using (var ctx = CreateContext(connectionString))
            {
                await AddPostedJournalAsync(
                    ctx,
                    envA,
                    periodIndex: 0,
                    journalNo: "JV-ISO-A1",
                    postingDate: new DateOnly(2026, 1, 10),
                    journalType: JournalType.General,
                    status: JournalStatus.Posted,
                    description: "Company A sales",
                    occurredAtUtc: clock.GetUtcNow().UtcDateTime,
                    lines:
                    [
                        (envA.CashAccountId, 30_000.000m, 0m, null, null),
                        (envA.RevenueAccountId, 0m, 30_000.000m, null, null)
                    ],
                    ct: ct);
            }

            var actorA = AnalyticsActorFor(envA.CompanyId, envA.AdminUserId, clock.GetUtcNow());
            var actorB = AnalyticsActorFor(envB.CompanyId, envB.AdminUserId, clock.GetUtcNow());

            // Seed KPI Target, Saved Report, and Management Pack in Company A.
            var targetA = await service.UpsertKpiTargetAsync(
                actorA,
                new UpsertAnalyticsKpiTargetCommand(
                    Guid.NewGuid(),
                    envA.FiscalYearId,
                    AnalyticsKpiCodes.GrossMarginPct,
                    AnalyticsKpiDirection.HigherIsBetter,
                    50m,
                    40m,
                    30m,
                    "Company A target"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, targetA.Status);

            var reportA = await service.SaveReportDefinitionAsync(
                actorA,
                new SaveAnalyticsReportDefinitionCommand(
                    Guid.NewGuid(),
                    "RPT-CO-A",
                    "Company A Report",
                    "تقرير الشركة أ",
                    AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    new AnalyticsSavedReportFilterDefinition(FiscalYearId: envA.FiscalYearId)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, reportA.Status);

            var packA = await service.GenerateManagementPackAsync(
                actorA,
                new GenerateAnalyticsManagementPackCommand(
                    Guid.NewGuid(),
                    envA.FiscalYearId,
                    AsOfDate: new DateOnly(2026, 9, 30)),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, packA.Status);

            // Cross-company isolation: Company B cannot read, archive, lock, or verify Company A's records.
            var listTargetsB = await service.ListKpiTargetsAsync(actorB, new AnalyticsKpiTargetQuery(), ct);
            Assert.Equal(AnalyticsOperationStatus.Success, listTargetsB.Status);
            Assert.Empty(listTargetsB.Value!);

            var archiveTargetByB = await service.ArchiveKpiTargetAsync(
                actorB,
                targetA.Value!.Id,
                new ArchiveAnalyticsKpiTargetCommand(targetA.Value.RowVersion),
                ct);
            Assert.Equal(AnalyticsOperationStatus.NotFound, archiveTargetByB.Status);

            var listReportsB = await service.ListSavedReportsAsync(actorB, new AnalyticsSavedReportQuery(), ct);
            Assert.Equal(AnalyticsOperationStatus.Success, listReportsB.Status);
            Assert.Empty(listReportsB.Value!);

            var lockReportByB = await service.LockSavedReportAsync(
                actorB,
                reportA.Value!.Id,
                new LockAnalyticsSavedReportCommand(reportA.Value.RowVersion),
                ct);
            Assert.Equal(AnalyticsOperationStatus.NotFound, lockReportByB.Status);

            var listPacksB = await service.ListManagementPacksAsync(actorB, ct);
            Assert.Equal(AnalyticsOperationStatus.Success, listPacksB.Status);
            Assert.Empty(listPacksB.Value!);

            var getPackByB = await service.GetManagementPackAsync(actorB, packA.Value!.Summary.Id, ct);
            Assert.Equal(AnalyticsOperationStatus.NotFound, getPackByB.Status);

            var verifyPackByB = await service.VerifyManagementPackAsync(actorB, packA.Value.Summary.Id, ct);
            Assert.Equal(AnalyticsOperationStatus.NotFound, verifyPackByB.Status);

            // Deterministic bilingual print models for Company A.
            var printActorA = PrintActorFor(envA.CompanyId, envA.AdminUserId, clock.GetUtcNow());
            var printActorB = PrintActorFor(envB.CompanyId, envB.AdminUserId, clock.GetUtcNow());

            var execPrint1 = await printService.ExecutiveScorecardAsync(
                printActorA,
                new AnalyticsScorecardQuery(FiscalYearId: envA.FiscalYearId, AsOfDate: new DateOnly(2026, 9, 30)),
                ct);
            var execPrint2 = await printService.ExecutiveScorecardAsync(
                printActorA,
                new AnalyticsScorecardQuery(FiscalYearId: envA.FiscalYearId, AsOfDate: new DateOnly(2026, 9, 30)),
                ct);
            Assert.Equal(AnalyticsPrintOperationStatus.Success, execPrint1.Status);
            Assert.Equal(AnalyticsPrintOperationStatus.Success, execPrint2.Status);
            Assert.Equal(AnalyticsPrintDocumentTypes.ExecutiveBiScorecard, execPrint1.Value!.Context.DocumentType);
            Assert.False(execPrint1.Value.Context.IsStatutoryStatement);
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, execPrint1.Value.Context.IndicatorClassification);
            Assert.False(string.IsNullOrWhiteSpace(execPrint1.Value.Context.TitleEn));
            Assert.False(string.IsNullOrWhiteSpace(execPrint1.Value.Context.TitleAr));
            Assert.False(string.IsNullOrWhiteSpace(execPrint1.Value.Context.DisclaimerEn));
            Assert.False(string.IsNullOrWhiteSpace(execPrint1.Value.Context.DisclaimerAr));
            Assert.Equal(
                JsonSerializer.Serialize(execPrint1.Value),
                JsonSerializer.Serialize(execPrint2.Value));

            var packPrint1 = await printService.ManagementPackSummaryAsync(printActorA, packA.Value.Summary.Id, ct);
            var packPrint2 = await printService.ManagementPackSummaryAsync(printActorA, packA.Value.Summary.Id, ct);
            Assert.Equal(AnalyticsPrintOperationStatus.Success, packPrint1.Status);
            Assert.Equal(AnalyticsPrintOperationStatus.Success, packPrint2.Status);
            Assert.Equal(AnalyticsPrintDocumentTypes.AnalyticsManagementPackSummary, packPrint1.Value!.Context.DocumentType);
            Assert.False(packPrint1.Value.Context.IsStatutoryStatement);
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, packPrint1.Value.Context.IndicatorClassification);
            Assert.True(packPrint1.Value.Verification.IsManifestHashValid);
            Assert.Equal(
                JsonSerializer.Serialize(packPrint1.Value),
                JsonSerializer.Serialize(packPrint2.Value));

            // Cross-company print isolation & permission enforcement.
            var packPrintByB = await printService.ManagementPackSummaryAsync(printActorB, packA.Value.Summary.Id, ct);
            Assert.Equal(AnalyticsPrintOperationStatus.NotFound, packPrintByB.Status);

            var noPrintActor = new AnalyticsPrintActor(
                envA.CompanyId,
                envA.AdminUserId,
                new HashSet<string>([PermissionKeys.AnalyticsView], StringComparer.Ordinal),
                Guid.NewGuid(),
                clock.GetUtcNow());
            var forbiddenPrint = await printService.ExecutiveScorecardAsync(
                noPrintActor,
                new AnalyticsScorecardQuery(FiscalYearId: envA.FiscalYearId),
                ct,
                AnalyticsPrintOutputPurpose.Print);
            Assert.Equal(AnalyticsPrintOperationStatus.Forbidden, forbiddenPrint.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnvironment(
        long CompanyId,
        long AdminUserId,
        long CheckerUserId,
        long FiscalYearId,
        AccountingPeriod[] Periods,
        long CashAccountId,
        long ReceivablesAccountId,
        long InventoryAccountId,
        long FixedAssetAccountId,
        long PayablesAccountId,
        long LongTermDebtAccountId,
        long ShareCapitalAccountId,
        long RetainedEarningsAccountId,
        long RevenueAccountId,
        long CogsAccountId,
        long OpExAccountId);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "ANALYTICS")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        return await SeedCompanyEntitiesAsync(context, companyCode, ct);
    }

    private static async Task<SeededEnvironment> SeedAdditionalCompanyAsync(
        string connectionString,
        string companyCode,
        CancellationToken ct)
    {
        await using var context = CreateContext(connectionString);
        return await SeedCompanyEntitiesAsync(context, companyCode, ct);
    }

    private static async Task<SeededEnvironment> SeedCompanyEntitiesAsync(
        LedgerFlowDbContext context,
        string companyCode,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
            NameAr = "شركة اختبار التحليلات",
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
            DisplayName = "Analytics Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "Analytics Checker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.AddRange(admin, checker);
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

        var cash = NewAccount(company.Id, "1100", "Cash on Hand", AccountClass.Asset, "D", isCash: true);
        var receivables = NewAccount(company.Id, "1200", "Accounts Receivable", AccountClass.Asset, "D", isControl: true, controlType: ControlAccountType.AccountsReceivable);
        var inventory = NewAccount(company.Id, "1300", "Merchandise Inventory", AccountClass.Asset, "D");
        var fixedAsset = NewAccount(company.Id, "1500", "Property and Equipment", AccountClass.Asset, "D");
        var payables = NewAccount(company.Id, "2100", "Accounts Payable", AccountClass.Liability, "C", isControl: true, controlType: ControlAccountType.AccountsPayable);
        var longTermDebt = NewAccount(company.Id, "2500", "Long-Term Debt", AccountClass.Liability, "C");
        var shareCapital = NewAccount(company.Id, "3100", "Share Capital", AccountClass.Equity, "C");
        var retainedEarnings = NewAccount(company.Id, "3200", "Retained Earnings", AccountClass.Equity, "C");
        var revenue = NewAccount(company.Id, "4100", "Sales Revenue", AccountClass.Revenue, "C");
        var cogs = NewAccount(company.Id, "5100", "Cost of Goods Sold", AccountClass.Expense, "D");
        var opEx = NewAccount(company.Id, "5200", "Operating Expenses", AccountClass.Expense, "D");

        context.Accounts.AddRange(
            cash,
            receivables,
            inventory,
            fixedAsset,
            payables,
            longTermDebt,
            shareCapital,
            retainedEarnings,
            revenue,
            cogs,
            opEx);
        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            checker.Id,
            fy.Id,
            periods,
            cash.Id,
            receivables.Id,
            inventory.Id,
            fixedAsset.Id,
            payables.Id,
            longTermDebt.Id,
            shareCapital.Id,
            retainedEarnings.Id,
            revenue.Id,
            cogs.Id,
            opEx.Id);
    }

    private static async Task<long> AddPostedJournalAsync(
        LedgerFlowDbContext context,
        SeededEnvironment env,
        int periodIndex,
        string journalNo,
        DateOnly postingDate,
        JournalType journalType,
        JournalStatus status,
        string description,
        DateTime occurredAtUtc,
        IReadOnlyList<(long AccountId, decimal Debit, decimal Credit, long? BranchId, long? CostCenterId)> lines,
        CancellationToken ct,
        long? reversalOfJournalEntryId = null)
    {
        var totalDebit = lines.Sum(l => l.Debit);
        var totalCredit = lines.Sum(l => l.Credit);
        Assert.Equal(totalDebit, totalCredit);

        var entry = new JournalEntry
        {
            CompanyId = env.CompanyId,
            FiscalYearId = env.FiscalYearId,
            AccountingPeriodId = env.Periods[periodIndex].Id,
            JournalNo = journalNo,
            DocumentDate = postingDate,
            PostingDate = postingDate,
            JournalType = (byte)journalType,
            Status = (byte)JournalStatus.Draft,
            Description = description,
            TotalDebit = totalDebit,
            TotalCredit = totalCredit,
            ReversalOfJournalEntryId = reversalOfJournalEntryId,
            CreatedByUserId = env.AdminUserId,
            CreatedAtUtc = occurredAtUtc
        };
        context.JournalEntries.Add(entry);
        await context.SaveChangesAsync(ct);

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            context.JournalEntryLines.Add(new JournalEntryLine
            {
                CompanyId = env.CompanyId,
                JournalEntryId = entry.Id,
                LineNo = i + 1,
                AccountId = line.AccountId,
                BranchId = line.BranchId,
                CostCenterId = line.CostCenterId,
                Debit = line.Debit,
                Credit = line.Credit,
                Description = description,
                CreatedAtUtc = occurredAtUtc
            });
        }

        await context.SaveChangesAsync(ct);

        entry.Status = (byte)status;
        entry.PostedByUserId = env.CheckerUserId;
        entry.PostedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(ct);
        return entry.Id;
    }

    private static void AssertUtf8BomAndCrlf(AnalyticsCsvExportPayload payload)
    {
        Assert.Equal("text/csv; charset=utf-8", payload.ContentType);
        Assert.True(payload.ContentBytes.Length >= 3);
        Assert.Equal((byte)0xEF, payload.ContentBytes[0]);
        Assert.Equal((byte)0xBB, payload.ContentBytes[1]);
        Assert.Equal((byte)0xBF, payload.ContentBytes[2]);

        var text = Encoding.UTF8.GetString(payload.ContentBytes, 3, payload.ContentBytes.Length - 3);
        Assert.Contains("\r\n", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\n", text.Replace("\r\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    private static AnalyticsService CreateAnalyticsService(string connectionString, TimeProvider timeProvider) =>
        new(new EfAnalyticsStore(connectionString), timeProvider);

    private static AnalyticsPrintModelService CreatePrintModelService(
        string connectionString,
        IAnalyticsService analyticsService,
        TimeProvider timeProvider) =>
        new(
            new CompanySettingsService(new EfCompanySettingsStore(connectionString)),
            analyticsService,
            timeProvider);

    private static AnalyticsActor AnalyticsActorFor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullAnalyticsPermissions, Guid.NewGuid(), occurredAtUtc, "integration-test-host");

    private static AnalyticsPrintActor PrintActorFor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullAnalyticsPermissions, Guid.NewGuid(), occurredAtUtc);

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        AccountClass accountClass,
        string normalBalance,
        bool isCash = false,
        bool isControl = false,
        ControlAccountType controlType = ControlAccountType.None) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsCashAccount = isCash,
            IsBankAccount = false,
            IsControlAccount = isControl,
            RequiresParty = false,
            ControlAccountType = (byte)controlType,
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

    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _currentUtc = initialUtc;

        public override DateTimeOffset GetUtcNow() => _currentUtc;
    }
}
