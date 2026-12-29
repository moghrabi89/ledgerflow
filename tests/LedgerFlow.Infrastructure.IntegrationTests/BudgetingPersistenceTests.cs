using System.Globalization;
using LedgerFlow.Domain.Budgeting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class BudgetingPersistenceTests
{
    private const string PreviousMigrationId = "20261228090841_AddComprehensiveFinancialImmutabilityHardening";
    private const string BudgetingMigrationId = "20261229064635_AddBudgetingAndForecastingPersistence";

    private static readonly string[] ExpectedTables =
    [
        "BudgetVersion",
        "BudgetLine",
        "BudgetRevision",
        "BudgetRevisionLine"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_BudgetVersion_ImmutableApproved",
        "TR_BudgetLine_ImmutableApproved",
        "TR_BudgetRevision_ImmutableApproved",
        "TR_BudgetRevisionLine_ImmutableApproved"
    ];

    [Fact]
    public void BudgetingMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudgetMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(BudgetingMigrationId, applied);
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
                Assert.DoesNotContain(BudgetingMigrationId, appliedAfterRollback);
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
                Assert.Contains(BudgetingMigrationId, appliedAfterReapply);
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
    public void BudgetingConstraintsUniqueIndexesAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowBudget_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long period1Id;
            long period2Id;
            long account1Id;
            long account2Id;
            long branchId;
            long departmentId;
            long costCenterId;
            long projectId;
            long profitCenterId;
            long approvedVersionId;
            long childlessApprovedVersionId;
            long approvedLineId;
            long approvedRevisionId;
            long childlessApprovedRevisionId;
            long approvedRevisionLineId;

            var now = DateTimeOffset.UtcNow;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "BUDGET-CO",
                    NameEn = "Budgeting Persistence Test Co",
                    NameAr = "شركة اختبار الموازنة",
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

                var account1 = new Account
                {
                    CompanyId = companyId,
                    Code = "5100",
                    NameEn = "Salaries Expense",
                    NameAr = "مصروف الرواتب",
                    AccountClass = 5,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var account2 = new Account
                {
                    CompanyId = companyId,
                    Code = "5200",
                    NameEn = "Marketing Expense",
                    NameAr = "مصروف التسويق",
                    AccountClass = 5,
                    NormalBalance = "D",
                    IsPostingAccount = true,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.AddRange(account1, account2);

                var branch = new Branch { CompanyId = companyId, Code = "BR-HQ", NameEn = "Headquarters", NameAr = "المقر الرئيسي", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var department = new Department { CompanyId = companyId, Code = "DEPT-OPS", NameEn = "Operations", NameAr = "العمليات", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var costCenter = new CostCenter { CompanyId = companyId, Code = "CC-01", NameEn = "Core Ops", NameAr = "مركز تكلفة", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var project = new ProjectDimension { CompanyId = companyId, Code = "PRJ-01", NameEn = "Expansion", NameAr = "مشروع التوسع", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                var profitCenter = new ProfitCenter { CompanyId = companyId, Code = "PC-01", NameEn = "Commercial", NameAr = "مركز ربحية", IsActive = true, CreatedAtUtc = DateTime.UtcNow };
                context.Branches.Add(branch);
                context.Departments.Add(department);
                context.CostCenters.Add(costCenter);
                context.Projects.Add(project);
                context.ProfitCenters.Add(profitCenter);
                context.SaveChanges();

                period1Id = period1.Id;
                period2Id = period2.Id;
                account1Id = account1.Id;
                account2Id = account2.Id;
                branchId = branch.Id;
                departmentId = department.Id;
                costCenterId = costCenter.Id;
                projectId = project.Id;
                profitCenterId = profitCenter.Id;

                var approvedVersion = NewVersion(
                    companyId,
                    fiscalYearId,
                    "OPEX-2027",
                    versionNumber: 1,
                    status: (byte)BudgetVersionStatus.Draft,
                    totalPlannedAmount: 10000.0000m,
                    now);
                var childlessApprovedVersion = NewVersion(
                    companyId,
                    fiscalYearId,
                    "OPEX-2027-DEL",
                    versionNumber: 1,
                    status: (byte)BudgetVersionStatus.Approved,
                    totalPlannedAmount: 5000.0000m,
                    now);
                context.BudgetVersions.AddRange(approvedVersion, childlessApprovedVersion);
                context.SaveChanges();

                approvedVersionId = approvedVersion.Id;
                childlessApprovedVersionId = childlessApprovedVersion.Id;

                var dimSlice = new BudgetDimensionSlice(branchId, departmentId, costCenterId, projectId, profitCenterId);
                var line = new BudgetLineRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = approvedVersionId,
                    AccountId = account1Id,
                    AccountingPeriodId = period1Id,
                    BranchId = branchId,
                    DepartmentId = departmentId,
                    CostCenterId = costCenterId,
                    ProjectId = projectId,
                    ProfitCenterId = profitCenterId,
                    DimensionKey = dimSlice.ToDimensionKey(),
                    PlannedAmount = 10000.0000m,
                    Notes = "Initial baseline"
                };
                context.BudgetLines.Add(line);
                context.SaveChanges();
                approvedLineId = line.Id;

                // Approve the budget version (Draft -> Approved).
                approvedVersion.Status = (byte)BudgetVersionStatus.Approved;
                approvedVersion.ApprovedByUserId = 1;
                approvedVersion.ApprovedAtUtc = now;
                approvedVersion.ContentSha256 = new string('b', 64);
                context.SaveChanges();

                var approvedRevision = new BudgetRevisionRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = approvedVersionId,
                    RevisionNo = 1,
                    Kind = (byte)BudgetRevisionKind.Transfer,
                    Status = (byte)BudgetRevisionStatus.Draft,
                    NetDeltaAmount = 0.0000m,
                    Reason = "Reallocate between salaries and marketing",
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                };
                var childlessApprovedRevision = new BudgetRevisionRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = approvedVersionId,
                    RevisionNo = 2,
                    Kind = (byte)BudgetRevisionKind.Supplementary,
                    Status = (byte)BudgetRevisionStatus.Approved,
                    NetDeltaAmount = 2500.0000m,
                    Reason = "Approved supplementary allocation",
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    ApprovedByUserId = 1,
                    ApprovedAtUtc = now
                };
                context.BudgetRevisions.AddRange(approvedRevision, childlessApprovedRevision);
                context.SaveChanges();

                approvedRevisionId = approvedRevision.Id;
                childlessApprovedRevisionId = childlessApprovedRevision.Id;

                var revisionLine = new BudgetRevisionLineRecord
                {
                    CompanyId = companyId,
                    BudgetRevisionId = approvedRevisionId,
                    AccountId = account1Id,
                    AccountingPeriodId = period1Id,
                    BranchId = branchId,
                    DepartmentId = departmentId,
                    CostCenterId = costCenterId,
                    ProjectId = projectId,
                    ProfitCenterId = profitCenterId,
                    DimensionKey = dimSlice.ToDimensionKey(),
                    PreviousAmount = 10000.0000m,
                    DeltaAmount = -1500.0000m,
                    NewAmount = 8500.0000m
                };
                context.BudgetRevisionLines.Add(revisionLine);
                context.SaveChanges();
                approvedRevisionLineId = revisionLine.Id;

                // Approve the revision (Draft -> Approved).
                approvedRevision.Status = (byte)BudgetRevisionStatus.Approved;
                approvedRevision.ApprovedByUserId = 1;
                approvedRevision.ApprovedAtUtc = now;
                context.SaveChanges();
            }

            // 1. Unique index UX_BudgetVersion_Company_Code_Version rejects duplicate code+version.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.BudgetVersions.Add(NewVersion(
                    companyId,
                    fiscalYearId,
                    "OPEX-2027",
                    versionNumber: 1,
                    status: (byte)BudgetVersionStatus.Draft,
                    totalPlannedAmount: 1000.0000m,
                    now)));

            // 2. Unique index UX_BudgetLine_Company_Version_Account_Period_DimKey rejects duplicate dimension key on a Draft version.
            long draftVersionId;
            using (var context = CreateContext(connectionString))
            {
                var draftVersion = NewVersion(
                    companyId,
                    fiscalYearId,
                    "OPEX-2027",
                    versionNumber: 2,
                    status: (byte)BudgetVersionStatus.Draft,
                    totalPlannedAmount: 3000.0000m,
                    now);
                context.BudgetVersions.Add(draftVersion);
                context.SaveChanges();
                draftVersionId = draftVersion.Id;

                context.BudgetLines.Add(new BudgetLineRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = draftVersionId,
                    AccountId = account1Id,
                    AccountingPeriodId = period1Id,
                    DimensionKey = BudgetDimensionSlice.Unassigned.ToDimensionKey(),
                    PlannedAmount = 3000.0000m
                });
                context.SaveChanges();
            }

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.BudgetLines.Add(new BudgetLineRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = draftVersionId,
                    AccountId = account1Id,
                    AccountingPeriodId = period1Id,
                    DimensionKey = BudgetDimensionSlice.Unassigned.ToDimensionKey(),
                    PlannedAmount = 500.0000m
                }));

            // 3. CHECK constraint CK_BudgetRevision_TransferZeroNet rejects Transfer (Kind=1) with NetDeltaAmount <> 0.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.BudgetRevisions.Add(new BudgetRevisionRecord
                {
                    CompanyId = companyId,
                    BudgetVersionId = approvedVersionId,
                    RevisionNo = 99,
                    Kind = (byte)BudgetRevisionKind.Transfer,
                    Status = (byte)BudgetRevisionStatus.Draft,
                    NetDeltaAmount = 100.0000m,
                    Reason = "Invalid non-zero transfer",
                    CommandId = Guid.NewGuid(),
                    CreatedByUserId = 1,
                    CreatedAtUtc = now
                }));

            // 4. Trigger 51033: TR_BudgetVersion_ImmutableApproved blocks mutating amounts/metadata or deleting an Approved version.
            AssertSqlErrorNumber(
                connectionString,
                51033,
                $"UPDATE [acct].[BudgetVersion] SET [TotalPlannedAmount] = 99999.0000 WHERE [Id] = {approvedVersionId};");
            AssertSqlErrorNumber(
                connectionString,
                51033,
                $"DELETE FROM [acct].[BudgetVersion] WHERE [Id] = {childlessApprovedVersionId};");

            // 5. Trigger 51033: Allows governed transitions Approved (2) -> Locked (3) -> Superseded (4), then blocks further updates.
            using (var context = CreateContext(connectionString))
            {
                var version = context.BudgetVersions.Single(x => x.Id == childlessApprovedVersionId);
                version.Status = (byte)BudgetVersionStatus.Locked;
                version.LockedByUserId = 1;
                version.LockedAtUtc = now;
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var version = context.BudgetVersions.Single(x => x.Id == childlessApprovedVersionId);
                version.Status = (byte)BudgetVersionStatus.Superseded;
                version.SupersededAtUtc = now;
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51033,
                $"UPDATE [acct].[BudgetVersion] SET [Status] = 3 WHERE [Id] = {childlessApprovedVersionId};");

            // 6. Trigger 51034: TR_BudgetLine_ImmutableApproved blocks INSERT, UPDATE, and DELETE on Approved BudgetVersion.
            AssertSqlErrorNumber(
                connectionString,
                51034,
                $"""
                INSERT INTO [acct].[BudgetLine]
                    ([CompanyId], [BudgetVersionId], [AccountId], [AccountingPeriodId], [DimensionKey], [PlannedAmount])
                VALUES
                    ({companyId}, {approvedVersionId}, {account2Id}, {period2Id}, N'B:0|D:0|C:0|P:0|R:0', 1200.0000);
                """);
            AssertSqlErrorNumber(
                connectionString,
                51034,
                $"UPDATE [acct].[BudgetLine] SET [PlannedAmount] = 12345.0000 WHERE [Id] = {approvedLineId};");
            AssertSqlErrorNumber(
                connectionString,
                51034,
                $"DELETE FROM [acct].[BudgetLine] WHERE [Id] = {approvedLineId};");

            // 7. Trigger 51035: TR_BudgetRevision_ImmutableApproved blocks UPDATE and DELETE on Approved BudgetRevision.
            AssertSqlErrorNumber(
                connectionString,
                51035,
                $"UPDATE [acct].[BudgetRevision] SET [Reason] = N'Tampered' WHERE [Id] = {approvedRevisionId};");
            AssertSqlErrorNumber(
                connectionString,
                51035,
                $"DELETE FROM [acct].[BudgetRevision] WHERE [Id] = {childlessApprovedRevisionId};");

            // 8. Trigger 51036: TR_BudgetRevisionLine_ImmutableApproved blocks INSERT, UPDATE, and DELETE on Approved BudgetRevision.
            AssertSqlErrorNumber(
                connectionString,
                51036,
                $"""
                INSERT INTO [acct].[BudgetRevisionLine]
                    ([CompanyId], [BudgetRevisionId], [AccountId], [AccountingPeriodId], [DimensionKey], [PreviousAmount], [DeltaAmount], [NewAmount])
                VALUES
                    ({companyId}, {approvedRevisionId}, {account2Id}, {period2Id}, N'B:0|D:0|C:0|P:0|R:0', 0.0000, 1500.0000, 1500.0000);
                """);
            AssertSqlErrorNumber(
                connectionString,
                51036,
                $"UPDATE [acct].[BudgetRevisionLine] SET [DeltaAmount] = -500.0000 WHERE [Id] = {approvedRevisionLineId};");
            AssertSqlErrorNumber(
                connectionString,
                51036,
                $"DELETE FROM [acct].[BudgetRevisionLine] WHERE [Id] = {approvedRevisionLineId};");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static BudgetVersionRecord NewVersion(
        long companyId,
        long fiscalYearId,
        string budgetCode,
        int versionNumber,
        byte status,
        decimal totalPlannedAmount,
        DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYearId,
            BudgetCode = budgetCode,
            NameEn = "FY2027 Operating Budget",
            NameAr = "الموازنة التشغيلية 2027",
            Kind = (byte)BudgetVersionKind.OriginalBudget,
            VersionNumber = versionNumber,
            Status = status,
            WarningThresholdPercent = 85.00m,
            ExceededThresholdPercent = 100.00m,
            TotalPlannedAmount = totalPlannedAmount,
            CommandId = Guid.NewGuid(),
            CreatedByUserId = 1,
            CreatedAtUtc = now,
            ApprovedByUserId = status == (byte)BudgetVersionStatus.Approved ? 1 : null,
            ApprovedAtUtc = status == (byte)BudgetVersionStatus.Approved ? now : null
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
