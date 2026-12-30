using System.Security.Cryptography;
using System.Text.Json;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Printing;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Operations;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.Foundation;
using LedgerFlow.Infrastructure.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class OperationsMandatoryTests
{
    private const string ReleaseGitCommitSha = "0123456789abcdef0123456789abcdef01234567";
    private const string ReleaseArtifactSha256 = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string PriorGitCommitSha = "fedcba9876543210fedcba9876543210fedcba98";
    private const string PriorArtifactSha256 = "fedcba9876543210fedcba9876543210fedcba9876543210fedcba9876543210";

    private static readonly IReadOnlySet<string> FullOperationsPermissions = new HashSet<string>(
        [
            PermissionKeys.OperationsView,
            PermissionKeys.OperationsManage,
            PermissionKeys.OperationsDiagnosticsExport,
            PermissionKeys.ReportsView,
            PermissionKeys.ReportsPrint,
            PermissionKeys.ReportsExport
        ],
        StringComparer.Ordinal);

    [Fact]
    public async Task RehearsalRecordingEnforcesReleaseCandidateShaBindingZeroDiffGateAndCommandIdIdempotency()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsReh_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 9, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // 1. Reject invalid release-candidate SHA digests.
            var invalidShaResult = await service.RecordRehearsalAsync(
                actor,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.BackupRestore,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: env.AppliedSchemaVersion,
                    GitCommitSha: "not-a-40-char-sha",
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 120,
                    MeasuredRtoSeconds: 240,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true),
                ct);
            Assert.Equal(OperationsOperationStatus.ValidationFailed, invalidShaResult.Status);
            Assert.Contains(invalidShaResult.Issues, i => i.Code == OperationsIssueCodes.DomainRuleViolation);

            // 2. Record a passing BackupRestore rehearsal with valid 40-char GitCommitSha,
            //    64-char ArtifactSha256, zero TB/AR/AP diffs, and zero integrity issues.
            var passedCommandId = Guid.NewGuid();
            var passedCommand = new RecordOperationalRehearsalCommand(
                CommandId: passedCommandId,
                Kind: OperationalRehearsalKind.BackupRestore,
                ApplicationVersion: "1.0.0-rc1",
                SchemaVersion: env.AppliedSchemaVersion,
                GitCommitSha: ReleaseGitCommitSha.ToUpperInvariant(),
                ArtifactSha256: ReleaseArtifactSha256.ToUpperInvariant(),
                MeasuredRpoSeconds: 90,
                MeasuredRtoSeconds: 180,
                IntegrityIssueCount: 0,
                TrialBalanceDiff: 0.000m,
                ArReconciliationDiff: 0.000m,
                ApReconciliationDiff: 0.000m,
                DocumentRecoveryPassed: true,
                PrivacyReconciliationPassed: true,
                Notes: "Controlled backup/restore rehearsal");

            var recorded = await service.RecordRehearsalAsync(actor, passedCommand, ct);
            Assert.Equal(OperationsOperationStatus.Success, recorded.Status);
            var snapshot = Assert.IsType<OperationalRehearsalRunSnapshot>(recorded.Value);

            Assert.Equal(OperationalRehearsalKind.BackupRestore, snapshot.Kind);
            Assert.Equal(OperationalRehearsalOutcome.Passed, snapshot.Outcome);
            Assert.Equal(ReleaseGitCommitSha, snapshot.GitCommitSha);
            Assert.Equal(ReleaseArtifactSha256, snapshot.ArtifactSha256);
            Assert.Equal(0.000m, snapshot.TrialBalanceDiff);
            Assert.Equal(0.000m, snapshot.ArReconciliationDiff);
            Assert.Equal(0.000m, snapshot.ApReconciliationDiff);
            Assert.Equal(0, snapshot.IntegrityIssueCount);

            var evidenceHashBytes = Convert.FromHexString(snapshot.EvidenceSha256Hex);
            Assert.Equal(OperationsRules.HashLengthBytes, evidenceHashBytes.Length);
            Assert.True(OperationsRules.VerifySha256(snapshot.EvidenceJson, evidenceHashBytes));
            Assert.Contains("\"productionDeploymentClaim\":false", snapshot.EvidenceJson, StringComparison.Ordinal);

            // 3. Idempotent replay with the exact same CommandId and payload.
            var replayed = await service.RecordRehearsalAsync(actor, passedCommand, ct);
            Assert.Equal(OperationsOperationStatus.Success, replayed.Status);
            var replayedSnapshot = Assert.IsType<OperationalRehearsalRunSnapshot>(replayed.Value);
            Assert.Equal(snapshot.Id, replayedSnapshot.Id);
            Assert.Equal(snapshot.RunCode, replayedSnapshot.RunCode);
            Assert.Equal(snapshot.EvidenceSha256Hex, replayedSnapshot.EvidenceSha256Hex);

            // 4. Reject CommandId reuse with mutated payload.
            var mismatched = await service.RecordRehearsalAsync(
                actor,
                passedCommand with { MeasuredRtoSeconds = 999 },
                ct);
            Assert.Equal(OperationsOperationStatus.Conflict, mismatched.Status);
            Assert.Contains(mismatched.Issues, i => i.Code == OperationsIssueCodes.CommandIdReuseMismatch);

            // 5. Record a rehearsal with a non-zero Trial Balance diff -> Outcome == Failed with failure summary.
            var failedResult = await service.RecordRehearsalAsync(
                actor,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.BackupRestore,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: env.AppliedSchemaVersion,
                    GitCommitSha: ReleaseGitCommitSha,
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 120,
                    MeasuredRtoSeconds: 240,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 12.500m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true,
                    Notes: "Zero-diff gate failure check"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, failedResult.Status);
            var failedSnapshot = Assert.IsType<OperationalRehearsalRunSnapshot>(failedResult.Value);
            Assert.Equal(OperationalRehearsalOutcome.Failed, failedSnapshot.Outcome);
            Assert.Equal(12.500m, failedSnapshot.TrialBalanceDiff);
            Assert.Contains("Trial balance reconciliation difference is non-zero", failedSnapshot.EvidenceJson, StringComparison.Ordinal);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task SlaPolicyLifecycleEnforcesFilteredUniqueActiveConstraintRowVersionConcurrencyAndTrigger51050()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsSla_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 10, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            // 1. Create initial active SLA policy.
            var created = await service.UpsertSlaPolicyAsync(
                actor,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-OPS-V1",
                    TargetRpoSeconds: 3600,
                    TargetRtoSeconds: 3600,
                    MaxBackupAgeHours: 24,
                    RehearsalCadenceDays: 30,
                    MaxDatabaseSizeMb: 4096,
                    MaxOutboxBacklogCount: 100,
                    Notes: "Initial SLA baseline"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, created.Status);
            var policyV1 = Assert.IsType<OperationalSlaPolicySnapshot>(created.Value);
            Assert.Equal(OperationalSlaPolicyStatus.Active, policyV1.Status);
            Assert.NotEmpty(policyV1.RowVersion);
            var originalRowVersion = policyV1.RowVersion.ToArray();

            // 2. Second active upsert updates the single active policy in-place under the filtered unique index.
            var updated = await service.UpsertSlaPolicyAsync(
                actor,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-OPS-V2",
                    TargetRpoSeconds: 1800,
                    TargetRtoSeconds: 1800,
                    MaxBackupAgeHours: 12,
                    RehearsalCadenceDays: 14,
                    MaxDatabaseSizeMb: 8192,
                    MaxOutboxBacklogCount: 50,
                    Notes: "Tightened SLA baseline"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, updated.Status);
            var policyV2 = Assert.IsType<OperationalSlaPolicySnapshot>(updated.Value);
            Assert.Equal(policyV1.Id, policyV2.Id);
            Assert.Equal("SLA-OPS-V2", policyV2.PolicyCode);
            Assert.Equal(1800, policyV2.TargetRpoSeconds);
            Assert.False(originalRowVersion.SequenceEqual(policyV2.RowVersion));

            var activePolicies = await service.ListSlaPoliciesAsync(
                actor,
                new OperationalSlaPolicyQuery(OperationalSlaPolicyStatus.Active),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, activePolicies.Status);
            Assert.Single(activePolicies.Value!);

            // Direct insert of a second Active policy for the same company must fail the filtered unique index.
            await using (var directCtx = CreateContext(connectionString))
            {
                directCtx.OperationalSlaPolicies.Add(new OperationalSlaPolicy
                {
                    CompanyId = env.CompanyId,
                    PolicyCode = "SLA-OPS-DUP-ACTIVE",
                    Status = (byte)OperationalSlaPolicyStatus.Active,
                    TargetRpoSeconds = 3600,
                    TargetRtoSeconds = 3600,
                    MaxBackupAgeHours = 24,
                    RehearsalCadenceDays = 30,
                    MaxDatabaseSizeMb = 4096,
                    MaxOutboxBacklogCount = 100,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = clock.GetUtcNow().UtcDateTime,
                    CommandId = Guid.NewGuid()
                });
                var ex = await Assert.ThrowsAsync<DbUpdateException>(() => directCtx.SaveChangesAsync(ct));
                var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
                Assert.Equal(2601, sqlEx.Number);
            }

            // 3. Archiving with stale RowVersion must be rejected with ConcurrencyConflict.
            var staleArchive = await service.ArchiveSlaPolicyAsync(
                actor,
                policyV2.Id,
                new ArchiveOperationalSlaPolicyCommand(originalRowVersion, "Stale archive attempt"),
                ct);
            Assert.Equal(OperationsOperationStatus.ConcurrencyConflict, staleArchive.Status);

            // 4. Archiving with current RowVersion succeeds.
            var archived = await service.ArchiveSlaPolicyAsync(
                actor,
                policyV2.Id,
                new ArchiveOperationalSlaPolicyCommand(policyV2.RowVersion, "Superseded by quarterly review"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, archived.Status);
            var archivedPolicy = Assert.IsType<OperationalSlaPolicySnapshot>(archived.Value);
            Assert.Equal(OperationalSlaPolicyStatus.Archived, archivedPolicy.Status);

            // Reusing the archived PolicyCode is rejected; a new PolicyCode succeeds now that no Active policy exists.
            var reactivateAttempt = await service.UpsertSlaPolicyAsync(
                actor,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-OPS-V2",
                    TargetRpoSeconds: 1800,
                    TargetRtoSeconds: 1800,
                    MaxBackupAgeHours: 12,
                    RehearsalCadenceDays: 14,
                    MaxDatabaseSizeMb: 8192,
                    MaxOutboxBacklogCount: 50),
                ct);
            Assert.Equal(OperationsOperationStatus.Conflict, reactivateAttempt.Status);
            Assert.Contains(reactivateAttempt.Issues, i => i.Code == OperationsIssueCodes.PolicyAlreadyArchived);

            var successor = await service.UpsertSlaPolicyAsync(
                actor,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-OPS-V3",
                    TargetRpoSeconds: 1200,
                    TargetRtoSeconds: 1200,
                    MaxBackupAgeHours: 12,
                    RehearsalCadenceDays: 14,
                    MaxDatabaseSizeMb: 8192,
                    MaxOutboxBacklogCount: 50),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, successor.Status);
            Assert.NotEqual(archivedPolicy.Id, successor.Value!.Id);

            // 5. Direct SQL UPDATE and DELETE on archived policy fail with SQL error 51050.
            AssertSqlError(
                connectionString,
                "UPDATE acct.OperationalSlaPolicy SET Notes = N'tampered' WHERE Id = @Id;",
                archivedPolicy.Id,
                expectedErrorNumber: 51050);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.OperationalSlaPolicy WHERE Id = @Id;",
                archivedPolicy.Id,
                expectedErrorNumber: 51050);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task HealthCapacitySnapshotEvaluatesLiveDatabaseSizeIntegrityDiagnosticsAndReleaseHistoryOrdering()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsHealth_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 12, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            var olderInstalledAt = new DateTime(2026, 11, 15, 8, 0, 0, DateTimeKind.Utc);
            var latestInstalledAt = new DateTime(2026, 12, 30, 8, 30, 0, DateTimeKind.Utc);
            var sealUtc = new DateTime(2026, 12, 30, 11, 0, 0, DateTimeKind.Utc);

            await using (var ctx = CreateContext(connectionString))
            {
                ctx.ApplicationReleases.AddRange(
                    new ApplicationRelease
                    {
                        CompanyId = env.CompanyId,
                        ApplicationVersion = "1.0.0-beta1",
                        SchemaVersion = "20261230063620_AddReportingAndBusinessIntelligencePersistence",
                        BuildSha256 = Convert.FromHexString(PriorArtifactSha256),
                        InstalledAtUtc = olderInstalledAt,
                        InstalledByUserId = env.AdminUserId,
                        Notes = JsonSerializer.Serialize(new
                        {
                            ApiVersion = "1.0",
                            GitCommitSha = PriorGitCommitSha,
                            OperatorNotes = "Prior controlled release"
                        })
                    },
                    new ApplicationRelease
                    {
                        CompanyId = env.CompanyId,
                        ApplicationVersion = "1.0.0-rc1",
                        SchemaVersion = env.AppliedSchemaVersion,
                        BuildSha256 = Convert.FromHexString(ReleaseArtifactSha256),
                        InstalledAtUtc = latestInstalledAt,
                        InstalledByUserId = env.AdminUserId,
                        Notes = JsonSerializer.Serialize(new
                        {
                            ApiVersion = "1.0",
                            GitCommitSha = ReleaseGitCommitSha,
                            OperatorNotes = "Latest controlled release candidate"
                        })
                    });

                var auditEvent = new AuditEvent
                {
                    CompanyId = env.CompanyId,
                    UserId = env.AdminUserId,
                    EventType = "OPERATIONS_HEALTH_SEED",
                    EntityType = "Company",
                    EntityId = env.CompanyId,
                    OccurredAtUtc = sealUtc.AddMinutes(-5),
                    ClientMachine = "integration-test-host",
                    CorrelationId = Guid.NewGuid(),
                    Reason = "Health baseline seed",
                    PayloadHash = SHA256.HashData("health-seed"u8)
                };
                ctx.AuditEvents.Add(auditEvent);
                await ctx.SaveChangesAsync(ct);

                ctx.AuditChainSeals.Add(new AuditChainSeal
                {
                    CompanyId = env.CompanyId,
                    SequenceNo = 1,
                    FromAuditEventId = auditEvent.Id,
                    ToAuditEventId = auditEvent.Id,
                    EventCount = 1,
                    PreviousSealHashSha256 = new byte[32],
                    ChainRootSha256 = SHA256.HashData("chain-root-1"u8),
                    SealHashSha256 = SHA256.HashData("seal-hash-1"u8),
                    SealedByUserId = env.AdminUserId,
                    SealedAtUtc = sealUtc,
                    Notes = "Sealed audit baseline",
                    CommandId = Guid.NewGuid()
                });

                await ctx.SaveChangesAsync(ct);
            }

            // Upsert active SLA policy and record a passed rehearsal.
            var slaResult = await service.UpsertSlaPolicyAsync(
                actor,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-HEALTH-001",
                    TargetRpoSeconds: 3600,
                    TargetRtoSeconds: 3600,
                    MaxBackupAgeHours: 24,
                    RehearsalCadenceDays: 30,
                    MaxDatabaseSizeMb: 4096,
                    MaxOutboxBacklogCount: 100),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, slaResult.Status);

            var rehearsalResult = await service.RecordRehearsalAsync(
                actor,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.BackupRestore,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: env.AppliedSchemaVersion,
                    GitCommitSha: ReleaseGitCommitSha,
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 60,
                    MeasuredRtoSeconds: 180,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, rehearsalResult.Status);

            // Call GetHealthCapacityAsync and verify live DB telemetry and integrity suite.
            var healthResult = await service.GetHealthCapacityAsync(actor, ct);
            Assert.Equal(OperationsOperationStatus.Success, healthResult.Status);
            var health = Assert.IsType<EnterpriseHealthCapacitySnapshot>(healthResult.Value);

            Assert.Equal(env.CompanyId, health.CompanyId);
            Assert.True(health.DatabaseReachable);
            Assert.True(health.SchemaCompatible);
            Assert.Equal(env.AppliedSchemaVersion, health.AppliedSchemaVersion);
            Assert.False(health.MaintenanceModeEnabled);
            Assert.True(health.DatabaseSizeMb > 0);
            Assert.Equal(0, health.IntegrityIssueCount);
            Assert.Equal(1L, health.LatestAuditSealSequenceNo);
            Assert.Equal(sealUtc, health.LatestAuditSealUtc);
            Assert.Equal(OperationalSlaComplianceStatus.Healthy, health.ComplianceStatus);
            Assert.Empty(health.ComplianceFindings);
            Assert.False(health.ProductionDeploymentClaim);
            Assert.Equal(0, health.LastPassedRehearsalAgeDays);
            Assert.Equal(60, health.LastMeasuredRpoSeconds);
            Assert.Equal(180, health.LastMeasuredRtoSeconds);

            Assert.NotNull(health.LatestRelease);
            Assert.Equal("1.0.0-rc1", health.LatestRelease.ApplicationVersion);
            Assert.Equal(env.AppliedSchemaVersion, health.LatestRelease.SchemaVersion);
            Assert.Equal(ReleaseGitCommitSha, health.LatestRelease.GitCommitSha);
            Assert.Equal(ReleaseArtifactSha256, health.LatestRelease.ArtifactSha256Hex);

            // Call ListReleaseHistoryAsync and verify newest-first ordering.
            var historyResult = await service.ListReleaseHistoryAsync(actor, ct);
            Assert.Equal(OperationsOperationStatus.Success, historyResult.Status);
            var history = Assert.IsAssignableFrom<IReadOnlyList<OperationalReleaseHistoryItem>>(historyResult.Value);
            Assert.Equal(2, history.Count);
            Assert.Equal("1.0.0-rc1", history[0].ApplicationVersion);
            Assert.Equal(latestInstalledAt, history[0].InstalledAtUtc);
            Assert.Equal("1.0.0-beta1", history[1].ApplicationVersion);
            Assert.Equal(olderInstalledAt, history[1].InstalledAtUtc);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task DiagnosticsBundleVerifiesManifestSha256AndEnforcesZeroSecretOrPiiLeakage()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsDiag_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 13, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            const string partyName = "Nadia Al-Khaled Private Client";
            const string partyPhone = "+962791234567";
            const string partyEmail = "nadia.khaled@private-example.test";
            const string partyNationalId = "9981234567";
            const string partyTaxRegNo = "TAX-JO-889900";

            const string employeeCode = "EMP-OPS-PII-01";
            const string employeeName = "Rami Al-Haddad Confidential";
            const string employeeNationalIdMasked = "991***7788";
            const string employeeIbanMasked = "JO88CBJO****5544";
            const string employeeBankName = "Private Payroll Bank";

            await using (var ctx = CreateContext(connectionString))
            {
                ctx.Parties.Add(new Party
                {
                    CompanyId = env.CompanyId,
                    PartyCode = "CUS-PII-001",
                    PartyType = 1,
                    NameEn = partyName,
                    NameAr = "نادية الخالد",
                    TaxRegistrationNo = partyTaxRegNo,
                    NationalOrCompanyNo = partyNationalId,
                    Phone = partyPhone,
                    Email = partyEmail,
                    IsActive = true,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = clock.GetUtcNow().UtcDateTime
                });

                ctx.PayrollEmployees.Add(new PayrollEmployee
                {
                    CompanyId = env.CompanyId,
                    EmployeeCode = employeeCode,
                    FullNameEn = employeeName,
                    FullNameAr = "رامي الحداد",
                    NationalIdMasked = employeeNationalIdMasked,
                    NationalIdHash = SHA256.HashData("9910007788"u8),
                    IbanMasked = employeeIbanMasked,
                    BankName = employeeBankName,
                    Status = (byte)PayrollEmployeeStatus.Active,
                    HireDate = new DateOnly(2025, 2, 1),
                    BaseSalary = 3_450.000m,
                    HousingAllowance = 250.000m,
                    TransportAllowance = 100.000m,
                    OtherFixedAllowance = 0m,
                    ExpenseAccountId = env.OpExAccountId,
                    IsSocialSecurityEligible = true,
                    IsIncomeTaxExempt = false,
                    CreatedByUserId = env.AdminUserId,
                    CreatedAtUtc = clock.GetUtcNow()
                });

                await ctx.SaveChangesAsync(ct);
            }

            const string syntheticConnStringNotes =
                "Operator diagnostics check against Server=10.0.0.5;Data Source=prod;Initial Catalog=LedgerFlowProd;";

            var bundleCmd = new GenerateOperationalDiagnosticsBundleCommand(
                CommandId: Guid.NewGuid(),
                Notes: syntheticConnStringNotes);

            var generated = await service.GenerateDiagnosticsBundleAsync(actor, bundleCmd, ct);
            Assert.Equal(OperationsOperationStatus.Success, generated.Status);
            var detail = Assert.IsType<OperationalDiagnosticsBundleDetailSnapshot>(generated.Value);

            Assert.StartsWith("OPDG-20261230-", detail.Summary.BundleCode, StringComparison.Ordinal);
            Assert.Equal(64, detail.Summary.ManifestSha256Hex.Length);

            // Idempotent replay & mismatch guard on bundle generation.
            var replayed = await service.GenerateDiagnosticsBundleAsync(actor, bundleCmd, ct);
            Assert.Equal(OperationsOperationStatus.Success, replayed.Status);
            Assert.Equal(detail.Summary.Id, replayed.Value!.Summary.Id);
            Assert.Equal(detail.Summary.ManifestSha256Hex, replayed.Value.Summary.ManifestSha256Hex);

            var mismatched = await service.GenerateDiagnosticsBundleAsync(
                actor,
                bundleCmd with { Notes = "Mutated bundle notes" },
                ct);
            Assert.Equal(OperationsOperationStatus.Conflict, mismatched.Status);
            Assert.Contains(mismatched.Issues, i => i.Code == OperationsIssueCodes.CommandIdReuseMismatch);

            // Verify ManifestSha256 via service.
            var verifyResult = await service.VerifyDiagnosticsBundleAsync(actor, detail.Summary.Id, ct);
            Assert.Equal(OperationsOperationStatus.Success, verifyResult.Status);
            var verification = Assert.IsType<OperationalDiagnosticsBundleVerificationSnapshot>(verifyResult.Value);
            Assert.True(verification.IsManifestHashValid);
            Assert.Equal(detail.Summary.ManifestSha256Hex, verification.ExpectedManifestSha256Hex);
            Assert.Equal(verification.ExpectedManifestSha256Hex, verification.ComputedManifestSha256Hex);
            Assert.Null(verification.FailureReason);

            // Verify redaction of connection-string fragments and ZERO secret/PII leakage.
            Assert.NotNull(detail.Summary.Notes);
            Assert.Contains(ComplianceRules.RedactedPlaceholder, detail.Summary.Notes, StringComparison.Ordinal);
            Assert.DoesNotContain("10.0.0.5", detail.Summary.Notes, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Data Source=prod", detail.Summary.Notes, StringComparison.OrdinalIgnoreCase);

            var manifest = detail.ManifestJson;
            Assert.Contains(ComplianceRules.RedactedPlaceholder, manifest, StringComparison.Ordinal);
            Assert.DoesNotContain("10.0.0.5", manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Data Source=prod", manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("LedgerFlowProd", manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PasswordHash", manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("integration-test-hash", manifest, StringComparison.OrdinalIgnoreCase);

            Assert.DoesNotContain(partyName, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(partyPhone, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(partyEmail, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(partyNationalId, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(partyTaxRegNo, manifest, StringComparison.OrdinalIgnoreCase);

            Assert.DoesNotContain(employeeCode, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(employeeName, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(employeeNationalIdMasked, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(employeeIbanMasked, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(employeeBankName, manifest, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("3450", manifest, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task AppendOnlyTriggers51049And51051BlockDirectUpdateAndDeleteOnRehearsalAndDiagnosticsTables()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsTrig_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 14, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            var rehearsal = await service.RecordRehearsalAsync(
                actor,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.UpgradeRollback,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: env.AppliedSchemaVersion,
                    GitCommitSha: ReleaseGitCommitSha,
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 100,
                    MeasuredRtoSeconds: 200,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, rehearsal.Status);

            var bundle = await service.GenerateDiagnosticsBundleAsync(
                actor,
                new GenerateOperationalDiagnosticsBundleCommand(Guid.NewGuid(), "Append-only trigger check"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, bundle.Status);

            // Trigger 51049 on acct.OperationalRehearsalRun
            AssertSqlError(
                connectionString,
                "UPDATE acct.OperationalRehearsalRun SET Notes = N'tampered' WHERE Id = @Id;",
                rehearsal.Value!.Id,
                expectedErrorNumber: 51049);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.OperationalRehearsalRun WHERE Id = @Id;",
                rehearsal.Value.Id,
                expectedErrorNumber: 51049);

            // Trigger 51051 on acct.OperationalDiagnosticsBundle
            AssertSqlError(
                connectionString,
                "UPDATE acct.OperationalDiagnosticsBundle SET Notes = N'tampered' WHERE Id = @Id;",
                bundle.Value!.Summary.Id,
                expectedErrorNumber: 51051);
            AssertSqlError(
                connectionString,
                "DELETE FROM acct.OperationalDiagnosticsBundle WHERE Id = @Id;",
                bundle.Value.Summary.Id,
                expectedErrorNumber: 51051);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task CrossCompanyTenantIsolationBlocksReadingArchivingVerifyingAndPrintingAnotherTenantsOperations()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsIso_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var envA = await SeedEnvironmentAsync(connectionString, ct, companyCode: "OPS-CO-A");
            var envB = await SeedAdditionalCompanyAsync(connectionString, companyCode: "OPS-CO-B", ct);

            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 15, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var printService = CreatePrintModelService(connectionString, service, clock);

            await using (var ctx = CreateContext(connectionString))
            {
                ctx.ApplicationReleases.Add(new ApplicationRelease
                {
                    CompanyId = envA.CompanyId,
                    ApplicationVersion = "1.0.0-rc1",
                    SchemaVersion = envA.AppliedSchemaVersion,
                    BuildSha256 = Convert.FromHexString(ReleaseArtifactSha256),
                    InstalledAtUtc = clock.GetUtcNow().UtcDateTime.AddHours(-1),
                    InstalledByUserId = envA.AdminUserId,
                    Notes = JsonSerializer.Serialize(new
                    {
                        ApiVersion = "1.0",
                        GitCommitSha = ReleaseGitCommitSha,
                        OperatorNotes = "Company A release"
                    })
                });
                await ctx.SaveChangesAsync(ct);
            }

            var actorA = OperationsActorFor(envA.CompanyId, envA.AdminUserId, clock.GetUtcNow());
            var actorB = OperationsActorFor(envB.CompanyId, envB.AdminUserId, clock.GetUtcNow());

            var rehearsalA = await service.RecordRehearsalAsync(
                actorA,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.DeploymentCutover,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: envA.AppliedSchemaVersion,
                    GitCommitSha: ReleaseGitCommitSha,
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 120,
                    MeasuredRtoSeconds: 240,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, rehearsalA.Status);

            var policyA = await service.UpsertSlaPolicyAsync(
                actorA,
                new UpsertOperationalSlaPolicyCommand(
                    CommandId: Guid.NewGuid(),
                    PolicyCode: "SLA-ISO-A",
                    TargetRpoSeconds: 3600,
                    TargetRtoSeconds: 3600,
                    MaxBackupAgeHours: 24,
                    RehearsalCadenceDays: 30,
                    MaxDatabaseSizeMb: 4096,
                    MaxOutboxBacklogCount: 100),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, policyA.Status);

            var bundleA = await service.GenerateDiagnosticsBundleAsync(
                actorA,
                new GenerateOperationalDiagnosticsBundleCommand(Guid.NewGuid(), "Company A bundle"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, bundleA.Status);

            // Company B cannot list, read, archive, or verify Company A's resources.
            var rehearsalsB = await service.ListRehearsalsAsync(actorB, new OperationalRehearsalQuery(), ct);
            Assert.Equal(OperationsOperationStatus.Success, rehearsalsB.Status);
            Assert.Empty(rehearsalsB.Value!);

            var getRehearsalByB = await service.GetRehearsalAsync(actorB, rehearsalA.Value!.Id, ct);
            Assert.Equal(OperationsOperationStatus.NotFound, getRehearsalByB.Status);

            var policiesB = await service.ListSlaPoliciesAsync(actorB, new OperationalSlaPolicyQuery(), ct);
            Assert.Equal(OperationsOperationStatus.Success, policiesB.Status);
            Assert.Empty(policiesB.Value!);

            var archivePolicyByB = await service.ArchiveSlaPolicyAsync(
                actorB,
                policyA.Value!.Id,
                new ArchiveOperationalSlaPolicyCommand(policyA.Value.RowVersion, "Cross-tenant archive"),
                ct);
            Assert.Equal(OperationsOperationStatus.NotFound, archivePolicyByB.Status);

            var bundlesB = await service.ListDiagnosticsBundlesAsync(actorB, ct);
            Assert.Equal(OperationsOperationStatus.Success, bundlesB.Status);
            Assert.Empty(bundlesB.Value!);

            var getBundleByB = await service.GetDiagnosticsBundleAsync(actorB, bundleA.Value!.Summary.Id, ct);
            Assert.Equal(OperationsOperationStatus.NotFound, getBundleByB.Status);

            var verifyBundleByB = await service.VerifyDiagnosticsBundleAsync(actorB, bundleA.Value.Summary.Id, ct);
            Assert.Equal(OperationsOperationStatus.NotFound, verifyBundleByB.Status);

            var releasesB = await service.ListReleaseHistoryAsync(actorB, ct);
            Assert.Equal(OperationsOperationStatus.Success, releasesB.Status);
            Assert.Empty(releasesB.Value!);

            // Company B cannot print Company A's rehearsal certificate and sees only its own readiness summary.
            var printActorB = PrintActorFor(envB.CompanyId, envB.AdminUserId, clock.GetUtcNow());

            var printCertByB = await printService.RehearsalCertificateAsync(printActorB, rehearsalA.Value.Id, ct);
            Assert.Equal(OperationsPrintOperationStatus.NotFound, printCertByB.Status);

            var printReadinessB = await printService.ReadinessSummaryAsync(printActorB, ct);
            Assert.Equal(OperationsPrintOperationStatus.Success, printReadinessB.Status);
            Assert.Equal(envB.CompanyId, printReadinessB.Value!.Context.CompanyId);
            Assert.Null(printReadinessB.Value.HealthCapacity.LatestRelease);
            Assert.Null(printReadinessB.Value.HealthCapacity.ActiveSlaPolicy);
            Assert.Empty(printReadinessB.Value.RecentReleases);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    [Fact]
    public async Task PrintModelsProduceDeterministicBilingualCertificatesAndReadinessSummariesWithPermissionEnforcement()
    {
        var ct = TestContext.Current.CancellationToken;
        var masterConnectionString = RequiredTestConnectionString();
        var databaseName = $"LedgerFlowOpsPrt_{Guid.NewGuid():N}";
        var connectionString = WithDatabase(masterConnectionString, databaseName);

        try
        {
            var env = await SeedEnvironmentAsync(connectionString, ct);
            var clock = new FixedTimeProvider(new DateTimeOffset(2026, 12, 30, 16, 0, 0, TimeSpan.Zero));
            var service = CreateOperationsService(connectionString, clock);
            var printService = CreatePrintModelService(connectionString, service, clock);
            var actor = OperationsActorFor(env.CompanyId, env.AdminUserId, clock.GetUtcNow());

            var rehearsal = await service.RecordRehearsalAsync(
                actor,
                new RecordOperationalRehearsalCommand(
                    CommandId: Guid.NewGuid(),
                    Kind: OperationalRehearsalKind.DisasterRecoveryDrill,
                    ApplicationVersion: "1.0.0-rc1",
                    SchemaVersion: env.AppliedSchemaVersion,
                    GitCommitSha: ReleaseGitCommitSha,
                    ArtifactSha256: ReleaseArtifactSha256,
                    MeasuredRpoSeconds: 180,
                    MeasuredRtoSeconds: 420,
                    IntegrityIssueCount: 0,
                    TrialBalanceDiff: 0.000m,
                    ArReconciliationDiff: 0.000m,
                    ApReconciliationDiff: 0.000m,
                    DocumentRecoveryPassed: true,
                    PrivacyReconciliationPassed: true,
                    Notes: "Bilingual print verification drill"),
                ct);
            Assert.Equal(OperationsOperationStatus.Success, rehearsal.Status);

            var printOnlyActor = new OperationsPrintActor(
                env.CompanyId,
                env.AdminUserId,
                new HashSet<string>([PermissionKeys.OperationsView, PermissionKeys.ReportsPrint], StringComparer.Ordinal),
                Guid.NewGuid(),
                clock.GetUtcNow());

            // 1. Deterministic bilingual Rehearsal Certificate.
            var cert1 = await printService.RehearsalCertificateAsync(
                printOnlyActor,
                rehearsal.Value!.Id,
                ct,
                OperationsPrintOutputPurpose.Print);
            var cert2 = await printService.RehearsalCertificateAsync(
                printOnlyActor,
                rehearsal.Value.Id,
                ct,
                OperationsPrintOutputPurpose.Print);
            Assert.Equal(OperationsPrintOperationStatus.Success, cert1.Status);
            Assert.Equal(OperationsPrintOperationStatus.Success, cert2.Status);
            Assert.NotNull(cert1.Value);
            Assert.Equal(OperationsPrintDocumentTypes.RehearsalCertificate, cert1.Value.Context.DocumentType);
            Assert.False(cert1.Value.Context.ProductionDeploymentClaim);
            Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerEn, cert1.Value.Context.DisclaimerEn);
            Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerAr, cert1.Value.Context.DisclaimerAr);
            Assert.False(string.IsNullOrWhiteSpace(cert1.Value.Context.TitleEn));
            Assert.False(string.IsNullOrWhiteSpace(cert1.Value.Context.TitleAr));
            Assert.Equal(rehearsal.Value.RunCode, cert1.Value.Rehearsal.RunCode);
            Assert.Equal(
                JsonSerializer.Serialize(cert1.Value),
                JsonSerializer.Serialize(cert2.Value));

            // 2. Deterministic bilingual Readiness Summary.
            var readiness1 = await printService.ReadinessSummaryAsync(
                printOnlyActor,
                ct,
                OperationsPrintOutputPurpose.Print);
            var readiness2 = await printService.ReadinessSummaryAsync(
                printOnlyActor,
                ct,
                OperationsPrintOutputPurpose.Print);
            Assert.Equal(OperationsPrintOperationStatus.Success, readiness1.Status);
            Assert.Equal(OperationsPrintOperationStatus.Success, readiness2.Status);
            Assert.NotNull(readiness1.Value);
            Assert.Equal(OperationsPrintDocumentTypes.ReadinessSummary, readiness1.Value.Context.DocumentType);
            Assert.False(readiness1.Value.Context.ProductionDeploymentClaim);
            Assert.False(readiness1.Value.HealthCapacity.ProductionDeploymentClaim);
            Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerEn, readiness1.Value.Context.DisclaimerEn);
            Assert.Equal(OperationsRules.TargetEnvironmentDisclaimerAr, readiness1.Value.Context.DisclaimerAr);
            Assert.False(string.IsNullOrWhiteSpace(readiness1.Value.Context.TitleEn));
            Assert.False(string.IsNullOrWhiteSpace(readiness1.Value.Context.TitleAr));
            Assert.Equal(
                JsonSerializer.Serialize(readiness1.Value),
                JsonSerializer.Serialize(readiness2.Value));

            // 3. ReportsPrint permission enforcement (OperationsView alone must be Forbidden for Print).
            var viewOnlyActor = new OperationsPrintActor(
                env.CompanyId,
                env.AdminUserId,
                new HashSet<string>([PermissionKeys.OperationsView], StringComparer.Ordinal),
                Guid.NewGuid(),
                clock.GetUtcNow());

            var forbiddenCert = await printService.RehearsalCertificateAsync(
                viewOnlyActor,
                rehearsal.Value.Id,
                ct,
                OperationsPrintOutputPurpose.Print);
            Assert.Equal(OperationsPrintOperationStatus.Forbidden, forbiddenCert.Status);

            var forbiddenReadiness = await printService.ReadinessSummaryAsync(
                viewOnlyActor,
                ct,
                OperationsPrintOutputPurpose.Print);
            Assert.Equal(OperationsPrintOperationStatus.Forbidden, forbiddenReadiness.Status);
        }
        finally
        {
            DropDatabase(masterConnectionString, databaseName);
        }
    }

    private sealed record SeededEnvironment(
        long CompanyId,
        long AdminUserId,
        long OpExAccountId,
        string AppliedSchemaVersion);

    private static async Task<SeededEnvironment> SeedEnvironmentAsync(
        string connectionString,
        CancellationToken ct,
        string companyCode = "OPERATIONS")
    {
        await using var context = CreateContext(connectionString);
        await context.Database.MigrateAsync(ct);

        var appliedMigrations = await context.Database.GetAppliedMigrationsAsync(ct);
        var appliedSchemaVersion = appliedMigrations.Last();

        return await SeedCompanyEntitiesAsync(context, companyCode, appliedSchemaVersion, ct);
    }

    private static async Task<SeededEnvironment> SeedAdditionalCompanyAsync(
        string connectionString,
        string companyCode,
        CancellationToken ct)
    {
        await using var context = CreateContext(connectionString);
        var appliedMigrations = await context.Database.GetAppliedMigrationsAsync(ct);
        var appliedSchemaVersion = appliedMigrations.Last();

        return await SeedCompanyEntitiesAsync(context, companyCode, appliedSchemaVersion, ct);
    }

    private static async Task<SeededEnvironment> SeedCompanyEntitiesAsync(
        LedgerFlowDbContext context,
        string companyCode,
        string appliedSchemaVersion,
        CancellationToken ct)
    {
        var now = DateTime.UtcNow;
        var company = new Company
        {
            Code = companyCode,
            NameEn = $"{companyCode} Operations Test Company",
            NameAr = "شركة اختبار العمليات المؤسسية",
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
            Username = $"{companyCode.ToLowerInvariant()}-ops-admin",
            DisplayName = "Operations Admin",
            PasswordHash = "integration-test-hash",
            IsActive = true,
            CreatedAtUtc = now
        };
        context.Users.Add(admin);
        await context.SaveChangesAsync(ct);

        var opEx = new Account
        {
            CompanyId = company.Id,
            Code = "5200",
            NameEn = "Operating Expenses",
            NameAr = "مصاريف تشغيلية",
            AccountClass = (byte)AccountClass.Expense,
            NormalBalance = "D",
            IsPostingAccount = true,
            IsCashAccount = false,
            IsBankAccount = false,
            IsControlAccount = false,
            RequiresParty = false,
            ControlAccountType = (byte)ControlAccountType.None,
            IsActive = true,
            CreatedByUserId = admin.Id,
            CreatedAtUtc = now
        };
        context.Accounts.Add(opEx);
        await context.SaveChangesAsync(ct);

        return new SeededEnvironment(company.Id, admin.Id, opEx.Id, appliedSchemaVersion);
    }

    private static EnterpriseOperationsService CreateOperationsService(
        string connectionString,
        TimeProvider timeProvider) =>
        new(
            new EfEnterpriseOperationsStore(
                connectionString,
                new EfSystemReadinessProbe(connectionString),
                new MaintenanceModeState(false)),
            timeProvider);

    private static OperationsPrintModelService CreatePrintModelService(
        string connectionString,
        IEnterpriseOperationsService operationsService,
        TimeProvider timeProvider) =>
        new(
            new CompanySettingsService(new EfCompanySettingsStore(connectionString)),
            operationsService,
            timeProvider);

    private static OperationsActor OperationsActorFor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullOperationsPermissions, Guid.NewGuid(), occurredAtUtc, "integration-test-host");

    private static OperationsPrintActor PrintActorFor(long companyId, long userId, DateTimeOffset occurredAtUtc) =>
        new(companyId, userId, FullOperationsPermissions, Guid.NewGuid(), occurredAtUtc);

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

    private sealed class FixedTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private readonly DateTimeOffset _currentUtc = initialUtc;

        public override DateTimeOffset GetUtcNow() => _currentUtc;
    }
}
