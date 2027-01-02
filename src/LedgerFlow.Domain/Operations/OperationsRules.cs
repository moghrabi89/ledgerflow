using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using LedgerFlow.Domain.Compliance;

namespace LedgerFlow.Domain.Operations;

public static partial class OperationsRules
{
    public const int HashLengthBytes = 32;
    public const int GitCommitShaLength = 40;
    public const int ArtifactSha256Length = 64;
    public const int MinTargetRpoSeconds = 60;
    public const int MinTargetRtoSeconds = 60;
    public const int MinMaxBackupAgeHours = 1;
    public const int MinRehearsalCadenceDays = 1;
    public const int MinMaxDatabaseSizeMb = 64;
    public const int WarningThresholdPercent = 80;

    public const string TargetEnvironmentDisclaimerEn =
        "Technical operational rehearsals verify backup/restore, upgrade/rollback, and cutover mechanics in controlled environments. " +
        "They do not substitute for target-environment Windows Service, LAN, and Task Scheduler handoff obligations or external PR-MARKET professional review.";

    public const string TargetEnvironmentDisclaimerAr =
        "تتحقق التمارين التشغيلية التقنية من آليات النسخ الاحتياطي والاستعادة والترقية والتراجع والانتقال التشغيلي في بيئات مضبوطة. " +
        "ولا تُعد بديلاً عن التزامات التسليم في البيئة المستهدفة (خدمة Windows والشبكة المحلية ومجدول المهام) أو المراجعة المهنية الخارجية PR-MARKET.";

    public static bool IsValidGitCommitSha(string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return false;
        }

        var trimmed = sha.Trim();
        if (trimmed.Length != GitCommitShaLength)
        {
            return false;
        }

        return IsAllHex(trimmed);
    }

    public static bool IsValidArtifactSha256(string? sha)
    {
        if (string.IsNullOrWhiteSpace(sha))
        {
            return false;
        }

        var trimmed = sha.Trim();
        if (trimmed.Length != ArtifactSha256Length)
        {
            return false;
        }

        return IsAllHex(trimmed);
    }

    public static OperationalRehearsalEvaluationResult ValidateAndEvaluateRehearsal(
        OperationalRehearsalEvaluationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        if (!Enum.IsDefined(input.Kind))
        {
            throw new OperationsDomainException(
                "operations.invalid_rehearsal_kind",
                $"Operational rehearsal kind '{input.Kind}' is not recognized.");
        }

        if (string.IsNullOrWhiteSpace(input.ApplicationVersion))
        {
            throw new OperationsDomainException(
                "operations.missing_application_version",
                "Application version is required for operational rehearsal evidence.");
        }

        if (string.IsNullOrWhiteSpace(input.SchemaVersion))
        {
            throw new OperationsDomainException(
                "operations.missing_schema_version",
                "Schema version is required for operational rehearsal evidence.");
        }

        if (!IsValidGitCommitSha(input.GitCommitSha))
        {
            throw new OperationsDomainException(
                "operations.invalid_git_commit_sha",
                "Git commit SHA must be a valid 40-character hexadecimal SHA-1 digest.");
        }

        if (!IsValidArtifactSha256(input.ArtifactSha256))
        {
            throw new OperationsDomainException(
                "operations.invalid_artifact_sha256",
                "Artifact SHA-256 must be a valid 64-character hexadecimal digest.");
        }

        if (input.MeasuredRpoSeconds < 0)
        {
            throw new OperationsDomainException(
                "operations.invalid_measured_rpo",
                "Measured RPO seconds cannot be negative.");
        }

        if (input.MeasuredRtoSeconds < 0)
        {
            throw new OperationsDomainException(
                "operations.invalid_measured_rto",
                "Measured RTO seconds cannot be negative.");
        }

        if (input.IntegrityIssueCount < 0)
        {
            throw new OperationsDomainException(
                "operations.invalid_integrity_issue_count",
                "Integrity issue count cannot be negative.");
        }

        var failureReasons = new List<string>();

        if (input.IntegrityIssueCount > 0)
        {
            failureReasons.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Integrity check reported {input.IntegrityIssueCount} issue(s)."));
        }

        if (input.TrialBalanceDiff != 0m)
        {
            failureReasons.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Trial balance reconciliation difference is non-zero ({input.TrialBalanceDiff})."));
        }

        if (input.ArReconciliationDiff != 0m)
        {
            failureReasons.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Accounts receivable reconciliation difference is non-zero ({input.ArReconciliationDiff})."));
        }

        if (input.ApReconciliationDiff != 0m)
        {
            failureReasons.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Accounts payable reconciliation difference is non-zero ({input.ApReconciliationDiff})."));
        }

        if (!input.DocumentRecoveryPassed)
        {
            failureReasons.Add("Document evidence recovery verification failed.");
        }

        if (!input.PrivacyReconciliationPassed)
        {
            failureReasons.Add("Privacy and data-governance reconciliation verification failed.");
        }

        var outcome = failureReasons.Count == 0
            ? OperationalRehearsalOutcome.Passed
            : OperationalRehearsalOutcome.Failed;

        return new OperationalRehearsalEvaluationResult(outcome, failureReasons);
    }

    public static void ValidateSlaPolicy(OperationalSlaPolicyDefinition policy)
    {
        ArgumentNullException.ThrowIfNull(policy);

        if (policy.TargetRpoSeconds < MinTargetRpoSeconds)
        {
            throw new OperationsDomainException(
                "operations.invalid_target_rpo",
                $"Target RPO must be at least {MinTargetRpoSeconds} seconds.");
        }

        if (policy.TargetRtoSeconds < MinTargetRtoSeconds)
        {
            throw new OperationsDomainException(
                "operations.invalid_target_rto",
                $"Target RTO must be at least {MinTargetRtoSeconds} seconds.");
        }

        if (policy.MaxBackupAgeHours < MinMaxBackupAgeHours)
        {
            throw new OperationsDomainException(
                "operations.invalid_max_backup_age",
                $"Maximum backup age must be at least {MinMaxBackupAgeHours} hour.");
        }

        if (policy.RehearsalCadenceDays < MinRehearsalCadenceDays)
        {
            throw new OperationsDomainException(
                "operations.invalid_rehearsal_cadence",
                $"Rehearsal cadence must be at least {MinRehearsalCadenceDays} day.");
        }

        if (policy.MaxDatabaseSizeMb < MinMaxDatabaseSizeMb)
        {
            throw new OperationsDomainException(
                "operations.invalid_max_database_size",
                $"Maximum database size must be at least {MinMaxDatabaseSizeMb} MB.");
        }

        if (policy.MaxOutboxBacklogCount < 0)
        {
            throw new OperationsDomainException(
                "operations.invalid_max_outbox_backlog",
                "Maximum outbox backlog count cannot be negative.");
        }
    }

    public static OperationalSlaEvaluationResult EvaluateSlaCompliance(
        OperationalSlaPolicyDefinition? policy,
        OperationalSlaTelemetryInput telemetry)
    {
        ArgumentNullException.ThrowIfNull(telemetry);

        if (telemetry.CurrentDatabaseSizeMb < 0 ||
            telemetry.CurrentOutboxBacklogCount < 0 ||
            telemetry.IntegrityIssueCount < 0 ||
            telemetry.LastRehearsalAgeDays < 0 ||
            telemetry.LastMeasuredRpoSeconds < 0 ||
            telemetry.LastMeasuredRtoSeconds < 0 ||
            telemetry.HoursSinceLastBackup < 0)
        {
            throw new OperationsDomainException(
                "operations.invalid_sla_telemetry",
                "Operational SLA telemetry measurements cannot be negative.");
        }

        if (policy is null)
        {
            return new OperationalSlaEvaluationResult(
                OperationalSlaComplianceStatus.Unconfigured,
                ["No active operational SLA policy is configured."]);
        }

        ValidateSlaPolicy(policy);

        var findings = new List<string>();
        var hasBreach = false;
        var hasWarning = false;

        if (!telemetry.SchemaCompatible)
        {
            hasBreach = true;
            findings.Add("Database schema is not compatible with the running application version.");
        }

        if (telemetry.IntegrityIssueCount > 0)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Data integrity verification reported {telemetry.IntegrityIssueCount} active issue(s)."));
        }

        if (telemetry.LastRehearsalAgeDays is null)
        {
            hasBreach = true;
            findings.Add("No completed operational rehearsal has been recorded.");
        }
        else if (telemetry.LastRehearsalAgeDays.Value > policy.RehearsalCadenceDays)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Last operational rehearsal age ({telemetry.LastRehearsalAgeDays.Value} days) exceeds cadence limit ({policy.RehearsalCadenceDays} days)."));
        }
        else if (telemetry.LastRehearsalAgeDays.Value * 100 >= policy.RehearsalCadenceDays * WarningThresholdPercent)
        {
            hasWarning = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Last operational rehearsal age ({telemetry.LastRehearsalAgeDays.Value} days) is at or above {WarningThresholdPercent}% of cadence limit ({policy.RehearsalCadenceDays} days)."));
        }

        if (telemetry.LastMeasuredRpoSeconds.HasValue &&
            telemetry.LastMeasuredRpoSeconds.Value > policy.TargetRpoSeconds)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Last measured RPO ({telemetry.LastMeasuredRpoSeconds.Value}s) exceeds target ({policy.TargetRpoSeconds}s)."));
        }

        if (telemetry.LastMeasuredRtoSeconds.HasValue &&
            telemetry.LastMeasuredRtoSeconds.Value > policy.TargetRtoSeconds)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Last measured RTO ({telemetry.LastMeasuredRtoSeconds.Value}s) exceeds target ({policy.TargetRtoSeconds}s)."));
        }

        if (telemetry.HoursSinceLastBackup.HasValue)
        {
            if (telemetry.HoursSinceLastBackup.Value > policy.MaxBackupAgeHours)
            {
                hasBreach = true;
                findings.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Hours since last verified backup ({telemetry.HoursSinceLastBackup.Value:0.#}h) exceeds maximum backup age ({policy.MaxBackupAgeHours}h)."));
            }
            else if (telemetry.HoursSinceLastBackup.Value * 100.0 >= policy.MaxBackupAgeHours * WarningThresholdPercent)
            {
                hasWarning = true;
                findings.Add(
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Hours since last verified backup ({telemetry.HoursSinceLastBackup.Value:0.#}h) is at or above {WarningThresholdPercent}% of maximum backup age ({policy.MaxBackupAgeHours}h)."));
            }
        }

        if (telemetry.CurrentDatabaseSizeMb > policy.MaxDatabaseSizeMb)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Current database size ({telemetry.CurrentDatabaseSizeMb} MB) exceeds limit ({policy.MaxDatabaseSizeMb} MB)."));
        }
        else if (telemetry.CurrentDatabaseSizeMb * 100 >= policy.MaxDatabaseSizeMb * WarningThresholdPercent)
        {
            hasWarning = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Current database size ({telemetry.CurrentDatabaseSizeMb} MB) is at or above {WarningThresholdPercent}% of limit ({policy.MaxDatabaseSizeMb} MB)."));
        }

        if (telemetry.CurrentOutboxBacklogCount > policy.MaxOutboxBacklogCount)
        {
            hasBreach = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Current outbox backlog ({telemetry.CurrentOutboxBacklogCount}) exceeds limit ({policy.MaxOutboxBacklogCount})."));
        }
        else if (policy.MaxOutboxBacklogCount > 0 &&
                 telemetry.CurrentOutboxBacklogCount * 100 >= policy.MaxOutboxBacklogCount * WarningThresholdPercent)
        {
            hasWarning = true;
            findings.Add(
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Current outbox backlog ({telemetry.CurrentOutboxBacklogCount}) is at or above {WarningThresholdPercent}% of limit ({policy.MaxOutboxBacklogCount})."));
        }

        var status = hasBreach
            ? OperationalSlaComplianceStatus.Breached
            : hasWarning
                ? OperationalSlaComplianceStatus.Warning
                : OperationalSlaComplianceStatus.Healthy;

        return new OperationalSlaEvaluationResult(status, findings);
    }

    public static string? SanitizeDiagnosticsText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        var redacted = ComplianceRules.RedactSensitiveText(text)!;
        redacted = ConnectionStringFragmentRegex().Replace(redacted, $"$1{ComplianceRules.RedactedPlaceholder}");
        return redacted;
    }

    public static string SanitizeDiagnosticsJson(string rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            throw new OperationsDomainException(
                "operations.empty_diagnostics_json",
                "Diagnostics JSON payload must not be empty.");
        }

        var baseRedacted = ComplianceRules.RedactSensitiveJson(rawJson);
        if (string.IsNullOrEmpty(baseRedacted) ||
            string.Equals(baseRedacted, ComplianceRules.RedactedPlaceholder, StringComparison.Ordinal))
        {
            return ComplianceRules.RedactedPlaceholder;
        }

        using var document = JsonDocument.Parse(baseRedacted);
        var buffer = new ArrayBufferWriter<byte>();
        using (var writer = new Utf8JsonWriter(buffer))
        {
            WriteSanitizedElement(document.RootElement, writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    public static byte[] ComputeSha256(string canonicalJson)
    {
        if (string.IsNullOrWhiteSpace(canonicalJson))
        {
            throw new OperationsDomainException(
                "operations.empty_canonical_json",
                "Canonical JSON payload must not be empty.");
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
    }

    public static bool VerifySha256(string canonicalJson, byte[] expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(canonicalJson) ||
            expectedSha256 is null ||
            expectedSha256.Length != HashLengthBytes)
        {
            return false;
        }

        var computed = ComputeSha256(canonicalJson);
        return CryptographicOperations.FixedTimeEquals(computed, expectedSha256);
    }

    private static bool IsAllHex(string value)
    {
        foreach (var ch in value)
        {
            if (!Uri.IsHexDigit(ch))
            {
                return false;
            }
        }

        return true;
    }

    private static void WriteSanitizedElement(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    WriteSanitizedElement(property.Value, writer);
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteSanitizedElement(item, writer);
                }

                writer.WriteEndArray();
                break;

            case JsonValueKind.String:
                var value = element.GetString();
                if (string.IsNullOrWhiteSpace(value) ||
                    string.Equals(value, ComplianceRules.RedactedPlaceholder, StringComparison.Ordinal))
                {
                    writer.WriteStringValue(value);
                }
                else
                {
                    writer.WriteStringValue(SanitizeDiagnosticsText(value));
                }

                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    [GeneratedRegex(
        @"(?i)\b((?:Server|Data\s+Source|Initial\s+Catalog|Database|User\s+Id|Uid|AttachDbFilename|Trusted_Connection|Integrated\s+Security)\s*=\s*)([^;""'\r\n]+)",
        RegexOptions.CultureInvariant)]
    private static partial Regex ConnectionStringFragmentRegex();
}
