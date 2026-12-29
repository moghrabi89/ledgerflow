using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Compliance;

namespace LedgerFlow.Application.Compliance;

public sealed class AuditComplianceService(
    IAuditComplianceStore store,
    TimeProvider timeProvider) : IAuditComplianceService
{
    public async Task<ComplianceResult<IReadOnlyList<AuditChainSealSnapshot>>> ListSealsAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasAuditOrComplianceView(actor))
        {
            return Forbidden<IReadOnlyList<AuditChainSealSnapshot>>();
        }

        var seals = await store.ListSealsAsync(actor.CompanyId, cancellationToken);
        return Success(seals);
    }

    public async Task<ComplianceResult<AuditChainSealSnapshot>> SealAuditChainAsync(
        ComplianceActor actor,
        SealAuditChainCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.AuditSeal))
        {
            return Forbidden<AuditChainSealSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AuditChainSealSnapshot>(issues);
        }

        return await store.SealAuditChainAsync(actor, command, cancellationToken);
    }

    public async Task<ComplianceResult<AuditChainVerificationSnapshot>> VerifyAuditChainAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasAuditOrComplianceView(actor))
        {
            return Forbidden<AuditChainVerificationSnapshot>();
        }

        var verifiedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var result = await store.VerifyAuditChainAsync(actor.CompanyId, verifiedAtUtc, cancellationToken);
        return Success(result);
    }

    public async Task<ComplianceResult<ComplianceScanSummarySnapshot>> RunComplianceScanAsync(
        ComplianceActor actor,
        RunComplianceScanCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceManage))
        {
            return Forbidden<ComplianceScanSummarySnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (command.FromUtc.HasValue && command.ToUtc.HasValue && command.ToUtc.Value < command.FromUtc.Value)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.InvalidWindow, "ToUtc must not precede FromUtc."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<ComplianceScanSummarySnapshot>(issues);
        }

        return await store.RunComplianceScanAsync(actor, command, cancellationToken);
    }

    public async Task<ComplianceResult<IReadOnlyList<ComplianceFindingSnapshot>>> ListFindingsAsync(
        ComplianceActor actor,
        ComplianceFindingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceView))
        {
            return Forbidden<IReadOnlyList<ComplianceFindingSnapshot>>();
        }

        var findings = await store.ListFindingsAsync(actor.CompanyId, query, cancellationToken);
        return Success(findings);
    }

    public async Task<ComplianceResult<ComplianceFindingSnapshot>> AcknowledgeFindingAsync(
        ComplianceActor actor,
        long findingId,
        AcknowledgeComplianceFindingCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceManage))
        {
            return Forbidden<ComplianceFindingSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (findingId <= 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "FindingId must be positive."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<ComplianceFindingSnapshot>(issues);
        }

        return await store.AcknowledgeFindingAsync(actor, findingId, command, cancellationToken);
    }

    public async Task<ComplianceResult<ComplianceFindingSnapshot>> ResolveFindingAsync(
        ComplianceActor actor,
        long findingId,
        ResolveComplianceFindingCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceManage))
        {
            return Forbidden<ComplianceFindingSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (findingId <= 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "FindingId must be positive."));
        }

        if (string.IsNullOrWhiteSpace(command.ResolutionNotes))
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ResolutionNotes is required."));
        }
        else if (command.ResolutionNotes.Trim().Length > 1000)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ResolutionNotes must not exceed 1000 characters."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<ComplianceFindingSnapshot>(issues);
        }

        return await store.ResolveFindingAsync(actor, findingId, command, cancellationToken);
    }

    public async Task<ComplianceResult<ComplianceDashboardSnapshot>> GetDashboardAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceView))
        {
            return Forbidden<ComplianceDashboardSnapshot>();
        }

        var generatedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var dashboard = await store.GetDashboardAsync(actor.CompanyId, generatedAtUtc, cancellationToken);
        return Success(dashboard);
    }

    public async Task<ComplianceResult<IReadOnlyList<ComplianceAttestationSnapshot>>> ListAttestationsAsync(
        ComplianceActor actor,
        ComplianceAttestationQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(query);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceView))
        {
            return Forbidden<IReadOnlyList<ComplianceAttestationSnapshot>>();
        }

        var attestations = await store.ListAttestationsAsync(actor.CompanyId, query, cancellationToken);
        return Success(attestations);
    }

    public async Task<ComplianceResult<ComplianceAttestationSnapshot>> RecordAttestationAsync(
        ComplianceActor actor,
        RecordComplianceAttestationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceAttest))
        {
            return Forbidden<ComplianceAttestationSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        try
        {
            ComplianceRules.ValidateAttestation(new ComplianceAttestationInput(
                command.CheckpointKey,
                command.ScopeDescription,
                command.AuthorityReference,
                command.AttestedBy,
                command.AttestedOn,
                command.ValidUntil,
                command.IsExternalProfessionalSignOff));
        }
        catch (ComplianceDomainException ex)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.DomainRuleViolation, ex.Message));
        }

        if (command.ScopeDescription is { Length: > 500 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ScopeDescription must not exceed 500 characters."));
        }

        if (command.AuthorityReference is { Length: > 200 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "AuthorityReference must not exceed 200 characters."));
        }

        if (command.AttestedBy is { Length: > 200 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "AttestedBy must not exceed 200 characters."));
        }

        if (command.ResidualRisks is { Length: > 1000 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ResidualRisks must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<ComplianceAttestationSnapshot>(issues);
        }

        return await store.RecordAttestationAsync(actor, command, cancellationToken);
    }

    public async Task<ComplianceResult<ComplianceAttestationSnapshot>> RevokeAttestationAsync(
        ComplianceActor actor,
        long attestationId,
        RevokeComplianceAttestationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.ComplianceAttest))
        {
            return Forbidden<ComplianceAttestationSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (attestationId <= 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "AttestationId must be positive."));
        }

        if (string.IsNullOrWhiteSpace(command.RevocationReason))
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "RevocationReason is required."));
        }
        else if (command.RevocationReason.Trim().Length > 500)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "RevocationReason must not exceed 500 characters."));
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length == 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "ExpectedRowVersion is required."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<ComplianceAttestationSnapshot>(issues);
        }

        return await store.RevokeAttestationAsync(actor, attestationId, command, cancellationToken);
    }

    public async Task<ComplianceResult<IReadOnlyList<AuditEvidencePackSummarySnapshot>>> ListEvidencePacksAsync(
        ComplianceActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasAuditOrComplianceView(actor))
        {
            return Forbidden<IReadOnlyList<AuditEvidencePackSummarySnapshot>>();
        }

        var packs = await store.ListEvidencePacksAsync(actor.CompanyId, cancellationToken);
        return Success(packs);
    }

    public async Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GetEvidencePackAsync(
        ComplianceActor actor,
        long packId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasAuditOrComplianceView(actor))
        {
            return Forbidden<AuditEvidencePackDetailSnapshot>();
        }

        if (packId <= 0)
        {
            return ValidationFailed<AuditEvidencePackDetailSnapshot>(
                [new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "PackId must be positive.")]);
        }

        var pack = await store.GetEvidencePackAsync(actor.CompanyId, packId, cancellationToken);
        return pack is null ? NotFound<AuditEvidencePackDetailSnapshot>() : Success(pack);
    }

    public async Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GenerateEvidencePackAsync(
        ComplianceActor actor,
        GenerateAuditEvidencePackCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!actor.Permissions.Contains(PermissionKeys.AuditExport))
        {
            return Forbidden<AuditEvidencePackDetailSnapshot>();
        }

        var issues = new List<ComplianceIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "CommandId must not be empty."));
        }

        if (command.ToUtc < command.FromUtc)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.InvalidWindow, "ToUtc must not precede FromUtc."));
        }

        if (command.FiscalYearId.HasValue && command.FiscalYearId.Value <= 0)
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.InvalidFiscalYear, "FiscalYearId must be positive when provided."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "Notes must not exceed 1000 characters."));
        }

        if (issues.Count > 0)
        {
            return ValidationFailed<AuditEvidencePackDetailSnapshot>(issues);
        }

        return await store.GenerateEvidencePackAsync(actor, command, cancellationToken);
    }

    public async Task<ComplianceResult<AuditEvidencePackVerificationSnapshot>> VerifyEvidencePackAsync(
        ComplianceActor actor,
        long packId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasAuditOrComplianceView(actor))
        {
            return Forbidden<AuditEvidencePackVerificationSnapshot>();
        }

        if (packId <= 0)
        {
            return ValidationFailed<AuditEvidencePackVerificationSnapshot>(
                [new ComplianceIssue(ComplianceIssueCodes.ValidationFailed, "PackId must be positive.")]);
        }

        var verifiedAtUtc = timeProvider.GetUtcNow().UtcDateTime;
        var verification = await store.VerifyEvidencePackAsync(actor.CompanyId, packId, verifiedAtUtc, cancellationToken);
        return verification is null ? NotFound<AuditEvidencePackVerificationSnapshot>() : Success(verification);
    }

    private static bool HasAuditOrComplianceView(ComplianceActor actor) =>
        actor.Permissions.Contains(PermissionKeys.AuditView) ||
        actor.Permissions.Contains(PermissionKeys.ComplianceView);

    private static ComplianceResult<T> Success<T>(T value) =>
        new(ComplianceOperationStatus.Success, value, []);

    private static ComplianceResult<T> Forbidden<T>() =>
        new(ComplianceOperationStatus.Forbidden, default, []);

    private static ComplianceResult<T> NotFound<T>() =>
        new(ComplianceOperationStatus.NotFound, default, [new ComplianceIssue(ComplianceIssueCodes.ResourceNotFound, "Requested compliance resource was not found.")]);

    private static ComplianceResult<T> ValidationFailed<T>(IReadOnlyList<ComplianceIssue> issues) =>
        new(ComplianceOperationStatus.ValidationFailed, default, issues);
}
