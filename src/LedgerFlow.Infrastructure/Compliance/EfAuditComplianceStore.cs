using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Compliance;

public sealed partial class EfAuditComplianceStore : IAuditComplianceStore
{
    private const string CommandTypeSealAuditChain = "SealAuditChain";
    private const string CommandTypeGenerateEvidencePack = "GenerateAuditEvidencePack";

    private const string TargetTypeAuditChainSeal = "AuditChainSeal";
    private const string TargetTypeAuditEvidencePack = "AuditEvidencePack";
    private const string TargetTypeComplianceFinding = "ComplianceFinding";
    private const string TargetTypeComplianceAttestation = "ComplianceAttestation";
    private const string TargetTypeComplianceScan = "ComplianceScan";

    private const int DefaultWarningWindowDays = 30;

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    private readonly Func<LedgerFlowDbContext> _contextFactory;

    public EfAuditComplianceStore(string? connectionString)
        : this(BuildOptions(connectionString))
    {
    }

    public EfAuditComplianceStore(DbContextOptions<LedgerFlowDbContext> options)
        : this(() => new LedgerFlowDbContext(options))
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfAuditComplianceStore(Func<LedgerFlowDbContext> contextFactory)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public async Task<IReadOnlyList<AuditChainSealSnapshot>> ListSealsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var seals = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderByDescending(s => s.SequenceNo)
            .ToArrayAsync(cancellationToken);

        return seals.Select(MapSeal).ToArray();
    }

    public async Task<ComplianceResult<AuditChainSealSnapshot>> SealAuditChainAsync(
        ComplianceActor actor,
        SealAuditChainCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHashBytes = ComputeSha256Bytes(
            string.Concat(
                CommandTypeSealAuditChain,
                "|",
                actor.CompanyId.ToString(CultureInfo.InvariantCulture),
                "|",
                command.CommandId.ToString("D"),
                "|",
                normalizedNotes ?? string.Empty));

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == actor.CompanyId && c.CommandId == command.CommandId,
                cancellationToken);

        if (existingCommand is not null)
        {
            var replayError = ValidateIdempotentReplay<AuditChainSealSnapshot>(
                existingCommand,
                CommandTypeSealAuditChain,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var existingSeal = await context.AuditChainSeals
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    s => s.CompanyId == actor.CompanyId && s.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return existingSeal is null
                ? NotFound<AuditChainSealSnapshot>()
                : Success(MapSeal(existingSeal));
        }

        await context.Companies
            .FromSql(
                $"""
                 SELECT *
                 FROM [core].[Company] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [Id] = {actor.CompanyId}
                 """)
            .Select(c => c.Id)
            .SingleOrDefaultAsync(cancellationToken);

        var latestSeal = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId)
            .OrderByDescending(s => s.SequenceNo)
            .FirstOrDefaultAsync(cancellationToken);

        var nextSequenceNo = latestSeal is null ? 1L : latestSeal.SequenceNo + 1L;
        var previousSealHash = latestSeal is null
            ? ComplianceRules.GenesisHashSha256
            : latestSeal.SealHashSha256;
        var afterAuditEventId = latestSeal?.ToAuditEventId ?? 0L;

        var unsealedEvents = await context.AuditEvents
            .AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId && e.Id > afterAuditEventId)
            .OrderBy(e => e.Id)
            .ToArrayAsync(cancellationToken);

        if (unsealedEvents.Length == 0)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AuditChainSealSnapshot>(
                ComplianceIssueCodes.NoUnsealedAuditEvents,
                "No unsealed audit events are available to seal for this company.");
        }

        var canonicalPayloads = unsealedEvents.Select(ToCanonicalPayload).ToArray();
        var fromId = canonicalPayloads[0].AuditEventId;
        var toId = canonicalPayloads[^1].AuditEventId;

        AuditChainSealComputation computation;
        try
        {
            computation = ComplianceRules.ComputeChainSeal(
                actor.CompanyId,
                nextSequenceNo,
                fromId,
                toId,
                previousSealHash,
                canonicalPayloads);
        }
        catch (ComplianceDomainException ex)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ValidationFailed<AuditChainSealSnapshot>(ComplianceIssueCodes.DomainRuleViolation, ex.Message);
        }

        var seal = new AuditChainSeal
        {
            CompanyId = actor.CompanyId,
            SequenceNo = nextSequenceNo,
            FromAuditEventId = fromId,
            ToAuditEventId = toId,
            EventCount = canonicalPayloads.Length,
            PreviousSealHashSha256 = previousSealHash.ToArray(),
            ChainRootSha256 = computation.ChainRootSha256,
            SealHashSha256 = computation.SealHashSha256,
            SealedByUserId = actor.UserId,
            SealedAtUtc = actor.OccurredAtUtc.UtcDateTime,
            Notes = ComplianceRules.RedactSensitiveText(normalizedNotes),
            CommandId = command.CommandId
        };

        context.AuditChainSeals.Add(seal);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AuditChainSealSnapshot>(
                ComplianceIssueCodes.Conflict,
                "An audit chain seal conflict occurred for this sequence or command.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeSealAuditChain,
            TargetTypeAuditChainSeal,
            seal.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            "AUDIT_CHAIN_SEALED",
            TargetTypeAuditChainSeal,
            seal.Id,
            reason: normalizedNotes,
            before: null,
            after: new
            {
                seal.Id,
                seal.SequenceNo,
                seal.FromAuditEventId,
                seal.ToAuditEventId,
                seal.EventCount,
                SealHashSha256 = ToLowerHex(seal.SealHashSha256)
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapSeal(seal));
    }

    public async Task<AuditChainVerificationSnapshot> VerifyAuditChainAsync(
        long companyId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var (verification, totalSeals, latestSealedId, unsealedCount) =
            await VerifyAuditChainCoreAsync(context, companyId, cancellationToken);

        return new AuditChainVerificationSnapshot(
            CompanyId: companyId,
            IsValid: verification.IsValid,
            VerifiedSealCount: verification.VerifiedSealCount,
            TotalSealCount: totalSeals,
            LatestSealedAuditEventId: latestSealedId,
            UnsealedAuditEventCount: unsealedCount,
            BrokenSequenceNo: verification.BrokenSequenceNo,
            FailureReason: verification.FailureReason,
            VerifiedAtUtc: verifiedAtUtc);
    }

    public async Task<ComplianceDashboardSnapshot> GetDashboardAsync(
        long companyId,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        var evaluationDate = DateOnly.FromDateTime(generatedAtUtc);
        await using var context = _contextFactory();

        var latestSeal = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderByDescending(s => s.SequenceNo)
            .FirstOrDefaultAsync(cancellationToken);

        var totalAuditSeals = await context.AuditChainSeals
            .AsNoTracking()
            .CountAsync(s => s.CompanyId == companyId, cancellationToken);

        var latestSealedEventId = latestSeal?.ToAuditEventId ?? 0L;
        var unsealedAuditEventCount = await context.AuditEvents
            .AsNoTracking()
            .CountAsync(e => e.CompanyId == companyId && e.Id > latestSealedEventId, cancellationToken);

        var findings = await context.ComplianceFindings
            .AsNoTracking()
            .Where(f => f.CompanyId == companyId)
            .Select(f => new { f.Status, f.Severity })
            .ToArrayAsync(cancellationToken);

        var openFindingsCount = findings.Count(f => f.Status == (byte)ComplianceFindingStatus.Open);
        var acknowledgedFindingsCount = findings.Count(f => f.Status == (byte)ComplianceFindingStatus.Acknowledged);
        var resolvedFindingsCount = findings.Count(f => f.Status == (byte)ComplianceFindingStatus.Resolved);
        var criticalOpenCount = findings.Count(f =>
            f.Status != (byte)ComplianceFindingStatus.Resolved &&
            f.Severity == (byte)ComplianceFindingSeverity.Critical);
        var highOpenCount = findings.Count(f =>
            f.Status != (byte)ComplianceFindingStatus.Resolved &&
            f.Severity == (byte)ComplianceFindingSeverity.High);

        var activeAttestations = await context.ComplianceAttestations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Status == (byte)ComplianceAttestationStatus.Active)
            .Select(a => new { a.ValidUntil })
            .ToArrayAsync(cancellationToken);

        var warningCutoff = evaluationDate.AddDays(DefaultWarningWindowDays);
        var expiredAttestationsCount = activeAttestations.Count(a => a.ValidUntil < evaluationDate);
        var expiringAttestationsCount = activeAttestations.Count(a => a.ValidUntil >= evaluationDate && a.ValidUntil <= warningCutoff);

        var activeRetentionPoliciesCount = await context.PrivacyRetentionPolicies
            .AsNoTracking()
            .CountAsync(p => p.CompanyId == companyId && p.IsActive, cancellationToken);

        var activeLegalHoldsCount = await context.PrivacyLegalHolds
            .AsNoTracking()
            .CountAsync(h => h.CompanyId == companyId && h.ReleasedAtUtc == null, cancellationToken);

        var evidencePacksCount = await context.AuditEvidencePacks
            .AsNoTracking()
            .CountAsync(p => p.CompanyId == companyId, cancellationToken);

        var documentEvidenceVersionsCount = await context.DocumentEvidenceVersions
            .AsNoTracking()
            .CountAsync(v => v.CompanyId == companyId, cancellationToken);

        var checkpoints = await BuildCheckpointStatusesAsync(context, companyId, evaluationDate, cancellationToken);

        return new ComplianceDashboardSnapshot(
            CompanyId: companyId,
            GeneratedAtUtc: generatedAtUtc,
            EvaluationDate: evaluationDate,
            TotalAuditSeals: totalAuditSeals,
            LatestSealSequenceNo: latestSeal?.SequenceNo,
            LatestSealedAtUtc: latestSeal?.SealedAtUtc,
            UnsealedAuditEventCount: unsealedAuditEventCount,
            OpenFindingsCount: openFindingsCount,
            AcknowledgedFindingsCount: acknowledgedFindingsCount,
            ResolvedFindingsCount: resolvedFindingsCount,
            CriticalOpenFindingsCount: criticalOpenCount,
            HighOpenFindingsCount: highOpenCount,
            ActiveAttestationsCount: activeAttestations.Length,
            ExpiringAttestationsCount: expiringAttestationsCount,
            ExpiredAttestationsCount: expiredAttestationsCount,
            ActiveRetentionPoliciesCount: activeRetentionPoliciesCount,
            ActiveLegalHoldsCount: activeLegalHoldsCount,
            EvidencePacksCount: evidencePacksCount,
            DocumentEvidenceVersionsCount: documentEvidenceVersionsCount,
            Checkpoints: checkpoints);
    }

    public async Task<IReadOnlyList<ComplianceAttestationSnapshot>> ListAttestationsAsync(
        long companyId,
        ComplianceAttestationQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();
        var q = context.ComplianceAttestations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId);

        if (!string.IsNullOrWhiteSpace(query.CheckpointKey))
        {
            var normalizedKey = query.CheckpointKey.Trim().ToUpperInvariant();
            q = q.Where(a => a.CheckpointKey == normalizedKey);
        }

        if (query.Status.HasValue)
        {
            var statusByte = (byte)query.Status.Value;
            q = q.Where(a => a.Status == statusByte);
        }

        var rows = await q
            .OrderByDescending(a => a.RecordedAtUtc)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapAttestation).ToArray();
    }

    public async Task<ComplianceResult<ComplianceAttestationSnapshot>> RecordAttestationAsync(
        ComplianceActor actor,
        RecordComplianceAttestationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var normalizedCheckpoint = command.CheckpointKey.Trim().ToUpperInvariant();
        var existingCount = await context.ComplianceAttestations
            .AsNoTracking()
            .CountAsync(a => a.CompanyId == actor.CompanyId, cancellationToken);

        var dateStamp = actor.OccurredAtUtc.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var attestationCode = $"ATT-{normalizedCheckpoint}-{dateStamp}-{existingCount + 1:D4}";

        var entity = new ComplianceAttestation
        {
            CompanyId = actor.CompanyId,
            AttestationCode = Truncate(attestationCode, 64),
            CheckpointKey = normalizedCheckpoint,
            ScopeDescription = command.ScopeDescription.Trim(),
            AuthorityReference = command.AuthorityReference.Trim(),
            AttestedBy = command.AttestedBy.Trim(),
            AttestedOn = command.AttestedOn,
            ValidUntil = command.ValidUntil,
            Status = (byte)ComplianceAttestationStatus.Active,
            IsExternalProfessionalSignOff = command.IsExternalProfessionalSignOff,
            ResidualRisks = ComplianceRules.RedactSensitiveText(command.ResidualRisks),
            RecordedByUserId = actor.UserId,
            RecordedAtUtc = actor.OccurredAtUtc.UtcDateTime
        };

        context.ComplianceAttestations.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<ComplianceAttestationSnapshot>(
                ComplianceIssueCodes.Conflict,
                "An attestation code conflict occurred.");
        }

        AddRedactedAuditEvent(
            context,
            actor,
            "COMPLIANCE_ATTESTATION_RECORDED",
            TargetTypeComplianceAttestation,
            entity.Id,
            reason: null,
            before: null,
            after: new
            {
                entity.Id,
                entity.AttestationCode,
                entity.CheckpointKey,
                entity.AttestedOn,
                entity.ValidUntil,
                entity.IsExternalProfessionalSignOff,
                Status = ComplianceAttestationStatus.Active.ToString()
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapAttestation(entity));
    }

    public async Task<ComplianceResult<ComplianceAttestationSnapshot>> RevokeAttestationAsync(
        ComplianceActor actor,
        long attestationId,
        RevokeComplianceAttestationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.ComplianceAttestations
            .SingleOrDefaultAsync(
                a => a.CompanyId == actor.CompanyId && a.Id == attestationId,
                cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<ComplianceAttestationSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceAttestationSnapshot>();
        }

        var currentStatus = (ComplianceAttestationStatus)entity.Status;
        if (currentStatus == ComplianceAttestationStatus.Revoked)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<ComplianceAttestationSnapshot>(
                ComplianceIssueCodes.AttestationAlreadyRevoked,
                "This compliance attestation has already been revoked.");
        }

        var beforeState = new
        {
            entity.Id,
            entity.AttestationCode,
            entity.CheckpointKey,
            Status = currentStatus.ToString()
        };

        var redactedReason = ComplianceRules.RedactSensitiveText(command.RevocationReason) ?? command.RevocationReason.Trim();
        entity.Status = (byte)ComplianceAttestationStatus.Revoked;
        entity.RevokedByUserId = actor.UserId;
        entity.RevokedAtUtc = actor.OccurredAtUtc.UtcDateTime;
        entity.RevocationReason = Truncate(redactedReason, 500);

        AddRedactedAuditEvent(
            context,
            actor,
            "COMPLIANCE_ATTESTATION_REVOKED",
            TargetTypeComplianceAttestation,
            entity.Id,
            reason: redactedReason,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.AttestationCode,
                entity.CheckpointKey,
                Status = ComplianceAttestationStatus.Revoked.ToString(),
                entity.RevokedByUserId,
                entity.RevokedAtUtc
            });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceAttestationSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapAttestation(entity));
    }

    private static async Task<(AuditChainVerificationResult Result, int TotalSeals, long? LatestSealedAuditEventId, int UnsealedCount)>
        VerifyAuditChainCoreAsync(
            LedgerFlowDbContext context,
            long companyId,
            CancellationToken cancellationToken)
    {
        var seals = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderBy(s => s.SequenceNo)
            .ToArrayAsync(cancellationToken);

        var latestSealedId = seals.Length > 0 ? seals[^1].ToAuditEventId : (long?)null;
        var afterEventId = latestSealedId ?? 0L;

        var unsealedCount = await context.AuditEvents
            .AsNoTracking()
            .CountAsync(e => e.CompanyId == companyId && e.Id > afterEventId, cancellationToken);

        if (seals.Length == 0)
        {
            return (new AuditChainVerificationResult(true, 0, null, null), 0, null, unsealedCount);
        }

        var maxEventId = seals.Max(s => s.ToAuditEventId);
        var allSealedEvents = await context.AuditEvents
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.Id <= maxEventId)
            .OrderBy(e => e.Id)
            .ToArrayAsync(cancellationToken);

        var entries = seals.Select(s => new AuditChainVerificationEntry(
            s.SequenceNo,
            s.FromAuditEventId,
            s.ToAuditEventId,
            s.EventCount,
            s.PreviousSealHashSha256,
            s.ChainRootSha256,
            s.SealHashSha256)).ToArray();

        var verification = ComplianceRules.VerifyChainSeals(
            entries,
            (fromId, toId) => allSealedEvents
                .Where(e => e.Id >= fromId && e.Id <= toId)
                .Select(ToCanonicalPayload)
                .ToArray(),
            companyId);

        return (verification, seals.Length, latestSealedId, unsealedCount);
    }

    private static async Task<IReadOnlyList<ComplianceCheckpointStatusSnapshot>> BuildCheckpointStatusesAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly evaluationDate,
        CancellationToken cancellationToken)
    {
        var activeAttestations = await context.ComplianceAttestations
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Status == (byte)ComplianceAttestationStatus.Active)
            .OrderByDescending(a => a.ValidUntil)
            .ThenByDescending(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var attestationsByKey = activeAttestations
            .GroupBy(a => a.CheckpointKey, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var checkpoints = new List<ComplianceCheckpointStatusSnapshot>();

        // PR-TAX
        var taxActivation = await context.TaxRegimeActivations
            .AsNoTracking()
            .Where(t => t.CompanyId == companyId)
            .OrderByDescending(t => t.UpdatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        attestationsByKey.TryGetValue("PR-TAX", out var taxAtt);
        var taxActive = (taxActivation?.IsActive ?? false) || taxAtt is not null;
        var taxValidUntil = MaxDate(taxActivation is { IsActive: true } ? taxActivation.ReviewValidUntil : null, taxAtt?.ValidUntil);
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "PR-TAX",
            "Tax Regime & Statutory Filing Readiness",
            ComplianceRules.EvaluateCheckpointReadiness(
                taxActive,
                taxValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "PR-TAX",
                taxAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(taxActivation?.ProfessionalReviewReference)),
            taxActive,
            taxValidUntil,
            taxAtt?.AuthorityReference ?? taxActivation?.AuthorityReference,
            taxAtt?.AttestedBy ?? taxActivation?.ProfessionalReviewReference,
            taxAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(taxActivation?.ProfessionalReviewReference),
            taxActive ? "Tax regime activation or attestation recorded." : "No active tax regime activation or attestation."));

        // PR-EINV
        var einvConfig = await context.EInvoiceCompanyConfigurations
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId)
            .OrderByDescending(e => e.UpdatedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);
        attestationsByKey.TryGetValue("PR-EINV", out var einvAtt);
        var einvLive = einvConfig is not null && einvConfig.IsEnabled && einvConfig.ActivationState == (int)EInvoiceActivationState.ProductionActivated;
        var einvActive = einvLive || einvAtt is not null;
        var einvConfigValidUntil = einvLive && einvConfig!.ProfessionalReviewValidUntilUtc.HasValue
            ? DateOnly.FromDateTime(einvConfig.ProfessionalReviewValidUntilUtc.Value.UtcDateTime)
            : (DateOnly?)null;
        var einvValidUntil = MaxDate(einvConfigValidUntil, einvAtt?.ValidUntil);
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "PR-EINV",
            "JoFotara E-Invoicing Readiness",
            ComplianceRules.EvaluateCheckpointReadiness(
                einvActive,
                einvValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "PR-EINV",
                einvAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(einvConfig?.ProfessionalReviewReference)),
            einvActive,
            einvValidUntil,
            einvAtt?.AuthorityReference ?? einvConfig?.IstdGuideReference,
            einvAtt?.AttestedBy ?? einvConfig?.ProfessionalReviewReference,
            einvAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(einvConfig?.ProfessionalReviewReference),
            einvActive ? "E-invoicing production activation or attestation recorded." : "E-invoicing not activated for production."));

        // PR-IFRS
        var ifrsVerification = await context.IfrsAuthorityVerifications
            .AsNoTracking()
            .Where(v => v.CompanyId == companyId && v.PrIfrsApproved && !v.HasConflict)
            .OrderByDescending(v => v.NextReviewDueDate)
            .FirstOrDefaultAsync(cancellationToken);
        attestationsByKey.TryGetValue("PR-IFRS", out var ifrsAtt);
        var ifrsActive = ifrsVerification is not null || ifrsAtt is not null;
        var ifrsValidUntil = MaxDate(ifrsVerification?.NextReviewDueDate, ifrsAtt?.ValidUntil);
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "PR-IFRS",
            "IFRS Authority & Financial Reporting Readiness",
            ComplianceRules.EvaluateCheckpointReadiness(
                ifrsActive,
                ifrsValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "PR-IFRS",
                ifrsAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(ifrsVerification?.PrIfrsReviewerReference)),
            ifrsActive,
            ifrsValidUntil,
            ifrsAtt?.AuthorityReference ?? ifrsVerification?.SourceReference,
            ifrsAtt?.AttestedBy ?? ifrsVerification?.PrIfrsReviewerReference,
            ifrsAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(ifrsVerification?.PrIfrsReviewerReference),
            ifrsActive ? "IFRS authority verification or attestation recorded." : "No approved IFRS authority verification."));

        // PR-PAYROLL
        var payrollActivation = await context.PayrollRegimeActivations
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.ActivationState == (byte)PayrollActivationState.Active)
            .OrderByDescending(p => p.ReviewValidUntil)
            .FirstOrDefaultAsync(cancellationToken);
        attestationsByKey.TryGetValue("PR-PAYROLL", out var payrollAtt);
        var payrollActive = payrollActivation is not null || payrollAtt is not null;
        var payrollValidUntil = MaxDate(payrollActivation?.ReviewValidUntil, payrollAtt?.ValidUntil);
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "PR-PAYROLL",
            "Payroll Statutory Regime Readiness",
            ComplianceRules.EvaluateCheckpointReadiness(
                payrollActive,
                payrollValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "PR-PAYROLL",
                payrollAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(payrollActivation?.ReviewedBy)),
            payrollActive,
            payrollValidUntil,
            payrollAtt?.AuthorityReference ?? payrollActivation?.AuthorityReference,
            payrollAtt?.AttestedBy ?? payrollActivation?.ReviewedBy,
            payrollAtt?.IsExternalProfessionalSignOff ?? !string.IsNullOrWhiteSpace(payrollActivation?.ReviewedBy),
            payrollActive ? "Payroll statutory activation or attestation recorded." : "No active payroll statutory activation."));

        // PR-PRIVACY
        var activeRetentionCount = await context.PrivacyRetentionPolicies
            .AsNoTracking()
            .CountAsync(p => p.CompanyId == companyId && p.IsActive, cancellationToken);
        attestationsByKey.TryGetValue("PR-PRIVACY", out var privacyAtt);
        var privacyActive = privacyAtt is not null;
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "PR-PRIVACY",
            "PDPL Privacy & Retention Governance",
            ComplianceRules.EvaluateCheckpointReadiness(
                privacyActive,
                privacyAtt?.ValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "PR-PRIVACY",
                privacyAtt?.IsExternalProfessionalSignOff ?? false),
            privacyActive,
            privacyAtt?.ValidUntil,
            privacyAtt?.AuthorityReference,
            privacyAtt?.AttestedBy,
            privacyAtt?.IsExternalProfessionalSignOff ?? false,
            $"Active retention policies: {activeRetentionCount}."));

        // PR-MARKET
        attestationsByKey.TryGetValue(ComplianceRules.MarketCheckpointKey, out var marketAtt);
        var marketActive = marketAtt is not null;
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            ComplianceRules.MarketCheckpointKey,
            "Commercial Market & External Assurance Sign-Off",
            ComplianceRules.EvaluateCheckpointReadiness(
                marketActive,
                marketAtt?.ValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                ComplianceRules.MarketCheckpointKey,
                marketAtt?.IsExternalProfessionalSignOff ?? false),
            marketActive,
            marketAtt?.ValidUntil,
            marketAtt?.AuthorityReference,
            marketAtt?.AttestedBy,
            marketAtt?.IsExternalProfessionalSignOff ?? false,
            marketAtt is null
                ? "External professional market sign-off not recorded."
                : marketAtt.IsExternalProfessionalSignOff
                    ? "External professional sign-off recorded."
                    : "Internal attestation only; external professional review required."));

        // INTERNAL-ASSURANCE
        attestationsByKey.TryGetValue("INTERNAL-ASSURANCE", out var internalAtt);
        var internalActive = internalAtt is not null;
        checkpoints.Add(new ComplianceCheckpointStatusSnapshot(
            "INTERNAL-ASSURANCE",
            "Internal Audit & Control Assurance",
            ComplianceRules.EvaluateCheckpointReadiness(
                internalActive,
                internalAtt?.ValidUntil,
                evaluationDate,
                DefaultWarningWindowDays,
                "INTERNAL-ASSURANCE",
                internalAtt?.IsExternalProfessionalSignOff ?? false),
            internalActive,
            internalAtt?.ValidUntil,
            internalAtt?.AuthorityReference,
            internalAtt?.AttestedBy,
            internalAtt?.IsExternalProfessionalSignOff ?? false,
            internalAtt is null ? "No internal assurance attestation recorded." : "Internal assurance attestation active."));

        return checkpoints;
    }

    private static DateOnly? MaxDate(DateOnly? left, DateOnly? right) =>
        (left, right) switch
        {
            (null, null) => null,
            ({ } l, null) => l,
            (null, { } r) => r,
            ({ } l, { } r) => l >= r ? l : r
        };

    private static AuditEventCanonicalPayload ToCanonicalPayload(AuditEvent entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.UserId,
            entity.EventType,
            entity.EntityType,
            entity.EntityId,
            entity.DocumentNo,
            entity.OccurredAtUtc,
            entity.CorrelationId,
            entity.Reason,
            entity.BeforeJson,
            entity.AfterJson);

    private static AuditChainSealSnapshot MapSeal(AuditChainSeal entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.SequenceNo,
            entity.FromAuditEventId,
            entity.ToAuditEventId,
            entity.EventCount,
            ToLowerHex(entity.PreviousSealHashSha256),
            ToLowerHex(entity.ChainRootSha256),
            ToLowerHex(entity.SealHashSha256),
            entity.SealedByUserId,
            entity.SealedAtUtc,
            entity.Notes,
            entity.CommandId);

    private static ComplianceFindingSnapshot MapFinding(ComplianceFinding entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.FindingCode,
            (ComplianceFindingCategory)entity.Category,
            (ComplianceFindingSeverity)entity.Severity,
            (ComplianceFindingStatus)entity.Status,
            entity.SubjectType,
            entity.SubjectId,
            entity.Title,
            entity.Details,
            ToLowerHex(entity.FingerprintSha256),
            entity.DetectedAtUtc,
            entity.DetectedByUserId,
            entity.AcknowledgedByUserId,
            entity.AcknowledgedAtUtc,
            entity.ResolutionNotes,
            entity.ResolvedByUserId,
            entity.ResolvedAtUtc,
            entity.RowVersion.ToArray());

    private static ComplianceAttestationSnapshot MapAttestation(ComplianceAttestation entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.AttestationCode,
            entity.CheckpointKey,
            entity.ScopeDescription,
            entity.AuthorityReference,
            entity.AttestedBy,
            entity.AttestedOn,
            entity.ValidUntil,
            (ComplianceAttestationStatus)entity.Status,
            entity.IsExternalProfessionalSignOff,
            entity.ResidualRisks,
            entity.RecordedByUserId,
            entity.RecordedAtUtc,
            entity.RevokedByUserId,
            entity.RevokedAtUtc,
            entity.RevocationReason,
            entity.RowVersion.ToArray());

    private static AuditEvidencePackSummarySnapshot MapPackSummary(AuditEvidencePack entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.PackCode,
            entity.FiscalYearId,
            entity.FromUtc,
            entity.ToUtc,
            entity.AuditEventCount,
            entity.SealCount,
            entity.FindingCount,
            entity.DocumentEvidenceCount,
            ToLowerHex(entity.ManifestSha256),
            entity.GeneratedByUserId,
            entity.GeneratedAtUtc,
            entity.Notes,
            entity.CommandId);

    private static ComplianceResult<T>? ValidateIdempotentReplay<T>(
        CommandExecution existing,
        string expectedCommandType,
        byte[] expectedRequestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.AsSpan().SequenceEqual(expectedRequestHash))
        {
            return Conflict<T>(
                ComplianceIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with a different compliance request payload.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            return Conflict<T>(
                ComplianceIssueCodes.CommandInProgress,
                "The compliance command is currently in progress.");
        }

        return null;
    }

    private static void AddCommandExecution(
        LedgerFlowDbContext context,
        long companyId,
        Guid commandId,
        string commandType,
        string targetEntityType,
        long targetEntityId,
        byte[] requestHash,
        long userId,
        DateTimeOffset occurredAtUtc)
    {
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = commandType,
            TargetEntityType = targetEntityType,
            TargetEntityId = targetEntityId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc.UtcDateTime,
            CompletedAtUtc = occurredAtUtc.UtcDateTime
        });
    }

    private static void AddRedactedAuditEvent(
        LedgerFlowDbContext context,
        ComplianceActor actor,
        string eventType,
        string entityType,
        long? entityId,
        string? reason,
        object? before,
        object after,
        byte[]? payloadHash = null)
    {
        var beforeJson = before is null
            ? null
            : ComplianceRules.RedactSensitiveJson(JsonSerializer.Serialize(before, CanonicalJsonOptions));
        var afterJson = ComplianceRules.RedactSensitiveJson(JsonSerializer.Serialize(after, CanonicalJsonOptions));
        var redactedReason = ComplianceRules.RedactSensitiveText(reason);
        var computedHash = payloadHash ?? ComputeSha256Bytes(afterJson ?? string.Empty);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc.UtcDateTime,
            ClientMachine = actor.ClientMachine,
            CorrelationId = actor.CorrelationId,
            Reason = redactedReason,
            BeforeJson = beforeJson,
            AfterJson = afterJson,
            PayloadHash = computedHash
        });
    }

    private static DateTime NormalizeUtc(DateTime value) =>
        value.Kind switch
        {
            DateTimeKind.Utc => value,
            DateTimeKind.Local => value.ToUniversalTime(),
            _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
        };

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];

    private static byte[] ComputeSha256Bytes(string text) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(text));

    private static string ToLowerHex(byte[] bytes) =>
        bytes.Length == 0 ? string.Empty : Convert.ToHexString(bytes).ToLowerInvariant();

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private static ComplianceResult<T> Success<T>(T value) =>
        new(ComplianceOperationStatus.Success, value, []);

    private static ComplianceResult<T> NotFound<T>() =>
        new(ComplianceOperationStatus.NotFound, default, [new ComplianceIssue(ComplianceIssueCodes.ResourceNotFound, "Requested compliance resource was not found.")]);

    private static ComplianceResult<T> ValidationFailed<T>(string code, string message) =>
        new(ComplianceOperationStatus.ValidationFailed, default, [new ComplianceIssue(code, message)]);

    private static ComplianceResult<T> Conflict<T>(string code, string message) =>
        new(ComplianceOperationStatus.Conflict, default, [new ComplianceIssue(code, message)]);

    private static ComplianceResult<T> ConcurrencyConflict<T>() =>
        new(ComplianceOperationStatus.ConcurrencyConflict, default, [new ComplianceIssue(ComplianceIssueCodes.ConcurrencyConflict, "The compliance record was modified concurrently.")]);

}
