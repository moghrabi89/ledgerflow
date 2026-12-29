using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LedgerFlow.Domain.Compliance;

public static partial class ComplianceRules
{
    public const int HashLengthBytes = 32;
    public const int MaxAttestationValidityDays = 366;
    public const string RedactedPlaceholder = "[REDACTED]";
    public const string MarketCheckpointKey = "PR-MARKET";

    private static readonly HashSet<string> AllowedCheckpointKeys = new(StringComparer.OrdinalIgnoreCase)
    {
        "PR-TAX",
        "PR-EINV",
        "PR-IFRS",
        "PR-PAYROLL",
        "PR-PRIVACY",
        MarketCheckpointKey,
        "INTERNAL-ASSURANCE"
    };

    private static readonly string[] SensitiveKeyFragments =
    [
        "authorization",
        "password",
        "pwd",
        "secret",
        "token",
        "credential",
        "apikey",
        "privatekey",
        "connectionstring",
        "cookie",
        "dpapi",
        "nationalid",
        "nationalorcompanyno",
        "buyeridentifiervalue",
        "iban",
        "accountnumber",
        "phone",
        "email",
        "address",
        "basesalary",
        "housingallowance",
        "transportallowance",
        "otherfixedallowance",
        "grosssalary",
        "insurablesalary",
        "netpay",
        "employeesalary",
        "taxregistrationno",
        "subjectid"
    ];

    private static readonly ToxicPermissionPair[] ToxicPairs =
    [
        new(
            "Users.Manage",
            "Audit.View",
            "SOD-001",
            "User administration must be separated from audit log oversight."),
        new(
            "Workflow.Submit",
            "Workflow.Override",
            "SOD-002",
            "Workflow submitters must not hold workflow override authority."),
        new(
            "Payroll.Employees.Manage",
            "Payroll.Runs.Post",
            "SOD-003",
            "Payroll master-data maintenance must be separated from payroll posting."),
        new(
            "Journal.Create",
            "Journal.Post",
            "SOD-004",
            "Journal creation must be separated from journal posting.")
    ];

    public static byte[] GenesisHashSha256 => new byte[HashLengthBytes];

    public static byte[] ComputeEventHashSha256(AuditEventCanonicalPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        var occurredAtUtc = payload.OccurredAtUtc.Kind switch
        {
            DateTimeKind.Utc => payload.OccurredAtUtc,
            DateTimeKind.Local => payload.OccurredAtUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(payload.OccurredAtUtc, DateTimeKind.Utc)
        };

        var canonical = string.Join(
            '|',
            payload.AuditEventId.ToString(CultureInfo.InvariantCulture),
            payload.CompanyId.ToString(CultureInfo.InvariantCulture),
            payload.UserId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            payload.EventType?.Trim() ?? string.Empty,
            payload.EntityType?.Trim() ?? string.Empty,
            payload.EntityId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            payload.DocumentNo?.Trim() ?? string.Empty,
            occurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
            payload.CorrelationId.ToString("D"),
            payload.Reason ?? string.Empty,
            payload.BeforeJson ?? string.Empty,
            payload.AfterJson ?? string.Empty);

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
    }

    public static AuditChainSealComputation ComputeChainSeal(
        long companyId,
        long sequenceNo,
        long fromId,
        long toId,
        byte[] previousSealHash,
        IReadOnlyList<AuditEventCanonicalPayload> events)
    {
        if (companyId <= 0)
        {
            throw new ComplianceDomainException("compliance.invalid_company", "Company ID must be positive.");
        }

        if (sequenceNo < 1)
        {
            throw new ComplianceDomainException("compliance.invalid_sequence_no", "Seal sequence number must be at least 1.");
        }

        if (events is null || events.Count == 0)
        {
            throw new ComplianceDomainException("compliance.empty_seal_range", "At least one audit event is required to compute a chain seal.");
        }

        if (previousSealHash is null || previousSealHash.Length != HashLengthBytes)
        {
            throw new ComplianceDomainException("compliance.invalid_previous_seal_hash", "Previous seal hash must be exactly 32 bytes.");
        }

        if (sequenceNo == 1 && !previousSealHash.AsSpan().SequenceEqual(GenesisHashSha256))
        {
            throw new ComplianceDomainException("compliance.invalid_genesis_hash", "The first audit chain seal must reference the all-zero genesis hash.");
        }

        if (events[0].AuditEventId != fromId || events[^1].AuditEventId != toId)
        {
            throw new ComplianceDomainException("compliance.seal_range_mismatch", "Audit events must start at FromAuditEventId and end at ToAuditEventId.");
        }

        var runningRoot = new byte[HashLengthBytes];
        Span<byte> combined = stackalloc byte[HashLengthBytes * 2];

        for (var i = 0; i < events.Count; i++)
        {
            var current = events[i];
            if (current.CompanyId != companyId)
            {
                throw new ComplianceDomainException("compliance.cross_tenant_audit_event", "Audit events in a chain seal must belong to the target company.");
            }

            if (i > 0 && current.AuditEventId <= events[i - 1].AuditEventId)
            {
                throw new ComplianceDomainException("compliance.non_monotonic_audit_events", "Audit events in a chain seal must be strictly increasing by AuditEventId.");
            }

            var eventHash = ComputeEventHashSha256(current);
            runningRoot.CopyTo(combined[..HashLengthBytes]);
            eventHash.CopyTo(combined[HashLengthBytes..]);
            SHA256.HashData(combined, runningRoot);
        }

        var sealCanonical = string.Create(
            CultureInfo.InvariantCulture,
            $"{companyId}|{sequenceNo}|{fromId}|{toId}|{events.Count}|{Convert.ToHexString(previousSealHash)}|{Convert.ToHexString(runningRoot)}");

        var sealHash = SHA256.HashData(Encoding.UTF8.GetBytes(sealCanonical));
        return new AuditChainSealComputation(runningRoot, sealHash);
    }

    public static AuditChainVerificationResult VerifyChainSeals(
        IReadOnlyList<AuditChainVerificationEntry> seals,
        Func<long, long, IReadOnlyList<AuditEventCanonicalPayload>> loadEventsForRange,
        long companyId)
    {
        ArgumentNullException.ThrowIfNull(seals);
        ArgumentNullException.ThrowIfNull(loadEventsForRange);

        if (companyId <= 0)
        {
            throw new ComplianceDomainException("compliance.invalid_company", "Company ID must be positive.");
        }

        if (seals.Count == 0)
        {
            return new AuditChainVerificationResult(true, 0, null, null);
        }

        var expectedPreviousHash = GenesisHashSha256;
        long expectedSequenceNo = 1;
        long? previousToId = null;
        var verifiedCount = 0;

        foreach (var seal in seals)
        {
            if (seal.SequenceNo != expectedSequenceNo)
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    $"Expected contiguous sequence {expectedSequenceNo} but found {seal.SequenceNo}.");
            }

            if (seal.EventCount <= 0 || seal.FromAuditEventId > seal.ToAuditEventId)
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    "Seal audit event range or event count is invalid.");
            }

            if (previousToId.HasValue && seal.FromAuditEventId <= previousToId.Value)
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    "Seal audit event ID range overlaps or is not strictly ascending.");
            }

            if (seal.PreviousSealHashSha256 is null ||
                seal.PreviousSealHashSha256.Length != HashLengthBytes ||
                !seal.PreviousSealHashSha256.AsSpan().SequenceEqual(expectedPreviousHash))
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    "Previous seal hash link is broken.");
            }

            var events = loadEventsForRange(seal.FromAuditEventId, seal.ToAuditEventId);
            if (events is null || events.Count != seal.EventCount)
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    $"Expected {seal.EventCount} audit events in range [{seal.FromAuditEventId}..{seal.ToAuditEventId}] but loaded {events?.Count ?? 0}.");
            }

            AuditChainSealComputation recomputed;
            try
            {
                recomputed = ComputeChainSeal(
                    companyId,
                    seal.SequenceNo,
                    seal.FromAuditEventId,
                    seal.ToAuditEventId,
                    seal.PreviousSealHashSha256,
                    events);
            }
            catch (ComplianceDomainException ex)
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    ex.Message);
            }

            if (seal.ChainRootSha256 is null ||
                seal.ChainRootSha256.Length != HashLengthBytes ||
                !recomputed.ChainRootSha256.AsSpan().SequenceEqual(seal.ChainRootSha256))
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    "Chain root hash mismatch; underlying audit events were modified.");
            }

            if (seal.SealHashSha256 is null ||
                seal.SealHashSha256.Length != HashLengthBytes ||
                !recomputed.SealHashSha256.AsSpan().SequenceEqual(seal.SealHashSha256))
            {
                return new AuditChainVerificationResult(
                    false,
                    verifiedCount,
                    seal.SequenceNo,
                    "Seal hash mismatch; seal metadata or chain link was modified.");
            }

            expectedPreviousHash = seal.SealHashSha256;
            previousToId = seal.ToAuditEventId;
            expectedSequenceNo++;
            verifiedCount++;
        }

        return new AuditChainVerificationResult(true, verifiedCount, null, null);
    }

    public static string? RedactSensitiveJson(string? rawJson)
    {
        if (string.IsNullOrWhiteSpace(rawJson))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(rawJson);
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                WriteRedactedElement(document.RootElement, writer);
            }

            return Encoding.UTF8.GetString(buffer.WrittenSpan);
        }
        catch (JsonException)
        {
            return RedactedPlaceholder;
        }
    }

    public static string? RedactSensitiveText(string? rawText)
    {
        if (string.IsNullOrWhiteSpace(rawText))
        {
            return null;
        }

        var trimmed = rawText.Trim();
        var redacted = BearerTokenRegex().Replace(trimmed, $"Bearer {RedactedPlaceholder}");
        redacted = SensitiveKeyValueRegex().Replace(redacted, $"$1{RedactedPlaceholder}");
        return redacted;
    }

    public static byte[] ComputeManifestHashSha256(string canonicalManifestJson)
    {
        if (string.IsNullOrWhiteSpace(canonicalManifestJson))
        {
            throw new ComplianceDomainException("compliance.empty_manifest", "Manifest JSON must not be empty.");
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonicalManifestJson));
    }

    public static bool VerifyManifestHash(string manifestJson, byte[] expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(manifestJson) || expectedSha256 is null || expectedSha256.Length != HashLengthBytes)
        {
            return false;
        }

        var computed = ComputeManifestHashSha256(manifestJson);
        return CryptographicOperations.FixedTimeEquals(computed, expectedSha256);
    }

    public static void ValidateAttestation(ComplianceAttestationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        var checkpointKey = input.CheckpointKey?.Trim();
        if (string.IsNullOrWhiteSpace(checkpointKey) || !AllowedCheckpointKeys.Contains(checkpointKey))
        {
            throw new ComplianceDomainException(
                "compliance.invalid_checkpoint_key",
                $"Checkpoint key '{input.CheckpointKey}' is not a recognized compliance checkpoint.");
        }

        if (string.IsNullOrWhiteSpace(input.ScopeDescription))
        {
            throw new ComplianceDomainException("compliance.missing_scope", "Attestation scope description is required.");
        }

        if (string.IsNullOrWhiteSpace(input.AuthorityReference))
        {
            throw new ComplianceDomainException("compliance.missing_authority_reference", "Authority reference is required.");
        }

        if (string.IsNullOrWhiteSpace(input.AttestedBy))
        {
            throw new ComplianceDomainException("compliance.missing_attested_by", "AttestedBy identity is required.");
        }

        if (input.ValidUntil < input.AttestedOn)
        {
            throw new ComplianceDomainException("compliance.invalid_attestation_dates", "ValidUntil cannot precede AttestedOn.");
        }

        if (input.ValidUntil > input.AttestedOn.AddDays(MaxAttestationValidityDays))
        {
            throw new ComplianceDomainException(
                "compliance.attestation_validity_exceeded",
                $"Attestation validity window cannot exceed {MaxAttestationValidityDays} days.");
        }
    }

    public static ComplianceCheckpointReadiness EvaluateCheckpointReadiness(
        bool isActive,
        DateOnly? validUntil,
        DateOnly evaluationDate,
        int warningWindowDays = 30,
        string? checkpointKey = null,
        bool isExternalProfessionalSignOff = false)
    {
        if (warningWindowDays < 0)
        {
            throw new ComplianceDomainException("compliance.invalid_warning_window", "Warning window days cannot be negative.");
        }

        if (!isActive || validUntil is null)
        {
            return ComplianceCheckpointReadiness.NotConfigured;
        }

        if (evaluationDate > validUntil.Value)
        {
            return ComplianceCheckpointReadiness.Expired;
        }

        if (string.Equals(checkpointKey?.Trim(), MarketCheckpointKey, StringComparison.OrdinalIgnoreCase) &&
            !isExternalProfessionalSignOff)
        {
            return ComplianceCheckpointReadiness.PendingProfessionalReview;
        }

        if (validUntil.Value <= evaluationDate.AddDays(warningWindowDays))
        {
            return ComplianceCheckpointReadiness.ExpiringSoon;
        }

        return ComplianceCheckpointReadiness.ReadyWithAttestation;
    }

    public static IReadOnlyList<ToxicPermissionPair> IsToxicPermissionPair(IReadOnlySet<string> permissions)
    {
        ArgumentNullException.ThrowIfNull(permissions);

        if (permissions.Count == 0)
        {
            return [];
        }

        var normalized = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var permission in permissions)
        {
            if (!string.IsNullOrWhiteSpace(permission))
            {
                normalized.Add(permission.Trim());
            }
        }

        var detected = new List<ToxicPermissionPair>();
        foreach (var pair in ToxicPairs)
        {
            if (normalized.Contains(pair.PermissionA) && normalized.Contains(pair.PermissionB))
            {
                detected.Add(pair);
            }
        }

        return detected;
    }

    private static void WriteRedactedElement(JsonElement element, Utf8JsonWriter writer)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                writer.WriteStartObject();
                foreach (var property in element.EnumerateObject())
                {
                    writer.WritePropertyName(property.Name);
                    if (IsSensitiveKey(property.Name))
                    {
                        writer.WriteStringValue(RedactedPlaceholder);
                    }
                    else
                    {
                        WriteRedactedElement(property.Value, writer);
                    }
                }

                writer.WriteEndObject();
                break;

            case JsonValueKind.Array:
                writer.WriteStartArray();
                foreach (var item in element.EnumerateArray())
                {
                    WriteRedactedElement(item, writer);
                }

                writer.WriteEndArray();
                break;

            default:
                element.WriteTo(writer);
                break;
        }
    }

    private static bool IsSensitiveKey(string propertyName)
    {
        if (string.IsNullOrWhiteSpace(propertyName))
        {
            return false;
        }

        var normalized = NormalizeKey(propertyName);
        foreach (var fragment in SensitiveKeyFragments)
        {
            if (normalized.Contains(fragment, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static string NormalizeKey(string propertyName)
    {
        var sb = new StringBuilder(propertyName.Length);
        foreach (var ch in propertyName)
        {
            if (char.IsLetterOrDigit(ch))
            {
                sb.Append(ch);
            }
        }

        return sb.ToString();
    }

    [GeneratedRegex(@"\bBearer\s+[A-Za-z0-9\-._~+/]+=*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BearerTokenRegex();

    [GeneratedRegex(@"(?i)\b((?:authorization|password|pwd|secret|token|credential|api[_-]?key|private[_-]?key|connection[_-]?string|cookie|dpapi|iban|national[_-]?id)\s*[:=]\s*)([^\s,;""']+)", RegexOptions.CultureInvariant)]
    private static partial Regex SensitiveKeyValueRegex();
}
