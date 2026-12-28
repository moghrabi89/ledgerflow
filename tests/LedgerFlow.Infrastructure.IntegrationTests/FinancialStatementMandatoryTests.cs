using LedgerFlow.Application.Closing;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FinancialStatements;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Ifrs;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Closing;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.FinancialStatements;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Ifrs;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FinancialStatementMandatoryTests
{
    private static readonly IReadOnlySet<string> FullPermissions = new HashSet<string>(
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
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport,
            PermissionKeys.FinancialStatementsPublish,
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
    public async Task StatementsReconcileToTrialBalanceAcrossOpenClosedAndReversedYecYears()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtRecon_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var closeService = CreateCloseService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var reportingService = CreateReportingService(connectionString);
            var fsService = CreateFinancialStatementService(connectionString);
            var fsActor = StatementActor(env.CompanyId, env.AdminUserId);
            var closeActor = CloseActor(env.CompanyId, env.AdminUserId);

            // Seed active Accounting Policies and active ReportMappingVersion covering ALL accounts.
            await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);

            // Post balanced Year 1 journals:
            // 1. Capital injection: Dr Cash 50,000 / Cr Share Capital 50,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 5),
                "Initial share capital injection",
                [(env.CashAccountId, 50000.000m, 0m), (env.ShareCapitalAccountId, 0m, 50000.000m)],
                ct);

            // 2. Long-Term Loan proceeds: Dr Bank 20,000 / Cr Long-Term Loan 20,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 10),
                "Long-term bank loan proceeds",
                [(env.BankAccountId, 20000.000m, 0m), (env.LongTermLoanAccountId, 0m, 20000.000m)],
                ct);

            // 3. Internal Cash-to-Bank transfer: Dr Bank 10,000 / Cr Cash 10,000 (must net to 0.000 in Cash Flows!)
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Internal cash to bank transfer",
                [(env.BankAccountId, 10000.000m, 0m), (env.CashAccountId, 0m, 10000.000m)],
                ct);

            // 4. PPE purchase: Dr Equipment 15,000 / Cr Bank 15,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 20),
                "Purchase of office equipment",
                [(env.EquipmentAccountId, 15000.000m, 0m), (env.BankAccountId, 0m, 15000.000m)],
                ct);

            // 5. Credit Sales: Dr AR 18,000 / Cr Sales Revenue 18,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Credit sales to customers",
                [(env.ArAccountId, 18000.000m, 0m), (env.SalesRevenueAccountId, 0m, 18000.000m)],
                ct);

            // 6. Cash collection: Dr Cash 12,000 / Cr AR 12,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 20),
                "Customer cash collection",
                [(env.CashAccountId, 12000.000m, 0m), (env.ArAccountId, 0m, 12000.000m)],
                ct);

            // 7. Operating Expense: Dr Operating Expense 5,000 / Cr AP 5,000
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 10),
                "Operating expenses accrued",
                [(env.OperatingExpenseAccountId, 5000.000m, 0m), (env.ApAccountId, 0m, 5000.000m)],
                ct);

            // 8. Depreciation: Dr Depreciation Expense 1,500 / Cr Accumulated Depreciation 1,500
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 25),
                "Annual equipment depreciation",
                [(env.DepreciationExpenseAccountId, 1500.000m, 0m), (env.AccumDeprAccountId, 0m, 1500.000m)],
                ct);

            // === OPEN YEAR 1 CHECK ===
            var openPkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(FiscalYearId: env.FiscalYear1Id, IncludeNotes: true),
                ct);

            Assert.False(openPkg.IsYearClosed);
            Assert.True(openPkg.Sofp.IsBalanced);
            Assert.Equal(0.000m, openPkg.Sofp.AccountingEquationDifference);
            Assert.Equal(18000.000m, openPkg.Sopl.TotalRevenue);
            Assert.Equal(6500.000m, openPkg.Sopl.TotalExpenses);
            Assert.Equal(11500.000m, openPkg.Sopl.NetIncome);
            Assert.Equal(openPkg.Sopl.NetIncome, openPkg.Sofp.CurrentPeriodUnclosedEarnings);
            Assert.Equal(86500.000m, openPkg.Sofp.TotalAssets);
            Assert.Equal(25000.000m, openPkg.Sofp.TotalLiabilities);
            Assert.Equal(61500.000m, openPkg.Sofp.TotalEquity);

            Assert.True(openPkg.Soce.IsReconciled);
            Assert.Equal(0.000m, openPkg.Soce.ReconciliationDifferenceToSofp);
            Assert.Equal(openPkg.Sofp.TotalEquity, openPkg.Soce.ClosingEquity);

            Assert.True(openPkg.CashFlows.IsReconciled);
            Assert.Equal(0.000m, openPkg.CashFlows.ReconciliationDifference);
            Assert.Equal(0.000m, openPkg.CashFlows.CashToSofpDifference);
            Assert.Equal(12000.000m, openPkg.CashFlows.OperatingCashFlow);
            Assert.Equal(-15000.000m, openPkg.CashFlows.InvestingCashFlow);
            Assert.Equal(70000.000m, openPkg.CashFlows.FinancingCashFlow);
            Assert.Equal(67000.000m, openPkg.CashFlows.ClosingCash);
            Assert.Equal(67000.000m, openPkg.CashFlows.SofpCashAndBankTotal);

            // Reconcile identically to LedgerReportingService.TrialBalanceAsync (0.000 difference).
            var tbResult = await reportingService.TrialBalanceAsync(
                new ReportActor(env.CompanyId, FullPermissions),
                new TrialBalanceQuery(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(ReportOperationStatus.Success, tbResult.Status);
            var tb = tbResult.Value!;
            Assert.Equal(0.000m, tb.Difference);

            var tbByAccount = tb.Rows.ToDictionary(r => r.AccountId);
            decimal TbDebitMinusCredit(long accountId) =>
                tbByAccount.TryGetValue(accountId, out var row) ? row.ClosingDebit - row.ClosingCredit : 0m;
            decimal TbCreditMinusDebit(long accountId) =>
                tbByAccount.TryGetValue(accountId, out var row) ? row.ClosingCredit - row.ClosingDebit : 0m;

            var tbAssets =
                TbDebitMinusCredit(env.CashAccountId) +
                TbDebitMinusCredit(env.BankAccountId) +
                TbDebitMinusCredit(env.ArAccountId) +
                TbDebitMinusCredit(env.EquipmentAccountId) +
                TbDebitMinusCredit(env.AccumDeprAccountId);
            var tbLiabilities =
                TbCreditMinusDebit(env.ApAccountId) +
                TbCreditMinusDebit(env.LongTermLoanAccountId);
            var tbMappedEquity =
                TbCreditMinusDebit(env.ShareCapitalAccountId) +
                TbCreditMinusDebit(env.RetainedEarningsAccountId);
            var tbRevenue = TbCreditMinusDebit(env.SalesRevenueAccountId);
            var tbExpenses =
                TbDebitMinusCredit(env.OperatingExpenseAccountId) +
                TbDebitMinusCredit(env.DepreciationExpenseAccountId);

            Assert.Equal(0.000m, openPkg.Sofp.TotalAssets - tbAssets);
            Assert.Equal(0.000m, openPkg.Sofp.TotalLiabilities - tbLiabilities);
            Assert.Equal(0.000m, openPkg.Sofp.MappedEquity - tbMappedEquity);
            Assert.Equal(0.000m, openPkg.Sopl.TotalRevenue - tbRevenue);
            Assert.Equal(0.000m, openPkg.Sopl.TotalExpenses - tbExpenses);

            // === CLOSED YEAR 1 CHECK ===
            await LockAllPeriodsAsync(closeService, closeActor, env.Year1Periods, ct);
            var yecRun = await closeService.ExecuteYearEndCloseAsync(
                closeActor,
                new ExecuteYearEndCloseCommand(
                    env.FiscalYear1Id,
                    env.RetainedEarningsAccountId,
                    Guid.NewGuid(),
                    "Close FY2026"),
                ct);
            Assert.Equal(YearEndCloseStatus.Completed, yecRun.Status);

            var closedPkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(FiscalYearId: env.FiscalYear1Id, IncludeNotes: true),
                ct);

            Assert.True(closedPkg.IsYearClosed);
            Assert.Equal(openPkg.Sopl.TotalRevenue, closedPkg.Sopl.TotalRevenue);
            Assert.Equal(openPkg.Sopl.TotalExpenses, closedPkg.Sopl.TotalExpenses);
            Assert.Equal(openPkg.Sopl.NetIncome, closedPkg.Sopl.NetIncome);
            Assert.Equal(0.000m, closedPkg.Sofp.CurrentPeriodUnclosedEarnings);
            Assert.Equal(openPkg.Sofp.TotalAssets, closedPkg.Sofp.TotalAssets);
            Assert.Equal(openPkg.Sofp.TotalLiabilities, closedPkg.Sofp.TotalLiabilities);
            Assert.Equal(openPkg.Sofp.TotalEquity, closedPkg.Sofp.TotalEquity);
            Assert.Equal(openPkg.Soce.ClosingEquity, closedPkg.Soce.ClosingEquity);
            Assert.Equal(openPkg.CashFlows.ClosingCash, closedPkg.CashFlows.ClosingCash);
            Assert.True(closedPkg.Sofp.IsBalanced);
            Assert.Equal(0.000m, closedPkg.Sofp.AccountingEquationDifference);
            Assert.True(closedPkg.Soce.IsReconciled);
            Assert.Equal(0.000m, closedPkg.Soce.ReconciliationDifferenceToSofp);
            Assert.True(closedPkg.CashFlows.IsReconciled);
            Assert.Equal(0.000m, closedPkg.CashFlows.ReconciliationDifference);
            Assert.Equal(0.000m, closedPkg.CashFlows.CashToSofpDifference);

            // === OSINT SHOCK #1: REVERSED YEAR-END CLOSE CHECK (RX(YEC)) ===
            var reversedYecRun = await closeService.ReverseYearEndCloseAsync(
                closeActor,
                new ReverseYearEndCloseCommand(
                    yecRun.Id,
                    Guid.NewGuid(),
                    "Audit adjustment requires reversing FY2026 year-end close"),
                ct);
            Assert.Equal(YearEndCloseStatus.Reversed, reversedYecRun.Status);

            var reversedYecPkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(FiscalYearId: env.FiscalYear1Id, IncludeNotes: true),
                ct);

            // SOPL must remain EXACTLY 1x (NOT 2x! Proving both YearEndClose (19) and its Reversal (5) are excluded!).
            Assert.Equal(openPkg.Sopl.TotalRevenue, reversedYecPkg.Sopl.TotalRevenue);
            Assert.Equal(openPkg.Sopl.TotalExpenses, reversedYecPkg.Sopl.TotalExpenses);
            Assert.Equal(openPkg.Sopl.NetIncome, reversedYecPkg.Sopl.NetIncome);
            Assert.Equal(openPkg.Sofp.TotalAssets, reversedYecPkg.Sofp.TotalAssets);
            Assert.Equal(openPkg.Sofp.TotalLiabilities, reversedYecPkg.Sofp.TotalLiabilities);
            Assert.Equal(openPkg.Sofp.TotalEquity, reversedYecPkg.Sofp.TotalEquity);
            Assert.True(reversedYecPkg.Sofp.IsBalanced);
            Assert.Equal(0.000m, reversedYecPkg.Sofp.AccountingEquationDifference);
            Assert.True(reversedYecPkg.Soce.IsReconciled);
            Assert.Equal(0.000m, reversedYecPkg.Soce.ReconciliationDifferenceToSofp);
            Assert.True(reversedYecPkg.CashFlows.IsReconciled);
            Assert.Equal(0.000m, reversedYecPkg.CashFlows.ReconciliationDifference);
            Assert.Equal(0.000m, reversedYecPkg.CashFlows.CashToSofpDifference);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task ComparativePeriodsHandleFirstYearAndZeroPriorVarianceCleanly()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtComp_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var fsService = CreateFinancialStatementService(connectionString);
            var fsActor = StatementActor(env.CompanyId, env.AdminUserId);

            await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);

            // Year 1: Capital 10,000; Revenue 4,000; NO Operating Expense (0.000 prior!) and NO Long-Term Loan (0.000 prior!).
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 10),
                "FY2026 Capital",
                [(env.CashAccountId, 10000.000m, 0m), (env.ShareCapitalAccountId, 0m, 10000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 5, 10),
                "FY2026 Sales",
                [(env.CashAccountId, 4000.000m, 0m), (env.SalesRevenueAccountId, 0m, 4000.000m)],
                ct);

            // 1. Run Year 1 without comparative -> HasComparative == false.
            var year1Pkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(FiscalYearId: env.FiscalYear1Id, IncludeNotes: false),
                ct);
            Assert.False(year1Pkg.HasComparative);
            Assert.All(year1Pkg.Sopl.Lines, l =>
            {
                Assert.Null(l.ComparativeAmount);
                Assert.Null(l.VarianceAmount);
                Assert.Null(l.VariancePercent);
            });

            // 2. Post Year 2 activity: Sales 6,000 (+50% vs 4,000) and Operating Expense 1,200 (vs 0.000 prior!).
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2027, 2, 15),
                "FY2027 Sales",
                [(env.CashAccountId, 6000.000m, 0m), (env.SalesRevenueAccountId, 0m, 6000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2027, 4, 20),
                "FY2027 Operating Expense",
                [(env.OperatingExpenseAccountId, 1200.000m, 0m), (env.CashAccountId, 0m, 1200.000m)],
                ct);

            // 3. Run Year 2 with Year 1 comparative -> verify exact variances and zero-prior null VariancePercent guard.
            var year2Pkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(
                    FiscalYearId: env.FiscalYear2Id,
                    ComparativeFiscalYearId: env.FiscalYear1Id,
                    IncludeNotes: false),
                ct);

            Assert.True(year2Pkg.HasComparative);
            Assert.Equal(env.FiscalYear1Id, year2Pkg.ComparativeFiscalYearId);
            Assert.Equal(6000.000m, year2Pkg.Sopl.TotalRevenue);
            Assert.Equal(4000.000m, year2Pkg.Sopl.ComparativeTotalRevenue);
            Assert.Equal(1200.000m, year2Pkg.Sopl.TotalExpenses);
            Assert.Equal(0.000m, year2Pkg.Sopl.ComparativeTotalExpenses);

            var revLine = year2Pkg.Sopl.Lines.Single(l => l.LineCode == "PL-REV");
            Assert.Equal(6000.000m, revLine.CurrentAmount);
            Assert.Equal(4000.000m, revLine.ComparativeAmount);
            Assert.Equal(2000.000m, revLine.VarianceAmount);
            Assert.Equal(50.00m, revLine.VariancePercent);

            var opexLine = year2Pkg.Sopl.Lines.Single(l => l.LineCode == "PL-OPEX");
            Assert.Equal(1200.000m, opexLine.CurrentAmount);
            Assert.Equal(0.000m, opexLine.ComparativeAmount);
            Assert.Equal(1200.000m, opexLine.VarianceAmount);
            Assert.Null(opexLine.VariancePercent);

            // Verify EVERY line across SOFP and SOPL with ComparativeAmount == 0.000m has VariancePercent == null.
            foreach (var line in year2Pkg.Sofp.Lines.Concat(year2Pkg.Sopl.Lines))
            {
                if (line.ComparativeAmount == 0.000m)
                {
                    Assert.Null(line.VariancePercent);
                }
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task LineDrilldownTracesToPostedJournalLinesAndNotesIncludeActivePolicies()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtDrill_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var fsService = CreateFinancialStatementService(connectionString);
            var fsActor = StatementActor(env.CompanyId, env.AdminUserId);

            var mappingId = await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 12),
                "Capital deposit",
                [(env.CashAccountId, 15000.000m, 0m), (env.ShareCapitalAccountId, 0m, 15000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 18),
                "Bank loan deposit",
                [(env.BankAccountId, 8000.000m, 0m), (env.LongTermLoanAccountId, 0m, 8000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 5),
                "March cash sales",
                [(env.CashAccountId, 3500.000m, 0m), (env.SalesRevenueAccountId, 0m, 3500.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 4, 9),
                "April credit sales",
                [(env.ArAccountId, 2500.000m, 0m), (env.SalesRevenueAccountId, 0m, 2500.000m)],
                ct);

            var pkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(FiscalYearId: env.FiscalYear1Id, IncludeNotes: true),
                ct);

            // 1. Drill-down on Revenue line (SOPL).
            var revLine = pkg.Sopl.Lines.Single(l => l.LineCode == "PL-REV");
            var revDrilldown = await fsService.GetLineDrilldownAsync(
                fsActor,
                new FinancialStatementDrilldownQuery(
                    ReportMappingVersionId: mappingId,
                    LineCode: "PL-REV",
                    FromDate: new DateOnly(2026, 1, 1),
                    ToDate: new DateOnly(2026, 12, 31)),
                ct);

            Assert.Equal(revLine.CurrentAmount, revDrilldown.SignedLineAmount);
            Assert.Equal(6000.000m, revDrilldown.SignedLineAmount);
            Assert.Equal(2, revDrilldown.Entries.Count);
            Assert.Equal(revDrilldown.TotalDebit, revDrilldown.Entries.Sum(e => e.Debit));
            Assert.Equal(revDrilldown.TotalCredit, revDrilldown.Entries.Sum(e => e.Credit));
            Assert.All(revDrilldown.Entries, e =>
            {
                Assert.False(string.IsNullOrWhiteSpace(e.JournalEntryNumber));
                Assert.Equal("4100-REV", e.AccountCode);
                Assert.NotEqual(default, e.PostingDate);
                Assert.True(e.Credit > 0m);
            });

            // 2. Drill-down on Cash line (SOFP).
            var cashLine = pkg.Sofp.Lines.Single(l => l.LineCode == "BS-CASH");
            var cashDrilldown = await fsService.GetLineDrilldownAsync(
                fsActor,
                new FinancialStatementDrilldownQuery(
                    ReportMappingVersionId: mappingId,
                    LineCode: "BS-CASH",
                    FromDate: new DateOnly(2026, 1, 1),
                    ToDate: new DateOnly(2026, 12, 31)),
                ct);

            Assert.Equal(cashLine.CurrentAmount, cashDrilldown.SignedLineAmount);
            Assert.Equal(18500.000m, cashDrilldown.SignedLineAmount);
            Assert.Equal(2, cashDrilldown.Entries.Count);
            Assert.Equal(cashDrilldown.TotalDebit - cashDrilldown.TotalCredit, cashDrilldown.SignedLineAmount);
            Assert.All(cashDrilldown.Entries, e =>
            {
                Assert.False(string.IsNullOrWhiteSpace(e.JournalEntryNumber));
                Assert.Equal("1010-CASH", e.AccountCode);
                Assert.NotEqual(default, e.PostingDate);
                Assert.True(e.Debit > 0m);
            });

            // 3. Verify Notes disclosures & LegalClaimDisclaimer.
            Assert.Equal(FinancialStatementRules.LegalClaimDisclaimer, pkg.LegalClaimDisclaimer);
            Assert.Contains("PR-IFRS", pkg.LegalClaimDisclaimer, StringComparison.Ordinal);
            Assert.NotNull(pkg.Notes);
            var notes = pkg.Notes!;

            Assert.Contains(notes.ActivePolicies, p => p.PolicyCode == "POL-IAS1-PRES");
            Assert.Contains(notes.ActivePolicies, p => p.PolicyCode == "POL-IAS16-PPE");
            Assert.NotNull(notes.ProductionActivationGate);
            Assert.Equal(ProductionActivationGateStatus.Blocked, notes.ProductionActivationGate.Status);

            var cashDisclosure = notes.CashAndBankAccounts.Single(a => a.AccountId == env.CashAccountId);
            Assert.True(cashDisclosure.IsCashAccount);
            Assert.Equal(18500.000m, cashDisclosure.ClosingBalance);

            var bankDisclosure = notes.CashAndBankAccounts.Single(a => a.AccountId == env.BankAccountId);
            Assert.True(bankDisclosure.IsBankAccount);
            Assert.Equal(8000.000m, bankDisclosure.ClosingBalance);

            Assert.Equal(env.FiscalYear1Id, notes.PeriodCloseStatus.FiscalYearId);
            Assert.Equal("FY2026", notes.PeriodCloseStatus.FiscalYearCode);
            Assert.False(notes.PeriodCloseStatus.IsYearClosed);
            Assert.Equal(env.Year1Periods.Length, notes.PeriodCloseStatus.OpenPeriodCount);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DimensionalFilteringSlicesSoplAndFlagsSofpAsSubset()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtDim_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var fsService = CreateFinancialStatementService(connectionString);
            var fsActor = StatementActor(env.CompanyId, env.AdminUserId);

            await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);

            // Seed Branch A and Branch B.
            long branchAId;
            long branchBId;
            await using (var context = CreateContext(connectionString))
            {
                var branchA = new Branch
                {
                    CompanyId = env.CompanyId,
                    Code = "BR-AMMAN",
                    NameEn = "Branch A - Amman",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var branchB = new Branch
                {
                    CompanyId = env.CompanyId,
                    Code = "BR-IRBID",
                    NameEn = "Branch B - Irbid",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Branches.AddRange(branchA, branchB);
                await context.SaveChangesAsync(ct);
                branchAId = branchA.Id;
                branchBId = branchB.Id;
            }

            var branchADim = new DimensionAssignment(null, null, branchAId, null, null);
            var branchBDim = new DimensionAssignment(null, null, branchBId, null, null);

            // Branch A: Revenue 9,000, Expense 2,500 -> Net Income 6,500 (tagged on P&L lines; Cash tagged to Branch A).
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 10),
                "Branch A sales",
                [(env.CashAccountId, 9000.000m, 0m), (env.SalesRevenueAccountId, 0m, 9000.000m)],
                ct,
                branchADim);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 2, 20),
                "Branch A expense",
                [(env.OperatingExpenseAccountId, 2500.000m, 0m), (env.ApAccountId, 0m, 2500.000m)],
                ct,
                branchADim);

            // Branch B: Revenue 4,000, Expense 1,000 -> Net Income 3,000.
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 10),
                "Branch B sales",
                [(env.CashAccountId, 4000.000m, 0m), (env.SalesRevenueAccountId, 0m, 4000.000m)],
                ct,
                branchBDim);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 20),
                "Branch B expense",
                [(env.OperatingExpenseAccountId, 1000.000m, 0m), (env.ApAccountId, 0m, 1000.000m)],
                ct,
                branchBDim);

            // Generate Branch A slice.
            var branchAPkg = await fsService.GeneratePackageAsync(
                fsActor,
                new GenerateFinancialStatementQuery(
                    FiscalYearId: env.FiscalYear1Id,
                    DimensionKind: FinancialStatementDimensionKind.Branch,
                    DimensionId: branchAId,
                    IncludeNotes: false),
                ct);

            Assert.True(branchAPkg.IsDimensionalSubset);
            Assert.Equal(FinancialStatementDimensionKind.Branch, branchAPkg.DimensionKind);
            Assert.Equal(branchAId, branchAPkg.DimensionId);
            Assert.Contains("BR-AMMAN", branchAPkg.DimensionLabel ?? string.Empty, StringComparison.Ordinal);
            Assert.Equal(9000.000m, branchAPkg.Sopl.TotalRevenue);
            Assert.Equal(2500.000m, branchAPkg.Sopl.TotalExpenses);
            Assert.Equal(6500.000m, branchAPkg.Sopl.NetIncome);
            Assert.NotEmpty(branchAPkg.Warnings);
            Assert.Contains(branchAPkg.Warnings, w => w.Contains("Dimensional subset", StringComparison.OrdinalIgnoreCase));

            // PublishPackageAsync MUST reject dimensional subset with FS_DIMENSIONAL_PUBLISH_REJECTED.
            var publishDimEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
                fsService.PublishPackageAsync(
                    fsActor,
                    new PublishFinancialStatementPackageCommand(
                        CommandId: Guid.NewGuid(),
                        PackageCode: "FS-2026-BR-A",
                        FiscalYearId: env.FiscalYear1Id,
                        DimensionKind: FinancialStatementDimensionKind.Branch,
                        DimensionId: branchAId),
                    ct));
            Assert.Equal(FinancialStatementService.DimensionalPublishRejectedErrorCode, publishDimEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PublishedStatementPackageIsIdempotentImmutableAndAudited()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtPub_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var journalService = CreateJournalService(connectionString);
            var ifrsService = CreateIfrsService(connectionString);
            var fsService = CreateFinancialStatementService(connectionString);
            var fsActor = StatementActor(env.CompanyId, env.AdminUserId);

            var mappingId = await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);

            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Capital injection",
                [(env.CashAccountId, 25000.000m, 0m), (env.ShareCapitalAccountId, 0m, 25000.000m)],
                ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 3, 15),
                "Sales revenue",
                [(env.CashAccountId, 7000.000m, 0m), (env.SalesRevenueAccountId, 0m, 7000.000m)],
                ct);

            // 1. Publish FS-2026 with CommandId C1 -> Version 1, Published, 64-char hex SHA-256, AuditEvent written.
            var commandId1 = Guid.NewGuid();
            var publishCmd1 = new PublishFinancialStatementPackageCommand(
                CommandId: commandId1,
                PackageCode: "FS-2026",
                FiscalYearId: env.FiscalYear1Id);

            var v1 = await fsService.PublishPackageAsync(fsActor, publishCmd1, ct);
            Assert.Equal(1, v1.Summary.VersionNumber);
            Assert.Equal(FinancialStatementPackageStatus.Published, v1.Summary.Status);
            Assert.Equal(64, v1.Summary.ContentSha256.Length);
            Assert.True(v1.Summary.ContentSha256.All(c => Uri.IsHexDigit(c)));
            Assert.NotEmpty(v1.Lines);

            await using (var auditContext = CreateContext(connectionString))
            {
                var publishedAudit = await auditContext.AuditEvents
                    .AsNoTracking()
                    .Where(e =>
                        e.CompanyId == env.CompanyId &&
                        e.EventType == "FINANCIAL_STATEMENT_PACKAGE_PUBLISHED" &&
                        e.EntityId == v1.Summary.Id)
                    .ToArrayAsync(ct);
                var audit = Assert.Single(publishedAudit);
                Assert.Equal(env.AdminUserId, audit.UserId);
            }

            // 2. Replay with same CommandId C1 -> returns identical package idempotently (zero duplicate rows!).
            var v1Replay = await fsService.PublishPackageAsync(fsActor, publishCmd1, ct);
            Assert.Equal(v1.Summary.Id, v1Replay.Summary.Id);
            Assert.Equal(v1.Summary.VersionNumber, v1Replay.Summary.VersionNumber);
            Assert.Equal(v1.Summary.ContentSha256, v1Replay.Summary.ContentSha256);

            await using (var countContext = CreateContext(connectionString))
            {
                var pkgCount = await countContext.FinancialStatementPackages
                    .CountAsync(p => p.CompanyId == env.CompanyId && p.PackageCode == "FS-2026", ct);
                Assert.Equal(1, pkgCount);
            }

            // 3. Publish FS-2026 again with CommandId C2 -> supersedes v1 and creates v2.
            var commandId2 = Guid.NewGuid();
            var v2 = await fsService.PublishPackageAsync(
                fsActor,
                new PublishFinancialStatementPackageCommand(
                    CommandId: commandId2,
                    PackageCode: "FS-2026",
                    FiscalYearId: env.FiscalYear1Id),
                ct);

            Assert.Equal(2, v2.Summary.VersionNumber);
            Assert.Equal(FinancialStatementPackageStatus.Published, v2.Summary.Status);
            Assert.NotEqual(v1.Summary.Id, v2.Summary.Id);

            var reloadedV1 = await fsService.GetPublishedPackageAsync(fsActor, v1.Summary.Id, ct);
            Assert.NotNull(reloadedV1);
            Assert.Equal(FinancialStatementPackageStatus.Superseded, reloadedV1.Summary.Status);
            Assert.NotNull(reloadedV1.Summary.SupersededAtUtc);

            // Seed a childless published package so SQL DELETE hits trigger 51025 directly (not FK 547).
            long childlessPublishedId;
            await using (var seedContext = CreateContext(connectionString))
            {
                var childless = new FinancialStatementPackageRecord
                {
                    CompanyId = env.CompanyId,
                    PackageCode = "FS-2026-DEL-GUARD",
                    VersionNumber = 1,
                    FiscalYearId = env.FiscalYear1Id,
                    FromDate = new DateOnly(2026, 1, 1),
                    ToDate = new DateOnly(2026, 12, 31),
                    ReportMappingVersionId = mappingId,
                    MappingCompletenessSha256 = new string('a', 64),
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    DimensionKind = (byte)FinancialStatementDimensionKind.None,
                    Status = (byte)FinancialStatementPackageStatus.Published,
                    IsYearClosed = false,
                    TotalAssets = 32000.000m,
                    TotalLiabilities = 0.000m,
                    TotalEquity = 32000.000m,
                    NetIncome = 7000.000m,
                    ClosingCash = 32000.000m,
                    ContentSha256 = new string('b', 64),
                    PayloadJson = "{}",
                    LegalClaimDisclaimer = FinancialStatementRules.LegalClaimDisclaimer,
                    CommandId = Guid.NewGuid(),
                    PublishedByUserId = env.AdminUserId,
                    PublishedAtUtc = DateTimeOffset.UtcNow
                };
                seedContext.FinancialStatementPackages.Add(childless);
                await seedContext.SaveChangesAsync(ct);
                childlessPublishedId = childless.Id;
            }

            // 4. Verify triggers 51025 & 51026 block direct SQL mutation/delete on published package and snapshot lines.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackage] SET [TotalAssets] = 999999.0000 WHERE [Id] = @Id;",
                v2.Summary.Id,
                51025);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FinancialStatementPackage] WHERE [Id] = @Id;",
                childlessPublishedId,
                51025);

            var snapshotLineId = v2.Lines[0].Id;
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackageLine] SET [CurrentAmount] = 1.0000 WHERE [Id] = @Id;",
                snapshotLineId,
                51026);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FinancialStatementPackageLine] WHERE [Id] = @Id;",
                snapshotLineId,
                51026);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PublishPackageRejectsContentDriftBetweenPreviewAndCommit()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFsDrift_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var ifrsService = new IfrsReadinessService(new EfIfrsReadinessStore(connectionString));
            var fsStore = new EfFinancialStatementStore(connectionString);
            var journalService = CreateJournalService(connectionString);

            await SeedActivePoliciesAndMappingAsync(ifrsService, env, ct);
            await PostManualJournalAsync(
                journalService,
                env.CompanyId,
                env.AdminUserId,
                new DateOnly(2026, 1, 15),
                "Initial capital",
                [(env.CashAccountId, 10000.000m, 0m), (env.ShareCapitalAccountId, 0m, 10000.000m)],
                ct);

            var driftEx = await Assert.ThrowsAsync<FinancialStatementDomainException>(() =>
                fsStore.PublishPackageAsync(
                    env.CompanyId,
                    new PublishFinancialStatementPackageCommand(
                        CommandId: Guid.NewGuid(),
                        PackageCode: "STAT-2026-DRIFT",
                        FiscalYearId: env.FiscalYear1Id),
                    resolvedWorkflowRequestId: null,
                    userId: env.AdminUserId,
                    occurredAtUtc: DateTimeOffset.UtcNow,
                    clientMachine: "integration-test-host",
                    cancellationToken: ct,
                    expectedContentSha256: new string('f', 64)));

            Assert.Equal(EfFinancialStatementStore.PublishContentDriftErrorCode, driftEx.ErrorCode);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task HistoricalNotesReflectAsOfDatePpeAndInventoryExcludingFutureMovements()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFsHistNotes_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var fsService = new FinancialStatementService(new EfFinancialStatementStore(connectionString));
            var fsActor = new FinancialStatementActor(env.AdminUserId, env.CompanyId, FullPermissions, "integration-test-host");

            long invAssetId;
            long cogsId;
            long varianceId;
            long grniId;
            long faGainId;
            long faLossId;
            long faImpairId;

            await using (var ctx = CreateContext(connectionString))
            {
                var invAsset = NewAccount(env.CompanyId, "1300-INV", "Inventory Asset", AccountClass.Asset, "D");
                var cogs = NewAccount(env.CompanyId, "5010-COGS", "COGS", AccountClass.Expense, "D");
                var variance = NewAccount(env.CompanyId, "5020-VAR", "Inventory Variance", AccountClass.Expense, "D");
                var grni = NewAccount(env.CompanyId, "2150-GRNI", "GRNI", AccountClass.Liability, "C");
                var faGain = NewAccount(env.CompanyId, "4900-FAG", "Disposal Gain", AccountClass.Revenue, "C");
                var faLoss = NewAccount(env.CompanyId, "5900-FAL", "Disposal Loss", AccountClass.Expense, "D");
                var faImpair = NewAccount(env.CompanyId, "5910-FAI", "Impairment Loss", AccountClass.Expense, "D");
                ctx.Accounts.AddRange(invAsset, cogs, variance, grni, faGain, faLoss, faImpair);
                await ctx.SaveChangesAsync(ct);

                invAssetId = invAsset.Id;
                cogsId = cogs.Id;
                varianceId = variance.Id;
                grniId = grni.Id;
                faGainId = faGain.Id;
                faLossId = faLoss.Id;
                faImpairId = faImpair.Id;
            }

            var invService = new LedgerFlow.Application.Inventory.InventoryService(
                new LedgerFlow.Infrastructure.Inventory.EfInventoryStore(connectionString));
            var invActor = new LedgerFlow.Application.Inventory.InventoryActor(
                env.AdminUserId,
                env.CompanyId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.InventoryView,
                    PermissionKeys.InventoryManage,
                    PermissionKeys.InventoryTransact,
                    PermissionKeys.InventoryAdjust
                },
                "integration-test-host");

            await invService.SetValuationPolicyAsync(
                invActor,
                new LedgerFlow.Application.Inventory.SetValuationPolicyCommand(
                    new DateOnly(2026, 1, 1),
                    LedgerFlow.Domain.Inventory.InventoryValuationMethod.WeightedAverage,
                    false,
                    "WA policy"),
                ct);
            var wh = await invService.CreateWarehouseAsync(
                invActor,
                new LedgerFlow.Application.Inventory.CreateWarehouseCommand("WH-01", "Main WH", null, null),
                ct);
            var item = await invService.CreateItemAsync(
                invActor,
                new LedgerFlow.Application.Inventory.CreateInventoryItemCommand(
                    "SKU-01",
                    "Widget",
                    "GEN",
                    "EA",
                    true,
                    LedgerFlow.Domain.Inventory.InventoryItemTrackingMode.None,
                    invAssetId,
                    cogsId,
                    varianceId,
                    grniId,
                    1m,
                    10m,
                    90,
                    180),
                ct);

            var faService = new LedgerFlow.Application.FixedAssets.FixedAssetsService(
                new LedgerFlow.Infrastructure.FixedAssets.EfFixedAssetsStore(connectionString));
            var faActor = new LedgerFlow.Application.FixedAssets.FixedAssetActor(
                env.AdminUserId,
                env.CompanyId,
                new HashSet<string>(StringComparer.Ordinal)
                {
                    PermissionKeys.FixedAssetsView,
                    PermissionKeys.FixedAssetsManage,
                    PermissionKeys.FixedAssetsDepreciate,
                    PermissionKeys.FixedAssetsDispose
                },
                "integration-test-host");

            var cat = await faService.CreateCategoryAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.CreateAssetCategoryCommand(
                    "EQUIP",
                    "Equipment",
                    12,
                    LedgerFlow.Domain.FixedAssets.DepreciationMethod.StraightLine,
                    null,
                    env.EquipmentAccountId,
                    env.AccumDeprAccountId,
                    env.DepreciationExpenseAccountId,
                    faGainId,
                    faLossId,
                    faImpairId),
                ct);

            // Period 1 (Jan 2026): Inventory 1,000 + PPE 12,000 - 1,000 depr = 11,000 NBV.
            await invService.PostReceiptAsync(
                invActor,
                new LedgerFlow.Application.Inventory.PostStockReceiptCommand(
                    Guid.NewGuid(),
                    wh.Id,
                    item.Id,
                    new DateOnly(2026, 1, 10),
                    10m,
                    "EA",
                    100.000m,
                    "JOD",
                    1m,
                    0m,
                    env.CashAccountId,
                    null,
                    null,
                    null,
                    null,
                    "Jan receipt"),
                ct);

            await faService.CapitalizeAssetAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.CapitalizeFixedAssetCommand(
                    Guid.NewGuid(),
                    "FA-01",
                    "Equipment",
                    cat.Id,
                    null,
                    "SN-01",
                    "HQ",
                    "Ops",
                    null,
                    null,
                    null,
                    null,
                    null,
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 1, 1),
                    "JOD",
                    12000.000m,
                    1m,
                    0m,
                    12,
                    LedgerFlow.Domain.FixedAssets.DepreciationMethod.StraightLine,
                    null,
                    env.CashAccountId,
                    "Jan capitalization"),
                ct);

            await faService.RunPeriodDepreciationAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.RunPeriodDepreciationCommand(
                    Guid.NewGuid(),
                    env.Year1Periods[0].Id,
                    new DateOnly(2026, 1, 31),
                    "Jan depreciation"),
                ct);

            // Period 2 (Feb 2026): Future inventory +500 and future depreciation +1,000!
            await invService.PostReceiptAsync(
                invActor,
                new LedgerFlow.Application.Inventory.PostStockReceiptCommand(
                    Guid.NewGuid(),
                    wh.Id,
                    item.Id,
                    new DateOnly(2026, 2, 10),
                    5m,
                    "EA",
                    100.000m,
                    "JOD",
                    1m,
                    0m,
                    env.CashAccountId,
                    null,
                    null,
                    null,
                    null,
                    "Feb receipt"),
                ct);

            await faService.RunPeriodDepreciationAsync(
                faActor,
                new LedgerFlow.Application.FixedAssets.RunPeriodDepreciationCommand(
                    Guid.NewGuid(),
                    env.Year1Periods[1].Id,
                    new DateOnly(2026, 2, 28),
                    "Feb depreciation"),
                ct);

            // Historical notes as of 2026-01-31 must reflect ONLY Period 1 balances!
            var janNotes = await fsService.GetNotesAsync(fsActor, env.FiscalYear1Id, new DateOnly(2026, 1, 31), ct);
            Assert.Equal(1, janNotes.PropertyPlantAndEquipment.ActiveAssetCount);
            Assert.Equal(12000.000m, janNotes.PropertyPlantAndEquipment.GrossCostBase);
            Assert.Equal(1000.000m, janNotes.PropertyPlantAndEquipment.AccumulatedDepreciationBase);
            Assert.Equal(11000.000m, janNotes.PropertyPlantAndEquipment.NetBookValueBase);
            Assert.Equal(1, janNotes.Inventory.StockedItemCount);
            Assert.Equal(1000.000m, janNotes.Inventory.TotalCarryingValueBase);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnvironment(
        long CompanyId,
        long AdminUserId,
        long FiscalYear1Id,
        long FiscalYear2Id,
        AccountingPeriod[] Year1Periods,
        long CashAccountId,
        long BankAccountId,
        long ArAccountId,
        long EquipmentAccountId,
        long AccumDeprAccountId,
        long ApAccountId,
        long LongTermLoanAccountId,
        long ShareCapitalAccountId,
        long RetainedEarningsAccountId,
        long SalesRevenueAccountId,
        long OperatingExpenseAccountId,
        long DepreciationExpenseAccountId);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "FINSTMT")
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
            DisplayName = "Financial Statements Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.Add(admin);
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

        var cash = NewAccount(company.Id, "1010-CASH", "Cash on Hand", AccountClass.Asset, "D", isCashAccount: true);
        var bank = NewAccount(company.Id, "1020-BANK", "Operating Bank", AccountClass.Asset, "D", isBankAccount: true);
        var ar = NewAccount(company.Id, "1100-AR", "Accounts Receivable", AccountClass.Asset, "D");
        var equipment = NewAccount(company.Id, "1500-PPE", "Equipment", AccountClass.Asset, "D");
        var accumDepr = NewAccount(company.Id, "1510-ACCDEP", "Accumulated Depreciation", AccountClass.Asset, "C");
        var ap = NewAccount(company.Id, "2100-AP", "Accounts Payable", AccountClass.Liability, "C");
        var longTermLoan = NewAccount(company.Id, "2500-LOAN", "Long-Term Loan", AccountClass.Liability, "C");
        var shareCapital = NewAccount(company.Id, "3100-CAP", "Share Capital", AccountClass.Equity, "C");
        var retainedEarnings = NewAccount(company.Id, "3200-RE", "Retained Earnings", AccountClass.Equity, "C");
        var salesRevenue = NewAccount(company.Id, "4100-REV", "Sales Revenue", AccountClass.Revenue, "C");
        var operatingExpense = NewAccount(company.Id, "5100-EXP", "Operating Expense", AccountClass.Expense, "D");
        var depreciationExpense = NewAccount(company.Id, "5200-DEPR", "Depreciation Expense", AccountClass.Expense, "D");

        context.Accounts.AddRange(
            cash,
            bank,
            ar,
            equipment,
            accumDepr,
            ap,
            longTermLoan,
            shareCapital,
            retainedEarnings,
            salesRevenue,
            operatingExpense,
            depreciationExpense);

        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            fy1.Id,
            fy2.Id,
            fy1Periods,
            cash.Id,
            bank.Id,
            ar.Id,
            equipment.Id,
            accumDepr.Id,
            ap.Id,
            longTermLoan.Id,
            shareCapital.Id,
            retainedEarnings.Id,
            salesRevenue.Id,
            operatingExpense.Id,
            depreciationExpense.Id);
    }

    private static async Task<long> SeedActivePoliciesAndMappingAsync(
        IfrsReadinessService ifrsService,
        SeededEnvironment env,
        CancellationToken ct)
    {
        var actor = new IfrsReadinessActor(env.AdminUserId, env.CompanyId, FullPermissions, "integration-test-host");

        var presDraft = await ifrsService.CreatePolicyVersionDraftAsync(
            actor,
            new CreatePolicyVersionDraftCommand(
                CommandId: Guid.NewGuid(),
                PolicyCode: "POL-IAS1-PRES",
                Title: "Presentation of Financial Statements",
                Scope: AccountingPolicyScope.PresentationOfFinancialStatements,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                StandardReference: "IAS 1",
                StandardVersion: "2026",
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                ApprovedTreatment: "Classified statement of financial position and nature-of-expense P&L.",
                ReportMappingImpact: "Governs full financial statement mapping."),
            ct);
        await ifrsService.ActivatePolicyVersionAsync(
            actor,
            new ActivatePolicyVersionCommand(presDraft.Id, Guid.NewGuid(), presDraft.RowVersion),
            ct);

        var ppeDraft = await ifrsService.CreatePolicyVersionDraftAsync(
            actor,
            new CreatePolicyVersionDraftCommand(
                CommandId: Guid.NewGuid(),
                PolicyCode: "POL-IAS16-PPE",
                Title: "Property, Plant and Equipment Measurement",
                Scope: AccountingPolicyScope.PropertyPlantAndEquipment,
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                StandardReference: "IAS 16",
                StandardVersion: "2026",
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                ApprovedTreatment: "Cost Model with straight-line depreciation.",
                ReportMappingImpact: "Maps Equipment and Accumulated Depreciation to non-current assets."),
            ct);
        await ifrsService.ActivatePolicyVersionAsync(
            actor,
            new ActivatePolicyVersionCommand(ppeDraft.Id, Guid.NewGuid(), ppeDraft.RowVersion),
            ct);

        var mappingDraft = await ifrsService.CreateReportMappingVersionDraftAsync(
            actor,
            new CreateReportMappingVersionDraftCommand(
                CommandId: Guid.NewGuid(),
                MappingCode: "IFRS-FULL-2026",
                NameEn: "Full IFRS Financial Statements Mapping",
                NameAr: "ربط القوائم المالية الكامل",
                EntityProfile: IfrsEntityReportingProfile.GeneralCommercialSme,
                EffectiveFrom: new DateOnly(2026, 1, 1),
                EffectiveTo: null,
                Lines:
                [
                    new ReportMappingLineInput("BS-CASH", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 1, "Cash on Hand", "النقد في الصندوق", AccountClass.Asset, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-BANK", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 2, "Cash at Banks", "النقد لدى البنوك", AccountClass.Asset, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-AR", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_ASSETS", 3, "Trade Receivables", "الذمم المدينة", AccountClass.Asset, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-PPE", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_ASSETS", 4, "Property, Plant and Equipment", "الممتلكات والمعدات", AccountClass.Asset, false, "POL-IAS16-PPE"),
                    new ReportMappingLineInput("BS-ACCUM-DEPR", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_ASSETS", 5, "Accumulated Depreciation", "مجمع الاستهلاك", AccountClass.Asset, true, "POL-IAS16-PPE"),
                    new ReportMappingLineInput("BS-AP", ReportStatementKind.StatementOfFinancialPosition, "CURRENT_LIABILITIES", 6, "Trade Payables", "الذمم الدائنة", AccountClass.Liability, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-LT-LOAN", ReportStatementKind.StatementOfFinancialPosition, "NON_CURRENT_LIABILITIES", 7, "Long-Term Borrowings", "القروض طويلة الأجل", AccountClass.Liability, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-SHARE-CAP", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 8, "Share Capital", "رأس المال", AccountClass.Equity, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("BS-RETAINED-EARNINGS", ReportStatementKind.StatementOfFinancialPosition, "EQUITY", 9, "Retained Earnings", "الأرباح المحتجزة", AccountClass.Equity, true, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("PL-REV", ReportStatementKind.StatementOfProfitOrLossAndOci, "REVENUE", 10, "Sales Revenue", "إيرادات المبيعات", AccountClass.Revenue, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("PL-OPEX", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 11, "Operating Expenses", "المصاريف التشغيلية", AccountClass.Expense, false, "POL-IAS1-PRES"),
                    new ReportMappingLineInput("PL-DEPR", ReportStatementKind.StatementOfProfitOrLossAndOci, "EXPENSES", 12, "Depreciation Expense", "مصروف الاستهلاك", AccountClass.Expense, false, "POL-IAS16-PPE")
                ],
                AccountMappings:
                [
                    new ReportAccountMappingInput(env.CashAccountId, "BS-CASH"),
                    new ReportAccountMappingInput(env.BankAccountId, "BS-BANK"),
                    new ReportAccountMappingInput(env.ArAccountId, "BS-AR"),
                    new ReportAccountMappingInput(env.EquipmentAccountId, "BS-PPE"),
                    new ReportAccountMappingInput(env.AccumDeprAccountId, "BS-ACCUM-DEPR"),
                    new ReportAccountMappingInput(env.ApAccountId, "BS-AP"),
                    new ReportAccountMappingInput(env.LongTermLoanAccountId, "BS-LT-LOAN"),
                    new ReportAccountMappingInput(env.ShareCapitalAccountId, "BS-SHARE-CAP"),
                    new ReportAccountMappingInput(env.RetainedEarningsAccountId, "BS-RETAINED-EARNINGS"),
                    new ReportAccountMappingInput(env.SalesRevenueAccountId, "PL-REV"),
                    new ReportAccountMappingInput(env.OperatingExpenseAccountId, "PL-OPEX"),
                    new ReportAccountMappingInput(env.DepreciationExpenseAccountId, "PL-DEPR")
                ]),
            ct);

        var activeMapping = await ifrsService.ActivateReportMappingVersionAsync(
            actor,
            new ActivateReportMappingVersionCommand(mappingDraft.Id, env.FiscalYear1Id, Guid.NewGuid(), mappingDraft.RowVersion),
            ct);

        return activeMapping.Id;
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

    private static FinancialStatementService CreateFinancialStatementService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new FinancialStatementService(
            new EfFinancialStatementStore(connectionString),
            new WorkflowApprovalGate(workflowStore));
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

    private static FinancialStatementActor StatementActor(long companyId, long userId) =>
        new(userId, companyId, FullPermissions, "integration-test-host");

    private static PeriodCloseActor CloseActor(long companyId, long userId) =>
        new(userId, companyId, FullPermissions, "integration-test-host");

    private static Account NewAccount(
        long companyId,
        string code,
        string nameEn,
        AccountClass accountClass,
        string normalBalance,
        bool isCashAccount = false,
        bool isBankAccount = false) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsCashAccount = isCashAccount,
            IsBankAccount = isBankAccount,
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
