using LedgerFlow.Application.Analytics;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Operations;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Infrastructure.Analytics;
using LedgerFlow.Infrastructure.FixedAssets;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Treasury;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class ConcurrencyAndBudgetSeparationTests
{
    [Fact]
    public void AggregateClassAwareBudgetTotalsMixedRevenueAndExpenseComputesNetOperatingBudgetAndActual()
    {
        var budgetEntries = new (byte AccountClass, decimal Amount)[]
        {
            ((byte)AccountClass.Revenue, 100_000m),
            ((byte)AccountClass.Expense, 60_000m)
        };

        var actualEntries = new (byte AccountClass, decimal Debit, decimal Credit)[]
        {
            ((byte)AccountClass.Revenue, 0m, 90_000m),
            ((byte)AccountClass.Expense, 50_000m, 0m)
        };

        var (budgetTotal, budgetActualTotal) = EfAnalyticsStore.AggregateClassAwareBudgetTotals(
            budgetEntries,
            actualEntries,
            scale: 3);

        Assert.Equal(40_000.000m, budgetTotal);
        Assert.Equal(40_000.000m, budgetActualTotal);

        var kpis = AnalyticsRules.EvaluateKpiScorecard(new AnalyticsFinancialInputs(
            CurrentAssets: 0m,
            Inventory: 0m,
            TotalAssets: 0m,
            CurrentLiabilities: 0m,
            TotalLiabilities: 0m,
            TotalEquity: 0m,
            Revenue: 90_000m,
            CostOfGoodsSold: 0m,
            OperatingExpenses: 50_000m,
            NetIncome: 40_000m,
            EndingReceivables: 0m,
            EndingPayables: 0m,
            AverageInventory: 0m,
            PeriodDays: 30,
            BudgetTotal: budgetTotal,
            BudgetActualTotal: budgetActualTotal,
            CurrencyScale: 3));

        var utilization = kpis.Single(k => k.KpiCode == AnalyticsKpiCodes.BudgetUtilizationPct);
        Assert.Equal(100.00m, utilization.Value);
    }

    [Fact]
    public void AggregateClassAwareBudgetTotalsExpenseOnlyAndRevenueOnlyKeepClassSignUnchanged()
    {
        var (expBudget, expActual) = EfAnalyticsStore.AggregateClassAwareBudgetTotals(
            [((byte)AccountClass.Expense, 60_000m)],
            [((byte)AccountClass.Expense, 45_000m, 0m)],
            scale: 3);

        Assert.Equal(60_000.000m, expBudget);
        Assert.Equal(45_000.000m, expActual);

        var (revBudget, revActual) = EfAnalyticsStore.AggregateClassAwareBudgetTotals(
            [((byte)AccountClass.Revenue, 120_000m)],
            [((byte)AccountClass.Revenue, 0m, 96_000m)],
            scale: 3);

        Assert.Equal(120_000.000m, revBudget);
        Assert.Equal(96_000.000m, revActual);
    }

    [Fact]
    public void AggregateClassAwareBudgetByPeriodMixedVersionUsesConsistentNetSignPerPeriod()
    {
        var totals = EfAnalyticsStore.AggregateClassAwareBudgetByPeriod(
        [
            (1L, (byte)AccountClass.Revenue, 100_000m),
            (1L, (byte)AccountClass.Expense, 60_000m),
            (2L, (byte)AccountClass.Expense, 25_000m),
            (3L, (byte)AccountClass.Revenue, 50_000m)
        ]);

        Assert.Equal(40_000m, totals[1L]);
        Assert.Equal(-25_000m, totals[2L]);
        Assert.Equal(50_000m, totals[3L]);
    }

    [Fact]
    public async Task AnalyticsMixedBudgetAndOptimisticConcurrencyUpsertsEnforceExpectedRowVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowW1CAna_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long fiscalYearId;
            long period1Id;
            long cashAccountId;
            long revenueAccountId;
            long expenseAccountId;
            var now = new DateTime(2026, 6, 30, 12, 0, 0, DateTimeKind.Utc);
            var nowOffset = new DateTimeOffset(now);

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(ct);

                var company = new Company
                {
                    Code = "W1C-ANA",
                    NameEn = "Wave 1C Analytics Co",
                    NameAr = "شركة تحليلات",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(ct);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "w1c_admin",
                    DisplayName = "Wave 1C Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(ct);
                userId = user.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = (byte)FiscalYearStatus.Open,
                    IsCurrent = true,
                    CreatedAtUtc = now
                };
                context.FiscalYears.Add(fiscalYear);
                await context.SaveChangesAsync(ct);
                fiscalYearId = fiscalYear.Id;

                var period1 = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 1,
                    Name = "2026-01",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 1, 31),
                    Status = (byte)AccountingPeriodStatus.Open
                };
                context.AccountingPeriods.Add(period1);
                await context.SaveChangesAsync(ct);
                period1Id = period1.Id;

                var cash = new Account
                {
                    CompanyId = companyId,
                    Code = "1110",
                    NameEn = "Cash",
                    NameAr = "نقد",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                var rev = new Account
                {
                    CompanyId = companyId,
                    Code = "4100",
                    NameEn = "Sales Revenue",
                    NameAr = "إيرادات",
                    AccountClass = (byte)AccountClass.Revenue,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                var exp = new Account
                {
                    CompanyId = companyId,
                    Code = "5100",
                    NameEn = "Operating Expense",
                    NameAr = "مصاريف تشغيلية",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Accounts.AddRange(cash, rev, exp);
                await context.SaveChangesAsync(ct);
                cashAccountId = cash.Id;
                revenueAccountId = rev.Id;
                expenseAccountId = exp.Id;

                var budgetVersion = new BudgetVersionRecord
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    BudgetCode = "BUD-2026-V1",
                    NameEn = "2026 Mixed Operating Budget",
                    NameAr = "موازنة تشغيلية 2026",
                    Kind = (byte)BudgetVersionKind.OriginalBudget,
                    VersionNumber = 1,
                    Status = (byte)BudgetVersionStatus.Draft,
                    TotalPlannedAmount = 160_000.000m,
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = userId,
                    CreatedAtUtc = nowOffset
                };
                context.BudgetVersions.Add(budgetVersion);
                await context.SaveChangesAsync(ct);

                context.BudgetLines.AddRange(
                    new BudgetLineRecord
                    {
                        CompanyId = companyId,
                        BudgetVersionId = budgetVersion.Id,
                        AccountId = revenueAccountId,
                        AccountingPeriodId = period1Id,
                        DimensionKey = "NONE",
                        PlannedAmount = 100_000.000m
                    },
                    new BudgetLineRecord
                    {
                        CompanyId = companyId,
                        BudgetVersionId = budgetVersion.Id,
                        AccountId = expenseAccountId,
                        AccountingPeriodId = period1Id,
                        DimensionKey = "NONE",
                        PlannedAmount = 60_000.000m
                    });
                await context.SaveChangesAsync(ct);

                budgetVersion.Status = (byte)BudgetVersionStatus.Approved;
                budgetVersion.ApprovedByUserId = userId;
                budgetVersion.ApprovedAtUtc = nowOffset;
                await context.SaveChangesAsync(ct);

                var je = new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = period1Id,
                    JournalNo = "JV-2026-0001",
                    DocumentDate = new DateOnly(2026, 1, 15),
                    PostingDate = new DateOnly(2026, 1, 15),
                    JournalType = (byte)JournalType.General,
                    Status = (byte)JournalStatus.Draft,
                    Description = "Mixed revenue and expense activity",
                    TotalDebit = 140_000.000m,
                    TotalCredit = 140_000.000m,
                    CreatedByUserId = userId,
                    CreatedAtUtc = now
                };
                context.JournalEntries.Add(je);
                await context.SaveChangesAsync(ct);

                context.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = je.Id,
                        LineNo = 1,
                        AccountId = cashAccountId,
                        Debit = 90_000.000m,
                        Credit = 0m,
                        CreatedAtUtc = now
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = je.Id,
                        LineNo = 2,
                        AccountId = revenueAccountId,
                        Debit = 0m,
                        Credit = 90_000.000m,
                        CreatedAtUtc = now
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = je.Id,
                        LineNo = 3,
                        AccountId = expenseAccountId,
                        Debit = 50_000.000m,
                        Credit = 0m,
                        CreatedAtUtc = now
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = je.Id,
                        LineNo = 4,
                        AccountId = cashAccountId,
                        Debit = 0m,
                        Credit = 50_000.000m,
                        CreatedAtUtc = now
                    });
                await context.SaveChangesAsync(ct);

                je.Status = (byte)JournalStatus.Posted;
                je.PostedByUserId = userId;
                je.PostedAtUtc = now;
                await context.SaveChangesAsync(ct);
            }

            var analyticsStore = new EfAnalyticsStore(connectionString);
            var scorecardResult = await analyticsStore.GetKpiScorecardAsync(
                companyId,
                new AnalyticsScorecardQuery(FiscalYearId: fiscalYearId, AccountingPeriodId: period1Id),
                now,
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, scorecardResult.Status);
            Assert.Equal(40_000.000m, scorecardResult.Value!.Inputs.BudgetTotal);
            Assert.Equal(40_000.000m, scorecardResult.Value.Inputs.BudgetActualTotal);

            var trendResult = await analyticsStore.GetMultiPeriodTrendAsync(
                companyId,
                new AnalyticsTrendQuery(FiscalYearId: fiscalYearId),
                now,
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, trendResult.Status);
            Assert.Equal(40_000.000m, Assert.Single(trendResult.Value!.Periods).BudgetAmount);

            // Optimistic concurrency on UpsertKpiTargetAsync
            var emptyPermissions = new HashSet<string>(StringComparer.Ordinal);
            var analyticsActor = new AnalyticsActor(companyId, userId, emptyPermissions, Guid.NewGuid(), nowOffset, "test-host");
            var createdTarget = await analyticsStore.UpsertKpiTargetAsync(
                analyticsActor,
                new UpsertAnalyticsKpiTargetCommand(
                    Guid.NewGuid(),
                    fiscalYearId,
                    AnalyticsKpiCodes.CurrentRatio,
                    AnalyticsKpiDirection.HigherIsBetter,
                    2.0m,
                    1.5m,
                    1.0m,
                    "initial"),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, createdTarget.Status);
            var staleTargetVersion = createdTarget.Value!.RowVersion;

            var updatedTarget = await analyticsStore.UpsertKpiTargetAsync(
                analyticsActor,
                new UpsertAnalyticsKpiTargetCommand(
                    Guid.NewGuid(),
                    fiscalYearId,
                    AnalyticsKpiCodes.CurrentRatio,
                    AnalyticsKpiDirection.HigherIsBetter,
                    2.5m,
                    1.8m,
                    1.2m,
                    "updated",
                    ExpectedRowVersion: staleTargetVersion),
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, updatedTarget.Status);

            var conflictTarget = await analyticsStore.UpsertKpiTargetAsync(
                analyticsActor,
                new UpsertAnalyticsKpiTargetCommand(
                    Guid.NewGuid(),
                    fiscalYearId,
                    AnalyticsKpiCodes.CurrentRatio,
                    AnalyticsKpiDirection.HigherIsBetter,
                    3.0m,
                    2.0m,
                    1.5m,
                    "stale overwrite",
                    ExpectedRowVersion: staleTargetVersion),
                ct);
            Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, conflictTarget.Status);

            // Optimistic concurrency on SaveReportDefinitionAsync
            var createdReport = await analyticsStore.SaveReportDefinitionAsync(
                analyticsActor,
                new SaveAnalyticsReportDefinitionCommand(
                    Guid.NewGuid(),
                    "RPT-W1C-01",
                    "Exec Report",
                    "تقرير تنفيذي",
                    AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    new AnalyticsSavedReportFilterDefinition(FiscalYearId: fiscalYearId),
                    IsShared: true,
                    Description: "v1"),
                "{\"fiscalYearId\":1}",
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, createdReport.Status);
            var staleReportVersion = createdReport.Value!.RowVersion;

            var updatedReport = await analyticsStore.SaveReportDefinitionAsync(
                analyticsActor,
                new SaveAnalyticsReportDefinitionCommand(
                    Guid.NewGuid(),
                    "RPT-W1C-01",
                    "Exec Report v2",
                    "تقرير تنفيذي 2",
                    AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    new AnalyticsSavedReportFilterDefinition(FiscalYearId: fiscalYearId),
                    IsShared: true,
                    Description: "v2",
                    ExpectedRowVersion: staleReportVersion),
                "{\"fiscalYearId\":1}",
                ct);
            Assert.Equal(AnalyticsOperationStatus.Success, updatedReport.Status);

            var conflictReport = await analyticsStore.SaveReportDefinitionAsync(
                analyticsActor,
                new SaveAnalyticsReportDefinitionCommand(
                    Guid.NewGuid(),
                    "RPT-W1C-01",
                    "Exec Report v3",
                    "تقرير تنفيذي 3",
                    AnalyticsSavedReportKind.ExecutiveKpiScorecard,
                    new AnalyticsSavedReportFilterDefinition(FiscalYearId: fiscalYearId),
                    IsShared: true,
                    Description: "stale",
                    ExpectedRowVersion: staleReportVersion),
                "{\"fiscalYearId\":1}",
                ct);
            Assert.Equal(AnalyticsOperationStatus.ConcurrencyConflict, conflictReport.Status);

            // Optimistic concurrency on EfEnterpriseOperationsStore.UpsertSlaPolicyAsync
            var opsStore = new EfEnterpriseOperationsStore(
                connectionString,
                new EfSystemReadinessProbe(connectionString),
                new MaintenanceModeState(false));
            var opsActor = new OperationsActor(companyId, userId, emptyPermissions, Guid.NewGuid(), nowOffset, "test-host");
            var createdSla = await opsStore.UpsertSlaPolicyAsync(
                opsActor,
                new UpsertOperationalSlaPolicyCommand(
                    Guid.NewGuid(),
                    "SLA-W1C-01",
                    3600,
                    7200,
                    24,
                    30,
                    4096,
                    100,
                    "v1"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, createdSla.Status);
            var staleSlaVersion = createdSla.Value!.RowVersion;

            var updatedSla = await opsStore.UpsertSlaPolicyAsync(
                opsActor,
                new UpsertOperationalSlaPolicyCommand(
                    Guid.NewGuid(),
                    "SLA-W1C-01",
                    1800,
                    3600,
                    12,
                    15,
                    4096,
                    50,
                    "v2",
                    ExpectedRowVersion: staleSlaVersion),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, updatedSla.Status);

            var conflictSla = await opsStore.UpsertSlaPolicyAsync(
                opsActor,
                new UpsertOperationalSlaPolicyCommand(
                    Guid.NewGuid(),
                    "SLA-W1C-01",
                    900,
                    1800,
                    6,
                    7,
                    4096,
                    25,
                    "stale",
                    ExpectedRowVersion: staleSlaVersion),
                ct);
            Assert.Equal(OperationsOperationStatus.ConcurrencyConflict, conflictSla.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task TreasuryReconciliationAndFixedAssetTransferEnforceCommandIdIdempotencyAndRowVersion()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowW1CTrsFa_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long reconciliationId;
            long statementLineId;
            long journalEntryLineId;
            byte[] initialRecRowVersion;
            long assetId;
            byte[] initialAssetRowVersion;
            var now = new DateTimeOffset(2026, 6, 30, 12, 0, 0, TimeSpan.Zero);

            await using (var context = CreateContext(connectionString))
            {
                await context.Database.MigrateAsync(ct);

                var company = new Company
                {
                    Code = "W1C-TF",
                    NameEn = "Wave 1C Treasury & FA Co",
                    NameAr = "شركة الخزينة والأصول",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.Companies.Add(company);
                await context.SaveChangesAsync(ct);
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "w1c_tf_admin",
                    DisplayName = "Wave 1C TF Admin",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.Users.Add(user);
                await context.SaveChangesAsync(ct);
                userId = user.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = (byte)FiscalYearStatus.Open,
                    IsCurrent = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.FiscalYears.Add(fiscalYear);
                await context.SaveChangesAsync(ct);

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNo = 1,
                    Name = "2026-01",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 1, 31),
                    Status = (byte)AccountingPeriodStatus.Open
                };
                context.AccountingPeriods.Add(period);
                await context.SaveChangesAsync(ct);

                var bankGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1120",
                    NameEn = "Bank JOD",
                    NameAr = "بنك",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var equityGl = new Account
                {
                    CompanyId = companyId,
                    Code = "3100",
                    NameEn = "Capital",
                    NameAr = "رأس المال",
                    AccountClass = (byte)AccountClass.Equity,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var assetGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1510",
                    NameEn = "Equipment",
                    NameAr = "معدات",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var accumDepGl = new Account
                {
                    CompanyId = companyId,
                    Code = "1590",
                    NameEn = "Accumulated Depreciation",
                    NameAr = "مجمع الاستهلاك",
                    AccountClass = (byte)AccountClass.Asset,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var depExpGl = new Account
                {
                    CompanyId = companyId,
                    Code = "5200",
                    NameEn = "Depreciation Expense",
                    NameAr = "مصروف الاستهلاك",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var dispGainGl = new Account
                {
                    CompanyId = companyId,
                    Code = "4210",
                    NameEn = "Disposal Gain",
                    NameAr = "أرباح الاستبعاد",
                    AccountClass = (byte)AccountClass.Revenue,
                    NormalBalance = "C",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var dispLossGl = new Account
                {
                    CompanyId = companyId,
                    Code = "5900",
                    NameEn = "Disposal Loss",
                    NameAr = "خسائر الاستبعاد",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                var impLossGl = new Account
                {
                    CompanyId = companyId,
                    Code = "5910",
                    NameEn = "Impairment Loss",
                    NameAr = "خسائر التدني",
                    AccountClass = (byte)AccountClass.Expense,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.Accounts.AddRange(bankGl, equityGl, assetGl, accumDepGl, depExpGl, dispGainGl, dispLossGl, impLossGl);
                await context.SaveChangesAsync(ct);

                var treasuryAccount = new TreasuryAccountRecord
                {
                    CompanyId = companyId,
                    Code = "BNK-01",
                    Name = "Main Bank",
                    Kind = (int)TreasuryAccountKind.BankAccount,
                    GlAccountId = bankGl.Id,
                    CurrencyCode = "JOD",
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.TreasuryAccounts.Add(treasuryAccount);
                await context.SaveChangesAsync(ct);

                var je = new JournalEntry
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYear.Id,
                    AccountingPeriodId = period.Id,
                    JournalNo = "JV-BNK-0001",
                    DocumentDate = new DateOnly(2026, 1, 10),
                    PostingDate = new DateOnly(2026, 1, 10),
                    JournalType = (byte)JournalType.General,
                    Status = (byte)JournalStatus.Draft,
                    Description = "Opening deposit",
                    TotalDebit = 1_000.000m,
                    TotalCredit = 1_000.000m,
                    CreatedByUserId = userId,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.JournalEntries.Add(je);
                await context.SaveChangesAsync(ct);

                var jeBankLine = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = je.Id,
                    LineNo = 1,
                    AccountId = bankGl.Id,
                    Debit = 1_000.000m,
                    Credit = 0m,
                    CreatedAtUtc = now.UtcDateTime
                };
                var jeEquityLine = new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = je.Id,
                    LineNo = 2,
                    AccountId = equityGl.Id,
                    Debit = 0m,
                    Credit = 1_000.000m,
                    CreatedAtUtc = now.UtcDateTime
                };
                context.JournalEntryLines.AddRange(jeBankLine, jeEquityLine);
                await context.SaveChangesAsync(ct);

                je.Status = (byte)JournalStatus.Posted;
                je.PostedByUserId = userId;
                je.PostedAtUtc = now.UtcDateTime;
                await context.SaveChangesAsync(ct);
                journalEntryLineId = jeBankLine.Id;

                var import = new BankStatementImportRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = treasuryAccount.Id,
                    StatementReference = "STMT-2026-01",
                    FingerprintSha256 = new string('a', 64),
                    StatementStartDate = new DateOnly(2026, 1, 1),
                    StatementEndDate = new DateOnly(2026, 1, 31),
                    OpeningBalance = 0m,
                    ClosingBalance = 1_000.000m,
                    LineCount = 1,
                    ImportedByUserId = userId,
                    ImportedAtUtc = now
                };
                context.BankStatementImports.Add(import);
                await context.SaveChangesAsync(ct);

                var stmtLine = new BankStatementLineRecord
                {
                    CompanyId = companyId,
                    BankStatementImportId = import.Id,
                    LineNumber = 1,
                    BookingDate = new DateOnly(2026, 1, 10),
                    ValueDate = new DateOnly(2026, 1, 10),
                    Description = "Opening deposit",
                    Reference = "REF-1",
                    DebitAmount = 0m,
                    CreditAmount = 1_000.000m,
                    SignedAmount = 1_000.000m,
                    Status = (int)BankStatementLineStatus.Unmatched
                };
                context.BankStatementLines.Add(stmtLine);
                await context.SaveChangesAsync(ct);
                statementLineId = stmtLine.Id;

                var rec = new BankReconciliationRecord
                {
                    CompanyId = companyId,
                    TreasuryAccountId = treasuryAccount.Id,
                    BankStatementImportId = import.Id,
                    StatementDate = new DateOnly(2026, 1, 31),
                    BookBalance = 1_000.000m,
                    StatementClosingBalance = 1_000.000m,
                    OutstandingDepositsTotal = 0m,
                    UnpresentedChequesTotal = 0m,
                    Difference = 0m,
                    Status = (int)BankReconciliationStatus.InProgress,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.BankReconciliations.Add(rec);
                await context.SaveChangesAsync(ct);
                reconciliationId = rec.Id;
                initialRecRowVersion = rec.RowVersion;

                var category = new FixedAssetCategoryRecord
                {
                    CompanyId = companyId,
                    Code = "CAT-EQ",
                    Name = "Equipment",
                    DefaultDepreciationMethod = (byte)DepreciationMethod.StraightLine,
                    DefaultUsefulLifeMonths = 60,
                    AssetCostAccountId = assetGl.Id,
                    AccumulatedDepreciationAccountId = accumDepGl.Id,
                    DepreciationExpenseAccountId = depExpGl.Id,
                    DisposalGainAccountId = dispGainGl.Id,
                    DisposalLossAccountId = dispLossGl.Id,
                    ImpairmentLossAccountId = impLossGl.Id,
                    IsActive = true,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.FixedAssetCategories.Add(category);
                await context.SaveChangesAsync(ct);

                var asset = new FixedAssetRecord
                {
                    CompanyId = companyId,
                    AssetCode = "FA-W1C-001",
                    Name = "Server Rack",
                    CategoryId = category.Id,
                    AcquisitionDate = new DateOnly(2026, 1, 5),
                    InServiceDate = new DateOnly(2026, 1, 5),
                    CurrencyCode = "JOD",
                    ExchangeRate = 1m,
                    AcquisitionCostTransaction = 5_000.000m,
                    AcquisitionCostBase = 5_000.000m,
                    SalvageValueBase = 0m,
                    UsefulLifeMonths = 60,
                    DepreciationMethod = (byte)DepreciationMethod.StraightLine,
                    AccumulatedDepreciationBase = 0m,
                    NetBookValueBase = 5_000.000m,
                    Status = (byte)FixedAssetStatus.Active,
                    Location = "HQ Room A",
                    Custodian = "Alice",
                    CreatedByUserId = userId,
                    CreatedAtUtc = now,
                    UpdatedAtUtc = now
                };
                context.FixedAssets.Add(asset);
                await context.SaveChangesAsync(ct);
                assetId = asset.Id;
                initialAssetRowVersion = asset.RowVersion;
            }

            // 1. Treasury ApplyManualMatchAsync: stale rowVersion rejected; CommandId idempotent; mismatch rejected
            var treasuryStore = new EfTreasuryStore(connectionString);
            var staleBytes = new byte[] { 0, 0, 0, 0, 0, 0, 0, 99 };

            BankReconciliationMatchRecord BuildMatch() => new()
            {
                CompanyId = companyId,
                BankReconciliationId = reconciliationId,
                BankStatementLineId = statementLineId,
                JournalEntryLineId = journalEntryLineId,
                MatchedAmount = 1_000.000m,
                MatchEvidence = "Manual test match",
                CreatedAtUtc = now
            };

            var rvEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
                treasuryStore.ApplyManualMatchAsync(
                    companyId,
                    reconciliationId,
                    statementLineId,
                    [BuildMatch()],
                    userId,
                    "test-host",
                    ct,
                    commandId: Guid.NewGuid(),
                    expectedRowVersion: staleBytes));
            Assert.Equal(EfTreasuryStore.ConcurrencyConflictErrorCode, rvEx.ErrorCode);

            var matchCmdId = Guid.NewGuid();
            var matched = await treasuryStore.ApplyManualMatchAsync(
                companyId,
                reconciliationId,
                statementLineId,
                [BuildMatch()],
                userId,
                "test-host",
                ct,
                commandId: matchCmdId,
                expectedRowVersion: initialRecRowVersion);
            Assert.Single(matched.Matches);

            // Idempotent replay with same CommandId succeeds without duplicating matches
            var replayedMatch = await treasuryStore.ApplyManualMatchAsync(
                companyId,
                reconciliationId,
                statementLineId,
                [BuildMatch()],
                userId,
                "test-host",
                ct,
                commandId: matchCmdId,
                expectedRowVersion: initialRecRowVersion);
            Assert.Single(replayedMatch.Matches);

            // Reusing same CommandId with different parameters fails
            var matchMismatchEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
                treasuryStore.ApplyManualMatchAsync(
                    companyId,
                    reconciliationId,
                    statementLineId + 1,
                    [BuildMatch()],
                    userId,
                    "test-host",
                    ct,
                    commandId: matchCmdId));
            Assert.Equal(EfTreasuryStore.CommandIdReuseMismatchErrorCode, matchMismatchEx.ErrorCode);

            // 2. Treasury FinalizeReconciliationAsync: CommandId idempotent
            var finalizeCmdId = Guid.NewGuid();
            var finalized = await treasuryStore.FinalizeReconciliationAsync(
                companyId,
                reconciliationId,
                1_000.000m,
                1_000.000m,
                0m,
                0m,
                0m,
                matched.Reconciliation.RowVersion,
                userId,
                now,
                "test-host",
                ct,
                commandId: finalizeCmdId);
            Assert.Equal((int)BankReconciliationStatus.Finalized, finalized.Reconciliation.Status);

            var replayedFinalize = await treasuryStore.FinalizeReconciliationAsync(
                companyId,
                reconciliationId,
                1_000.000m,
                1_000.000m,
                0m,
                0m,
                0m,
                matched.Reconciliation.RowVersion,
                userId,
                now,
                "test-host",
                ct,
                commandId: finalizeCmdId);
            Assert.Equal((int)BankReconciliationStatus.Finalized, replayedFinalize.Reconciliation.Status);

            // 3. Treasury ReverseReconciliationAsync: CommandId idempotent & mismatch rejected
            var reverseCmdId = Guid.NewGuid();
            var reversed = await treasuryStore.ReverseReconciliationAsync(
                companyId,
                reconciliationId,
                "Correction needed",
                finalized.Reconciliation.RowVersion,
                userId,
                now.AddMinutes(1),
                "test-host",
                ct,
                commandId: reverseCmdId);
            Assert.Equal((int)BankReconciliationStatus.Reversed, reversed.Reconciliation.Status);

            var replayedReverse = await treasuryStore.ReverseReconciliationAsync(
                companyId,
                reconciliationId,
                "Correction needed",
                finalized.Reconciliation.RowVersion,
                userId,
                now.AddMinutes(1),
                "test-host",
                ct,
                commandId: reverseCmdId);
            Assert.Equal((int)BankReconciliationStatus.Reversed, replayedReverse.Reconciliation.Status);

            var revMismatchEx = await Assert.ThrowsAsync<TreasuryDomainException>(() =>
                treasuryStore.ReverseReconciliationAsync(
                    companyId,
                    reconciliationId,
                    "Different reason",
                    finalized.Reconciliation.RowVersion,
                    userId,
                    now.AddMinutes(1),
                    "test-host",
                    ct,
                    commandId: reverseCmdId));
            Assert.Equal(EfTreasuryStore.CommandIdReuseMismatchErrorCode, revMismatchEx.ErrorCode);

            // 4. FixedAssets TransferAssetAsync: CommandId idempotent & mismatch rejected
            var faStore = new EfFixedAssetsStore(connectionString);
            var transferCmdId = Guid.NewGuid();

            var transfer = await faStore.TransferAssetAsync(
                companyId,
                assetId,
                new DateOnly(2026, 2, 1),
                "HQ Room B",
                "Bob",
                null,
                null,
                null,
                null,
                "Moved to Room B",
                initialAssetRowVersion,
                userId,
                now,
                "test-host",
                ct,
                commandId: transferCmdId);
            Assert.Equal("HQ Room B", transfer.ToLocation);

            var replayedTransfer = await faStore.TransferAssetAsync(
                companyId,
                assetId,
                new DateOnly(2026, 2, 1),
                "HQ Room B",
                "Bob",
                null,
                null,
                null,
                null,
                "Moved to Room B",
                initialAssetRowVersion,
                userId,
                now,
                "test-host",
                ct,
                commandId: transferCmdId);
            Assert.Equal(transfer.Id, replayedTransfer.Id);

            var faMismatchEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
                faStore.TransferAssetAsync(
                    companyId,
                    assetId,
                    new DateOnly(2026, 2, 1),
                    "HQ Room C",
                    "Charlie",
                    null,
                    null,
                    null,
                    null,
                    "Different destination",
                    initialAssetRowVersion,
                    userId,
                    now,
                    "test-host",
                    ct,
                    commandId: transferCmdId));
            Assert.Equal(EfFixedAssetsStore.CommandIdReuseMismatchErrorCode, faMismatchEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for Wave 1C integration tests.")
            : value;
    }

    private static string WithDatabase(string connectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = databaseName };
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
