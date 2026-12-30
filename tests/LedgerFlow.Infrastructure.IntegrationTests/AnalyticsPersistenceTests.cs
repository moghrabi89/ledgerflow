using LedgerFlow.Domain.Analytics;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class AnalyticsPersistenceTests
{
    private const string PreviousMigrationId = "20261229132323_AddAdvancedAuditAndCompliancePersistence";
    private const string AnalyticsMigrationId = "20261230063620_AddReportingAndBusinessIntelligencePersistence";

    private static readonly (string Schema, string Table)[] ExpectedTables =
    [
        ("acct", "AnalyticsKpiTarget"),
        ("acct", "AnalyticsSavedReport"),
        ("acct", "AnalyticsManagementPack")
    ];

    private static readonly (string Schema, string Trigger)[] ExpectedTriggers =
    [
        ("acct", "TR_AnalyticsKpiTarget_ImmutableArchived"),
        ("acct", "TR_AnalyticsSavedReport_ImmutableLocked"),
        ("acct", "TR_AnalyticsManagementPack_AppendOnly")
    ];

    [Fact]
    public void AnalyticsMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnalyticsMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(AnalyticsMigrationId, applied);
            }

            foreach (var (schema, table) in ExpectedTables)
            {
                Assert.Equal(1, TableExists(connectionString, schema, table));
            }

            foreach (var (schema, trigger) in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, schema, trigger));
            }

            Assert.Equal(1, TriggerExists(connectionString, "audit", "TR_AuditEvent_AppendOnly"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(AnalyticsMigrationId, appliedAfterRollback);
                Assert.Contains(PreviousMigrationId, appliedAfterRollback);
            }

            foreach (var (schema, table) in ExpectedTables)
            {
                Assert.Equal(0, TableExists(connectionString, schema, table));
            }

            foreach (var (schema, trigger) in ExpectedTriggers)
            {
                Assert.Equal(0, TriggerExists(connectionString, schema, trigger));
            }

            Assert.Equal(1, TriggerExists(connectionString, "audit", "TR_AuditEvent_AppendOnly"));

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var appliedAfterReapply = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(AnalyticsMigrationId, appliedAfterReapply);
            }

            foreach (var (schema, table) in ExpectedTables)
            {
                Assert.Equal(1, TableExists(connectionString, schema, table));
            }

            foreach (var (schema, trigger) in ExpectedTriggers)
            {
                Assert.Equal(1, TriggerExists(connectionString, schema, trigger));
            }
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public void AnalyticsConstraintsUniqueIndexesAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowAnalytics_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long fiscalYearId;
            long periodId;
            long kpiTargetId;
            long savedReportId;
            long packId;
            var packCommandId = Guid.NewGuid();
            var now = new DateTime(2026, 12, 30, 8, 0, 0, DateTimeKind.Utc);

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "COMP-BI",
                    NameEn = "Analytics Persistence Test Co",
                    NameAr = "شركة اختبار التحليلات",
                    BaseCurrencyCode = "JOD",
                    CurrencyScale = 3,
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Companies.Add(company);
                context.SaveChanges();
                companyId = company.Id;

                var user = new ApplicationUser
                {
                    CompanyId = companyId,
                    Username = "analytics-director",
                    DisplayName = "Analytics Director",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Users.Add(user);

                var fiscalYear = new FiscalYear
                {
                    CompanyId = companyId,
                    Code = "FY2026",
                    StartDate = new DateOnly(2026, 1, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0,
                    IsCurrent = true,
                    CreatedAtUtc = now
                };
                context.FiscalYears.Add(fiscalYear);
                context.SaveChanges();
                userId = user.Id;
                fiscalYearId = fiscalYear.Id;

                var period = new AccountingPeriod
                {
                    CompanyId = companyId,
                    FiscalYearId = fiscalYearId,
                    PeriodNo = 12,
                    Name = "December 2026",
                    StartDate = new DateOnly(2026, 12, 1),
                    EndDate = new DateOnly(2026, 12, 31),
                    Status = 0
                };
                context.AccountingPeriods.Add(period);
                context.SaveChanges();
                periodId = period.Id;

                var kpiTarget = NewKpiTarget(companyId, fiscalYearId, userId, AnalyticsKpiCodes.CurrentRatio, now);
                context.AnalyticsKpiTargets.Add(kpiTarget);

                var savedReport = NewSavedReport(companyId, userId, "RPT-EXEC-001", now);
                context.AnalyticsSavedReports.Add(savedReport);

                var pack = NewManagementPack(companyId, fiscalYearId, periodId, userId, "PACK-BI-2026-12", packCommandId, now);
                context.AnalyticsManagementPacks.Add(pack);

                context.SaveChanges();
                kpiTargetId = kpiTarget.Id;
                savedReportId = savedReport.Id;
                packId = pack.Id;
            }

            // 1. Filtered unique index on AnalyticsKpiTarget: duplicate Active (CompanyId, FiscalYearId, KpiCode) rejected.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AnalyticsKpiTargets.Add(
                    NewKpiTarget(companyId, fiscalYearId, userId, AnalyticsKpiCodes.CurrentRatio, now)));

            // 2. Unique indexes on AnalyticsSavedReport and AnalyticsManagementPack.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AnalyticsSavedReports.Add(
                    NewSavedReport(companyId, userId, "RPT-EXEC-001", now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AnalyticsManagementPacks.Add(
                    NewManagementPack(companyId, fiscalYearId, periodId, userId, "PACK-BI-2026-12", Guid.NewGuid(), now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AnalyticsManagementPacks.Add(
                    NewManagementPack(companyId, fiscalYearId, periodId, userId, "PACK-BI-2026-12-DUPCMD", packCommandId, now)));

            // 3. CHECK constraints across all 3 tables.
            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badTarget = NewKpiTarget(companyId, fiscalYearId, userId, AnalyticsKpiCodes.QuickRatio, now);
                    badTarget.Direction = 9;
                    context.AnalyticsKpiTargets.Add(badTarget);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badTarget = NewKpiTarget(companyId, fiscalYearId, userId, AnalyticsKpiCodes.QuickRatio, now);
                    badTarget.Status = 9;
                    context.AnalyticsKpiTargets.Add(badTarget);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badReport = NewSavedReport(companyId, userId, "RPT-BAD-KIND", now);
                    badReport.Kind = 9;
                    context.AnalyticsSavedReports.Add(badReport);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badReport = NewSavedReport(companyId, userId, "RPT-BAD-STS", now);
                    badReport.Status = 9;
                    context.AnalyticsSavedReports.Add(badReport);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badPack = NewManagementPack(companyId, fiscalYearId, null, userId, "PACK-BAD-CNT", Guid.NewGuid(), now);
                    badPack.WarningCount = -1;
                    context.AnalyticsManagementPacks.Add(badPack);
                });

            // 4. Trigger 51046: acct.TR_AnalyticsKpiTarget_ImmutableArchived blocks DELETE always,
            //    allows UPDATE while Active (1) and transition to Archived (2), then blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51046,
                $"DELETE FROM [acct].[AnalyticsKpiTarget] WHERE [Id] = {kpiTargetId};");

            using (var context = CreateContext(connectionString))
            {
                var target = context.AnalyticsKpiTargets.Single(x => x.Id == kpiTargetId);
                target.TargetValue = 2.250m;
                target.UpdatedByUserId = userId;
                target.UpdatedAtUtc = now.AddMinutes(5);
                context.SaveChanges();

                target.Status = (byte)AnalyticsKpiTargetStatus.Archived;
                target.UpdatedAtUtc = now.AddMinutes(10);
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51046,
                $"UPDATE [acct].[AnalyticsKpiTarget] SET [Notes] = N'tamper' WHERE [Id] = {kpiTargetId};");
            AssertSqlErrorNumber(
                connectionString,
                51046,
                $"DELETE FROM [acct].[AnalyticsKpiTarget] WHERE [Id] = {kpiTargetId};");

            // Filtered unique index allows a new Active target for the same (CompanyId, FiscalYearId, KpiCode) once archived.
            using (var context = CreateContext(connectionString))
            {
                context.AnalyticsKpiTargets.Add(
                    NewKpiTarget(companyId, fiscalYearId, userId, AnalyticsKpiCodes.CurrentRatio, now.AddMinutes(15)));
                context.SaveChanges();
            }

            // 5. Trigger 51047: acct.TR_AnalyticsSavedReport_ImmutableLocked blocks DELETE always,
            //    allows UPDATE while Active (1) and transition to Locked (2), then blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51047,
                $"DELETE FROM [acct].[AnalyticsSavedReport] WHERE [Id] = {savedReportId};");

            using (var context = CreateContext(connectionString))
            {
                var report = context.AnalyticsSavedReports.Single(x => x.Id == savedReportId);
                report.Description = "Updated before locking.";
                report.UpdatedByUserId = userId;
                report.UpdatedAtUtc = now.AddMinutes(5);
                context.SaveChanges();

                report.Status = (byte)AnalyticsSavedReportStatus.Locked;
                report.UpdatedAtUtc = now.AddMinutes(10);
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51047,
                $"UPDATE [acct].[AnalyticsSavedReport] SET [Description] = N'tamper' WHERE [Id] = {savedReportId};");
            AssertSqlErrorNumber(
                connectionString,
                51047,
                $"DELETE FROM [acct].[AnalyticsSavedReport] WHERE [Id] = {savedReportId};");

            // 6. Trigger 51048: acct.TR_AnalyticsManagementPack_AppendOnly blocks ALL UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51048,
                $"UPDATE [acct].[AnalyticsManagementPack] SET [Notes] = N'tamper' WHERE [Id] = {packId};");
            AssertSqlErrorNumber(
                connectionString,
                51048,
                $"DELETE FROM [acct].[AnalyticsManagementPack] WHERE [Id] = {packId};");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static AnalyticsKpiTarget NewKpiTarget(
        long companyId,
        long? fiscalYearId,
        long userId,
        string kpiCode,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYearId,
            KpiCode = kpiCode,
            Direction = (byte)AnalyticsKpiDirection.HigherIsBetter,
            TargetValue = 2.000m,
            WarningThreshold = 1.500m,
            CriticalThreshold = 1.000m,
            Status = (byte)AnalyticsKpiTargetStatus.Active,
            Notes = "Board liquidity target",
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            CommandId = Guid.NewGuid()
        };

    private static AnalyticsSavedReport NewSavedReport(
        long companyId,
        long userId,
        string reportCode,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            ReportCode = reportCode,
            NameEn = "Executive KPI Scorecard",
            NameAr = "بطاقة مؤشرات الأداء التنفيذية",
            Kind = (byte)AnalyticsSavedReportKind.ExecutiveKpiScorecard,
            Status = (byte)AnalyticsSavedReportStatus.Active,
            DefinitionJson = "{\"period\":\"2026-12\",\"currency\":\"JOD\"}",
            IsShared = true,
            Description = "Monthly executive board scorecard",
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            CommandId = Guid.NewGuid()
        };

    private static AnalyticsManagementPack NewManagementPack(
        long companyId,
        long fiscalYearId,
        long? accountingPeriodId,
        long userId,
        string packCode,
        Guid commandId,
        DateTime now)
    {
        const string manifestJson = "{\"pack\":\"board-2026-12\",\"kpis\":11}";
        return new AnalyticsManagementPack
        {
            CompanyId = companyId,
            PackCode = packCode,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = accountingPeriodId,
            AsOfDate = new DateOnly(2026, 12, 31),
            TitleEn = "December 2026 Management Pack",
            TitleAr = "حزمة الإدارة لشهر كانون الأول 2026",
            KpiCount = 11,
            WarningCount = 1,
            CriticalCount = 0,
            ManifestJson = manifestJson,
            ManifestSha256 = AnalyticsRules.ComputeManifestHashSha256(manifestJson),
            GeneratedByUserId = userId,
            GeneratedAtUtc = now,
            Notes = "Year-end management pack",
            CommandId = commandId
        };
    }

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

    private static int TableExists(string connectionString, string schemaName, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.tables AS t
            INNER JOIN sys.schemas AS s ON s.schema_id = t.schema_id
            WHERE s.name = @SchemaName AND t.name = @TableName;
            """,
            connection);
        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TableName", tableName);
        return (int)command.ExecuteScalar()!;
    }

    private static int TriggerExists(string connectionString, string schemaName, string triggerName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.triggers AS tr
            INNER JOIN sys.objects AS o ON o.object_id = tr.parent_id
            INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE s.name = @SchemaName AND tr.name = @TriggerName;
            """,
            connection);
        command.Parameters.AddWithValue("@SchemaName", schemaName);
        command.Parameters.AddWithValue("@TriggerName", triggerName);
        return (int)command.ExecuteScalar()!;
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
            ? throw new InvalidOperationException("LEDGERFLOW_TEST_CONNECTION is required for SQL Server persistence integration tests.")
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
