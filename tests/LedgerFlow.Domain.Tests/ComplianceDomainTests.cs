using System.Text.Json;
using LedgerFlow.Domain.Compliance;
using Xunit;

namespace LedgerFlow.Domain.Tests;

public sealed class ComplianceDomainTests
{
    private const long CompanyId = 7;

    private static AuditEventCanonicalPayload CreateEvent(
        long id,
        string eventType = "JournalPosted",
        string? reason = "Monthly close",
        string? beforeJson = null,
        string? afterJson = "{\"status\":\"Posted\"}") =>
        new(
            AuditEventId: id,
            CompanyId: CompanyId,
            UserId: 11,
            EventType: eventType,
            EntityType: "JournalEntry",
            EntityId: 1000 + id,
            DocumentNo: $"JV-2026-{id:D4}",
            OccurredAtUtc: new DateTime(2026, 12, 29, 10, (int)(id % 60), 0, DateTimeKind.Utc),
            CorrelationId: Guid.Parse($"00000000-0000-0000-0000-{id:D12}"),
            Reason: reason,
            BeforeJson: beforeJson,
            AfterJson: afterJson);

    [Fact]
    public void ComputeChainSealAndVerifyChainSealsSucceedsForValidMultiSealChain()
    {
        var batch1 = new[] { CreateEvent(1), CreateEvent(2), CreateEvent(3) };
        var batch2 = new[] { CreateEvent(4), CreateEvent(5) };

        var seal1Computation = ComplianceRules.ComputeChainSeal(
            CompanyId, 1, 1, 3, ComplianceRules.GenesisHashSha256, batch1);
        var seal2Computation = ComplianceRules.ComputeChainSeal(
            CompanyId, 2, 4, 5, seal1Computation.SealHashSha256, batch2);

        var seals = new[]
        {
            new AuditChainVerificationEntry(
                1, 1, 3, 3, ComplianceRules.GenesisHashSha256,
                seal1Computation.ChainRootSha256, seal1Computation.SealHashSha256),
            new AuditChainVerificationEntry(
                2, 4, 5, 2, seal1Computation.SealHashSha256,
                seal2Computation.ChainRootSha256, seal2Computation.SealHashSha256)
        };

        var allEvents = batch1.Concat(batch2).ToList();
        var result = ComplianceRules.VerifyChainSeals(
            seals,
            (fromId, toId) => allEvents.Where(e => e.AuditEventId >= fromId && e.AuditEventId <= toId).ToList(),
            CompanyId);

        Assert.True(result.IsValid);
        Assert.Equal(2, result.VerifiedSealCount);
        Assert.Null(result.BrokenSequenceNo);
        Assert.Null(result.FailureReason);
    }

    [Fact]
    public void ComputeChainSealRejectsNonGenesisHashOnFirstSeal()
    {
        var badPrevious = new byte[32];
        badPrevious[0] = 0xAA;

        var ex = Assert.Throws<ComplianceDomainException>(() =>
            ComplianceRules.ComputeChainSeal(CompanyId, 1, 1, 1, badPrevious, [CreateEvent(1)]));

        Assert.Equal("compliance.invalid_genesis_hash", ex.ErrorCode);
    }

    [Fact]
    public void VerifyChainSealsDetectsTamperedEventPayload()
    {
        var batch1 = new[] { CreateEvent(1), CreateEvent(2) };
        var seal1 = ComplianceRules.ComputeChainSeal(
            CompanyId, 1, 1, 2, ComplianceRules.GenesisHashSha256, batch1);

        var seals = new[]
        {
            new AuditChainVerificationEntry(
                1, 1, 2, 2, ComplianceRules.GenesisHashSha256,
                seal1.ChainRootSha256, seal1.SealHashSha256)
        };

        var tamperedBatch = new[]
        {
            batch1[0],
            batch1[1] with { Reason = "Tampered reason" }
        };

        var result = ComplianceRules.VerifyChainSeals(seals, (_, _) => tamperedBatch, CompanyId);

        Assert.False(result.IsValid);
        Assert.Equal(0, result.VerifiedSealCount);
        Assert.Equal(1, result.BrokenSequenceNo);
        Assert.Contains("Chain root hash mismatch", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VerifyChainSealsDetectsBrokenPreviousHashLink()
    {
        var batch1 = new[] { CreateEvent(1), CreateEvent(2) };
        var batch2 = new[] { CreateEvent(3) };

        var seal1 = ComplianceRules.ComputeChainSeal(
            CompanyId, 1, 1, 2, ComplianceRules.GenesisHashSha256, batch1);
        var forgedPrevious = (byte[])seal1.SealHashSha256.Clone();
        forgedPrevious[0] ^= 0xFF;

        var seal2Forged = ComplianceRules.ComputeChainSeal(
            CompanyId, 2, 3, 3, forgedPrevious, batch2);

        var seals = new[]
        {
            new AuditChainVerificationEntry(
                1, 1, 2, 2, ComplianceRules.GenesisHashSha256,
                seal1.ChainRootSha256, seal1.SealHashSha256),
            new AuditChainVerificationEntry(
                2, 3, 3, 1, forgedPrevious,
                seal2Forged.ChainRootSha256, seal2Forged.SealHashSha256)
        };

        var allEvents = batch1.Concat(batch2).ToList();
        var result = ComplianceRules.VerifyChainSeals(
            seals,
            (fromId, toId) => allEvents.Where(e => e.AuditEventId >= fromId && e.AuditEventId <= toId).ToList(),
            CompanyId);

        Assert.False(result.IsValid);
        Assert.Equal(1, result.VerifiedSealCount);
        Assert.Equal(2, result.BrokenSequenceNo);
        Assert.Contains("Previous seal hash link is broken", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void VerifyChainSealsDetectsMissingEventInRange()
    {
        var batch1 = new[] { CreateEvent(1), CreateEvent(2), CreateEvent(3) };
        var seal1 = ComplianceRules.ComputeChainSeal(
            CompanyId, 1, 1, 3, ComplianceRules.GenesisHashSha256, batch1);

        var seals = new[]
        {
            new AuditChainVerificationEntry(
                1, 1, 3, 3, ComplianceRules.GenesisHashSha256,
                seal1.ChainRootSha256, seal1.SealHashSha256)
        };

        var missingEventBatch = new[] { batch1[0], batch1[2] };

        var result = ComplianceRules.VerifyChainSeals(seals, (_, _) => missingEventBatch, CompanyId);

        Assert.False(result.IsValid);
        Assert.Equal(0, result.VerifiedSealCount);
        Assert.Equal(1, result.BrokenSequenceNo);
        Assert.Contains("Expected 3 audit events", result.FailureReason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void RedactSensitiveJsonRecursivelyRedactsNestedPiiAndSecretsWhilePreservingNonSensitiveFields()
    {
        const string rawJson = """
        {
          "DocumentNo": "PAY-2026-001",
          "Status": "Posted",
          "Party": {
            "Code": "CUST-01",
            "NationalOrCompanyNo": "9981234567",
            "Iban": "JO94CBJO0010000000000131000302",
            "Email": "accountant@example.jo",
            "Phone": "+962790000001"
          },
          "Lines": [
            {
              "EmployeeCode": "EMP-01",
              "BaseSalary": 1500.000,
              "NetPay": 1325.500,
              "Security": {
                "PasswordHash": "sha512-placeholder-value",
                "AccessToken": "tok-abc-123",
                "Api_Key": "key-xyz-999"
              }
            }
          ]
        }
        """;

        var redacted = ComplianceRules.RedactSensitiveJson(rawJson);

        Assert.NotNull(redacted);
        using var doc = JsonDocument.Parse(redacted!);
        var root = doc.RootElement;

        Assert.Equal("PAY-2026-001", root.GetProperty("DocumentNo").GetString());
        Assert.Equal("Posted", root.GetProperty("Status").GetString());

        var party = root.GetProperty("Party");
        Assert.Equal("CUST-01", party.GetProperty("Code").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, party.GetProperty("NationalOrCompanyNo").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, party.GetProperty("Iban").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, party.GetProperty("Email").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, party.GetProperty("Phone").GetString());

        var line = root.GetProperty("Lines")[0];
        Assert.Equal("EMP-01", line.GetProperty("EmployeeCode").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, line.GetProperty("BaseSalary").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, line.GetProperty("NetPay").GetString());

        var security = line.GetProperty("Security");
        Assert.Equal(ComplianceRules.RedactedPlaceholder, security.GetProperty("PasswordHash").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, security.GetProperty("AccessToken").GetString());
        Assert.Equal(ComplianceRules.RedactedPlaceholder, security.GetProperty("Api_Key").GetString());
    }

    [Fact]
    public void RedactSensitiveJsonAndTextHandleNullWhitespaceAndInlineSecrets()
    {
        Assert.Null(ComplianceRules.RedactSensitiveJson(null));
        Assert.Null(ComplianceRules.RedactSensitiveJson("   "));
        Assert.Equal(ComplianceRules.RedactedPlaceholder, ComplianceRules.RedactSensitiveJson("{not-json"));

        Assert.Null(ComplianceRules.RedactSensitiveText(null));
        Assert.Null(ComplianceRules.RedactSensitiveText("  \t "));

        var redactedText = ComplianceRules.RedactSensitiveText("Auth failed for Bearer eyJhbGciOiJIUzI1NiJ9 with token=abc123");
        Assert.NotNull(redactedText);
        Assert.DoesNotContain("eyJhbGciOiJIUzI1NiJ9", redactedText, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", redactedText, StringComparison.Ordinal);
        Assert.Contains(ComplianceRules.RedactedPlaceholder, redactedText, StringComparison.Ordinal);
    }

    [Fact]
    public void ComputeAndVerifyManifestHashDetectsAnyModification()
    {
        const string manifest = """{"packCode":"PACK-2026-001","auditEventCount":42,"sealCount":3}""";

        var hash = ComplianceRules.ComputeManifestHashSha256(manifest);
        Assert.Equal(32, hash.Length);
        Assert.True(ComplianceRules.VerifyManifestHash(manifest, hash));

        const string tampered = """{"packCode":"PACK-2026-001","auditEventCount":41,"sealCount":3}""";
        Assert.False(ComplianceRules.VerifyManifestHash(tampered, hash));
        Assert.False(ComplianceRules.VerifyManifestHash(manifest, new byte[16]));
    }

    [Fact]
    public void ValidateAttestationEnforcesAllowedCheckpointsAnd366DayValidityCap()
    {
        var attestedOn = new DateOnly(2026, 1, 1);

        var validBoundary = new ComplianceAttestationInput(
            CheckpointKey: "PR-TAX",
            ScopeDescription: "Jordan GST & income tax compliance verification",
            AuthorityReference: "ISTD-2026-01",
            AttestedBy: "Amman Certified Auditors LLP",
            AttestedOn: attestedOn,
            ValidUntil: attestedOn.AddDays(366),
            IsExternalProfessionalSignOff: true);

        ComplianceRules.ValidateAttestation(validBoundary);

        var exceedsCap = validBoundary with { ValidUntil = attestedOn.AddDays(367) };
        var capEx = Assert.Throws<ComplianceDomainException>(() => ComplianceRules.ValidateAttestation(exceedsCap));
        Assert.Equal("compliance.attestation_validity_exceeded", capEx.ErrorCode);

        var invalidCheckpoint = validBoundary with { CheckpointKey = "PR-UNKNOWN" };
        var keyEx = Assert.Throws<ComplianceDomainException>(() => ComplianceRules.ValidateAttestation(invalidCheckpoint));
        Assert.Equal("compliance.invalid_checkpoint_key", keyEx.ErrorCode);

        var invertedDates = validBoundary with { ValidUntil = attestedOn.AddDays(-1) };
        var dateEx = Assert.Throws<ComplianceDomainException>(() => ComplianceRules.ValidateAttestation(invertedDates));
        Assert.Equal("compliance.invalid_attestation_dates", dateEx.ErrorCode);
    }

    [Fact]
    public void EvaluateCheckpointReadinessEvaluatesExpiryWarningAndMarketExternalSignOff()
    {
        var today = new DateOnly(2026, 6, 1);

        Assert.Equal(
            ComplianceCheckpointReadiness.NotConfigured,
            ComplianceRules.EvaluateCheckpointReadiness(false, today.AddDays(90), today));

        Assert.Equal(
            ComplianceCheckpointReadiness.NotConfigured,
            ComplianceRules.EvaluateCheckpointReadiness(true, null, today));

        Assert.Equal(
            ComplianceCheckpointReadiness.Expired,
            ComplianceRules.EvaluateCheckpointReadiness(true, today.AddDays(-1), today));

        Assert.Equal(
            ComplianceCheckpointReadiness.ExpiringSoon,
            ComplianceRules.EvaluateCheckpointReadiness(true, today.AddDays(30), today, warningWindowDays: 30));

        Assert.Equal(
            ComplianceCheckpointReadiness.ReadyWithAttestation,
            ComplianceRules.EvaluateCheckpointReadiness(true, today.AddDays(31), today, warningWindowDays: 30));

        Assert.Equal(
            ComplianceCheckpointReadiness.PendingProfessionalReview,
            ComplianceRules.EvaluateCheckpointReadiness(
                true, today.AddDays(90), today, 30, ComplianceRules.MarketCheckpointKey, isExternalProfessionalSignOff: false));

        Assert.Equal(
            ComplianceCheckpointReadiness.ReadyWithAttestation,
            ComplianceRules.EvaluateCheckpointReadiness(
                true, today.AddDays(90), today, 30, ComplianceRules.MarketCheckpointKey, isExternalProfessionalSignOff: true));
    }

    [Fact]
    public void IsToxicPermissionPairDetectsAllToxicSegregationOfDutiesCombinations()
    {
        var cleanPermissions = new HashSet<string>
        {
            "Audit.View",
            "Journal.Create",
            "Workflow.Submit"
        };

        Assert.Empty(ComplianceRules.IsToxicPermissionPair(cleanPermissions));

        var toxicPermissions = new HashSet<string>
        {
            "Users.Manage",
            "Audit.View",
            "Workflow.Submit",
            "Workflow.Override",
            "Payroll.Employees.Manage",
            "Payroll.Runs.Post",
            "Journal.Create",
            "Journal.Post"
        };

        var detected = ComplianceRules.IsToxicPermissionPair(toxicPermissions);

        Assert.Equal(4, detected.Count);
        Assert.Contains(detected, p => p.RuleCode == "SOD-001");
        Assert.Contains(detected, p => p.RuleCode == "SOD-002");
        Assert.Contains(detected, p => p.RuleCode == "SOD-003");
        Assert.Contains(detected, p => p.RuleCode == "SOD-004");
    }
}
