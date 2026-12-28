using System.Globalization;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FinancialStatements;
using LedgerFlow.Domain.Ifrs;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class FinancialStatementPersistenceTests
{
    private const string PreviousMigrationId = "20261227133801_AddIfrsAccountingReadinessPersistence";
    private const string FinancialStatementsMigrationId = "20261228063402_AddFinancialStatementsPersistence";

    private static readonly string[] ExpectedTables =
    [
        "FinancialStatementPackage",
        "FinancialStatementPackageLine"
    ];

    private static readonly string[] ExpectedTriggers =
    [
        "TR_FinancialStatementPackage_ImmutablePublished",
        "TR_FinancialStatementPackageLine_AppendOnly"
    ];

    [Fact]
    public void FinancialStatementsMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmtMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(FinancialStatementsMigrationId, applied);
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
                Assert.DoesNotContain(FinancialStatementsMigrationId, appliedAfterRollback);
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
                Assert.Contains(FinancialStatementsMigrationId, appliedAfterReapply);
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
    public void FinancialStatementConstraintsUniqueIndexesAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowFinStmt_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long fiscalYearId;
            long comparativeFiscalYearId;
            long mappingVersionId;
            long publishedPackageId;
            long childlessPublishedPackageId;
            long draftPackageId;
            long lineId;

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "FINSTMT-CO",
                    NameEn = "Financial Statements Test Co",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var priorFiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 1,
                    IsCurrent = false,
                    CreatedAtUtc = DateTime.UtcNow
                };
                var currentFiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2027",
                    StartDate = new DateOnly(2027, 1, 1),
                    EndDate = new DateOnly(2027, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = DateTime.UtcNow
                };
                context.FiscalYears.AddRange(priorFiscalYear, currentFiscalYear);

                var now = DateTimeOffset.UtcNow;
                var mappingVersion = new ReportMappingVersionRecord
                {
                    CompanyId = companyId,
                    MappingCode = "IFRS-FULL-2027",
                    NameEn = "IFRS Financial Statements Mapping 2027",
                    NameAr = "ربط القوائم المالية 2027",
                    EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
                    VersionNumber = 1,
                    EffectiveFrom = new DateOnly(2027, 1, 1),
                    Status = (byte)ReportMappingVersionStatus.Active,
                    CompletenessSha256 = new string('a', 64),
                    ReviewerReference = "CPA-JO-2027",
                    CreatedByUserId = 1,
                    CreatedAtUtc = now,
                    ActivatedByUserId = 1,
                    ActivatedAtUtc = now
                };
                context.ReportMappingVersions.Add(mappingVersion);
                context.SaveChanges();

                comparativeFiscalYearId = priorFiscalYear.Id;
                fiscalYearId = currentFiscalYear.Id;
                mappingVersionId = mappingVersion.Id;

                var publishedPackage = NewPackage(
                    companyId,
                    fiscalYearId,
                    comparativeFiscalYearId,
                    mappingVersionId,
                    "FS-FY2027-ANNUAL",
                    versionNumber: 1,
                    status: (byte)FinancialStatementPackageStatus.Draft,
                    now);
                var childlessPublishedPackage = NewPackage(
                    companyId,
                    fiscalYearId,
                    comparativeFiscalYearId: null,
                    mappingVersionId,
                    "FS-FY2027-DELETE-GUARD",
                    versionNumber: 1,
                    status: (byte)FinancialStatementPackageStatus.Published,
                    now);
                var draftPackage = NewPackage(
                    companyId,
                    fiscalYearId,
                    comparativeFiscalYearId,
                    mappingVersionId,
                    "FS-FY2027-ANNUAL",
                    versionNumber: 2,
                    status: (byte)FinancialStatementPackageStatus.Draft,
                    now);
                context.FinancialStatementPackages.AddRange(
                    publishedPackage,
                    childlessPublishedPackage,
                    draftPackage);
                context.SaveChanges();

                publishedPackageId = publishedPackage.Id;
                childlessPublishedPackageId = childlessPublishedPackage.Id;
                draftPackageId = draftPackage.Id;

                var line = new FinancialStatementPackageLineRecord
                {
                    CompanyId = companyId,
                    FinancialStatementPackageId = publishedPackageId,
                    StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                    SectionCode = "CURRENT_ASSETS",
                    LineCode = "SFP-CA-CASH",
                    DisplayOrder = 1,
                    NameEn = "Cash and Cash Equivalents",
                    NameAr = "النقد وما في حكمه",
                    LinkedPolicyCode = "POL-IAS1-PRES",
                    CurrentAmount = 25000.0000m,
                    ComparativeAmount = 20000.0000m,
                    VarianceAmount = 5000.0000m,
                    VariancePercent = 25.0000m,
                    IsComputedTotal = false
                };
                context.FinancialStatementPackageLines.Add(line);
                context.SaveChanges();
                lineId = line.Id;

                publishedPackage.Status = (byte)FinancialStatementPackageStatus.Published;
                context.SaveChanges();
            }

            // 1. Unique index UX_FinancialStatementPackage_Company_Code_Version rejects duplicate code+version.
            AssertDatabaseUpdateRejected(
                connectionString,
                NewPackage(
                    companyId,
                    fiscalYearId,
                    comparativeFiscalYearId: null,
                    mappingVersionId,
                    "FS-FY2027-ANNUAL",
                    versionNumber: 1,
                    status: (byte)FinancialStatementPackageStatus.Draft,
                    DateTimeOffset.UtcNow));

            // 2. Unique index UX_FinancialStatementPackageLine_Company_Package_Stmt_Line rejects duplicate line.
            AssertDatabaseUpdateRejected(
                connectionString,
                new FinancialStatementPackageLineRecord
                {
                    CompanyId = companyId,
                    FinancialStatementPackageId = publishedPackageId,
                    StatementKind = (byte)ReportStatementKind.StatementOfFinancialPosition,
                    SectionCode = "CURRENT_ASSETS",
                    LineCode = "SFP-CA-CASH",
                    DisplayOrder = 2,
                    NameEn = "Duplicate Cash Line",
                    NameAr = "سطر نقد مكرر",
                    CurrentAmount = 100.0000m,
                    IsComputedTotal = false
                });

            // 3. CHECK constraint rejects ToDate < FromDate.
            var invalidDatePackage = NewPackage(
                companyId,
                fiscalYearId,
                comparativeFiscalYearId: null,
                mappingVersionId,
                "FS-FY2027-BAD-DATES",
                versionNumber: 1,
                status: (byte)FinancialStatementPackageStatus.Draft,
                DateTimeOffset.UtcNow);
            invalidDatePackage.FromDate = new DateOnly(2027, 12, 31);
            invalidDatePackage.ToDate = new DateOnly(2027, 1, 1);
            AssertDatabaseUpdateRejected(connectionString, invalidDatePackage);

            // 4. Trigger 51025 blocks unauthorized UPDATE and DELETE on Published FinancialStatementPackage.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackage] SET [TotalAssets] = 999999.0000 WHERE [Id] = @Id;",
                publishedPackageId,
                51025);

            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackage] SET [PayloadJson] = N'{\"tampered\":true}' WHERE [Id] = @Id;",
                publishedPackageId,
                51025);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FinancialStatementPackage] WHERE [Id] = @Id;",
                childlessPublishedPackageId,
                51025);

            // 5. Draft FinancialStatementPackage can still be updated and deleted.
            using (var context = CreateContext(connectionString))
            {
                var draft = context.FinancialStatementPackages.Single(x => x.Id == draftPackageId);
                draft.TotalAssets = 26000.0000m;
                context.SaveChanges();

                context.FinancialStatementPackages.Remove(draft);
                context.SaveChanges();
            }

            // 6. Governed Published (2) -> Superseded (3) transition succeeds when only Status and SupersededAtUtc change.
            using (var context = CreateContext(connectionString))
            {
                var published = context.FinancialStatementPackages.Single(x => x.Id == publishedPackageId);
                published.Status = (byte)FinancialStatementPackageStatus.Superseded;
                published.SupersededAtUtc = DateTimeOffset.UtcNow;

                var childlessPublished = context.FinancialStatementPackages.Single(x => x.Id == childlessPublishedPackageId);
                childlessPublished.Status = (byte)FinancialStatementPackageStatus.Superseded;
                childlessPublished.SupersededAtUtc = DateTimeOffset.UtcNow;
                context.SaveChanges();
            }

            // 7. After superseding, further UPDATE or DELETE on Superseded FinancialStatementPackage fails with 51025.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackage] SET [Status] = 2 WHERE [Id] = @Id;",
                publishedPackageId,
                51025);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FinancialStatementPackage] WHERE [Id] = @Id;",
                childlessPublishedPackageId,
                51025);

            // 8. Trigger 51026 blocks ALL UPDATE and DELETE on FinancialStatementPackageLine.
            AssertSqlError(
                connectionString,
                "UPDATE [acct].[FinancialStatementPackageLine] SET [CurrentAmount] = 1.0000 WHERE [Id] = @Id;",
                lineId,
                51026);

            AssertSqlError(
                connectionString,
                "DELETE FROM [acct].[FinancialStatementPackageLine] WHERE [Id] = @Id;",
                lineId,
                51026);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static FinancialStatementPackageRecord NewPackage(
        long companyId,
        long fiscalYearId,
        long? comparativeFiscalYearId,
        long reportMappingVersionId,
        string packageCode,
        int versionNumber,
        byte status,
        DateTimeOffset now) =>
        new()
        {
            CompanyId = companyId,
            PackageCode = packageCode,
            VersionNumber = versionNumber,
            FiscalYearId = fiscalYearId,
            ComparativeFiscalYearId = comparativeFiscalYearId,
            FromDate = new DateOnly(2027, 1, 1),
            ToDate = new DateOnly(2027, 12, 31),
            ComparativeFromDate = comparativeFiscalYearId.HasValue ? new DateOnly(2026, 1, 1) : null,
            ComparativeToDate = comparativeFiscalYearId.HasValue ? new DateOnly(2026, 12, 31) : null,
            ReportMappingVersionId = reportMappingVersionId,
            MappingCompletenessSha256 = new string('a', 64),
            EntityProfile = (byte)IfrsEntityReportingProfile.GeneralCommercialSme,
            DimensionKind = (byte)FinancialStatementDimensionKind.None,
            DimensionId = null,
            Status = status,
            IsYearClosed = false,
            TotalAssets = 25000.0000m,
            TotalLiabilities = 10000.0000m,
            TotalEquity = 15000.0000m,
            NetIncome = 5000.0000m,
            ClosingCash = 25000.0000m,
            ContentSha256 = new string('b', 64),
            PayloadJson = "{\"statementPackage\":\"v1\"}",
            LegalClaimDisclaimer = "Prepared for management review; requires independent practitioner attestation before statutory filing.",
            WorkflowApprovalRequestId = null,
            CommandId = Guid.NewGuid(),
            PublishedByUserId = 1,
            PublishedAtUtc = now,
            SupersededAtUtc = null
        };

    private static int TableExistsInAcctSchema(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables t
            INNER JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = N'acct' AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static int TriggerExists(string connectionString, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            "SELECT COUNT(*) FROM sys.triggers WHERE name = @TriggerName;",
            connection);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return Convert.ToInt32(command.ExecuteScalar(), CultureInfo.InvariantCulture);
    }

    private static void AssertDatabaseUpdateRejected<TEntity>(string connectionString, TEntity entity)
        where TEntity : class
    {
        using var context = CreateContext(connectionString);
        context.Add(entity);
        Assert.Throws<DbUpdateException>(() => context.SaveChanges());
    }

    private static void AssertSqlError(string connectionString, string sql, long id, int expectedErrorNumber)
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for Financial Statements persistence tests.")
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
