using System.Globalization;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class PayrollPersistenceTests
{
    private const string PreviousMigrationId = "20261229064635_AddBudgetingAndForecastingPersistence";
    private const string PayrollMigrationId = "20261229104337_AddPayrollAndEmployeeAccountingPersistence";

    private static readonly string[] ExpectedTables =
    [
        "PayrollEmployee",
        "PayrollStatutoryRuleVersion",
        "PayrollStatutoryTaxBracket",
        "PayrollRegimeActivation",
        "PayrollRun",
        "PayrollRunLine"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_PayrollStatutoryRuleVersion_ImmutableActive",
        "TR_PayrollStatutoryTaxBracket_ImmutableActive",
        "TR_PayrollRegimeActivation_ImmutableRevoked",
        "TR_PayrollRun_ImmutablePosted",
        "TR_PayrollRunLine_ImmutableFinalized"
    ];

    [Fact]
    public void PayrollMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayrollMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(PayrollMigrationId, applied);
            }

            foreach (var tableName in ExpectedTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(PayrollMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var tableName in ExpectedTables)
            {
                Assert.Equal(0, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(0, TriggerExists(connectionString, triggerName));
            }

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(PayrollMigrationId, appliedAfterReapply);
            }

            foreach (var tableName in ExpectedTables)
            {
                Assert.Equal(1, TableExistsInAcctSchema(connectionString, tableName));
            }

            foreach (var triggerName in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, triggerName));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void PayrollConstraintsFilteredUniqueIndexAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowPayroll_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long period1Id;
            long period2Id;
            long salaryExpenseAccountId;
            long employerSscExpenseAccountId;
            long netPayableAccountId;
            long sscPayableAccountId;
            long incomeTaxPayableAccountId;
            long otherDeductionsPayableAccountId;
            long branchId;
            long departmentId;
            long costCenterId;
            long projectId;
            long profitCenterId;
            long employee1Id;
            long employee2Id;
            long activeRuleId;
            long childlessActiveRuleId;
            long activeBracketId;
            long pendingActivationId;
            long activeActivationId;
            long childlessActiveActivationId;
            long postedJournalId;
            long reversalJournalId;
            long postedRunId;
            long childlessPostedRunId;
            long postedRunLineId;
            long approvedRunId;

            var now = DateTimeOffset.UtcNow;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "PAYROLL-CO",
                    NameEn = "Payroll Persistence Test Co",
                    NameAr = "شركة اختبار الرواتب",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                fiscalYearId = fiscalYear.Id;

                var period1 = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 1,
                    Name = "Jan 2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 1, 31),
                    Status = 0
                };
                var period2 = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 2,
                    Name = "Feb 2027",
                    StartDate = new DateOnly(2027, 2, 1),
                    EndDate = new DateOnly(2027, 2, 28),
                    Status = 0
                };
                context.AccountingPeriods.AddRange(period1, period2);

                var salaryExpense = NewAccount(companyId, "5100", "Salaries Expense", 5, "D");
                var employerSscExpense = NewAccount(companyId, "5110", "Employer SSC Expense", 5, "D");
                var netPayable = NewAccount(companyId, "2150", "Net Payroll Payable", 2, "C");
                var sscPayable = NewAccount(companyId, "2160", "SSC Payable", 2, "C");
                var taxPayable = NewAccount(companyId, "2170", "Income Tax Payable", 2, "C");
                var otherDedPayable = NewAccount(companyId, "2180", "Other Deductions Payable", 2, "C");
                context.Accounts.AddRange(
                    salaryExpense,
                    employerSscExpense,
                    netPayable,
                    sscPayable,
                    taxPayable,
                    otherDedPayable);

                var branch = new Branch { CompanyId = companyId, Code = "BR-HQ", NameEn = "HQ", NameAr = "المقر", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var department = new Department { CompanyId = companyId, Code = "DEPT-HR", NameEn = "HR", NameAr = "الموارد البشرية", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var costCenter = new CostCenter { CompanyId = companyId, Code = "CC-01", NameEn = "Core", NameAr = "مركز", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var project = new ProjectDimension { CompanyId = companyId, Code = "PRJ-01", NameEn = "Payroll", NameAr = "مشروع", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var profitCenter = new ProfitCenter { CompanyId = companyId, Code = "PC-01", NameEn = "Admin", NameAr = "ربحية", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                context.Branches.Add(branch);
                context.Departments.Add(department);
                context.CostCenters.Add(costCenter);
                context.Projects.Add(project);
                context.ProfitCenters.Add(profitCenter);
                context.SaveChanges();

                period1Id = period1.Id;
                period2Id = period2.Id;
                salaryExpenseAccountId = salaryExpense.Id;
                employerSscExpenseAccountId = employerSscExpense.Id;
                netPayableAccountId = netPayable.Id;
                sscPayableAccountId = sscPayable.Id;
                incomeTaxPayableAccountId = taxPayable.Id;
                otherDeductionsPayableAccountId = otherDedPayable.Id;
                branchId = branch.Id;
                departmentId = department.Id;
                costCenterId = costCenter.Id;
                projectId = project.Id;
                profitCenterId = profitCenter.Id;

                // Verify widened CHECK constraints accept JournalType=20 and DocumentType=20.
                context.DocumentSequences.Add(new DocumentSequence
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    DocumentType = 20,
                    Prefix = "PAY",
                    NextValue = 1,
                    Padding = 6
                });

                var postedJournal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = "PAY-2027-000001",
                    JournalType = 20,
                    DocumentDate = new DateOnly(2027, 1, 28),
                    PostingDate = new DateOnly(2027, 1, 28),
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = period1Id,
                    Description = "Payroll journal",
                    Status = 0,
                    TotalDebit = 1000.000m,
                    TotalCredit = 1000.000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var reversalJournal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = "PAY-2027-000002",
                    JournalType = 20,
                    DocumentDate = new DateOnly(2027, 1, 29),
                    PostingDate = new DateOnly(2027, 1, 29),
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = period1Id,
                    Description = "Payroll reversal journal",
                    Status = 0,
                    TotalDebit = 1000.000m,
                    TotalCredit = 1000.000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntries.AddRange(postedJournal, reversalJournal);

                var employee1 = NewEmployee(
                    companyId,
                    "EMP-001",
                    "9876543210",
                    salaryExpenseAccountId,
                    branchId,
                    departmentId,
                    costCenterId,
                    projectId,
                    profitCenterId,
                    now);
                var employee2 = NewEmployee(
                    companyId,
                    "EMP-002",
                    "9876543211",
                    salaryExpenseAccountId,
                    branchId,
                    departmentId,
                    costCenterId,
                    projectId,
                    profitCenterId,
                    now);
                context.PayrollEmployees.AddRange(employee1, employee2);

                var activeRule = NewRuleVersion(companyId, "JO-STAT", 1, (byte)PayrollStatutoryRuleStatus.Draft, now);
                var childlessActiveRule = NewRuleVersion(companyId, "JO-STAT-DEL", 1, (byte)PayrollStatutoryRuleStatus.Active, now);
                context.PayrollStatutoryRuleVersions.AddRange(activeRule, childlessActiveRule);

                var pendingActivation = NewActivation(companyId, (byte)PayrollActivationState.PendingReview, now);
                var activeActivation = NewActivation(companyId, (byte)PayrollActivationState.Active, now);
                var childlessActiveActivation = NewActivation(companyId, (byte)PayrollActivationState.Active, now);
                context.PayrollRegimeActivations.AddRange(pendingActivation, activeActivation, childlessActiveActivation);
                context.SaveChanges();

                postedJournalId = postedJournal.Id;
                reversalJournalId = reversalJournal.Id;
                employee1Id = employee1.Id;
                employee2Id = employee2.Id;
                activeRuleId = activeRule.Id;
                childlessActiveRuleId = childlessActiveRule.Id;
                pendingActivationId = pendingActivation.Id;
                activeActivationId = activeActivation.Id;
                childlessActiveActivationId = childlessActiveActivation.Id;

                var bracket1 = new PayrollStatutoryTaxBracket
                {
                    CompanyId = companyId,
                    RuleVersionId = activeRuleId,
                    BracketOrder = 1,
                    AnnualLowerBound = 0.000m,
                    AnnualUpperBound = 5000.000m,
                    MarginalRate = 0.050000m
                };
                context.PayrollStatutoryTaxBrackets.Add(bracket1);
                context.SaveChanges();
                activeBracketId = bracket1.Id;

                // Activate the rule version (Draft -> Active).
                activeRule.Status = (byte)PayrollStatutoryRuleStatus.Active;
                activeRule.ActivatedByUserId = 1;
                activeRule.ActivatedAtUtc = now;
                context.SaveChanges();

                var postedRun = NewRun(
                    companyId,
                    "PR-2027-01-REG",
                    fiscalYearId,
                    period1Id,
                    (byte)PayrollRunKind.Regular,
                    (byte)PayrollRunStatus.Draft,
                    activeRuleId,
                    activeActivationId,
                    employerSscExpenseAccountId,
                    netPayableAccountId,
                    sscPayableAccountId,
                    incomeTaxPayableAccountId,
                    otherDeductionsPayableAccountId,
                    postedJournalId,
                    now);
                var childlessPostedRun = NewRun(
                    companyId,
                    "PR-2027-01-OFF",
                    fiscalYearId,
                    period1Id,
                    (byte)PayrollRunKind.OffCycle,
                    (byte)PayrollRunStatus.Posted,
                    activeRuleId,
                    activeActivationId,
                    employerSscExpenseAccountId,
                    netPayableAccountId,
                    sscPayableAccountId,
                    incomeTaxPayableAccountId,
                    otherDeductionsPayableAccountId,
                    postedJournalId,
                    now);
                var approvedRun = NewRun(
                    companyId,
                    "PR-2027-02-REG",
                    fiscalYearId,
                    period2Id,
                    (byte)PayrollRunKind.Regular,
                    (byte)PayrollRunStatus.Approved,
                    activeRuleId,
                    activeActivationId,
                    employerSscExpenseAccountId,
                    netPayableAccountId,
                    sscPayableAccountId,
                    incomeTaxPayableAccountId,
                    otherDeductionsPayableAccountId,
                    null,
                    now);
                context.PayrollRuns.AddRange(postedRun, childlessPostedRun, approvedRun);
                context.SaveChanges();

                postedRunId = postedRun.Id;
                childlessPostedRunId = childlessPostedRun.Id;
                approvedRunId = approvedRun.Id;

                var line1 = NewRunLine(
                    companyId,
                    postedRunId,
                    employee1Id,
                    salaryExpenseAccountId,
                    branchId,
                    departmentId,
                    costCenterId,
                    projectId,
                    profitCenterId);
                context.PayrollRunLines.Add(line1);
                context.SaveChanges();
                postedRunLineId = line1.Id;

                // Post the run (Draft -> Posted).
                postedRun.Status = (byte)PayrollRunStatus.Posted;
                postedRun.PostedByUserId = 1;
                postedRun.PostedAtUtc = now;
                context.SaveChanges();
            }

            // 1. Unique index UX_PayrollEmployee_Company_EmployeeCode rejects duplicate EmployeeCode.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.PayrollEmployees.Add(NewEmployee(
                    companyId,
                    "EMP-001",
                    "9876543299",
                    salaryExpenseAccountId,
                    branchId,
                    departmentId,
                    costCenterId,
                    projectId,
                    profitCenterId,
                    now)));

            // 2. Filtered unique index UX_PayrollEmployee_Company_NationalIdHash rejects duplicate NationalIdHash.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.PayrollEmployees.Add(NewEmployee(
                    companyId,
                    "EMP-099",
                    "9876543210",
                    salaryExpenseAccountId,
                    branchId,
                    departmentId,
                    costCenterId,
                    projectId,
                    profitCenterId,
                    now)));

            // 3. Filtered unique index UX_PayrollRun_Company_Period_Kind_Active rejects second active run for same period+kind.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.PayrollRuns.Add(NewRun(
                    companyId,
                    "PR-2027-01-REG-DUP",
                    fiscalYearId,
                    period1Id,
                    (byte)PayrollRunKind.Regular,
                    (byte)PayrollRunStatus.Draft,
                    activeRuleId,
                    activeActivationId,
                    employerSscExpenseAccountId,
                    netPayableAccountId,
                    sscPayableAccountId,
                    incomeTaxPayableAccountId,
                    otherDeductionsPayableAccountId,
                    null,
                    now)));

            // 4. Filtered unique index allows Cancelled (6) run alongside active run for same period+kind.
            using (var context = CreateContext(connectionString))
            {
                context.PayrollRuns.Add(NewRun(
                    companyId,
                    "PR-2027-01-REG-CANC",
                    fiscalYearId,
                    period1Id,
                    (byte)PayrollRunKind.Regular,
                    (byte)PayrollRunStatus.Cancelled,
                    activeRuleId,
                    activeActivationId,
                    employerSscExpenseAccountId,
                    netPayableAccountId,
                    sscPayableAccountId,
                    incomeTaxPayableAccountId,
                    otherDeductionsPayableAccountId,
                    null,
                    now));
                context.SaveChanges();
            }

            // 5. CHECK constraints reject negative salary, invalid dates, out-of-range rates, and invalid bracket bounds.
            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var emp = NewEmployee(companyId, "EMP-BAD", "1112223334", salaryExpenseAccountId, null, null, null, null, null, now);
                    emp.BaseSalary = -1.000m;
                    context.PayrollEmployees.Add(emp);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var rule = NewRuleVersion(companyId, "JO-BAD", 1, (byte)PayrollStatutoryRuleStatus.Draft, now);
                    rule.EmployeeSscRate = 1.500000m;
                    context.PayrollStatutoryRuleVersions.Add(rule);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var act = NewActivation(companyId, (byte)PayrollActivationState.PendingReview, now);
                    act.ReviewValidUntil = act.AuthorityVerifiedOn.AddDays(-1);
                    context.PayrollRegimeActivations.Add(act);
                });

            // 6. Trigger 51037: TR_PayrollStatutoryRuleVersion_ImmutableActive blocks parameter mutation and DELETE,
            //    allows governed Active (1) -> Superseded (2), then blocks further updates.
            AssertSqlErrorNumber(
                connectionString,
                51037,
                $"UPDATE [acct].[PayrollStatutoryRuleVersion] SET [EmployeeSscRate] = 0.080000 WHERE [Id] = {activeRuleId};");
            AssertSqlErrorNumber(
                connectionString,
                51037,
                $"DELETE FROM [acct].[PayrollStatutoryRuleVersion] WHERE [Id] = {childlessActiveRuleId};");

            using (var context = CreateContext(connectionString))
            {
                var rule = context.PayrollStatutoryRuleVersions.Single(x => x.Id == childlessActiveRuleId);
                rule.Status = (byte)PayrollStatutoryRuleStatus.Superseded;
                rule.SupersededAtUtc = now;
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51037,
                $"UPDATE [acct].[PayrollStatutoryRuleVersion] SET [Status] = 1 WHERE [Id] = {childlessActiveRuleId};");
            AssertSqlErrorNumber(
                connectionString,
                51037,
                $"DELETE FROM [acct].[PayrollStatutoryRuleVersion] WHERE [Id] = {childlessActiveRuleId};");

            // 7. Trigger 51038: TR_PayrollStatutoryTaxBracket_ImmutableActive blocks INSERT, UPDATE, and DELETE when parent rule Status <> 0.
            AssertSqlErrorNumber(
                connectionString,
                51038,
                $"""
                INSERT INTO [acct].[PayrollStatutoryTaxBracket]
                    ([CompanyId], [RuleVersionId], [BracketOrder], [AnnualLowerBound], [AnnualUpperBound], [MarginalRate])
                VALUES
                    ({companyId}, {activeRuleId}, 2, 5000.000, 10000.000, 0.100000);
                """);
            AssertSqlErrorNumber(
                connectionString,
                51038,
                $"UPDATE [acct].[PayrollStatutoryTaxBracket] SET [MarginalRate] = 0.150000 WHERE [Id] = {activeBracketId};");
            AssertSqlErrorNumber(
                connectionString,
                51038,
                $"DELETE FROM [acct].[PayrollStatutoryTaxBracket] WHERE [Id] = {activeBracketId};");

            // 8. Trigger 51039: TR_PayrollRegimeActivation_ImmutableRevoked blocks DELETE always,
            //    blocks parameter mutation on Active, allows governed Active (1) -> Revoked (2), then blocks updates on Revoked.
            AssertSqlErrorNumber(
                connectionString,
                51039,
                $"DELETE FROM [acct].[PayrollRegimeActivation] WHERE [Id] = {pendingActivationId};");
            AssertSqlErrorNumber(
                connectionString,
                51039,
                $"UPDATE [acct].[PayrollRegimeActivation] SET [AuthorityReference] = N'Tampered' WHERE [Id] = {activeActivationId};");

            using (var context = CreateContext(connectionString))
            {
                var activation = context.PayrollRegimeActivations.Single(x => x.Id == childlessActiveActivationId);
                activation.ActivationState = (byte)PayrollActivationState.Revoked;
                activation.RevokedByUserId = 1;
                activation.RevokedAtUtc = now;
                activation.RevocationReason = "Superseded by annual compliance review";
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51039,
                $"UPDATE [acct].[PayrollRegimeActivation] SET [ActivationState] = 1 WHERE [Id] = {childlessActiveActivationId};");

            // 9. Trigger 51040: TR_PayrollRun_ImmutablePosted blocks mutating totals/JournalEntryId or DELETE on Posted,
            //    allows governed Posted (4) -> Reversed (5), then blocks further updates/deletes.
            AssertSqlErrorNumber(
                connectionString,
                51040,
                $"UPDATE [acct].[PayrollRun] SET [TotalNetPay] = 9999.000 WHERE [Id] = {postedRunId};");
            AssertSqlErrorNumber(
                connectionString,
                51040,
                $"DELETE FROM [acct].[PayrollRun] WHERE [Id] = {childlessPostedRunId};");

            using (var context = CreateContext(connectionString))
            {
                var run = context.PayrollRuns.Single(x => x.Id == childlessPostedRunId);
                run.Status = (byte)PayrollRunStatus.Reversed;
                run.ReversalJournalEntryId = reversalJournalId;
                run.ReversalReason = "Incorrect bonus input";
                run.ReversedByUserId = 1;
                run.ReversedAtUtc = now;
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51040,
                $"UPDATE [acct].[PayrollRun] SET [Status] = 4 WHERE [Id] = {childlessPostedRunId};");
            AssertSqlErrorNumber(
                connectionString,
                51040,
                $"DELETE FROM [acct].[PayrollRun] WHERE [Id] = {childlessPostedRunId};");

            // 10. Trigger 51041: TR_PayrollRunLine_ImmutableFinalized blocks INSERT, UPDATE, and DELETE when parent Run Status IN (3,4,5,6).
            AssertSqlErrorNumber(
                connectionString,
                51041,
                $"""
                INSERT INTO [acct].[PayrollRunLine]
                    ([CompanyId], [PayrollRunId], [EmployeeId], [ExpenseAccountId], [BaseSalary], [HousingAllowance], [TransportAllowance], [OtherFixedAllowance], [GrossSalary], [InsurableSalary], [EmployeeSscAmount], [EmployerSscAmount], [AnnualizedTaxableIncome], [IncomeTaxAmount], [OtherDeductionsAmount], [NetPay])
                VALUES
                    ({companyId}, {approvedRunId}, {employee2Id}, {salaryExpenseAccountId}, 1000.000, 0.000, 0.000, 0.000, 1000.000, 1000.000, 75.000, 142.500, 0.000, 0.000, 0.000, 925.000);
                """);
            AssertSqlErrorNumber(
                connectionString,
                51041,
                $"UPDATE [acct].[PayrollRunLine] SET [NetPay] = 1.000 WHERE [Id] = {postedRunLineId};");
            AssertSqlErrorNumber(
                connectionString,
                51041,
                $"DELETE FROM [acct].[PayrollRunLine] WHERE [Id] = {postedRunLineId};");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Account NewAccount(long companyId, string code, string nameEn, byte accountClass, string normalBalance) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            NameAr = nameEn,
            AccountClass = accountClass,
            NormalBalance = normalBalance,
            IsPostingAccount = true,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static PayrollEmployee NewEmployee(
        long companyId,
        string employeeCode,
        string rawNationalId,
        long expenseAccountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId,
        DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            EmployeeCode = employeeCode,
            FullNameEn = "Employee " + employeeCode,
            FullNameAr = "موظف " + employeeCode,
            NationalIdMasked = PayrollRules.MaskSensitiveIdentifier(rawNationalId),
            NationalIdHash = PayrollRules.ComputeSha256Hash(rawNationalId),
            IbanMasked = "****1234",
            BankName = "Arab Bank",
            Status = (byte)PayrollEmployeeStatus.Active,
            HireDate = new DateOnly(2026, 1, 1),
            BaseSalary = 1000.000m,
            HousingAllowance = 100.000m,
            TransportAllowance = 50.000m,
            OtherFixedAllowance = 0.000m,
            IsSocialSecurityEligible = true,
            IsIncomeTaxExempt = false,
            AnnualPersonalExemption = 9000.000m,
            ExpenseAccountId = expenseAccountId,
            BranchId = branchId,
            DepartmentId = departmentId,
            CostCenterId = costCenterId,
            ProjectId = projectId,
            ProfitCenterId = profitCenterId,
            CreatedByUserId = 1,
            CreatedAtUtc = now
        };

    private static PayrollStatutoryRuleVersion NewRuleVersion(
        long companyId,
        string ruleCode,
        int versionNumber,
        byte status,
        DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            RuleCode = ruleCode,
            VersionNumber = versionNumber,
            Status = status,
            EffectiveFrom = new DateOnly(2027, 1, 1),
            EmployeeSscRate = 0.075000m,
            EmployerSscRate = 0.142500m,
            SscMonthlySalaryCeiling = 3612.000m,
            StandardAnnualExemption = 9000.000m,
            AuthorityReference = "JO-SSC-ISTD-2027",
            AuthorityVerifiedOn = new DateOnly(2027, 1, 1),
            CreatedByUserId = 1,
            CreatedAtUtc = now,
            ActivatedByUserId = status == (byte)PayrollStatutoryRuleStatus.Active ? 1 : null,
            ActivatedAtUtc = status == (byte)PayrollStatutoryRuleStatus.Active ? now : null
        };

    private static PayrollRegimeActivation NewActivation(long companyId, byte state, DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            ActivationState = state,
            AuthorityReference = "JO-LABOR-SSC-ISTD-2027",
            AuthorityVerifiedOn = new DateOnly(2027, 1, 1),
            ProfessionalReviewReference = "CPA-REVIEW-2027-001",
            ReviewedBy = "Licensed CPA",
            PrivacyAssessmentReference = "PDPL-DPIA-2027-001",
            ReviewValidUntil = new DateOnly(2027, 12, 31),
            CreatedByUserId = 1,
            CreatedAtUtc = now
        };

    private static PayrollRun NewRun(
        long companyId,
        string runNo,
        long fiscalYearId,
        long accountingPeriodId,
        byte runKind,
        byte status,
        long ruleVersionId,
        long activationId,
        long employerSscExpenseAccountId,
        long netPayrollPayableAccountId,
        long sscPayableAccountId,
        long incomeTaxPayableAccountId,
        long otherDeductionsPayableAccountId,
        long? journalEntryId,
        DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            RunNo = runNo,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = accountingPeriodId,
            RunKind = runKind,
            Status = status,
            PayDate = new DateOnly(2027, 1, 28),
            CurrencyCode = "JOD",
            RuleVersionId = ruleVersionId,
            ActivationId = activationId,
            EmployerSscExpenseAccountId = employerSscExpenseAccountId,
            NetPayrollPayableAccountId = netPayrollPayableAccountId,
            SscPayableAccountId = sscPayableAccountId,
            IncomeTaxPayableAccountId = incomeTaxPayableAccountId,
            OtherDeductionsPayableAccountId = otherDeductionsPayableAccountId,
            EmployeeCount = 1,
            TotalGrossSalary = 1150.000m,
            TotalEmployeeSsc = 86.250m,
            TotalEmployerSsc = 163.875m,
            TotalIncomeTax = 0.000m,
            TotalOtherDeductions = 0.000m,
            TotalNetPay = 1063.750m,
            JournalEntryId = journalEntryId,
            CommandId = Guid.NewGuid(),
            CreatedByUserId = 1,
            CreatedAtUtc = now,
            PostedByUserId = status == (byte)PayrollRunStatus.Posted ? 1 : null,
            PostedAtUtc = status == (byte)PayrollRunStatus.Posted ? now : null
        };

    private static PayrollRunLine NewRunLine(
        long companyId,
        long payrollRunId,
        long employeeId,
        long expenseAccountId,
        long? branchId,
        long? departmentId,
        long? costCenterId,
        long? projectId,
        long? profitCenterId) =>
        new()
        {
            CompanyId = companyId,
            PayrollRunId = payrollRunId,
            EmployeeId = employeeId,
            ExpenseAccountId = expenseAccountId,
            BranchId = branchId,
            DepartmentId = departmentId,
            CostCenterId = costCenterId,
            ProjectId = projectId,
            ProfitCenterId = profitCenterId,
            BaseSalary = 1000.000m,
            HousingAllowance = 100.000m,
            TransportAllowance = 50.000m,
            OtherFixedAllowance = 0.000m,
            GrossSalary = 1150.000m,
            InsurableSalary = 1150.000m,
            EmployeeSscAmount = 86.250m,
            EmployerSscAmount = 163.875m,
            AnnualizedTaxableIncome = 0.000m,
            IncomeTaxAmount = 0.000m,
            OtherDeductionsAmount = 0.000m,
            NetPay = 1063.750m
        };

    private static void AssertDatabaseUpdateRejected(string connectionString, Action<LedgerFlowDbContext> mutate)
    {
        using var context = CreateContext(connectionString);
        mutate(context);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlErrorNumber(string connectionString, int expectedErrorNumber, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        var exception = Assert.Throws<SqlException>(() => command.ExecuteNonQuery());
        Assert.Equal(expectedErrorNumber, exception.Number);
    }

    private static int TableExistsInAcctSchema(string connectionString, string tableName) =>
        ExecuteScalarInt(
            connectionString,
            $"SELECT COUNT(*) FROM sys.tables AS t INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id WHERE s.name = N'acct' AND t.name = N'{tableName}';");

    private static int TriggerExists(string connectionString, string triggerName) =>
        ExecuteScalarInt(
            connectionString,
            $"SELECT COUNT(*) FROM sys.triggers AS tr INNER JOIN sys.objects AS o ON o.object_id = tr.parent_id INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id WHERE s.name = N'acct' AND tr.name = N'{triggerName}';");

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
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
        var connectionString =
            Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_CONNECTION")
            ?? Environment.GetEnvironmentVariable("LEDGERFLOW_TEST_SQLSERVER_CONNECTION");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return @"Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;";
        }

        return connectionString;
    }

    private static string WithDatabase(string masterConnectionString, string databaseName)
    {
        var builder = new SqlConnectionStringBuilder(masterConnectionString)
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
            $"""
            IF DB_ID(N'{databaseName}') IS NOT NULL
            BEGIN
                ALTER DATABASE [{databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                DROP DATABASE [{databaseName}];
            END;
            """,
            connection);
        command.ExecuteNonQuery();
    }
}
