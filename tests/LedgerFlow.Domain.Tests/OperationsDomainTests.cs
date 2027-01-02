using System.Text.Json;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Operations;
using Xunit;

namespace LedgerFlow.Domain.Tests;

public sealed class OperationsDomainTests
{
    private const string ValidGitShaLower = "0123456789abcdef0123456789abcdef01234567";
    private const string ValidGitShaUpper = "ABCDEF0123456789ABCDEF0123456789ABCDEF01";
    private const string ValidArtifactShaLower = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string ValidArtifactShaUpper = "FEDCBA9876543210FEDCBA9876543210FEDCBA9876543210FEDCBA9876543210";

    private static OperationalRehearsalEvaluationInput CreatePassingRehearsalInput(
        OperationalRehearsalKind kind = OperationalRehearsalKind.BackupRestore) =>
        new(
            Kind: kind,
            ApplicationVersion: "0.15.0",
            SchemaVersion: "20261230100000_AddEnterpriseOperationsPersistence",
            GitCommitSha: ValidGitShaLower,
            ArtifactSha256: ValidArtifactShaLower,
            MeasuredRpoSeconds: 120,
            MeasuredRtoSeconds: 300,
            IntegrityIssueCount: 0,
            TrialBalanceDiff: 0m,
            ArReconciliationDiff: 0m,
            ApReconciliationDiff: 0m,
            DocumentRecoveryPassed: true,
            PrivacyReconciliationPassed: true);

    private static OperationalSlaPolicyDefinition CreateStandardPolicy() =>
        new(
            TargetRpoSeconds: 900,
            TargetRtoSeconds: 1800,
            MaxBackupAgeHours: 24,
            RehearsalCadenceDays: 30,
            MaxDatabaseSizeMb: 1000,
            MaxOutboxBacklogCount: 100);

    private static OperationalSlaTelemetryInput CreateHealthyTelemetry() =>
        new(
            LastRehearsalAgeDays: 10,
            LastMeasuredRpoSeconds: 300,
            LastMeasuredRtoSeconds: 600,
            CurrentDatabaseSizeMb: 400,
            CurrentOutboxBacklogCount: 10,
            IntegrityIssueCount: 0,
            SchemaCompatible: true);

    [Fact]
    public void TargetEnvironmentDisclaimersAreExplicitInEnglishAndArabic()
    {
        Assert.Contains("Windows Service", OperationsRules.TargetEnvironmentDisclaimerEn, StringComparison.Ordinal);
        Assert.Contains("LAN", OperationsRules.TargetEnvironmentDisclaimerEn, StringComparison.Ordinal);
        Assert.Contains("Task Scheduler", OperationsRules.TargetEnvironmentDisclaimerEn, StringComparison.Ordinal);
        Assert.Contains("PR-MARKET", OperationsRules.TargetEnvironmentDisclaimerEn, StringComparison.Ordinal);

        Assert.Contains("Windows", OperationsRules.TargetEnvironmentDisclaimerAr, StringComparison.Ordinal);
        Assert.Contains("PR-MARKET", OperationsRules.TargetEnvironmentDisclaimerAr, StringComparison.Ordinal);
    }

    [Fact]
    public void OperationsDomainExceptionStoresTrimmedErrorCodeAndInnerException()
    {
        var ex1 = new OperationsDomainException("  operations.test_code  ", "Failure details.");
        Assert.Equal("operations.test_code", ex1.ErrorCode);
        Assert.Equal("Failure details.", ex1.Message);

        var inner = new InvalidOperationException("inner");
        var ex2 = new OperationsDomainException("operations.wrapped", "Wrapped failure.", inner);
        Assert.Equal("operations.wrapped", ex2.ErrorCode);
        Assert.Same(inner, ex2.InnerException);

        Assert.Throws<ArgumentException>(() => new OperationsDomainException(" ", "Message"));
        Assert.Throws<ArgumentException>(() => new OperationsDomainException("operations.code", " "));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456", false)]   // 39 chars
    [InlineData("0123456789abcdef0123456789abcdef012345678", false)] // 41 chars
    [InlineData("0123456789abcdef0123456789abcdef0123456g", false)]  // non-hex
    [InlineData(ValidGitShaLower, true)]
    [InlineData(ValidGitShaUpper, true)]
    [InlineData("  0123456789abcdef0123456789abcdef01234567  ", true)]
    public void IsValidGitCommitShaEnforcesExact40HexCharacters(string? candidate, bool expected)
    {
        Assert.Equal(expected, OperationsRules.IsValidGitCommitSha(candidate));
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("   ", false)]
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcde", false)]   // 63 chars
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef0", false)] // 65 chars
    [InlineData("0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdez", false)]  // non-hex
    [InlineData(ValidArtifactShaLower, true)]
    [InlineData(ValidArtifactShaUpper, true)]
    [InlineData("  0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef  ", true)]
    public void IsValidArtifactSha256EnforcesExact64HexCharacters(string? candidate, bool expected)
    {
        Assert.Equal(expected, OperationsRules.IsValidArtifactSha256(candidate));
    }

    [Theory]
    [InlineData(OperationalRehearsalKind.BackupRestore)]
    [InlineData(OperationalRehearsalKind.UpgradeRollback)]
    [InlineData(OperationalRehearsalKind.DeploymentCutover)]
    [InlineData(OperationalRehearsalKind.DisasterRecoveryDrill)]
    public void ValidateAndEvaluateRehearsalPassesWhenAllChecksAreZeroDiffAndHealthy(OperationalRehearsalKind kind)
    {
        var result = OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput(kind));

        Assert.Equal(OperationalRehearsalOutcome.Passed, result.Outcome);
        Assert.Empty(result.FailureReasons);
    }

    [Fact]
    public void ValidateAndEvaluateRehearsalRejectsInvalidInputs()
    {
        Assert.Throws<ArgumentNullException>(() => OperationsRules.ValidateAndEvaluateRehearsal(null!));

        var exKind = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { Kind = (OperationalRehearsalKind)99 }));
        Assert.Equal("operations.invalid_rehearsal_kind", exKind.ErrorCode);

        var exAppVer = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { ApplicationVersion = "  " }));
        Assert.Equal("operations.missing_application_version", exAppVer.ErrorCode);

        var exSchemaVer = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { SchemaVersion = "" }));
        Assert.Equal("operations.missing_schema_version", exSchemaVer.ErrorCode);

        var exGit = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { GitCommitSha = "short" }));
        Assert.Equal("operations.invalid_git_commit_sha", exGit.ErrorCode);

        var exArtifact = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { ArtifactSha256 = "not-a-sha256" }));
        Assert.Equal("operations.invalid_artifact_sha256", exArtifact.ErrorCode);

        var exRpo = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { MeasuredRpoSeconds = -1 }));
        Assert.Equal("operations.invalid_measured_rpo", exRpo.ErrorCode);

        var exRto = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { MeasuredRtoSeconds = -1 }));
        Assert.Equal("operations.invalid_measured_rto", exRto.ErrorCode);

        var exIntegrity = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.ValidateAndEvaluateRehearsal(CreatePassingRehearsalInput() with { IntegrityIssueCount = -1 }));
        Assert.Equal("operations.invalid_integrity_issue_count", exIntegrity.ErrorCode);
    }

    [Fact]
    public void ValidateAndEvaluateRehearsalFailsOnEachIndividualFailureCondition()
    {
        var integrityFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { IntegrityIssueCount = 1 });
        Assert.Equal(OperationalRehearsalOutcome.Failed, integrityFail.Outcome);
        Assert.Single(integrityFail.FailureReasons);
        Assert.Contains("Integrity", integrityFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        // Even a 0.001 JOD (1 fils) trial balance difference must fail the zero-diff gate.
        var tbFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { TrialBalanceDiff = 0.001m });
        Assert.Equal(OperationalRehearsalOutcome.Failed, tbFail.Outcome);
        Assert.Single(tbFail.FailureReasons);
        Assert.Contains("Trial balance", tbFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        var arFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { ArReconciliationDiff = -0.005m });
        Assert.Equal(OperationalRehearsalOutcome.Failed, arFail.Outcome);
        Assert.Single(arFail.FailureReasons);
        Assert.Contains("Accounts receivable", arFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        var apFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { ApReconciliationDiff = 1.250m });
        Assert.Equal(OperationalRehearsalOutcome.Failed, apFail.Outcome);
        Assert.Single(apFail.FailureReasons);
        Assert.Contains("Accounts payable", apFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        var docFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { DocumentRecoveryPassed = false });
        Assert.Equal(OperationalRehearsalOutcome.Failed, docFail.Outcome);
        Assert.Single(docFail.FailureReasons);
        Assert.Contains("Document", docFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        var privacyFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with { PrivacyReconciliationPassed = false });
        Assert.Equal(OperationalRehearsalOutcome.Failed, privacyFail.Outcome);
        Assert.Single(privacyFail.FailureReasons);
        Assert.Contains("Privacy", privacyFail.FailureReasons[0], StringComparison.OrdinalIgnoreCase);

        var allFail = OperationsRules.ValidateAndEvaluateRehearsal(
            CreatePassingRehearsalInput() with
            {
                IntegrityIssueCount = 2,
                TrialBalanceDiff = 0.001m,
                ArReconciliationDiff = 0.002m,
                ApReconciliationDiff = 0.003m,
                DocumentRecoveryPassed = false,
                PrivacyReconciliationPassed = false
            });
        Assert.Equal(OperationalRehearsalOutcome.Failed, allFail.Outcome);
        Assert.Equal(6, allFail.FailureReasons.Count);
    }

    [Fact]
    public void ValidateSlaPolicyEnforcesAllPositiveBoundedLimits()
    {
        Assert.Throws<ArgumentNullException>(() => OperationsRules.ValidateSlaPolicy(null!));

        // Exact minimum valid bounds succeed.
        OperationsRules.ValidateSlaPolicy(new OperationalSlaPolicyDefinition(
            TargetRpoSeconds: 60,
            TargetRtoSeconds: 60,
            MaxBackupAgeHours: 1,
            RehearsalCadenceDays: 1,
            MaxDatabaseSizeMb: 64,
            MaxOutboxBacklogCount: 0));

        Assert.Equal("operations.invalid_target_rpo",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { TargetRpoSeconds = 59 })).ErrorCode);

        Assert.Equal("operations.invalid_target_rto",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { TargetRtoSeconds = 59 })).ErrorCode);

        Assert.Equal("operations.invalid_max_backup_age",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { MaxBackupAgeHours = 0 })).ErrorCode);

        Assert.Equal("operations.invalid_rehearsal_cadence",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { RehearsalCadenceDays = 0 })).ErrorCode);

        Assert.Equal("operations.invalid_max_database_size",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { MaxDatabaseSizeMb = 63 })).ErrorCode);

        Assert.Equal("operations.invalid_max_outbox_backlog",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.ValidateSlaPolicy(CreateStandardPolicy() with { MaxOutboxBacklogCount = -1 })).ErrorCode);
    }

    [Fact]
    public void EvaluateSlaComplianceReturnsUnconfiguredWhenPolicyIsNull()
    {
        var result = OperationsRules.EvaluateSlaCompliance(null, CreateHealthyTelemetry());

        Assert.Equal(OperationalSlaComplianceStatus.Unconfigured, result.Status);
        Assert.Single(result.Findings);
    }

    [Fact]
    public void EvaluateSlaComplianceRejectsNullOrNegativeTelemetry()
    {
        Assert.Throws<ArgumentNullException>(() =>
            OperationsRules.EvaluateSlaCompliance(CreateStandardPolicy(), null!));

        var policy = CreateStandardPolicy();
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { CurrentDatabaseSizeMb = -1 })).ErrorCode);
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { CurrentOutboxBacklogCount = -1 })).ErrorCode);
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { IntegrityIssueCount = -1 })).ErrorCode);
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { LastRehearsalAgeDays = -1 })).ErrorCode);
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { LastMeasuredRpoSeconds = -1 })).ErrorCode);
        Assert.Equal("operations.invalid_sla_telemetry",
            Assert.Throws<OperationsDomainException>(() =>
                OperationsRules.EvaluateSlaCompliance(policy, CreateHealthyTelemetry() with { LastMeasuredRtoSeconds = -1 })).ErrorCode);
    }

    [Fact]
    public void EvaluateSlaComplianceReturnsHealthyWhenAllTelemetryWithinLimits()
    {
        var result = OperationsRules.EvaluateSlaCompliance(CreateStandardPolicy(), CreateHealthyTelemetry());

        Assert.Equal(OperationalSlaComplianceStatus.Healthy, result.Status);
        Assert.Empty(result.Findings);

        // Zero max outbox backlog with zero actual backlog and null RPO/RTO stays Healthy (no false 80% warning).
        var strictOutboxPolicy = CreateStandardPolicy() with { MaxOutboxBacklogCount = 0 };
        var zeroOutboxTelemetry = CreateHealthyTelemetry() with
        {
            CurrentOutboxBacklogCount = 0,
            LastMeasuredRpoSeconds = null,
            LastMeasuredRtoSeconds = null
        };
        var strictResult = OperationsRules.EvaluateSlaCompliance(strictOutboxPolicy, zeroOutboxTelemetry);
        Assert.Equal(OperationalSlaComplianceStatus.Healthy, strictResult.Status);
        Assert.Empty(strictResult.Findings);
    }

    [Fact]
    public void EvaluateSlaComplianceReturnsWarningAt80PercentThresholds()
    {
        var policy = CreateStandardPolicy();

        // 24 / 30 days = 80%
        var cadenceWarn = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { LastRehearsalAgeDays = 24 });
        Assert.Equal(OperationalSlaComplianceStatus.Warning, cadenceWarn.Status);
        Assert.Single(cadenceWarn.Findings);

        // 800 / 1000 MB = 80%
        var dbSizeWarn = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { CurrentDatabaseSizeMb = 800 });
        Assert.Equal(OperationalSlaComplianceStatus.Warning, dbSizeWarn.Status);
        Assert.Single(dbSizeWarn.Findings);

        // 80 / 100 outbox = 80%
        var outboxWarn = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { CurrentOutboxBacklogCount = 80 });
        Assert.Equal(OperationalSlaComplianceStatus.Warning, outboxWarn.Status);
        Assert.Single(outboxWarn.Findings);
    }

    [Fact]
    public void EvaluateSlaComplianceReturnsBreachedForEveryBreachCondition()
    {
        var policy = CreateStandardPolicy();

        var schemaBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { SchemaCompatible = false });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, schemaBreach.Status);
        Assert.Single(schemaBreach.Findings);

        // Even 1 integrity issue must trigger Breached.
        var integrityBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { IntegrityIssueCount = 1 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, integrityBreach.Status);
        Assert.Single(integrityBreach.Findings);

        var noRehearsalBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { LastRehearsalAgeDays = null });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, noRehearsalBreach.Status);
        Assert.Single(noRehearsalBreach.Findings);

        var staleRehearsalBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { LastRehearsalAgeDays = 31 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, staleRehearsalBreach.Status);
        Assert.Single(staleRehearsalBreach.Findings);

        var rpoBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { LastMeasuredRpoSeconds = 901 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, rpoBreach.Status);
        Assert.Single(rpoBreach.Findings);

        var rtoBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { LastMeasuredRtoSeconds = 1801 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, rtoBreach.Status);
        Assert.Single(rtoBreach.Findings);

        var dbSizeBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { CurrentDatabaseSizeMb = 1001 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, dbSizeBreach.Status);
        Assert.Single(dbSizeBreach.Findings);

        var outboxBreach = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { CurrentOutboxBacklogCount = 101 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, outboxBreach.Status);
        Assert.Single(outboxBreach.Findings);
    }

    [Fact]
    public void SanitizeDiagnosticsTextRedactsConnectionStringsAndTokens()
    {
        Assert.Null(OperationsRules.SanitizeDiagnosticsText(null));
        Assert.Null(OperationsRules.SanitizeDiagnosticsText("   "));

        var sqlConn = "Connection failed for Server=10.10.20.5,1433;Database=LedgerFlowProd;User Id=svc_ledger;Trusted_Connection=True";
        var sanitizedSql = OperationsRules.SanitizeDiagnosticsText(sqlConn);
        Assert.NotNull(sanitizedSql);
        Assert.DoesNotContain("10.10.20.5", sanitizedSql, StringComparison.Ordinal);
        Assert.DoesNotContain("LedgerFlowProd", sanitizedSql, StringComparison.Ordinal);
        Assert.DoesNotContain("svc_ledger", sanitizedSql, StringComparison.Ordinal);
        Assert.Contains(ComplianceRules.RedactedPlaceholder, sanitizedSql, StringComparison.Ordinal);

        var sqliteAndBearer = "Data Source=C:\\LedgerFlow\\prod.db; Authorization: Bearer eyJhbGciOiJIUzI1NiJ9.payload.sig";
        var sanitizedSqlite = OperationsRules.SanitizeDiagnosticsText(sqliteAndBearer);
        Assert.NotNull(sanitizedSqlite);
        Assert.DoesNotContain("prod.db", sanitizedSqlite, StringComparison.Ordinal);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", sanitizedSqlite, StringComparison.Ordinal);
    }

    [Fact]
    public void SanitizeDiagnosticsJsonRedactsPiiSecretsAndConnectionStringFragments()
    {
        Assert.Equal("operations.empty_diagnostics_json",
            Assert.Throws<OperationsDomainException>(() => OperationsRules.SanitizeDiagnosticsJson("   ")).ErrorCode);

        Assert.Equal(ComplianceRules.RedactedPlaceholder, OperationsRules.SanitizeDiagnosticsJson("{not-valid-json"));

        var rawJson = """
        {
          "status": "Healthy",
          "count": 4,
          "isReady": true,
          "emptyNote": "",
          "apiKey": "live-key-value",
          "nested": {
            "email": "ops@company.jo",
            "nationalId": "9981020304",
            "diagnostic": "Connected via Server=db.lan.local;Initial Catalog=LedgerProd;User Id=ops_svc"
          },
          "entries": [
            "Data Source=/var/lib/ledgerflow/ledger.db",
            "OK"
          ]
        }
        """;

        var sanitized = OperationsRules.SanitizeDiagnosticsJson(rawJson);

        Assert.DoesNotContain("live-key-value", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("ops@company.jo", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("9981020304", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("db.lan.local", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("LedgerProd", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("ops_svc", sanitized, StringComparison.Ordinal);
        Assert.DoesNotContain("ledger.db", sanitized, StringComparison.Ordinal);

        using var doc = JsonDocument.Parse(sanitized);
        var root = doc.RootElement;
        Assert.Equal("Healthy", root.GetProperty("status").GetString());
        Assert.Equal(4, root.GetProperty("count").GetInt32());
        Assert.True(root.GetProperty("isReady").GetBoolean());
        Assert.Equal("", root.GetProperty("emptyNote").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, root.GetProperty("apiKey").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, root.GetProperty("nested").GetProperty("email").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, root.GetProperty("nested").GetProperty("nationalId").GetString());
        Assert.Contains(ComplianceRules.RedactedPlaceholder, root.GetProperty("nested").GetProperty("diagnostic").GetString());
        Assert.Contains(ComplianceRules.RedactedPlaceholder, root.GetProperty("entries")[0].GetString());
        Assert.Equal("OK", root.GetProperty("entries")[1].GetString());
    }

    [Fact]
    public void ComputeAndVerifySha256DetectTamperingAndInvalidInputs()
    {
        Assert.Equal("operations.empty_canonical_json",
            Assert.Throws<OperationsDomainException>(() => OperationsRules.ComputeSha256(" ")).ErrorCode);

        const string payload = """{"version":"0.15.0","status":"Passed"}""";
        var digest = OperationsRules.ComputeSha256(payload);

        Assert.Equal(OperationsRules.HashLengthBytes, digest.Length);
        Assert.True(OperationsRules.VerifySha256(payload, digest));

        // Tampered payload fails verification.
        Assert.False(OperationsRules.VerifySha256("""{"version":"0.15.0","status":"Failed"}""", digest));

        // Tampered digest fails verification.
        var tamperedDigest = (byte[])digest.Clone();
        tamperedDigest[0] ^= 0xFF;
        Assert.False(OperationsRules.VerifySha256(payload, tamperedDigest));

        // Invalid arguments return false.
        Assert.False(OperationsRules.VerifySha256(" ", digest));
        Assert.False(OperationsRules.VerifySha256(payload, null!));
        Assert.False(OperationsRules.VerifySha256(payload, new byte[16]));
    }

    [Fact]
    public void OperationsPersistenceEntitiesInitializeAndStoreValues()
    {
        var commandId = Guid.NewGuid();
        var now = DateTime.UtcNow;

        var run = new OperationalRehearsalRun
        {
            Id = 1,
            CompanyId = 10,
            RunCode = "REH-2026-0001",
            Kind = (byte)OperationalRehearsalKind.BackupRestore,
            Outcome = (byte)OperationalRehearsalOutcome.Passed,
            ApplicationVersion = "0.15.0",
            SchemaVersion = "20261230",
            GitCommitSha = ValidGitShaLower,
            ArtifactSha256 = ValidArtifactShaLower,
            MeasuredRpoSeconds = 60,
            MeasuredRtoSeconds = 180,
            IntegrityIssueCount = 0,
            TrialBalanceDiff = 0m,
            ArReconciliationDiff = 0m,
            ApReconciliationDiff = 0m,
            DocumentRecoveryPassed = true,
            PrivacyReconciliationPassed = true,
            EvidenceJson = "{}",
            EvidenceSha256 = new byte[32],
            Notes = "Clean drill",
            RecordedByUserId = 2,
            RecordedAtUtc = now,
            CommandId = commandId
        };
        Assert.Equal("REH-2026-0001", run.RunCode);

        var policy = new OperationalSlaPolicy
        {
            Id = 2,
            CompanyId = 10,
            PolicyCode = "SLA-DEFAULT",
            Status = (byte)OperationalSlaPolicyStatus.Active,
            TargetRpoSeconds = 900,
            TargetRtoSeconds = 1800,
            MaxBackupAgeHours = 24,
            RehearsalCadenceDays = 30,
            MaxDatabaseSizeMb = 2048,
            MaxOutboxBacklogCount = 50,
            Notes = "Standard SLA",
            CreatedByUserId = 2,
            CreatedAtUtc = now,
            UpdatedByUserId = 3,
            UpdatedAtUtc = now,
            CommandId = commandId,
            RowVersion = new byte[8]
        };
        Assert.Equal("SLA-DEFAULT", policy.PolicyCode);

        var bundle = new OperationalDiagnosticsBundle
        {
            Id = 3,
            CompanyId = 10,
            BundleCode = "DIAG-2026-0001",
            ApplicationVersion = "0.15.0",
            SchemaVersion = "20261230",
            GitCommitSha = ValidGitShaLower,
            ComplianceStatus = (byte)OperationalSlaComplianceStatus.Healthy,
            ManifestJson = "{}",
            ManifestSha256 = new byte[32],
            Notes = "Support bundle",
            GeneratedByUserId = 2,
            GeneratedAtUtc = now,
            CommandId = commandId
        };
        Assert.Equal("DIAG-2026-0001", bundle.BundleCode);
    }

    [Fact]
    public void EvaluateSlaComplianceEvaluatesMaxBackupAgeHoursWarningAndBreach()
    {
        var policy = CreateStandardPolicy() with { MaxBackupAgeHours = 24 };

        var healthy = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { HoursSinceLastBackup = 10.0 });
        Assert.Equal(OperationalSlaComplianceStatus.Healthy, healthy.Status);
        Assert.Empty(healthy.Findings);

        var warning = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { HoursSinceLastBackup = 20.0 });
        Assert.Equal(OperationalSlaComplianceStatus.Warning, warning.Status);
        Assert.Contains(warning.Findings, f => f.Contains("backup age", StringComparison.OrdinalIgnoreCase));

        var breached = OperationsRules.EvaluateSlaCompliance(
            policy,
            CreateHealthyTelemetry() with { HoursSinceLastBackup = 30.5 });
        Assert.Equal(OperationalSlaComplianceStatus.Breached, breached.Status);
        Assert.Contains(breached.Findings, f => f.Contains("exceeds maximum backup age", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<OperationsDomainException>(() =>
            OperationsRules.EvaluateSlaCompliance(
                policy,
                CreateHealthyTelemetry() with { HoursSinceLastBackup = -0.1 }));
        Assert.Equal("operations.invalid_sla_telemetry", ex.ErrorCode);
    }
}
