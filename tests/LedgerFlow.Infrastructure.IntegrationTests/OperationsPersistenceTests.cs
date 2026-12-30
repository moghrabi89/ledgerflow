using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class OperationsPersistenceTests
{
    private const string PreviousMigrationId = "20261230063620_AddReportingAndBusinessIntelligencePersistence";
    private const string OperationsMigrationId = "20261230080905_AddEnterpriseOperationsPersistence";
    private const string SampleGitCommitSha = "0123456789abcdef0123456789abcdef01234567";
    private const string SampleArtifactSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

    private static readonly (string Schema, string Table)[] ExpectedTables =
    [
        ("acct", "OperationalRehearsalRun"),
        ("acct", "OperationalSlaPolicy"),
        ("acct", "OperationalDiagnosticsBundle")
    ];

    private static readonly (string Schema, string Trigger)[] ExpectedTriggers =
    [
        ("acct", "TR_OperationalRehearsalRun_AppendOnly"),
        ("acct", "TR_OperationalSlaPolicy_ImmutableArchived"),
        ("acct", "TR_OperationalDiagnosticsBundle_AppendOnly")
    ];

    [Fact]
    public void OperationsMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(OperationsMigrationId, applied);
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
                Assert.DoesNotContain(OperationsMigrationId, appliedAfterRollback);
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
                Assert.Contains(OperationsMigrationId, appliedAfterReapply);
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
    public void OperationsConstraintsUniqueIndexesAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOps_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long rehearsalId;
            long slaPolicyId;
            long bundleId;
            var rehearsalCommandId = Guid.NewGuid();
            var bundleCommandId = Guid.NewGuid();
            var now = new DateTime(2026, 12, 30, 8, 15, 0, DateTimeKind.Utc);

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "COMP-OPS",
                    NameEn = "Operations Persistence Test Co",
                    NameAr = "شركة اختبار العمليات المؤسسية",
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
                    Username = "ops-lead",
                    DisplayName = "Operations Lead",
                    PasswordHash = "integration-test-hash",
                    IsActive = true,
                    CreatedAtUtc = now
                };
                context.Users.Add(user);
                context.SaveChanges();
                userId = user.Id;

                var rehearsal = NewRehearsalRun(companyId, userId, "REH-2026-001", rehearsalCommandId, now);
                context.OperationalRehearsalRuns.Add(rehearsal);

                var slaPolicy = NewSlaPolicy(companyId, userId, "SLA-2026-001", now);
                context.OperationalSlaPolicies.Add(slaPolicy);

                var bundle = NewDiagnosticsBundle(companyId, userId, "DIAG-2026-001", bundleCommandId, now);
                context.OperationalDiagnosticsBundles.Add(bundle);

                context.SaveChanges();
                rehearsalId = rehearsal.Id;
                slaPolicyId = slaPolicy.Id;
                bundleId = bundle.Id;
            }

            // 1. Unique indexes on OperationalRehearsalRun (RunCode, CommandId).
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalRehearsalRuns.Add(
                    NewRehearsalRun(companyId, userId, "REH-2026-001", Guid.NewGuid(), now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalRehearsalRuns.Add(
                    NewRehearsalRun(companyId, userId, "REH-2026-DUPCMD", rehearsalCommandId, now)));

            // 2. Unique indexes on OperationalSlaPolicy (PolicyCode and filtered Active per company).
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalSlaPolicies.Add(
                    NewSlaPolicy(companyId, userId, "SLA-2026-001", now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalSlaPolicies.Add(
                    NewSlaPolicy(companyId, userId, "SLA-2026-002", now)));

            // 3. Unique indexes on OperationalDiagnosticsBundle (BundleCode, CommandId).
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalDiagnosticsBundles.Add(
                    NewDiagnosticsBundle(companyId, userId, "DIAG-2026-001", Guid.NewGuid(), now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.OperationalDiagnosticsBundles.Add(
                    NewDiagnosticsBundle(companyId, userId, "DIAG-2026-DUPCMD", bundleCommandId, now)));

            // 4. CHECK constraints across all 3 tables.
            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badRehearsal = NewRehearsalRun(companyId, userId, "REH-BAD-KIND", Guid.NewGuid(), now);
                    badRehearsal.Kind = 9;
                    context.OperationalRehearsalRuns.Add(badRehearsal);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badRehearsal = NewRehearsalRun(companyId, userId, "REH-BAD-OUTCOME", Guid.NewGuid(), now);
                    badRehearsal.Outcome = 9;
                    context.OperationalRehearsalRuns.Add(badRehearsal);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badRehearsal = NewRehearsalRun(companyId, userId, "REH-BAD-METRICS", Guid.NewGuid(), now);
                    badRehearsal.MeasuredRpoSeconds = -1;
                    context.OperationalRehearsalRuns.Add(badRehearsal);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badPolicy = NewSlaPolicy(companyId, userId, "SLA-BAD-STS", now);
                    badPolicy.Status = 9;
                    context.OperationalSlaPolicies.Add(badPolicy);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badPolicy = NewSlaPolicy(companyId, userId, "SLA-BAD-BOUNDS", now);
                    badPolicy.Status = (byte)OperationalSlaPolicyStatus.Archived;
                    badPolicy.TargetRpoSeconds = 30;
                    context.OperationalSlaPolicies.Add(badPolicy);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badBundle = NewDiagnosticsBundle(companyId, userId, "DIAG-BAD-STS", Guid.NewGuid(), now);
                    badBundle.ComplianceStatus = 9;
                    context.OperationalDiagnosticsBundles.Add(badBundle);
                });

            // 5. Trigger 51049: acct.TR_OperationalRehearsalRun_AppendOnly blocks ALL UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51049,
                $"UPDATE [acct].[OperationalRehearsalRun] SET [Notes] = N'tamper' WHERE [Id] = {rehearsalId};");
            AssertSqlErrorNumber(
                connectionString,
                51049,
                $"DELETE FROM [acct].[OperationalRehearsalRun] WHERE [Id] = {rehearsalId};");

            // 6. Trigger 51050: acct.TR_OperationalSlaPolicy_ImmutableArchived blocks DELETE always,
            //    allows UPDATE while Active (1) and transition to Archived (2), then blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51050,
                $"DELETE FROM [acct].[OperationalSlaPolicy] WHERE [Id] = {slaPolicyId};");

            using (var context = CreateContext(connectionString))
            {
                var policy = context.OperationalSlaPolicies.Single(x => x.Id == slaPolicyId);
                policy.TargetRtoSeconds = 1800;
                policy.UpdatedByUserId = userId;
                policy.UpdatedAtUtc = now.AddMinutes(5);
                context.SaveChanges();

                policy.Status = (byte)OperationalSlaPolicyStatus.Archived;
                policy.UpdatedAtUtc = now.AddMinutes(10);
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51050,
                $"UPDATE [acct].[OperationalSlaPolicy] SET [Notes] = N'tamper' WHERE [Id] = {slaPolicyId};");
            AssertSqlErrorNumber(
                connectionString,
                51050,
                $"DELETE FROM [acct].[OperationalSlaPolicy] WHERE [Id] = {slaPolicyId};");

            // Filtered unique index allows a new Active SLA policy for the company once the prior one is Archived.
            using (var context = CreateContext(connectionString))
            {
                context.OperationalSlaPolicies.Add(
                    NewSlaPolicy(companyId, userId, "SLA-2026-002", now.AddMinutes(15)));
                context.SaveChanges();
            }

            // 7. Trigger 51051: acct.TR_OperationalDiagnosticsBundle_AppendOnly blocks ALL UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51051,
                $"UPDATE [acct].[OperationalDiagnosticsBundle] SET [Notes] = N'tamper' WHERE [Id] = {bundleId};");
            AssertSqlErrorNumber(
                connectionString,
                51051,
                $"DELETE FROM [acct].[OperationalDiagnosticsBundle] WHERE [Id] = {bundleId};");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static OperationalRehearsalRun NewRehearsalRun(
        long companyId,
        long userId,
        string runCode,
        Guid commandId,
        DateTime now)
    {
        const string evidenceJson = "{\"rehearsal\":\"backup-restore\",\"production_deployment_completed\":false}";
        return new OperationalRehearsalRun
        {
            CompanyId = companyId,
            RunCode = runCode,
            Kind = (byte)OperationalRehearsalKind.BackupRestore,
            Outcome = (byte)OperationalRehearsalOutcome.Passed,
            ApplicationVersion = "1.0.0-rc1",
            SchemaVersion = OperationsMigrationId,
            GitCommitSha = SampleGitCommitSha,
            ArtifactSha256 = SampleArtifactSha256,
            MeasuredRpoSeconds = 120,
            MeasuredRtoSeconds = 300,
            IntegrityIssueCount = 0,
            TrialBalanceDiff = 0.000m,
            ArReconciliationDiff = 0.000m,
            ApReconciliationDiff = 0.000m,
            DocumentRecoveryPassed = true,
            PrivacyReconciliationPassed = true,
            EvidenceJson = evidenceJson,
            EvidenceSha256 = OperationsRules.ComputeSha256(evidenceJson),
            Notes = "Controlled rehearsal run",
            RecordedByUserId = userId,
            RecordedAtUtc = now,
            CommandId = commandId
        };
    }

    private static OperationalSlaPolicy NewSlaPolicy(
        long companyId,
        long userId,
        string policyCode,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            PolicyCode = policyCode,
            Status = (byte)OperationalSlaPolicyStatus.Active,
            TargetRpoSeconds = 3600,
            TargetRtoSeconds = 3600,
            MaxBackupAgeHours = 24,
            RehearsalCadenceDays = 30,
            MaxDatabaseSizeMb = 8192,
            MaxOutboxBacklogCount = 100,
            Notes = "Baseline operational SLA policy",
            CreatedByUserId = userId,
            CreatedAtUtc = now,
            CommandId = Guid.NewGuid()
        };

    private static OperationalDiagnosticsBundle NewDiagnosticsBundle(
        long companyId,
        long userId,
        string bundleCode,
        Guid commandId,
        DateTime now)
    {
        const string manifestJson = "{\"bundle\":\"redacted-diagnostics\",\"schemaCompatible\":true}";
        return new OperationalDiagnosticsBundle
        {
            CompanyId = companyId,
            BundleCode = bundleCode,
            ApplicationVersion = "1.0.0-rc1",
            SchemaVersion = OperationsMigrationId,
            GitCommitSha = SampleGitCommitSha,
            ComplianceStatus = (byte)OperationalSlaComplianceStatus.Healthy,
            ManifestJson = manifestJson,
            ManifestSha256 = OperationsRules.ComputeSha256(manifestJson),
            Notes = "Redacted operational diagnostics bundle",
            GeneratedByUserId = userId,
            GeneratedAtUtc = now,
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
