using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class OrganizationalDimensionPersistenceTests
{
    private const string IntegrityMigrationId = "20261206110000_AddPersistenceIntegrityGuards";
    private const string DimensionMigrationId = "20261208133015_AddOrganizationalDimensions";

    [Fact]
    public void DimensionMastersPoliciesAndJournalReferencesAreCompanyScoped()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDimensions_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long secondCompanyId;
            long accountId;
            long journalId;
            long secondCompanyCostCenterId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = NewCompany("DIM-A", "Dimensions Company A");
                var secondCompany = NewCompany("DIM-B", "Dimensions Company B");
                context.Companies.AddRange(company, secondCompany);
                context.SaveChanges();
                companyId = company.Id;
                secondCompanyId = secondCompany.Id;

                var account = NewAccount(companyId, "5100-DIM");
                context.Accounts.Add(account);

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                accountId = account.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNo = 12,
                    Name = "December 2026",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);
                context.SaveChanges();

                var journal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = "JV-DIM-0001",
                    JournalType = 1,
                    DocumentDate = new DateOnly(2026, 12, 8),
                    PostingDate = new DateOnly(2026, 12, 8),
                    FiscalYearId = fiscalYear.Id,
                    AccountingPeriodId = period.Id,
                    Description = "Dimension persistence",
                    Status = 0,
                    TotalDebit = 10.000m,
                    TotalCredit = 10.000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.JournalEntries.Add(journal);

                var costCenter = NewCostCenter(companyId, "OPS", "Operations");
                var department = new Department
                {
                    CompanyId = companyId,
                    Code = "FIN",
                    NameEn = "Finance",
                    NameAr = "المالية",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var branch = new Branch
                {
                    CompanyId = companyId,
                    Code = "AMM",
                    NameEn = "Amman",
                    NameAr = "عمان",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var project = new ProjectDimension
                {
                    CompanyId = companyId,
                    Code = "ERP",
                    NameEn = "ERP Expansion",
                    NameAr = "توسعة النظام",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var profitCenter = new ProfitCenter
                {
                    CompanyId = companyId,
                    Code = "SERVICES",
                    NameEn = "Services",
                    NameAr = "الخدمات",
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var secondCompanyCostCenter = NewCostCenter(secondCompanyId, "OPS", "Operations");
                context.AddRange(costCenter, department, branch, project, profitCenter, secondCompanyCostCenter);
                context.SaveChanges();
                journalId = journal.Id;
                secondCompanyCostCenterId = secondCompanyCostCenter.Id;

                Assert.NotEmpty(costCenter.RowVersion);
                Assert.NotEmpty(department.RowVersion);

                context.DimensionPolicies.Add(new DimensionPolicy
                {
                    CompanyId = companyId,
                    TargetType = 1,
                    AccountId = accountId,
                    DimensionType = 1,
                    Requirement = 2,
                    EffectiveFrom = new DateOnly(2026, 1, 1),
                    IsActive = true,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow
                });

                context.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journalId,
                        LineNo = 1,
                        AccountId = accountId,
                        CostCenterId = costCenter.Id,
                        DepartmentId = department.Id,
                        BranchId = branch.Id,
                        ProjectId = project.Id,
                        ProfitCenterId = profitCenter.Id,
                        Debit = 10.000m,
                        Credit = 0m,
                        CreatedAtUtc = DateTime.UtcNow
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journalId,
                        LineNo = 2,
                        AccountId = accountId,
                        Debit = 0m,
                        Credit = 10.000m,
                        CreatedAtUtc = DateTime.UtcNow
                    });
                context.SaveChanges();
            }

            using (var context = CreateContext(connectionString))
            {
                var line = context.JournalEntryLines
                    .AsNoTracking()
                    .Single(item => item.JournalEntryId == journalId && item.LineNo == 1);

                Assert.NotNull(line.CostCenterId);
                Assert.NotNull(line.DepartmentId);
                Assert.NotNull(line.BranchId);
                Assert.NotNull(line.ProjectId);
                Assert.NotNull(line.ProfitCenterId);
            }

            AssertDatabaseUpdateRejected(connectionString, NewCostCenter(companyId, "OPS", "Duplicate"));
            AssertDatabaseUpdateRejected(connectionString, new CostCenter
            {
                CompanyId = companyId,
                Code = "BAD-DATE",
                NameEn = "Invalid dates",
                EffectiveFrom = new DateOnly(2026, 12, 31),
                EffectiveTo = new DateOnly(2026, 1, 1),
                IsActive = true,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            });

            AssertDatabaseUpdateRejected(connectionString, new DimensionPolicy
            {
                CompanyId = companyId,
                TargetType = 1,
                AccountId = accountId,
                DocumentType = 1,
                DimensionType = 2,
                Requirement = 2,
                EffectiveFrom = new DateOnly(2026, 1, 1),
                IsActive = true,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            });

            AssertDatabaseUpdateRejected(connectionString, new DimensionPolicy
            {
                CompanyId = secondCompanyId,
                TargetType = 1,
                AccountId = accountId,
                DimensionType = 1,
                Requirement = 2,
                EffectiveFrom = new DateOnly(2026, 2, 1),
                IsActive = true,
                CreatedByUserId = 1,
                CreatedAtUtc = DateTime.UtcNow
            });

            AssertDatabaseUpdateRejected(connectionString, new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journalId,
                LineNo = 3,
                AccountId = accountId,
                CostCenterId = secondCompanyCostCenterId,
                Debit = 1.000m,
                Credit = 0m,
                CreatedAtUtc = DateTime.UtcNow
            });
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void DimensionMigrationPreservesLegacyJournalMeaningAndSupportsRollback()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowDimensionUpgrade_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long journalId;
            long lineId;

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(IntegrityMigrationId);

                var company = NewCompany("LEGACY-DIM", "Legacy Dimension Upgrade");
                context.Companies.Add(company);
                context.SaveChanges();

                var account = NewAccount(company.Id, "5100-LEGACY");
                var fiscalYear = new FiscalYear
                {
                    CompanyId = company.Id,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Accounts.Add(account);
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();

                var period = new AccountingPeriod
                {
                    CompanyId = company.Id,
                    FiscalYearId = fiscalYear.Id,
                    PeriodNo = 12,
                    Name = "December 2026",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);
                context.SaveChanges();

                var journal = new JournalEntry
                {
                    CompanyId = company.Id,
                    JournalNo = "JV-LEGACY-DIM",
                    JournalType = 1,
                    DocumentDate = new DateOnly(2026, 12, 8),
                    PostingDate = new DateOnly(2026, 12, 8),
                    FiscalYearId = fiscalYear.Id,
                    AccountingPeriodId = period.Id,
                    Description = "Legacy dimension migration",
                    Status = 1,
                    TotalDebit = 25.000m,
                    TotalCredit = 25.000m,
                    CreatedByUserId = 1,
                    CreatedAtUtc = DateTime.UtcNow,
                    PostedByUserId = 1,
                    PostedAtUtc = DateTime.UtcNow
                };
                context.JournalEntries.Add(journal);
                context.SaveChanges();
                journalId = journal.Id;

                context.Database.ExecuteSql(
                    $"""
                    INSERT INTO [acct].[JournalEntryLine]
                        ([CompanyId], [JournalEntryId], [LineNo], [AccountId], [PartyId],
                         [SourceVoucherLineId], [Debit], [Credit], [Description], [ReferenceNo], [CreatedAtUtc])
                    VALUES
                        ({company.Id}, {journal.Id}, 1, {account.Id}, NULL,
                         NULL, {25.000m}, {0m}, {"legacy debit"}, NULL, {DateTime.UtcNow});
                    """);

                lineId = ExecuteScalarLong(
                    connectionString,
                    $"SELECT TOP (1) [Id] FROM [acct].[JournalEntryLine] WHERE [JournalEntryId] = {journalId} ORDER BY [Id];");

                context.GetService<IMigrator>().Migrate(DimensionMigrationId);
            }

            Assert.Equal(
                DimensionMigrationId,
                ExecuteScalarString(
                    connectionString,
                    "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {lineId};"));
            Assert.Equal(
                1,
                ExecuteScalarInt(
                    connectionString,
                    $"SELECT CASE WHEN [CostCenterId] IS NULL AND [DepartmentId] IS NULL AND [BranchId] IS NULL AND [ProjectId] IS NULL AND [ProfitCenterId] IS NULL THEN 1 ELSE 0 END FROM [acct].[JournalEntryLine] WHERE [Id] = {lineId};"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(IntegrityMigrationId);
            }

            Assert.Equal(
                IntegrityMigrationId,
                ExecuteScalarString(
                    connectionString,
                    "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {lineId};"));
            Assert.Equal(
                0,
                ExecuteScalarInt(
                    connectionString,
                    "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID(N'[acct].[JournalEntryLine]') AND name = N'CostCenterId';"));

            using (var context = CreateContext(connectionString))
            {
                context.GetService<IMigrator>().Migrate(DimensionMigrationId);
            }

            Assert.Equal(
                DimensionMigrationId,
                ExecuteScalarString(
                    connectionString,
                    "SELECT TOP (1) [MigrationId] FROM [dbo].[__EFMigrationsHistory] ORDER BY [MigrationId] DESC;"));
            Assert.Equal(25.000m, ExecuteScalarDecimal(connectionString, $"SELECT [Debit] FROM [acct].[JournalEntryLine] WHERE [Id] = {lineId};"));
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static Company NewCompany(string code, string nameEn) =>
        new()
        {
            Code = code,
            NameEn = nameEn,
            BaseCurrencyCode = "JOD",
            CurrencyScale = 3,
            IsActive = true,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static Account NewAccount(long companyId, string code) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = code,
            AccountClass = 5,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static CostCenter NewCostCenter(long companyId, string code, string nameEn) =>
        new()
        {
            CompanyId = companyId,
            Code = code,
            NameEn = nameEn,
            EffectiveFrom = new DateOnly(2026, 1, 1),
            IsActive = true,
            CreatedByUserId = 1,
            CreatedAtUtc = DateTime.UtcNow
        };

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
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
                "LEDGERFLOW_TEST_CONNECTION is required for organizational-dimension persistence tests.")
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

    private static int ExecuteScalarInt(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt32(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static long ExecuteScalarLong(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToInt64(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static decimal ExecuteScalarDecimal(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToDecimal(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string ExecuteScalarString(string connectionString, string sql)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(sql, connection);
        return Convert.ToString(command.ExecuteScalar(), System.Globalization.CultureInfo.InvariantCulture)
               ?? string.Empty;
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
