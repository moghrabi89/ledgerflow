using System.Globalization;
using LedgerFlow.Application.Dimensions;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Payroll;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Dimensions;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Domain.Workflow;
using LedgerFlow.Infrastructure.Accounting;
using LedgerFlow.Infrastructure.Dimensions;
using LedgerFlow.Infrastructure.FiscalPeriods;
using LedgerFlow.Infrastructure.Journals;
using LedgerFlow.Infrastructure.Parties;
using LedgerFlow.Infrastructure.Payroll;
using LedgerFlow.Infrastructure.Persistence;
using LedgerFlow.Infrastructure.Reporting;
using LedgerFlow.Infrastructure.Workflow;
using LedgerFlow.Reporting;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PayrollMandatoryTests
{
    private static readonly IReadOnlySet<string> FullPermissions = new HashSet<string>(
        [
            PermissionKeys.PayrollView,
            PermissionKeys.PayrollEmployeesManage,
            PermissionKeys.PayrollRulesManage,
            PermissionKeys.PayrollActivationManage,
            PermissionKeys.PayrollRunsManage,
            PermissionKeys.PayrollRunsPost,
            PermissionKeys.PayrollRunsReverse,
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
    public async Task PayrollRunPostsBalancedJournalOmitsZeroLinesReconcilesLiabilitiesAndReportsInGl()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollE2E_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var reportingService = CreateReportingService(connectionString);
            var actor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero));

            await ActivateStandardRegimeAndRuleAsync(payrollService, actor, ct);

            // Employee 1: SSC-eligible & income-taxable with other deductions.
            var taxableEmpResult = await payrollService.CreateEmployeeAsync(
                actor,
                new CreatePayrollEmployeeCommand(
                    EmployeeCode: "EMP-TAX-001",
                    FullNameEn: "Tariq Al-Masri",
                    FullNameAr: "طارق المصري",
                    NationalId: "9911002233",
                    Iban: "JO94CBJO0010000000000131000302",
                    BankName: "Arab Bank",
                    HireDate: new DateOnly(2025, 6, 1),
                    BaseSalary: 1800.000m,
                    HousingAllowance: 200.000m,
                    TransportAllowance: 0.000m,
                    OtherFixedAllowance: 0.000m,
                    IsSocialSecurityEligible: true,
                    IsIncomeTaxExempt: false,
                    AnnualPersonalExemption: 0.000m,
                    ExpenseAccountId: env.SalariesExpenseAccountId,
                    Dimensions: new DimensionAssignment(CostCenterId: null, DepartmentId: env.DepartmentHrId, BranchId: env.BranchAId, ProjectId: null, ProfitCenterId: null)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, taxableEmpResult.Status);
            var taxableEmp = taxableEmpResult.Value!;

            // Employee 2: SSC-ineligible & income-tax-exempt with zero deductions (tests zero-line omission).
            var exemptEmpResult = await payrollService.CreateEmployeeAsync(
                actor,
                new CreatePayrollEmployeeCommand(
                    EmployeeCode: "EMP-EXM-002",
                    FullNameEn: "Lina Haddad",
                    FullNameAr: "لينا حداد",
                    NationalId: "9922003344",
                    Iban: "JO71ARAB1000000000123456789012",
                    BankName: "Housing Bank",
                    HireDate: new DateOnly(2025, 8, 1),
                    BaseSalary: 800.000m,
                    HousingAllowance: 0.000m,
                    TransportAllowance: 0.000m,
                    OtherFixedAllowance: 0.000m,
                    IsSocialSecurityEligible: false,
                    IsIncomeTaxExempt: true,
                    AnnualPersonalExemption: 9000.000m,
                    ExpenseAccountId: env.SalariesExpenseAccountId,
                    Dimensions: new DimensionAssignment(CostCenterId: null, DepartmentId: env.DepartmentHrId, BranchId: env.BranchAId, ProjectId: null, ProfitCenterId: null)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, exemptEmpResult.Status);
            var exemptEmp = exemptEmpResult.Value!;

            // 1. Period 1: Exempt-only run verifies 3-step Draft -> Lines -> Posted compatibility & zero-line omission.
            var exemptRunCalc = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap,
                    EmployeeIds: [exemptEmp.Id],
                    Adjustments: null,
                    Notes: "January exempt-only payroll run"),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, exemptRunCalc.Status);
            Assert.Equal(PayrollRunStatus.Calculated, exemptRunCalc.Value!.Summary.Status);
            Assert.Equal(0.000m, exemptRunCalc.Value.Summary.TotalEmployeeSsc);
            Assert.Equal(0.000m, exemptRunCalc.Value.Summary.TotalEmployerSsc);
            Assert.Equal(0.000m, exemptRunCalc.Value.Summary.TotalIncomeTax);
            Assert.Equal(0.000m, exemptRunCalc.Value.Summary.TotalOtherDeductions);
            Assert.Equal(800.000m, exemptRunCalc.Value.Summary.TotalNetPay);

            var exemptRunPost = await payrollService.PostRunAsync(
                actor,
                exemptRunCalc.Value.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), exemptRunCalc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, exemptRunPost.Status);
            Assert.Equal(PayrollRunStatus.Posted, exemptRunPost.Value!.Summary.Status);
            Assert.NotNull(exemptRunPost.Value.Summary.JournalEntryId);

            await using (var verifyCtx = CreateContext(connectionString))
            {
                var exemptJournal = await verifyCtx.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(j => j.Id == exemptRunPost.Value.Summary.JournalEntryId!.Value, ct);
                Assert.Equal((byte)JournalStatus.Posted, exemptJournal.Status);
                Assert.Equal((byte)JournalType.PayrollRun, exemptJournal.JournalType);
                Assert.Equal(800.000m, exemptJournal.TotalDebit);
                Assert.Equal(800.000m, exemptJournal.TotalCredit);

                var exemptLines = await verifyCtx.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.JournalEntryId == exemptJournal.Id)
                    .ToArrayAsync(ct);

                // Only Dr SalariesExpense (800) and Cr NetPayrollPayable (800); zero SSC/Tax/Other lines omitted!
                Assert.Equal(2, exemptLines.Length);
                Assert.All(exemptLines, line => Assert.True(line.Debit > 0m || line.Credit > 0m));
                Assert.DoesNotContain(exemptLines, l => l.AccountId == env.EmployerSscExpenseAccountId);
                Assert.DoesNotContain(exemptLines, l => l.AccountId == env.SscPayableAccountId);
                Assert.DoesNotContain(exemptLines, l => l.AccountId == env.IncomeTaxPayableAccountId);
                Assert.DoesNotContain(exemptLines, l => l.AccountId == env.OtherDeductionsPayableAccountId);
            }

            // 2. Period 2: Full multi-employee run with SSC, Income Tax, and Other Deductions.
            var febActor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 2, 25, 9, 0, 0, TimeSpan.Zero));
            var fullRunCalc = await payrollService.CreateAndCalculateRunAsync(
                febActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[1].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 2, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap,
                    EmployeeIds: null,
                    Adjustments: [new PayrollEmployeeAdjustmentInput(taxableEmp.Id, 50.000m)],
                    Notes: "February regular payroll run"),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, fullRunCalc.Status);

            var fullSummary = fullRunCalc.Value!.Summary;
            Assert.Equal(2, fullSummary.EmployeeCount);
            Assert.Equal(2800.000m, fullSummary.TotalGrossSalary);
            Assert.Equal(150.000m, fullSummary.TotalEmployeeSsc);
            Assert.Equal(285.000m, fullSummary.TotalEmployerSsc);
            Assert.Equal(125.000m, fullSummary.TotalIncomeTax);
            Assert.Equal(50.000m, fullSummary.TotalOtherDeductions);
            Assert.Equal(2475.000m, fullSummary.TotalNetPay);

            // Double-entry balancing identity:
            // Gross + EmployerSSC == NetPay + EmployeeSSC + EmployerSSC + IncomeTax + OtherDeductions
            var totalDebitsExpected = fullSummary.TotalGrossSalary + fullSummary.TotalEmployerSsc;
            var totalCreditsExpected = fullSummary.TotalNetPay
                + fullSummary.TotalEmployeeSsc
                + fullSummary.TotalEmployerSsc
                + fullSummary.TotalIncomeTax
                + fullSummary.TotalOtherDeductions;
            Assert.Equal(totalDebitsExpected, totalCreditsExpected);
            Assert.Equal(3085.000m, totalDebitsExpected);

            var postCmd = new PostPayrollRunCommand(Guid.NewGuid(), fullSummary.RowVersion);
            var posted1 = await payrollService.PostRunAsync(febActor, fullSummary.Id, postCmd, ct);
            var posted2 = await payrollService.PostRunAsync(febActor, fullSummary.Id, postCmd, ct);

            Assert.Equal(PayrollOperationStatus.Success, posted1.Status);
            Assert.Equal(PayrollOperationStatus.Success, posted2.Status);
            Assert.Equal(PayrollRunStatus.Posted, posted1.Value!.Summary.Status);
            Assert.Equal(posted1.Value.Summary.JournalEntryId, posted2.Value!.Summary.JournalEntryId);

            await using (var verifyCtx = CreateContext(connectionString))
            {
                var fullJournal = await verifyCtx.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(j => j.Id == posted1.Value.Summary.JournalEntryId!.Value, ct);
                Assert.Equal((byte)JournalStatus.Posted, fullJournal.Status);
                Assert.Equal((byte)JournalType.PayrollRun, fullJournal.JournalType);
                Assert.Equal(totalDebitsExpected, fullJournal.TotalDebit);
                Assert.Equal(totalCreditsExpected, fullJournal.TotalCredit);

                var fullLines = await verifyCtx.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.JournalEntryId == fullJournal.Id)
                    .ToArrayAsync(ct);
                Assert.All(fullLines, line => Assert.True(line.Debit > 0m || line.Credit > 0m));
                Assert.Equal(totalDebitsExpected, fullLines.Sum(l => l.Debit));
                Assert.Equal(totalCreditsExpected, fullLines.Sum(l => l.Credit));
            }

            // 3. Zero-difference liability reconciliation.
            var reconResult = await payrollService.GetLiabilityReconciliationAsync(febActor, fullSummary.Id, ct);
            Assert.Equal(PayrollOperationStatus.Success, reconResult.Status);
            var recon = reconResult.Value!;
            Assert.True(recon.IsReconciled);
            Assert.Equal(0.000m, recon.TotalDifference);
            Assert.Equal(3085.000m, recon.TotalSubledgerLiability);
            Assert.Equal(3085.000m, recon.TotalPostedGlCredit);
            Assert.Equal(4, recon.Buckets.Count);
            Assert.All(recon.Buckets, b => Assert.Equal(0.000m, b.Difference));

            // 4. Trial Balance, General Ledger, and General Journal reporting handle JournalType.PayrollRun cleanly.
            var reportActor = new ReportActor(env.CompanyId, FullPermissions);
            var tbResult = await reportingService.TrialBalanceAsync(
                reportActor,
                new TrialBalanceQuery(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(ReportOperationStatus.Success, tbResult.Status);
            Assert.Equal(tbResult.Value!.TotalClosingDebit, tbResult.Value.TotalClosingCredit);

            var tbByAccount = tbResult.Value.Rows.ToDictionary(r => r.AccountId);
            Assert.Equal(3600.000m, tbByAccount[env.SalariesExpenseAccountId].ClosingDebit);
            Assert.Equal(285.000m, tbByAccount[env.EmployerSscExpenseAccountId].ClosingDebit);
            Assert.Equal(3275.000m, tbByAccount[env.NetPayrollPayableAccountId].ClosingCredit);
            Assert.Equal(435.000m, tbByAccount[env.SscPayableAccountId].ClosingCredit);
            Assert.Equal(125.000m, tbByAccount[env.IncomeTaxPayableAccountId].ClosingCredit);
            Assert.Equal(50.000m, tbByAccount[env.OtherDeductionsPayableAccountId].ClosingCredit);

            var glResult = await reportingService.GeneralLedgerAsync(
                reportActor,
                new GeneralLedgerQuery(env.SalariesExpenseAccountId, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(ReportOperationStatus.Success, glResult.Status);
            Assert.NotEmpty(glResult.Value!.Lines);
            Assert.Equal(3600.000m, glResult.Value.PeriodDebit);

            var gjResult = await reportingService.GeneralJournalAsync(
                reportActor,
                new GeneralJournalQuery(new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(ReportOperationStatus.Success, gjResult.Status);
            Assert.Equal(gjResult.Value!.TotalDebit, gjResult.Value.TotalCredit);
            Assert.Equal(2, gjResult.Value.Lines.Select(line => line.JournalEntryId).Distinct().Count());
            Assert.All(gjResult.Value.Lines, line => Assert.Equal("PayrollRun", line.SourceType));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task RegimeActivationGateFailsClosedWhenMissingExpiredOrRevokedAndWritesZeroGlEntries()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollGate_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var janActor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 5, 9, 0, 0, TimeSpan.Zero));

            // Seed active statutory rule and active employee, but NO active regime activation yet.
            await CreateAndActivateRuleAsync(
                payrollService,
                janActor,
                "JO-STAT",
                new DateOnly(2026, 1, 1),
                0.075000m,
                0.142500m,
                [new PayrollTaxBracketDefinition(1, 0m, null, 0.050000m)],
                ct);

            var empResult = await payrollService.CreateEmployeeAsync(
                janActor,
                NewEmployeeCommand("EMP-GATE-01", "9800112233", "JO94CBJO0010000000000131000302", 1500.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, empResult.Status);

            // Case 1: No activation exists -> fails closed with ActivationRequired.
            var noActResult = await payrollService.CreateAndCalculateRunAsync(
                janActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.ActivationRequired, noActResult.Status);
            Assert.Contains(noActResult.Issues, i => i.Code == PayrollIssueCodes.ActivationRequired);

            // Case 2: Activation exists with ReviewValidUntil < PayDate -> fails closed with ActivationExpired.
            var expiringActResult = await payrollService.RecordRegimeActivationAsync(
                janActor,
                new RecordPayrollRegimeActivationCommand(
                    ActivationState: PayrollActivationState.Active,
                    AuthorityReference: "JO-SSC-ISTD-2026",
                    AuthorityVerifiedOn: new DateOnly(2026, 1, 2),
                    ProfessionalReviewReference: "CPA-2026-001",
                    ReviewedBy: "Licensed CPA",
                    PrivacyAssessmentReference: "PDPL-DPIA-2026-001",
                    ReviewValidUntil: new DateOnly(2026, 1, 15)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, expiringActResult.Status);

            var expiredCalcResult = await payrollService.CreateAndCalculateRunAsync(
                janActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.ActivationRequired, expiredCalcResult.Status);
            Assert.Contains(expiredCalcResult.Issues, i => i.Code == PayrollIssueCodes.ActivationExpired);

            // Revoke the short-lived activation and record a valid one covering PayDate.
            var revokeShort = await payrollService.RevokeRegimeActivationAsync(
                janActor,
                expiringActResult.Value!.Id,
                new RevokePayrollRegimeActivationCommand("Replaced by annual review", expiringActResult.Value.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, revokeShort.Status);

            var validActResult = await payrollService.RecordRegimeActivationAsync(
                janActor,
                new RecordPayrollRegimeActivationCommand(
                    ActivationState: PayrollActivationState.Active,
                    AuthorityReference: "JO-SSC-ISTD-2026",
                    AuthorityVerifiedOn: new DateOnly(2026, 1, 5),
                    ProfessionalReviewReference: "CPA-2026-002",
                    ReviewedBy: "Licensed CPA",
                    PrivacyAssessmentReference: "PDPL-DPIA-2026-002",
                    ReviewValidUntil: new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, validActResult.Status);

            // Calculate succeeds under valid activation.
            var calcResult = await payrollService.CreateAndCalculateRunAsync(
                janActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, calcResult.Status);
            var calculatedRun = calcResult.Value!.Summary;

            // Case 3: Revoke activation before posting -> PostRunAsync fails closed and writes ZERO GL entries.
            var revokeValid = await payrollService.RevokeRegimeActivationAsync(
                janActor,
                validActResult.Value!.Id,
                new RevokePayrollRegimeActivationCommand("Compliance hold prior to payroll posting", validActResult.Value.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, revokeValid.Status);
            Assert.Equal(PayrollActivationState.Revoked, revokeValid.Value!.ActivationState);

            var blockedPost = await payrollService.PostRunAsync(
                janActor,
                calculatedRun.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calculatedRun.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.ActivationRequired, blockedPost.Status);
            Assert.Contains(blockedPost.Issues, i => i.Code == PayrollIssueCodes.ActivationRequired);

            await using var verifyCtx = CreateContext(connectionString);
            var glCount = await verifyCtx.JournalEntries.CountAsync(j => j.CompanyId == env.CompanyId, ct);
            Assert.Equal(0, glCount);

            var persistedRun = await verifyCtx.PayrollRuns.AsNoTracking().SingleAsync(r => r.Id == calculatedRun.Id, ct);
            Assert.Equal((byte)PayrollRunStatus.Calculated, persistedRun.Status);
            Assert.Null(persistedRun.JournalEntryId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task EffectiveDatedStatutoryRuleVersionsPreserveHistoricalRunReproducibility()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollRules_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var janActor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero));

            await RecordActiveRegimeAsync(payrollService, janActor, ct);

            // Rule v1: EmpSSC 7.5%, ErSSC 14.25%, 5% flat marginal tax rate.
            var ruleV1 = await CreateAndActivateRuleAsync(
                payrollService,
                janActor,
                "JO-STAT",
                new DateOnly(2026, 1, 1),
                0.075000m,
                0.142500m,
                [new PayrollTaxBracketDefinition(1, 0m, null, 0.050000m)],
                ct);

            var empResult = await payrollService.CreateEmployeeAsync(
                janActor,
                NewEmployeeCommand("EMP-HIST-01", "9855443322", "JO94CBJO0010000000000131000302", 2000.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, empResult.Status);
            var emp = empResult.Value!;

            // Run 1 in Period 1 under Rule v1.
            var run1Calc = await payrollService.CreateAndCalculateRunAsync(
                janActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Calc.Status);

            var run1Post = await payrollService.PostRunAsync(
                janActor,
                run1Calc.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), run1Calc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Post.Status);
            var run1BeforeV2 = run1Post.Value!;
            Assert.Equal(ruleV1.Id, run1BeforeV2.Summary.RuleVersionId);
            Assert.Equal(150.000m, run1BeforeV2.Summary.TotalEmployeeSsc);
            Assert.Equal(285.000m, run1BeforeV2.Summary.TotalEmployerSsc);
            Assert.Equal(25.000m, run1BeforeV2.Summary.TotalIncomeTax);
            Assert.Equal(1825.000m, run1BeforeV2.Summary.TotalNetPay);

            // Activate Rule v2 effective 2026-02-01 with higher SSC & tax rates (superseding Rule v1).
            var febActor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 2, 10, 9, 0, 0, TimeSpan.Zero));
            var ruleV2 = await CreateAndActivateRuleAsync(
                payrollService,
                febActor,
                "JO-STAT",
                new DateOnly(2026, 2, 1),
                0.080000m,
                0.150000m,
                [new PayrollTaxBracketDefinition(1, 0m, null, 0.100000m)],
                ct);
            Assert.Equal(2, ruleV2.VersionNumber);
            Assert.Equal(PayrollStatutoryRuleStatus.Active, ruleV2.Status);

            // Verify Run 1 historical lines & GL journal are completely unmutated and reproducible from Rule v1.
            var run1AfterV2Result = await payrollService.GetRunAsync(febActor, run1BeforeV2.Summary.Id, ct);
            Assert.Equal(PayrollOperationStatus.Success, run1AfterV2Result.Status);
            var run1AfterV2 = run1AfterV2Result.Value!;

            Assert.Equal(ruleV1.Id, run1AfterV2.Summary.RuleVersionId);
            Assert.Equal(run1BeforeV2.Summary.TotalEmployeeSsc, run1AfterV2.Summary.TotalEmployeeSsc);
            Assert.Equal(run1BeforeV2.Summary.TotalEmployerSsc, run1AfterV2.Summary.TotalEmployerSsc);
            Assert.Equal(run1BeforeV2.Summary.TotalIncomeTax, run1AfterV2.Summary.TotalIncomeTax);
            Assert.Equal(run1BeforeV2.Summary.TotalNetPay, run1AfterV2.Summary.TotalNetPay);

            var persistedRun1Line = Assert.Single(run1AfterV2.Lines);
            var reproducedLine = PayrollRules.CalculateEmployeeLine(
                new PayrollEmployeeCalculationInput(
                    emp.Id,
                    emp.EmployeeCode,
                    emp.FullNameEn,
                    emp.ExpenseAccountId,
                    emp.BaseSalary,
                    emp.HousingAllowance,
                    emp.TransportAllowance,
                    emp.OtherFixedAllowance,
                    OtherDeductions: 0m,
                    emp.IsSocialSecurityEligible,
                    emp.IsIncomeTaxExempt,
                    emp.AnnualPersonalExemption,
                    emp.Dimensions),
                new PayrollStatutoryRuleDefinition(
                    ruleV1.EmployeeSscRate,
                    ruleV1.EmployerSscRate,
                    ruleV1.SscMonthlySalaryCeiling,
                    ruleV1.StandardAnnualExemption,
                    ruleV1.TaxBrackets));

            Assert.Equal(reproducedLine.EmployeeSscAmount, persistedRun1Line.EmployeeSscAmount);
            Assert.Equal(reproducedLine.EmployerSscAmount, persistedRun1Line.EmployerSscAmount);
            Assert.Equal(reproducedLine.IncomeTaxAmount, persistedRun1Line.IncomeTaxAmount);
            Assert.Equal(reproducedLine.NetPay, persistedRun1Line.NetPay);

            // Run 2 in Period 2 automatically resolves Rule v2 and computes v2 statutory rates.
            var run2Calc = await payrollService.CreateAndCalculateRunAsync(
                febActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[1].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 2, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run2Calc.Status);

            var run2Post = await payrollService.PostRunAsync(
                febActor,
                run2Calc.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), run2Calc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run2Post.Status);
            var run2 = run2Post.Value!.Summary;

            Assert.Equal(ruleV2.Id, run2.RuleVersionId);
            Assert.Equal(160.000m, run2.TotalEmployeeSsc);
            Assert.Equal(300.000m, run2.TotalEmployerSsc);
            Assert.Equal(50.000m, run2.TotalIncomeTax);
            Assert.Equal(1790.000m, run2.TotalNetPay);
            Assert.NotEqual(run1AfterV2.Summary.TotalNetPay, run2.TotalNetPay);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DirectGlReversalIsBlockedWhileGovernedPayrollReversalIsIdempotentAndAllowsReplacementRun()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollRev_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var journalService = CreateJournalService(connectionString);
            var actor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero));

            await ActivateStandardRegimeAndRuleAsync(payrollService, actor, ct);

            var empResult = await payrollService.CreateEmployeeAsync(
                actor,
                NewEmployeeCommand("EMP-REV-01", "9877665544", "JO94CBJO0010000000000131000302", 1600.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, empResult.Status);

            var run1Calc = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Calc.Status);

            var run1Post = await payrollService.PostRunAsync(
                actor,
                run1Calc.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), run1Calc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Post.Status);
            var postedRun1 = run1Post.Value!.Summary;
            Assert.NotNull(postedRun1.JournalEntryId);

            // 1. Direct JournalService.ReverseAsync on JournalType.PayrollRun MUST be rejected with JOURNAL_PAYROLL_LINKED.
            var journalActor = new JournalActor(
                env.CompanyId,
                env.AdminUserId,
                FullPermissions,
                Guid.NewGuid(),
                new DateTime(2026, 1, 29, 10, 0, 0, DateTimeKind.Utc));
            var directReversal = await journalService.ReverseAsync(
                journalActor,
                postedRun1.JournalEntryId!.Value,
                new ReverseJournalCommand(Guid.NewGuid(), new DateOnly(2026, 1, 29), "Unauthorized direct GL reversal"),
                ct);
            Assert.Equal(JournalOperationStatus.Conflict, directReversal.Status);
            Assert.Contains(directReversal.Issues, i => i.Code == JournalIssueCodes.JournalPayrollLinked);

            // 2. Governed PayrollService.ReverseRunAsync succeeds idempotently with CommandId.
            var reverseCmd = new ReversePayrollRunCommand(
                CommandId: Guid.NewGuid(),
                ReversalPostingDate: new DateOnly(2026, 1, 29),
                Reason: "Correcting January allowance input",
                ExpectedRowVersion: postedRun1.RowVersion);

            var rev1 = await payrollService.ReverseRunAsync(actor, postedRun1.Id, reverseCmd, ct);
            var rev2 = await payrollService.ReverseRunAsync(actor, postedRun1.Id, reverseCmd, ct);

            Assert.Equal(PayrollOperationStatus.Success, rev1.Status);
            Assert.Equal(PayrollOperationStatus.Success, rev2.Status);
            Assert.Equal(PayrollRunStatus.Reversed, rev1.Value!.Summary.Status);
            Assert.NotNull(rev1.Value.Summary.ReversalJournalEntryId);
            Assert.Equal(rev1.Value.Summary.ReversalJournalEntryId, rev2.Value!.Summary.ReversalJournalEntryId);
            Assert.Equal("Correcting January allowance input", rev1.Value.Summary.ReversalReason);

            // Verify balanced reversal GL journal nets original payroll journal to zero across every account.
            await using (var verifyCtx = CreateContext(connectionString))
            {
                var origJournal = await verifyCtx.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(j => j.Id == postedRun1.JournalEntryId!.Value, ct);
                var revJournal = await verifyCtx.JournalEntries
                    .AsNoTracking()
                    .SingleAsync(j => j.Id == rev1.Value.Summary.ReversalJournalEntryId!.Value, ct);

                Assert.Equal((byte)JournalStatus.Posted, revJournal.Status);
                Assert.Equal(origJournal.Id, revJournal.ReversalOfJournalEntryId);
                Assert.Equal(origJournal.TotalDebit, revJournal.TotalDebit);
                Assert.Equal(origJournal.TotalCredit, revJournal.TotalCredit);

                var combinedLines = await verifyCtx.JournalEntryLines
                    .AsNoTracking()
                    .Where(l => l.JournalEntryId == origJournal.Id || l.JournalEntryId == revJournal.Id)
                    .ToArrayAsync(ct);

                foreach (var accountGroup in combinedLines.GroupBy(l => l.AccountId))
                {
                    Assert.Equal(0.000m, accountGroup.Sum(l => l.Debit - l.Credit));
                }
            }

            // 3. Replacement Regular run for the SAME (CompanyId, AccountingPeriodId) succeeds
            //    because filtered unique index UX_PayrollRun_Company_Period_Kind_Active excludes Reversed runs.
            var replacementCalc = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 30),
                    RuleVersionId: null,
                    Accounts: env.AccountMap,
                    Notes: "Replacement January payroll run"),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, replacementCalc.Status);
            Assert.NotEqual(postedRun1.Id, replacementCalc.Value!.Summary.Id);

            var replacementPost = await payrollService.PostRunAsync(
                actor,
                replacementCalc.Value.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), replacementCalc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, replacementPost.Status);
            Assert.Equal(PayrollRunStatus.Posted, replacementPost.Value!.Summary.Status);
            Assert.NotNull(replacementPost.Value.Summary.JournalEntryId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task WorkflowApprovalGateEnforcesMakerCheckerAndPayloadBindingOnPayrollRunPosting()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollWf_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var workflowStore = new EfWorkflowStore(connectionString);
            var workflowAdmin = new WorkflowAdministrationService(workflowStore);
            var workflowRuntime = new WorkflowService(workflowStore);
            var payrollService = new PayrollService(
                new EfPayrollStore(connectionString),
                new WorkflowApprovalGate(workflowStore));

            var nowUtc = new DateTime(2026, 1, 25, 10, 0, 0, DateTimeKind.Utc);
            var adminActor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(nowUtc));
            var makerActor = PayrollActor(env.CompanyId, env.MakerUserId, new DateTimeOffset(nowUtc));

            // 1. Configure active "payroll-run-post" Maker/Checker workflow policy.
            var policyResult = await workflowAdmin.CreatePolicyAsync(
                new WorkflowActor(env.CompanyId, env.AdminUserId, FullPermissions, Guid.NewGuid(), nowUtc),
                new CreateWorkflowPolicyCommand(
                    new WorkflowPolicyDefinition(
                        PayrollService.PostRunWorkflowPolicyKey,
                        PayrollService.PostRunWorkflowSubjectType,
                        RequireMakerCheckerSeparation: true,
                        [
                            new WorkflowThresholdRoute(
                                0m,
                                null,
                                [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])
                        ]),
                    nowUtc.AddDays(-1),
                    null),
                ct);
            Assert.Equal(WorkflowAdministrationOperationStatus.Success, policyResult.Status);

            await ActivateStandardRegimeAndRuleAsync(payrollService, adminActor, ct);

            var empResult = await payrollService.CreateEmployeeAsync(
                adminActor,
                NewEmployeeCommand("EMP-WF-01", "9812345678", "JO94CBJO0010000000000131000302", 1800.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, empResult.Status);

            var runCalc = await payrollService.CreateAndCalculateRunAsync(
                makerActor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, runCalc.Status);
            var calculatedRun = runCalc.Value!.Summary;

            // 2. Posting without workflow approval fails closed and writes zero GL entries.
            var blockedNoWf = await payrollService.PostRunAsync(
                makerActor,
                calculatedRun.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calculatedRun.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.ApprovalRequired, blockedNoWf.Status);
            Assert.Contains(blockedNoWf.Issues, i => i.Code == PayrollIssueCodes.WorkflowApprovalRequired);

            await using (var checkCtx = CreateContext(connectionString))
            {
                Assert.Equal(0, await checkCtx.JournalEntries.CountAsync(j => j.CompanyId == env.CompanyId, ct));
            }

            // 3. Maker submits workflow with exact RowVersion & SHA-256 payload binding.
            var binding = PayrollService.BuildPostRunApprovalWorkflowBinding(calculatedRun);
            Assert.Equal(64, binding.PayloadHash.Length);

            var submitResult = await workflowRuntime.SubmitAsync(
                new WorkflowActor(env.CompanyId, env.MakerUserId, FullPermissions, Guid.NewGuid(), nowUtc),
                new SubmitWorkflowCommand(
                    PayrollService.PostRunWorkflowPolicyKey,
                    PayrollService.PostRunWorkflowSubjectType,
                    calculatedRun.Id,
                    Amount: calculatedRun.TotalGrossSalary + calculatedRun.TotalEmployerSsc,
                    PayloadVersion: binding.PayloadVersion,
                    PayloadHash: binding.PayloadHash),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, submitResult.Status);
            var workflow = submitResult.Workflow!;

            // Posting while Pending still fails closed.
            var blockedPending = await payrollService.PostRunAsync(
                makerActor,
                calculatedRun.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calculatedRun.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.ApprovalRequired, blockedPending.Status);
            Assert.Contains(blockedPending.Issues, i => i.Code == PayrollIssueCodes.WorkflowApprovalPending);

            // Maker attempting self-approval is rejected by Maker/Checker separation.
            var selfApprove = await workflowRuntime.DecideAsync(
                new WorkflowActor(env.CompanyId, env.MakerUserId, FullPermissions, Guid.NewGuid(), nowUtc.AddMinutes(1)),
                workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    workflow.PayloadVersion,
                    workflow.PayloadHash,
                    workflow.RowVersion,
                    "Self-approval must be blocked"),
                ct);
            Assert.NotEqual(WorkflowOperationStatus.Success, selfApprove.Status);

            // 4. Independent Checker approves workflow with exact payload version & hash.
            var decideResult = await workflowRuntime.DecideAsync(
                new WorkflowActor(env.CompanyId, env.CheckerUserId, FullPermissions, Guid.NewGuid(), nowUtc.AddMinutes(2)),
                workflow.Id,
                new DecideWorkflowCommand(
                    WorkflowDecisionKind.Approve,
                    workflow.PayloadVersion,
                    workflow.PayloadHash,
                    workflow.RowVersion,
                    "Approved January payroll posting"),
                ct);
            Assert.Equal(WorkflowOperationStatus.Success, decideResult.Status);
            Assert.Equal(WorkflowState.Approved, decideResult.Workflow?.State);

            // 5. Posting now succeeds and links WorkflowApprovalId to the approved workflow.
            var postResult = await payrollService.PostRunAsync(
                adminActor,
                calculatedRun.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calculatedRun.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, postResult.Status);
            Assert.Equal(PayrollRunStatus.Posted, postResult.Value!.Summary.Status);
            Assert.Equal(workflow.Id, postResult.Value.Summary.WorkflowApprovalId);
            Assert.NotNull(postResult.Value.Summary.JournalEntryId);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AuditEventsIsolatePdplPiiAndIndividualEmployeeSalaries()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollPdpl_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var actor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero));

            await ActivateStandardRegimeAndRuleAsync(payrollService, actor, ct);

            const string rawNationalId1 = "9988776655";
            const string rawNationalId2 = "1122334455";
            const string rawIban1 = "JO94CBJO0010000000000131000302";
            const string rawIban2 = "JO71ARAB1000000000123456789012";
            const decimal emp1Salary = 1731.250m;
            const decimal emp2Salary = 2389.750m;

            var emp1Create = await payrollService.CreateEmployeeAsync(
                actor,
                NewEmployeeCommand("EMP-PDPL-01", rawNationalId1, rawIban1, emp1Salary, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp1Create.Status);
            var emp1 = emp1Create.Value!;

            // Stored employee snapshot masks National ID & IBAN.
            Assert.DoesNotContain(rawNationalId1, emp1.NationalIdMasked, StringComparison.OrdinalIgnoreCase);
            Assert.NotNull(emp1.IbanMasked);
            Assert.DoesNotContain(rawIban1, emp1.IbanMasked, StringComparison.OrdinalIgnoreCase);

            var emp2Create = await payrollService.CreateEmployeeAsync(
                actor,
                NewEmployeeCommand("EMP-PDPL-02", rawNationalId2, rawIban2, emp2Salary, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp2Create.Status);

            // Update Employee 1 to also exercise PAYROLL_EMPLOYEE_UPDATED audit payload redaction.
            var emp1Update = await payrollService.UpdateEmployeeAsync(
                actor,
                emp1.Id,
                new UpdatePayrollEmployeeCommand(
                    FullNameEn: emp1.FullNameEn,
                    FullNameAr: emp1.FullNameAr,
                    Iban: rawIban1,
                    BankName: "Arab Bank",
                    Status: PayrollEmployeeStatus.Active,
                    TerminationDate: null,
                    BaseSalary: emp1Salary,
                    HousingAllowance: 0m,
                    TransportAllowance: 0m,
                    OtherFixedAllowance: 0m,
                    IsSocialSecurityEligible: true,
                    IsIncomeTaxExempt: false,
                    AnnualPersonalExemption: 9000.000m,
                    ExpenseAccountId: env.SalariesExpenseAccountId,
                    Dimensions: null,
                    PrivacySubjectReference: "SUBJ-001",
                    ExpectedRowVersion: emp1.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp1Update.Status);

            // Calculate and post a multi-employee payroll run.
            var calcResult = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, calcResult.Status);

            var postResult = await payrollService.PostRunAsync(
                actor,
                calcResult.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), calcResult.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, postResult.Status);

            var emp1Line = postResult.Value!.Lines.Single(l => l.EmployeeId == emp1.Id);
            var emp2Line = postResult.Value.Lines.Single(l => l.EmployeeId == emp2Create.Value!.Id);

            // Sensitive tokens that MUST NEVER appear in audit.AuditEvent (Reason, BeforeJson, AfterJson).
            string[] forbiddenTokens =
            [
                rawNationalId1,
                rawNationalId2,
                rawIban1,
                rawIban2,
                "1731.25",
                "2389.75",
                emp1Line.NetPay.ToString("0.00", CultureInfo.InvariantCulture),
                emp2Line.NetPay.ToString("0.00", CultureInfo.InvariantCulture)
            ];

            // Query [audit].[AuditEvent] directly in SQL Server.
            var observedEventTypes = new List<string>();
            await using (var connection = new SqlConnection(connectionString))
            {
                await connection.OpenAsync(ct);
                await using var command = new SqlCommand(
                    """
                    SELECT [EventType], [Reason], [BeforeJson], [AfterJson]
                    FROM [audit].[AuditEvent]
                    WHERE [CompanyId] = @CompanyId;
                    """,
                    connection);
                command.Parameters.AddWithValue("@CompanyId", env.CompanyId);

                await using var reader = await command.ExecuteReaderAsync(ct);
                while (await reader.ReadAsync(ct))
                {
                    var eventType = reader.GetString(0);
                    var reason = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
                    var beforeJson = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
                    var afterJson = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);

                    observedEventTypes.Add(eventType);

                    foreach (var token in forbiddenTokens)
                    {
                        Assert.DoesNotContain(token, reason, StringComparison.OrdinalIgnoreCase);
                        Assert.DoesNotContain(token, beforeJson, StringComparison.OrdinalIgnoreCase);
                        Assert.DoesNotContain(token, afterJson, StringComparison.OrdinalIgnoreCase);
                    }
                }
            }

            Assert.Contains("PAYROLL_EMPLOYEE_CREATED", observedEventTypes);
            Assert.Contains("PAYROLL_EMPLOYEE_UPDATED", observedEventTypes);
            Assert.Contains("PAYROLL_RUN_CALCULATED", observedEventTypes);
            Assert.Contains("PAYROLL_RUN_POSTED", observedEventTypes);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SqlImmutabilityTriggersAndDuplicateActivePeriodConstraintAreEnforced()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollTrig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var payrollService = CreatePayrollService(connectionString);
            var actor = PayrollActor(env.CompanyId, env.AdminUserId, new DateTimeOffset(2026, 1, 25, 9, 0, 0, TimeSpan.Zero));

            var (activation, rule) = await ActivateStandardRegimeAndRuleAsync(payrollService, actor, ct);

            var empResult = await payrollService.CreateEmployeeAsync(
                actor,
                NewEmployeeCommand("EMP-TRG-01", "9899887766", "JO94CBJO0010000000000131000302", 1400.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, empResult.Status);

            // Calculate & post Regular run in Period 1.
            var run1Calc = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 28),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Calc.Status);

            // 1. Duplicate active Regular run in the same (CompanyId, AccountingPeriodId) is rejected.
            var duplicateRun = await payrollService.CreateAndCalculateRunAsync(
                actor,
                new CreateAndCalculatePayrollRunCommand(
                    CommandId: Guid.NewGuid(),
                    FiscalYearId: env.FiscalYearId,
                    AccountingPeriodId: env.Periods[0].Id,
                    RunKind: PayrollRunKind.Regular,
                    PayDate: new DateOnly(2026, 1, 29),
                    RuleVersionId: null,
                    Accounts: env.AccountMap),
                ct);
            Assert.Equal(PayrollOperationStatus.Conflict, duplicateRun.Status);
            Assert.Contains(duplicateRun.Issues, i => i.Code == PayrollIssueCodes.Conflict);

            var run1Post = await payrollService.PostRunAsync(
                actor,
                run1Calc.Value!.Summary.Id,
                new PostPayrollRunCommand(Guid.NewGuid(), run1Calc.Value.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, run1Post.Status);
            var postedRun = run1Post.Value!;
            var postedLineId = Assert.Single(postedRun.Lines).Id;

            long bracketId;
            await using (var lookupCtx = CreateContext(connectionString))
            {
                bracketId = await lookupCtx.PayrollStatutoryTaxBrackets
                    .AsNoTracking()
                    .Where(b => b.RuleVersionId == rule.Id)
                    .Select(b => b.Id)
                    .FirstAsync(ct);
            }

            // 2. Trigger 51037: Active PayrollStatutoryRuleVersion is immutable.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollStatutoryRuleVersion] SET [EmployeeSscRate] = 0.090000 WHERE [Id] = @Id;",
                rule.Id,
                51037);

            // 3. Trigger 51038: Tax brackets on active PayrollStatutoryRuleVersion block INSERT, UPDATE, DELETE.
            AssertSqlError(
                connectionString,
                $"""
                 INSERT INTO [acct].[PayrollStatutoryTaxBracket]
                     ([CompanyId], [RuleVersionId], [BracketOrder], [AnnualLowerBound], [AnnualUpperBound], [MarginalRate])
                 VALUES
                     ({env.CompanyId}, @Id, 99, 50000.000, 100000.000, 0.250000);
                 """,
                rule.Id,
                51038);
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollStatutoryTaxBracket] SET [MarginalRate] = 0.300000 WHERE [Id] = @Id;",
                bracketId,
                51038);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[PayrollStatutoryTaxBracket] WHERE [Id] = @Id;",
                bracketId,
                51038);

            // 4. Trigger 51039: Active PayrollRegimeActivation blocks parameter tampering and DELETE.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollRegimeActivation] SET [AuthorityReference] = N'Tampered' WHERE [Id] = @Id;",
                activation.Id,
                51039);

            var pendingActResult = await payrollService.RecordRegimeActivationAsync(
                actor,
                new RecordPayrollRegimeActivationCommand(
                    ActivationState: PayrollActivationState.PendingReview,
                    AuthorityReference: "JO-SSC-DEL-GUARD",
                    AuthorityVerifiedOn: new DateOnly(2026, 1, 1),
                    ProfessionalReviewReference: "CPA-DEL-GUARD",
                    ReviewedBy: "Licensed CPA",
                    PrivacyAssessmentReference: "PDPL-DEL-GUARD",
                    ReviewValidUntil: new DateOnly(2026, 12, 31)),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, pendingActResult.Status);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[PayrollRegimeActivation] WHERE [Id] = @Id;",
                pendingActResult.Value!.Id,
                51039);

            // 5. Trigger 51040: Posted PayrollRun blocks mutating totals/fields and DELETE.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollRun] SET [TotalNetPay] = 9999.000 WHERE [Id] = @Id;",
                postedRun.Summary.Id,
                51040);

            // Create a second employee not included in postedRun so INSERT hits trigger 51041 instead of UX (Run, Employee).
            var emp2Result = await payrollService.CreateEmployeeAsync(
                actor,
                NewEmployeeCommand("EMP-TRG-02", "9899887755", "JO71ARAB1000000000123456789012", 1000.000m, env.SalariesExpenseAccountId),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, emp2Result.Status);
            var emp2 = emp2Result.Value!;

            // 6. Trigger 51041: PayrollRunLine on Posted/Finalized run blocks INSERT, UPDATE, and DELETE.
            AssertSqlError(
                connectionString,
                $"""
                 INSERT INTO [acct].[PayrollRunLine]
                     ([CompanyId], [PayrollRunId], [EmployeeId], [ExpenseAccountId], [BaseSalary], [HousingAllowance], [TransportAllowance], [OtherFixedAllowance], [GrossSalary], [InsurableSalary], [EmployeeSscAmount], [EmployerSscAmount], [AnnualizedTaxableIncome], [IncomeTaxAmount], [OtherDeductionsAmount], [NetPay])
                 VALUES
                     ({env.CompanyId}, @Id, {emp2.Id}, {env.SalariesExpenseAccountId}, 1000.000, 0.000, 0.000, 0.000, 1000.000, 1000.000, 75.000, 142.500, 0.000, 0.000, 0.000, 925.000);
                 """,
                postedRun.Summary.Id,
                51041);
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollRunLine] SET [NetPay] = 1.000 WHERE [Id] = @Id;",
                postedLineId,
                51041);
            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[PayrollRunLine] WHERE [Id] = @Id;",
                postedLineId,
                51041);

            // Verify trigger 51040 also blocks DELETE on a posted run (childless OffCycle posted run) and UPDATE after Reversed.
            long childlessPostedRunId;
            await using (var seedCtx = CreateContext(connectionString))
            {
                var childlessPosted = new PayrollRun
                {
                    CompanyId = env.CompanyId,
                    RunNo = "PR-2026-01-DEL-GUARD",
                    FiscalYearId = env.FiscalYearId,
                    AccountingPeriodId = env.Periods[0].Id,
                    RunKind = (byte)PayrollRunKind.OffCycle,
                    Status = (byte)PayrollRunStatus.Posted,
                    PayDate = new DateOnly(2026, 1, 28),
                    CurrencyCode = "JOD",
                    RuleVersionId = rule.Id,
                    ActivationId = activation.Id,
                    EmployerSscExpenseAccountId = env.EmployerSscExpenseAccountId,
                    NetPayrollPayableAccountId = env.NetPayrollPayableAccountId,
                    SscPayableAccountId = env.SscPayableAccountId,
                    IncomeTaxPayableAccountId = env.IncomeTaxPayableAccountId,
                    OtherDeductionsPayableAccountId = env.OtherDeductionsPayableAccountId,
                    EmployeeCount = 0,
                    TotalGrossSalary = 0m,
                    TotalEmployeeSsc = 0m,
                    TotalEmployerSsc = 0m,
                    TotalIncomeTax = 0m,
                    TotalOtherDeductions = 0m,
                    TotalNetPay = 0m,
                    JournalEntryId = postedRun.Summary.JournalEntryId,
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = DateTimeOffset.UtcNow,
                    PostedByUserId = env.AdminUserId,
                    PostedAtUtc = DateTimeOffset.UtcNow
                };
                seedCtx.PayrollRuns.Add(childlessPosted);
                await seedCtx.SaveChangesAsync(ct);
                childlessPostedRunId = childlessPosted.Id;
            }

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[PayrollRun] WHERE [Id] = @Id;",
                childlessPostedRunId,
                51040);

            var revResult = await payrollService.ReverseRunAsync(
                actor,
                postedRun.Summary.Id,
                new ReversePayrollRunCommand(Guid.NewGuid(), new DateOnly(2026, 1, 29), "Reversal for immutability check", postedRun.Summary.RowVersion),
                ct);
            Assert.Equal(PayrollOperationStatus.Success, revResult.Status);

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[PayrollRun] SET [Status] = 4 WHERE [Id] = @Id;",
                postedRun.Summary.Id,
                51040);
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
        long SalariesExpenseAccountId,
        long EmployerSscExpenseAccountId,
        long NetPayrollPayableAccountId,
        long SscPayableAccountId,
        long IncomeTaxPayableAccountId,
        long OtherDeductionsPayableAccountId,
        long BranchAId,
        long DepartmentHrId,
        PayrollJournalAccountMap AccountMap);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "PAYROLL")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Test Company",
            NameAr = "شركة اختبار الرواتب",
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
            DisplayName = "Payroll Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var maker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-maker",
            DisplayName = "Payroll Maker",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        var checker = new ApplicationUser
        {
            CompanyId = company.Id,
            Username = $"{companyCode.ToLowerInvariant()}-checker",
            DisplayName = "Payroll Checker",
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

        var salariesExpense = NewAccount(company.Id, "5100-SAL", "Salaries Expense", AccountClass.Expense, "D");
        var employerSscExpense = NewAccount(company.Id, "5110-SSC", "Employer SSC Expense", AccountClass.Expense, "D");
        var netPayrollPayable = NewAccount(company.Id, "2150-NET", "Net Payroll Payable", AccountClass.Liability, "C");
        var sscPayable = NewAccount(company.Id, "2160-SSC", "SSC Payable", AccountClass.Liability, "C");
        var incomeTaxPayable = NewAccount(company.Id, "2170-TAX", "Income Tax Payable", AccountClass.Liability, "C");
        var otherDeductionsPayable = NewAccount(company.Id, "2180-OTH", "Other Deductions Payable", AccountClass.Liability, "C");
        context.Accounts.AddRange(
            salariesExpense,
            employerSscExpense,
            netPayrollPayable,
            sscPayable,
            incomeTaxPayable,
            otherDeductionsPayable);

        var branchA = new Branch
        {
            CompanyId = company.Id,
            Code = "BR-HQ",
            NameEn = "Headquarters",
            NameAr = "المقر الرئيسي",
            EffectiveFrom = new DateOnly(2026, 1, 1),
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now
        };
        var deptHr = new Department
        {
            CompanyId = company.Id,
            Code = "DEPT-HR",
            NameEn = "Human Resources",
            NameAr = "الموارد البشرية",
            EffectiveFrom = new DateOnly(2026, 1, 1),
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now
        };
        context.Branches.Add(branchA);
        context.Departments.Add(deptHr);
        await context.SaveChangesAsync(ct);

        var accountMap = new PayrollJournalAccountMap(
            EmployerSscExpenseAccountId: employerSscExpense.Id,
            NetPayrollPayableAccountId: netPayrollPayable.Id,
            SscPayableAccountId: sscPayable.Id,
            IncomeTaxPayableAccountId: incomeTaxPayable.Id,
            OtherDeductionsPayableAccountId: otherDeductionsPayable.Id);

        return new SeededEnvironment(
            company.Id,
            admin.Id,
            maker.Id,
            checker.Id,
            fy.Id,
            periods,
            salariesExpense.Id,
            employerSscExpense.Id,
            netPayrollPayable.Id,
            sscPayable.Id,
            incomeTaxPayable.Id,
            otherDeductionsPayable.Id,
            branchA.Id,
            deptHr.Id,
            accountMap);
    }

    private static async Task<(PayrollRegimeActivationSnapshot Activation, PayrollStatutoryRuleVersionSnapshot Rule)>
        ActivateStandardRegimeAndRuleAsync(
            PayrollService payrollService,
            PayrollActor actor,
            CancellationToken ct)
    {
        var activation = await RecordActiveRegimeAsync(payrollService, actor, ct);
        var rule = await CreateAndActivateRuleAsync(
            payrollService,
            actor,
            "JO-STAT",
            new DateOnly(2026, 1, 1),
            0.075000m,
            0.142500m,
            [
                new PayrollTaxBracketDefinition(1, 0.000m, 5000.000m, 0.050000m),
                new PayrollTaxBracketDefinition(2, 5000.000m, 10000.000m, 0.100000m),
                new PayrollTaxBracketDefinition(3, 10000.000m, null, 0.150000m)
            ],
            ct);
        return (activation, rule);
    }

    private static async Task<PayrollRegimeActivationSnapshot> RecordActiveRegimeAsync(
        PayrollService payrollService,
        PayrollActor actor,
        CancellationToken ct)
    {
        var result = await payrollService.RecordRegimeActivationAsync(
            actor,
            new RecordPayrollRegimeActivationCommand(
                ActivationState: PayrollActivationState.Active,
                AuthorityReference: "JO-LABOR-SSC-ISTD-2026",
                AuthorityVerifiedOn: new DateOnly(2026, 1, 1),
                ProfessionalReviewReference: "CPA-REVIEW-2026-001",
                ReviewedBy: "Licensed CPA",
                PrivacyAssessmentReference: "PDPL-DPIA-2026-001",
                ReviewValidUntil: new DateOnly(2026, 12, 31),
                Notes: "Annual payroll regime activation verified"),
            ct);
        Assert.Equal(PayrollOperationStatus.Success, result.Status);
        return result.Value!;
    }

    private static async Task<PayrollStatutoryRuleVersionSnapshot> CreateAndActivateRuleAsync(
        PayrollService payrollService,
        PayrollActor actor,
        string ruleCode,
        DateOnly effectiveFrom,
        decimal employeeSscRate,
        decimal employerSscRate,
        IReadOnlyList<PayrollTaxBracketDefinition> brackets,
        CancellationToken ct)
    {
        var created = await payrollService.CreateStatutoryRuleVersionAsync(
            actor,
            new CreatePayrollStatutoryRuleVersionCommand(
                RuleCode: ruleCode,
                EffectiveFrom: effectiveFrom,
                EffectiveTo: null,
                EmployeeSscRate: employeeSscRate,
                EmployerSscRate: employerSscRate,
                SscMonthlySalaryCeiling: 3612.000m,
                StandardAnnualExemption: 9000.000m,
                AuthorityReference: "JO-SSC-ISTD-2026",
                AuthorityVerifiedOn: effectiveFrom,
                Notes: $"Statutory rule {ruleCode}",
                TaxBrackets: brackets),
            ct);
        Assert.Equal(PayrollOperationStatus.Success, created.Status);

        var activated = await payrollService.ActivateStatutoryRuleVersionAsync(
            actor,
            created.Value!.Id,
            new ActivatePayrollStatutoryRuleVersionCommand(created.Value.RowVersion),
            ct);
        Assert.Equal(PayrollOperationStatus.Success, activated.Status);
        return activated.Value!;
    }

    private static CreatePayrollEmployeeCommand NewEmployeeCommand(
        string employeeCode,
        string rawNationalId,
        string rawIban,
        decimal baseSalary,
        long expenseAccountId) =>
        new(
            EmployeeCode: employeeCode,
            FullNameEn: $"Employee {employeeCode}",
            FullNameAr: $"موظف {employeeCode}",
            NationalId: rawNationalId,
            Iban: rawIban,
            BankName: "Arab Bank",
            HireDate: new DateOnly(2025, 1, 1),
            BaseSalary: baseSalary,
            HousingAllowance: 0.000m,
            TransportAllowance: 0.000m,
            OtherFixedAllowance: 0.000m,
            IsSocialSecurityEligible: true,
            IsIncomeTaxExempt: false,
            AnnualPersonalExemption: 9000.000m,
            ExpenseAccountId: expenseAccountId);

    private static PayrollService CreatePayrollService(string connectionString)
    {
        var workflowStore = new EfWorkflowStore(connectionString);
        return new PayrollService(
            new EfPayrollStore(connectionString),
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

    private static PayrollActor PayrollActor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullPermissions, Guid.NewGuid(), occurredAtUtc, "integration-test-host");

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
            NameAr = nameEn,
            AccountClass = (byte)accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsCashAccount = false,
            IsBankAccount = false,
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
