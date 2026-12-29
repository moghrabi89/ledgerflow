using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class CompliancePersistenceTests
{
    private const string PreviousMigrationId = "20261229104337_AddPayrollAndEmployeeAccountingPersistence";
    private const string ComplianceMigrationId = "20261229132323_AddAdvancedAuditAndCompliancePersistence";

    private static readonly (string Schema, string Table)[] ExpectedTables =
    [
        ("audit", "AuditChainSeal"),
        ("audit", "AuditEvidencePack"),
        ("acct", "ComplianceFinding"),
        ("acct", "ComplianceAttestation")
    ];

    private static readonly (string Schema, string Trigger)[] ExpectedTriggers =
    [
        ("audit", "TR_AuditChainSeal_AppendOnly"),
        ("audit", "TR_AuditEvidencePack_AppendOnly"),
        ("acct", "TR_ComplianceFinding_ImmutableResolved"),
        ("acct", "TR_ComplianceAttestation_ImmutableRevoked")
    ];

    [Fact]
    public void ComplianceMigrationAppliesRollsBackAndReAppliesCleanly()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowComplianceMig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();
                var applied = context.Database.GetAppliedMigrations().ToArray();
                Assert.Contains(ComplianceMigrationId, applied);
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
            Assert.Equal(2, AuditTableDenyCount(connectionString, "AuditChainSeal"));
            Assert.Equal(2, AuditTableDenyCount(connectionString, "AuditEvidencePack"));

            using (var context = CreateContext(connectionString))
            {
                var migrator = context.GetService<IMigrator>();
                migrator.Migrate(PreviousMigrationId);
                var appliedAfterRollback = context.Database.GetAppliedMigrations().ToArray();
                Assert.DoesNotContain(ComplianceMigrationId, appliedAfterRollback);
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
                Assert.Contains(ComplianceMigrationId, appliedAfterReapply);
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
    public void ComplianceConstraintsUniqueIndexesAndImmutabilityTriggersAreEnforced()
    {
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowCompliance_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            long companyId;
            long userId;
            long fiscalYearId;
            long auditEventId;
            long sealId;
            long packId;
            long findingId;
            long attestationId;
            var sealCommandId = Guid.NewGuid();
            var packCommandId = Guid.NewGuid();
            var now = new DateTime(2026, 12, 29, 12, 0, 0, DateTimeKind.Utc);

            using (var context = CreateContext(connectionString))
            {
                context.Database.Migrate();

                var company = new Company
                {
                    Code = "COMP-AUDIT",
                    NameEn = "Compliance Persistence Test Co",
                    NameAr = "شركة اختبار الامتثال",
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
                    Username = "compliance-officer",
                    DisplayName = "Compliance Officer",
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

                var auditEvent = new AuditEvent
                {
                    CompanyId = companyId,
                    UserId = userId,
                    EventType = "COMPLIANCE_PROBE",
                    EntityType = "Company",
                    EntityId = companyId,
                    OccurredAtUtc = now,
                    CorrelationId = Guid.NewGuid(),
                    AfterJson = "{\"ok\":true}"
                };
                context.AuditEvents.Add(auditEvent);
                context.SaveChanges();
                auditEventId = auditEvent.Id;

                var seal = NewSeal(companyId, userId, sequenceNo: 1, auditEventId, auditEventId, sealCommandId, now);
                context.AuditChainSeals.Add(seal);

                var pack = NewEvidencePack(companyId, userId, fiscalYearId, "PACK-2026-0001", packCommandId, now);
                context.AuditEvidencePacks.Add(pack);

                var finding = NewFinding(companyId, userId, "FND-2026-0001", now);
                context.ComplianceFindings.Add(finding);

                var attestation = NewAttestation(companyId, userId, "ATT-2026-0001", now);
                context.ComplianceAttestations.Add(attestation);

                context.SaveChanges();
                sealId = seal.Id;
                packId = pack.Id;
                findingId = finding.Id;
                attestationId = attestation.Id;
            }

            // 1. Confirm pre-existing trigger 51001 on audit.AuditEvent is untouched.
            AssertSqlErrorNumber(
                connectionString,
                51001,
                $"UPDATE [audit].[AuditEvent] SET [Reason] = N'tamper' WHERE [Id] = {auditEventId};");
            AssertSqlErrorNumber(
                connectionString,
                51001,
                $"DELETE FROM [audit].[AuditEvent] WHERE [Id] = {auditEventId};");

            // 2. Unique indexes on AuditChainSeal, AuditEvidencePack, ComplianceFinding, ComplianceAttestation.
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AuditChainSeals.Add(
                    NewSeal(companyId, userId, sequenceNo: 1, auditEventId, auditEventId, Guid.NewGuid(), now)));
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AuditChainSeals.Add(
                    NewSeal(companyId, userId, sequenceNo: 2, auditEventId, auditEventId, sealCommandId, now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AuditEvidencePacks.Add(
                    NewEvidencePack(companyId, userId, fiscalYearId, "PACK-2026-0001", Guid.NewGuid(), now)));
            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.AuditEvidencePacks.Add(
                    NewEvidencePack(companyId, userId, fiscalYearId, "PACK-2026-0002", packCommandId, now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.ComplianceFindings.Add(
                    NewFinding(companyId, userId, "FND-2026-0001", now)));

            AssertDatabaseUpdateRejected(
                connectionString,
                context => context.ComplianceAttestations.Add(
                    NewAttestation(companyId, userId, "ATT-2026-0001", now)));

            // 3. CHECK constraints across all 4 tables.
            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badSeal = NewSeal(companyId, userId, sequenceNo: 2, auditEventId + 5, auditEventId, Guid.NewGuid(), now);
                    context.AuditChainSeals.Add(badSeal);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badPack = NewEvidencePack(companyId, userId, null, "PACK-BAD-WIN", Guid.NewGuid(), now);
                    badPack.ToUtc = badPack.FromUtc.AddMinutes(-1);
                    context.AuditEvidencePacks.Add(badPack);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badFinding = NewFinding(companyId, userId, "FND-BAD-CAT", now);
                    badFinding.Category = 99;
                    context.ComplianceFindings.Add(badFinding);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badFinding = NewFinding(companyId, userId, "FND-BAD-SEV", now);
                    badFinding.Severity = 9;
                    context.ComplianceFindings.Add(badFinding);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badFinding = NewFinding(companyId, userId, "FND-BAD-STS", now);
                    badFinding.Status = 9;
                    context.ComplianceFindings.Add(badFinding);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badAttestation = NewAttestation(companyId, userId, "ATT-BAD-DATE", now);
                    badAttestation.ValidUntil = badAttestation.AttestedOn.AddDays(-1);
                    context.ComplianceAttestations.Add(badAttestation);
                });

            AssertDatabaseUpdateRejected(
                connectionString,
                context =>
                {
                    var badAttestation = NewAttestation(companyId, userId, "ATT-BAD-STS", now);
                    badAttestation.Status = 3;
                    context.ComplianceAttestations.Add(badAttestation);
                });

            // 4. Trigger 51042: audit.TR_AuditChainSeal_AppendOnly blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51042,
                $"UPDATE [audit].[AuditChainSeal] SET [Notes] = N'tamper' WHERE [Id] = {sealId};");
            AssertSqlErrorNumber(
                connectionString,
                51042,
                $"DELETE FROM [audit].[AuditChainSeal] WHERE [Id] = {sealId};");

            // 5. Trigger 51043: audit.TR_AuditEvidencePack_AppendOnly blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51043,
                $"UPDATE [audit].[AuditEvidencePack] SET [Notes] = N'tamper' WHERE [Id] = {packId};");
            AssertSqlErrorNumber(
                connectionString,
                51043,
                $"DELETE FROM [audit].[AuditEvidencePack] WHERE [Id] = {packId};");

            // 6. Trigger 51044: acct.TR_ComplianceFinding_ImmutableResolved blocks DELETE always,
            //    allows Open (1) -> Acknowledged (2) -> Resolved (3), then blocks UPDATE and DELETE.
            AssertSqlErrorNumber(
                connectionString,
                51044,
                $"DELETE FROM [acct].[ComplianceFinding] WHERE [Id] = {findingId};");

            using (var context = CreateContext(connectionString))
            {
                var finding = context.ComplianceFindings.Single(x => x.Id == findingId);
                finding.Status = (byte)ComplianceFindingStatus.Acknowledged;
                finding.AcknowledgedByUserId = userId;
                finding.AcknowledgedAtUtc = now.AddMinutes(5);
                context.SaveChanges();

                finding.Status = (byte)ComplianceFindingStatus.Resolved;
                finding.ResolvedByUserId = userId;
                finding.ResolvedAtUtc = now.AddMinutes(10);
                finding.ResolutionNotes = "Remediated and verified.";
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51044,
                $"UPDATE [acct].[ComplianceFinding] SET [ResolutionNotes] = N'tamper' WHERE [Id] = {findingId};");
            AssertSqlErrorNumber(
                connectionString,
                51044,
                $"DELETE FROM [acct].[ComplianceFinding] WHERE [Id] = {findingId};");

            // 7. Trigger 51045: acct.TR_ComplianceAttestation_ImmutableRevoked blocks DELETE always,
            //    blocks mutating core fields on Active, allows governed Active (1) -> Revoked (2),
            //    then blocks UPDATE and DELETE on Revoked.
            AssertSqlErrorNumber(
                connectionString,
                51045,
                $"DELETE FROM [acct].[ComplianceAttestation] WHERE [Id] = {attestationId};");
            AssertSqlErrorNumber(
                connectionString,
                51045,
                $"UPDATE [acct].[ComplianceAttestation] SET [AuthorityReference] = N'Tampered' WHERE [Id] = {attestationId};");
            AssertSqlErrorNumber(
                connectionString,
                51045,
                $"UPDATE [acct].[ComplianceAttestation] SET [Status] = 2, [CheckpointKey] = N'PR-TAX' WHERE [Id] = {attestationId};");

            using (var context = CreateContext(connectionString))
            {
                var attestation = context.ComplianceAttestations.Single(x => x.Id == attestationId);
                attestation.Status = (byte)ComplianceAttestationStatus.Revoked;
                attestation.RevokedByUserId = userId;
                attestation.RevokedAtUtc = now.AddMinutes(15);
                attestation.RevocationReason = "Superseded by annual renewal.";
                context.SaveChanges();
            }

            AssertSqlErrorNumber(
                connectionString,
                51045,
                $"UPDATE [acct].[ComplianceAttestation] SET [Status] = 1 WHERE [Id] = {attestationId};");
            AssertSqlErrorNumber(
                connectionString,
                51045,
                $"DELETE FROM [acct].[ComplianceAttestation] WHERE [Id] = {attestationId};");
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private static AuditChainSeal NewSeal(
        long companyId,
        long userId,
        long sequenceNo,
        long fromAuditEventId,
        long toAuditEventId,
        Guid commandId,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            SequenceNo = sequenceNo,
            FromAuditEventId = fromAuditEventId,
            ToAuditEventId = toAuditEventId,
            EventCount = 1,
            PreviousSealHashSha256 = ComplianceRules.GenesisHashSha256,
            ChainRootSha256 = Enumerable.Repeat((byte)0x11, 32).ToArray(),
            SealHashSha256 = Enumerable.Repeat((byte)0x22, 32).ToArray(),
            SealedByUserId = userId,
            SealedAtUtc = now,
            Notes = "Initial chain seal",
            CommandId = commandId
        };

    private static AuditEvidencePack NewEvidencePack(
        long companyId,
        long userId,
        long? fiscalYearId,
        string packCode,
        Guid commandId,
        DateTime now)
    {
        const string manifestJson = "{\"pack\":\"probe\",\"events\":1}";
        return new AuditEvidencePack
        {
            CompanyId = companyId,
            PackCode = packCode,
            FiscalYearId = fiscalYearId,
            FromUtc = now.AddHours(-1),
            ToUtc = now,
            AuditEventCount = 1,
            SealCount = 1,
            FindingCount = 0,
            DocumentEvidenceCount = 0,
            ManifestJson = manifestJson,
            ManifestSha256 = ComplianceRules.ComputeManifestHashSha256(manifestJson),
            GeneratedByUserId = userId,
            GeneratedAtUtc = now,
            Notes = "Probe evidence pack",
            CommandId = commandId
        };
    }

    private static ComplianceFinding NewFinding(
        long companyId,
        long userId,
        string findingCode,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            FindingCode = findingCode,
            Category = (byte)ComplianceFindingCategory.SegregationOfDuties,
            Severity = (byte)ComplianceFindingSeverity.High,
            Status = (byte)ComplianceFindingStatus.Open,
            SubjectType = "ApplicationUser",
            SubjectId = userId,
            Title = "Toxic permission combination",
            Details = "User holds both Journal.Create and Journal.Post.",
            FingerprintSha256 = Enumerable.Repeat((byte)0x33, 32).ToArray(),
            DetectedAtUtc = now,
            DetectedByUserId = userId
        };

    private static ComplianceAttestation NewAttestation(
        long companyId,
        long userId,
        string attestationCode,
        DateTime now) =>
        new()
        {
            CompanyId = companyId,
            AttestationCode = attestationCode,
            CheckpointKey = "INTERNAL-ASSURANCE",
            ScopeDescription = "Annual internal audit readiness review",
            AuthorityReference = "INTERNAL-AUDIT-2026-001",
            AttestedBy = "Chief Compliance Officer",
            AttestedOn = new DateOnly(2026, 12, 1),
            ValidUntil = new DateOnly(2027, 11, 30),
            Status = (byte)ComplianceAttestationStatus.Active,
            IsExternalProfessionalSignOff = false,
            ResidualRisks = "None",
            RecordedByUserId = userId,
            RecordedAtUtc = now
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

    private static int AuditTableDenyCount(string connectionString, string tableName)
    {
        using var connection = new SqlConnection(connectionString);
        connection.Open();
        using var command = new SqlCommand(
            """
            SELECT COUNT(*)
            FROM sys.database_permissions AS p
            INNER JOIN sys.database_principals AS r ON r.principal_id = p.grantee_principal_id
            INNER JOIN sys.objects AS o ON o.object_id = p.major_id
            INNER JOIN sys.schemas AS s ON s.schema_id = o.schema_id
            WHERE r.name = N'ledgerflow_app'
              AND s.name = N'audit'
              AND o.name = @TableName
              AND p.state_desc = N'DENY'
              AND p.permission_name IN (N'UPDATE', N'DELETE');
            """,
            connection);
        command.Parameters.AddWithValue("@TableName", tableName);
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
