using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Operations;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Integrations;
using LedgerFlow.Domain.Operations;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace LedgerFlow.Infrastructure.Operations;

public sealed class EfEnterpriseOperationsStore : IEnterpriseOperationsStore
{
    private const string CommandTypeRecordRehearsal = "RecordOperationalRehearsal";
    private const string CommandTypeUpsertSlaPolicy = "UpsertOperationalSlaPolicy";
    private const string CommandTypeGenerateDiagnosticsBundle = "GenerateOperationalDiagnosticsBundle";

    private const string TargetTypeRehearsal = "OperationalRehearsalRun";
    private const string TargetTypeSlaPolicy = "OperationalSlaPolicy";
    private const string TargetTypeDiagnosticsBundle = "OperationalDiagnosticsBundle";

    private const string DefaultZeroGitCommitSha = "0000000000000000000000000000000000000000";

    private static readonly JsonSerializerOptions CanonicalJsonOptions = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = false
    };

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly ISystemReadinessProbe _readinessProbe;
    private readonly IMaintenanceModeState _maintenanceModeState;

    public EfEnterpriseOperationsStore(
        string? connectionString,
        ISystemReadinessProbe readinessProbe,
        IMaintenanceModeState maintenanceModeState)
        : this(BuildOptions(connectionString), readinessProbe, maintenanceModeState)
    {
    }

    public EfEnterpriseOperationsStore(
        DbContextOptions<LedgerFlowDbContext> options,
        ISystemReadinessProbe readinessProbe,
        IMaintenanceModeState maintenanceModeState)
        : this(() => new LedgerFlowDbContext(options), readinessProbe, maintenanceModeState)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfEnterpriseOperationsStore(
        Func<LedgerFlowDbContext> contextFactory,
        ISystemReadinessProbe readinessProbe,
        IMaintenanceModeState maintenanceModeState)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _readinessProbe = readinessProbe ?? throw new ArgumentNullException(nameof(readinessProbe));
        _maintenanceModeState = maintenanceModeState ?? throw new ArgumentNullException(nameof(maintenanceModeState));
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public async Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> GetHealthCapacityAsync(
        long companyId,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await ComputeHealthCapacityInternalAsync(context, companyId, generatedAtUtc, cancellationToken);
    }

    public async Task<IReadOnlyList<OperationalReleaseHistoryItem>> ListReleaseHistoryAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var releases = await context.ApplicationReleases
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .OrderByDescending(r => r.InstalledAtUtc)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return releases.Select(MapReleaseHistoryItem).ToArray();
    }

    public async Task<IReadOnlyList<OperationalRehearsalRunSnapshot>> ListRehearsalsAsync(
        long companyId,
        OperationalRehearsalQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();

        var q = context.OperationalRehearsalRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId);

        if (query.Kind.HasValue)
        {
            var kindByte = (byte)query.Kind.Value;
            q = q.Where(r => r.Kind == kindByte);
        }

        if (query.Outcome.HasValue)
        {
            var outcomeByte = (byte)query.Outcome.Value;
            q = q.Where(r => r.Outcome == outcomeByte);
        }

        var rows = await q
            .OrderByDescending(r => r.RecordedAtUtc)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapRehearsal).ToArray();
    }

    public async Task<OperationalRehearsalRunSnapshot?> GetRehearsalAsync(
        long companyId,
        long rehearsalId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var row = await context.OperationalRehearsalRuns
            .AsNoTracking()
            .SingleOrDefaultAsync(r => r.CompanyId == companyId && r.Id == rehearsalId, cancellationToken);

        return row is null ? null : MapRehearsal(row);
    }

    public async Task<OperationsResult<OperationalRehearsalRunSnapshot>> RecordRehearsalAsync(
        OperationsActor actor,
        RecordOperationalRehearsalCommand command,
        OperationalRehearsalEvaluationResult evaluation,
        string canonicalEvidenceJson,
        byte[] evidenceSha256,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(evaluation);

        var normalizedAppVersion = command.ApplicationVersion.Trim();
        var normalizedSchemaVersion = command.SchemaVersion.Trim();
        var normalizedGitSha = command.GitCommitSha.Trim().ToLowerInvariant();
        var normalizedArtifactSha = command.ArtifactSha256.Trim().ToLowerInvariant();
        var normalizedNotes = NormalizeOptional(command.Notes);

        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeRecordRehearsal,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
            ((byte)command.Kind).ToString(CultureInfo.InvariantCulture),
            normalizedAppVersion,
            normalizedSchemaVersion,
            normalizedGitSha,
            normalizedArtifactSha,
            command.MeasuredRpoSeconds.ToString(CultureInfo.InvariantCulture),
            command.MeasuredRtoSeconds.ToString(CultureInfo.InvariantCulture),
            command.IntegrityIssueCount.ToString(CultureInfo.InvariantCulture),
            command.TrialBalanceDiff.ToString(CultureInfo.InvariantCulture),
            command.ArReconciliationDiff.ToString(CultureInfo.InvariantCulture),
            command.ApReconciliationDiff.ToString(CultureInfo.InvariantCulture),
            command.DocumentRecoveryPassed ? "1" : "0",
            command.PrivacyReconciliationPassed ? "1" : "0",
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
            var replayError = ValidateIdempotentReplay<OperationalRehearsalRunSnapshot>(
                existingCommand,
                CommandTypeRecordRehearsal,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.OperationalRehearsalRuns
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    r => r.CompanyId == actor.CompanyId && r.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null ? NotFound<OperationalRehearsalRunSnapshot>() : Success(MapRehearsal(replayed));
        }

        var companyExists = await context.Companies
            .AsNoTracking()
            .AnyAsync(c => c.Id == actor.CompanyId, cancellationToken);
        if (!companyExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<OperationalRehearsalRunSnapshot>();
        }

        var recordedAtUtc = actor.OccurredAtUtc.UtcDateTime;
        var existingCount = await context.OperationalRehearsalRuns
            .AsNoTracking()
            .CountAsync(r => r.CompanyId == actor.CompanyId, cancellationToken);

        var runCode = string.Create(
            CultureInfo.InvariantCulture,
            $"REH-{recordedAtUtc:yyyyMMdd}-{existingCount + 1:D4}");

        var entity = new OperationalRehearsalRun
        {
            CompanyId = actor.CompanyId,
            RunCode = runCode,
            Kind = (byte)command.Kind,
            Outcome = (byte)evaluation.Outcome,
            ApplicationVersion = normalizedAppVersion,
            SchemaVersion = normalizedSchemaVersion,
            GitCommitSha = normalizedGitSha,
            ArtifactSha256 = normalizedArtifactSha,
            MeasuredRpoSeconds = command.MeasuredRpoSeconds,
            MeasuredRtoSeconds = command.MeasuredRtoSeconds,
            IntegrityIssueCount = command.IntegrityIssueCount,
            TrialBalanceDiff = command.TrialBalanceDiff,
            ArReconciliationDiff = command.ArReconciliationDiff,
            ApReconciliationDiff = command.ApReconciliationDiff,
            DocumentRecoveryPassed = command.DocumentRecoveryPassed,
            PrivacyReconciliationPassed = command.PrivacyReconciliationPassed,
            EvidenceJson = canonicalEvidenceJson,
            EvidenceSha256 = evidenceSha256.ToArray(),
            Notes = OperationsRules.SanitizeDiagnosticsText(normalizedNotes),
            RecordedByUserId = actor.UserId,
            RecordedAtUtc = recordedAtUtc,
            CommandId = command.CommandId
        };

        context.OperationalRehearsalRuns.Add(entity);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<OperationalRehearsalRunSnapshot>(
                OperationsIssueCodes.Conflict,
                "A rehearsal run conflict occurred for this run code or command.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeRecordRehearsal,
            TargetTypeRehearsal,
            entity.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            "OPERATIONAL_REHEARSAL_RECORDED",
            TargetTypeRehearsal,
            entity.Id,
            reason: normalizedNotes,
            before: null,
            after: new
            {
                entity.Id,
                entity.RunCode,
                entity.Kind,
                entity.Outcome,
                entity.ApplicationVersion,
                entity.SchemaVersion,
                entity.MeasuredRpoSeconds,
                entity.MeasuredRtoSeconds,
                entity.IntegrityIssueCount,
                EvidenceSha256 = ToLowerHex(entity.EvidenceSha256)
            },
            payloadHash: entity.EvidenceSha256);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapRehearsal(entity));
    }

    public async Task<IReadOnlyList<OperationalSlaPolicySnapshot>> ListSlaPoliciesAsync(
        long companyId,
        OperationalSlaPolicyQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        await using var context = _contextFactory();

        var q = context.OperationalSlaPolicies
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId);

        if (query.Status.HasValue)
        {
            var statusByte = (byte)query.Status.Value;
            q = q.Where(p => p.Status == statusByte);
        }

        var rows = await q
            .OrderBy(p => p.Status)
            .ThenByDescending(p => p.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapSlaPolicy).ToArray();
    }

    public async Task<OperationsResult<OperationalSlaPolicySnapshot>> UpsertSlaPolicyAsync(
        OperationsActor actor,
        UpsertOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedCode = command.PolicyCode.Trim();
        var normalizedNotes = NormalizeOptional(command.Notes);

        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeUpsertSlaPolicy,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
            normalizedCode,
            command.TargetRpoSeconds.ToString(CultureInfo.InvariantCulture),
            command.TargetRtoSeconds.ToString(CultureInfo.InvariantCulture),
            command.MaxBackupAgeHours.ToString(CultureInfo.InvariantCulture),
            command.RehearsalCadenceDays.ToString(CultureInfo.InvariantCulture),
            command.MaxDatabaseSizeMb.ToString(CultureInfo.InvariantCulture),
            command.MaxOutboxBacklogCount.ToString(CultureInfo.InvariantCulture),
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
            var replayError = ValidateIdempotentReplay<OperationalSlaPolicySnapshot>(
                existingCommand,
                CommandTypeUpsertSlaPolicy,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.OperationalSlaPolicies
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    p => p.CompanyId == actor.CompanyId && p.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null ? NotFound<OperationalSlaPolicySnapshot>() : Success(MapSlaPolicy(replayed));
        }

        var companyExists = await context.Companies
            .AsNoTracking()
            .AnyAsync(c => c.Id == actor.CompanyId, cancellationToken);
        if (!companyExists)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<OperationalSlaPolicySnapshot>();
        }

        var existingByCode = await context.OperationalSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == actor.CompanyId && p.PolicyCode == normalizedCode,
                cancellationToken);

        if (existingByCode is not null && existingByCode.Status == (byte)OperationalSlaPolicyStatus.Archived)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<OperationalSlaPolicySnapshot>(
                OperationsIssueCodes.PolicyAlreadyArchived,
                "An archived SLA policy cannot be reactivated or overwritten with the same policy code.");
        }

        var activeStatus = (byte)OperationalSlaPolicyStatus.Active;
        var activePolicy = await context.OperationalSlaPolicies
            .SingleOrDefaultAsync(
                p => p.CompanyId == actor.CompanyId && p.Status == activeStatus,
                cancellationToken);

        object? beforeState = null;
        string auditEventType;
        OperationalSlaPolicy entity;

        if (activePolicy is null)
        {
            entity = new OperationalSlaPolicy
            {
                CompanyId = actor.CompanyId,
                PolicyCode = normalizedCode,
                Status = activeStatus,
                TargetRpoSeconds = command.TargetRpoSeconds,
                TargetRtoSeconds = command.TargetRtoSeconds,
                MaxBackupAgeHours = command.MaxBackupAgeHours,
                RehearsalCadenceDays = command.RehearsalCadenceDays,
                MaxDatabaseSizeMb = command.MaxDatabaseSizeMb,
                MaxOutboxBacklogCount = command.MaxOutboxBacklogCount,
                Notes = OperationsRules.SanitizeDiagnosticsText(normalizedNotes),
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc.UtcDateTime,
                CommandId = command.CommandId
            };
            context.OperationalSlaPolicies.Add(entity);
            auditEventType = "OPERATIONAL_SLA_POLICY_CREATED";
        }
        else
        {
            if (command.ExpectedRowVersion is { Length: > 0 })
            {
                if (!activePolicy.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return ConcurrencyConflict<OperationalSlaPolicySnapshot>();
                }

                context.Entry(activePolicy).Property(p => p.RowVersion).OriginalValue = command.ExpectedRowVersion;
            }

            beforeState = new
            {
                activePolicy.Id,
                activePolicy.PolicyCode,
                activePolicy.TargetRpoSeconds,
                activePolicy.TargetRtoSeconds,
                activePolicy.MaxBackupAgeHours,
                activePolicy.RehearsalCadenceDays,
                activePolicy.MaxDatabaseSizeMb,
                activePolicy.MaxOutboxBacklogCount
            };

            activePolicy.PolicyCode = normalizedCode;
            activePolicy.TargetRpoSeconds = command.TargetRpoSeconds;
            activePolicy.TargetRtoSeconds = command.TargetRtoSeconds;
            activePolicy.MaxBackupAgeHours = command.MaxBackupAgeHours;
            activePolicy.RehearsalCadenceDays = command.RehearsalCadenceDays;
            activePolicy.MaxDatabaseSizeMb = command.MaxDatabaseSizeMb;
            activePolicy.MaxOutboxBacklogCount = command.MaxOutboxBacklogCount;
            activePolicy.Notes = OperationsRules.SanitizeDiagnosticsText(normalizedNotes);
            activePolicy.UpdatedByUserId = actor.UserId;
            activePolicy.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;
            activePolicy.CommandId = command.CommandId;
            entity = activePolicy;
            auditEventType = "OPERATIONAL_SLA_POLICY_UPDATED";
        }

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<OperationalSlaPolicySnapshot>();
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<OperationalSlaPolicySnapshot>(
                OperationsIssueCodes.Conflict,
                "An operational SLA policy conflict occurred for this company or policy code.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeUpsertSlaPolicy,
            TargetTypeSlaPolicy,
            entity.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            auditEventType,
            TargetTypeSlaPolicy,
            entity.Id,
            reason: normalizedNotes,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.PolicyCode,
                entity.Status,
                entity.TargetRpoSeconds,
                entity.TargetRtoSeconds,
                entity.MaxBackupAgeHours,
                entity.RehearsalCadenceDays,
                entity.MaxDatabaseSizeMb,
                entity.MaxOutboxBacklogCount
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(MapSlaPolicy(entity));
    }

    public async Task<OperationsResult<OperationalSlaPolicySnapshot>> ArchiveSlaPolicyAsync(
        OperationsActor actor,
        long policyId,
        ArchiveOperationalSlaPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.OperationalSlaPolicies
            .SingleOrDefaultAsync(p => p.CompanyId == actor.CompanyId && p.Id == policyId, cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<OperationalSlaPolicySnapshot>();
        }

        if (entity.Status == (byte)OperationalSlaPolicyStatus.Archived)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<OperationalSlaPolicySnapshot>(
                OperationsIssueCodes.PolicyAlreadyArchived,
                "The operational SLA policy is already archived.");
        }

        if (!entity.RowVersion.AsSpan().SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<OperationalSlaPolicySnapshot>();
        }

        var normalizedNotes = NormalizeOptional(command.Notes);
        var beforeState = new { entity.Id, entity.PolicyCode, entity.Status };

        entity.Status = (byte)OperationalSlaPolicyStatus.Archived;
        if (normalizedNotes is not null)
        {
            entity.Notes = OperationsRules.SanitizeDiagnosticsText(normalizedNotes);
        }

        entity.UpdatedByUserId = actor.UserId;
        entity.UpdatedAtUtc = actor.OccurredAtUtc.UtcDateTime;

        AddRedactedAuditEvent(
            context,
            actor,
            "OPERATIONAL_SLA_POLICY_ARCHIVED",
            TargetTypeSlaPolicy,
            entity.Id,
            reason: normalizedNotes,
            before: beforeState,
            after: new { entity.Id, entity.PolicyCode, entity.Status });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<OperationalSlaPolicySnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapSlaPolicy(entity));
    }

    public async Task<IReadOnlyList<OperationalDiagnosticsBundleSummarySnapshot>> ListDiagnosticsBundlesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var rows = await context.OperationalDiagnosticsBundles
            .AsNoTracking()
            .Where(b => b.CompanyId == companyId)
            .OrderByDescending(b => b.GeneratedAtUtc)
            .ThenByDescending(b => b.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapBundleSummary).ToArray();
    }

    public async Task<OperationalDiagnosticsBundleDetailSnapshot?> GetDiagnosticsBundleAsync(
        long companyId,
        long bundleId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var row = await context.OperationalDiagnosticsBundles
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.CompanyId == companyId && b.Id == bundleId, cancellationToken);

        return row is null
            ? null
            : new OperationalDiagnosticsBundleDetailSnapshot(MapBundleSummary(row), row.ManifestJson);
    }

    public async Task<OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>> GenerateDiagnosticsBundleAsync(
        OperationsActor actor,
        GenerateOperationalDiagnosticsBundleCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var normalizedNotes = NormalizeOptional(command.Notes);
        var requestHashBytes = ComputeSha256Bytes(string.Join(
            '|',
            CommandTypeGenerateDiagnosticsBundle,
            actor.CompanyId.ToString(CultureInfo.InvariantCulture),
            command.CommandId.ToString("D"),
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
            var replayError = ValidateIdempotentReplay<OperationalDiagnosticsBundleDetailSnapshot>(
                existingCommand,
                CommandTypeGenerateDiagnosticsBundle,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var replayed = await context.OperationalDiagnosticsBundles
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    b => b.CompanyId == actor.CompanyId && b.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return replayed is null
                ? NotFound<OperationalDiagnosticsBundleDetailSnapshot>()
                : Success(new OperationalDiagnosticsBundleDetailSnapshot(MapBundleSummary(replayed), replayed.ManifestJson));
        }

        var generatedAtUtc = actor.OccurredAtUtc.UtcDateTime;
        var healthResult = await ComputeHealthCapacityInternalAsync(
            context,
            actor.CompanyId,
            generatedAtUtc,
            cancellationToken);

        if (healthResult.Status != OperationsOperationStatus.Success || healthResult.Value is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new OperationsResult<OperationalDiagnosticsBundleDetailSnapshot>(
                healthResult.Status,
                null,
                healthResult.Issues);
        }

        var health = healthResult.Value;
        var recentReleases = (await context.ApplicationReleases
                .AsNoTracking()
                .Where(r => r.CompanyId == actor.CompanyId)
                .OrderByDescending(r => r.InstalledAtUtc)
                .ThenByDescending(r => r.Id)
                .Take(10)
                .ToArrayAsync(cancellationToken))
            .Select(MapReleaseHistoryItem)
            .ToArray();

        var recentRehearsals = await context.OperationalRehearsalRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId)
            .OrderByDescending(r => r.RecordedAtUtc)
            .ThenByDescending(r => r.Id)
            .Take(10)
            .Select(r => new
            {
                r.Id,
                r.RunCode,
                Kind = ((OperationalRehearsalKind)r.Kind).ToString(),
                Outcome = ((OperationalRehearsalOutcome)r.Outcome).ToString(),
                r.ApplicationVersion,
                r.SchemaVersion,
                r.MeasuredRpoSeconds,
                r.MeasuredRtoSeconds,
                r.IntegrityIssueCount,
                r.RecordedAtUtc
            })
            .ToArrayAsync(cancellationToken);

        var existingCount = await context.OperationalDiagnosticsBundles
            .AsNoTracking()
            .CountAsync(b => b.CompanyId == actor.CompanyId, cancellationToken);

        var bundleCode = string.Create(
            CultureInfo.InvariantCulture,
            $"OPDG-{generatedAtUtc:yyyyMMdd}-{existingCount + 1:D4}");

        var applicationVersion = health.LatestRelease?.ApplicationVersion is { Length: > 0 } ver
            ? Truncate(ver, 64)
            : "0.0.0";
        var schemaVersion = !string.IsNullOrWhiteSpace(health.AppliedSchemaVersion)
            ? Truncate(health.AppliedSchemaVersion, 128)
            : "unknown";
        var gitCommitSha = OperationsRules.IsValidGitCommitSha(health.LatestRelease?.GitCommitSha)
            ? health.LatestRelease!.GitCommitSha.Trim().ToLowerInvariant()
            : DefaultZeroGitCommitSha;

        var sanitizedNotes = OperationsRules.SanitizeDiagnosticsText(normalizedNotes);

        var rawManifestPayload = new
        {
            BundleCode = bundleCode,
            CompanyId = actor.CompanyId,
            GeneratedAtUtc = generatedAtUtc,
            GeneratedByUserId = actor.UserId,
            ApplicationVersion = applicationVersion,
            SchemaVersion = schemaVersion,
            GitCommitSha = gitCommitSha,
            HealthCapacity = health,
            RecentReleases = recentReleases,
            RecentRehearsals = recentRehearsals,
            Notes = sanitizedNotes,
            ProductionDeploymentClaim = false,
            DisclaimerEn = OperationsRules.TargetEnvironmentDisclaimerEn,
            DisclaimerAr = OperationsRules.TargetEnvironmentDisclaimerAr
        };

        var rawManifestJson = JsonSerializer.Serialize(rawManifestPayload, CanonicalJsonOptions);
        var sanitizedManifestJson = OperationsRules.SanitizeDiagnosticsJson(rawManifestJson);
        var manifestSha256 = OperationsRules.ComputeSha256(sanitizedManifestJson);

        var bundle = new OperationalDiagnosticsBundle
        {
            CompanyId = actor.CompanyId,
            BundleCode = bundleCode,
            ApplicationVersion = applicationVersion,
            SchemaVersion = schemaVersion,
            GitCommitSha = gitCommitSha,
            ComplianceStatus = (byte)health.ComplianceStatus,
            ManifestJson = sanitizedManifestJson,
            ManifestSha256 = manifestSha256,
            Notes = sanitizedNotes,
            GeneratedByUserId = actor.UserId,
            GeneratedAtUtc = generatedAtUtc,
            CommandId = command.CommandId
        };

        context.OperationalDiagnosticsBundles.Add(bundle);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<OperationalDiagnosticsBundleDetailSnapshot>(
                OperationsIssueCodes.Conflict,
                "A diagnostics bundle conflict occurred for this bundle code or command.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeGenerateDiagnosticsBundle,
            TargetTypeDiagnosticsBundle,
            bundle.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            "OPERATIONAL_DIAGNOSTICS_BUNDLE_GENERATED",
            TargetTypeDiagnosticsBundle,
            bundle.Id,
            reason: normalizedNotes,
            before: null,
            after: new
            {
                bundle.Id,
                bundle.BundleCode,
                bundle.ApplicationVersion,
                bundle.SchemaVersion,
                bundle.ComplianceStatus,
                ManifestSha256 = ToLowerHex(bundle.ManifestSha256)
            },
            payloadHash: bundle.ManifestSha256);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(new OperationalDiagnosticsBundleDetailSnapshot(MapBundleSummary(bundle), bundle.ManifestJson));
    }

    public async Task<OperationalDiagnosticsBundleVerificationSnapshot?> VerifyDiagnosticsBundleAsync(
        long companyId,
        long bundleId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var bundle = await context.OperationalDiagnosticsBundles
            .AsNoTracking()
            .SingleOrDefaultAsync(b => b.CompanyId == companyId && b.Id == bundleId, cancellationToken);

        if (bundle is null)
        {
            return null;
        }

        var expectedHex = ToLowerHex(bundle.ManifestSha256);
        string computedHex;
        bool isValid;
        string? failureReason = null;

        if (string.IsNullOrWhiteSpace(bundle.ManifestJson))
        {
            computedHex = string.Empty;
            isValid = false;
            failureReason = "Stored diagnostics bundle manifest JSON is empty.";
        }
        else
        {
            var computedBytes = OperationsRules.ComputeSha256(bundle.ManifestJson);
            computedHex = ToLowerHex(computedBytes);
            isValid = OperationsRules.VerifySha256(bundle.ManifestJson, bundle.ManifestSha256);
            if (!isValid)
            {
                failureReason = "Computed SHA-256 hash does not match the stored diagnostics bundle manifest hash.";
            }
        }

        return new OperationalDiagnosticsBundleVerificationSnapshot(
            BundleId: bundle.Id,
            CompanyId: bundle.CompanyId,
            BundleCode: bundle.BundleCode,
            IsManifestHashValid: isValid,
            ExpectedManifestSha256Hex: expectedHex,
            ComputedManifestSha256Hex: computedHex,
            VerifiedAtUtc: verifiedAtUtc,
            FailureReason: failureReason);
    }

    private async Task<OperationsResult<EnterpriseHealthCapacitySnapshot>> ComputeHealthCapacityInternalAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateTime generatedAtUtc,
        CancellationToken cancellationToken)
    {
        var companyExists = await context.Companies
            .AsNoTracking()
            .AnyAsync(c => c.Id == companyId, cancellationToken);
        if (!companyExists)
        {
            return NotFound<EnterpriseHealthCapacitySnapshot>();
        }

        var readiness = await _readinessProbe.CheckAsync(cancellationToken);
        var maintenanceModeEnabled = _maintenanceModeState.IsEnabled;
        var databaseSizeMb = await QueryDatabaseSizeMbSafeAsync(context, cancellationToken);
        var integrityIssueCount = await QueryIntegrityIssueCountAsync(context, cancellationToken);

        var pendingStatus = (byte)IntegrationOutboxStatus.Pending;
        var inProgressStatus = (byte)IntegrationOutboxStatus.InProgress;
        var deadLetterStatus = (byte)IntegrationOutboxStatus.DeadLettered;

        var pendingOutboxCount = await context.IntegrationOutboxMessages
            .AsNoTracking()
            .CountAsync(
                m => m.CompanyId == companyId && (m.Status == pendingStatus || m.Status == inProgressStatus),
                cancellationToken);

        var failedOutboxCount = await context.IntegrationOutboxMessages
            .AsNoTracking()
            .CountAsync(
                m => m.CompanyId == companyId && m.Status == deadLetterStatus,
                cancellationToken);

        var latestSeal = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId)
            .OrderByDescending(s => s.SequenceNo)
            .Select(s => new { s.SequenceNo, s.SealedAtUtc })
            .FirstOrDefaultAsync(cancellationToken);

        var latestReleaseEntity = await context.ApplicationReleases
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId)
            .OrderByDescending(r => r.InstalledAtUtc)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);

        var activeStatus = (byte)OperationalSlaPolicyStatus.Active;
        var activePolicyEntity = await context.OperationalSlaPolicies
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.CompanyId == companyId && p.Status == activeStatus, cancellationToken);

        var passedOutcome = (byte)OperationalRehearsalOutcome.Passed;
        var latestPassedRehearsal = await context.OperationalRehearsalRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId && r.Outcome == passedOutcome)
            .OrderByDescending(r => r.RecordedAtUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => new { r.RecordedAtUtc, r.MeasuredRpoSeconds, r.MeasuredRtoSeconds })
            .FirstOrDefaultAsync(cancellationToken);

        int? lastPassedAgeDays = latestPassedRehearsal is null
            ? null
            : Math.Max(0, (int)Math.Floor((generatedAtUtc - latestPassedRehearsal.RecordedAtUtc).TotalDays));

        var backupRestoreKind = (byte)OperationalRehearsalKind.BackupRestore;
        var latestPassedBackupRehearsalUtc = await context.OperationalRehearsalRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.Outcome == passedOutcome &&
                        r.Kind == backupRestoreKind)
            .OrderByDescending(r => r.RecordedAtUtc)
            .ThenByDescending(r => r.Id)
            .Select(r => (DateTime?)r.RecordedAtUtc)
            .FirstOrDefaultAsync(cancellationToken);

        double? hoursSinceLastBackup = latestPassedBackupRehearsalUtc is null
            ? null
            : Math.Max(0.0, (generatedAtUtc - latestPassedBackupRehearsalUtc.Value).TotalHours);

        var policyDefinition = activePolicyEntity is null
            ? null
            : new OperationalSlaPolicyDefinition(
                activePolicyEntity.TargetRpoSeconds,
                activePolicyEntity.TargetRtoSeconds,
                activePolicyEntity.MaxBackupAgeHours,
                activePolicyEntity.RehearsalCadenceDays,
                activePolicyEntity.MaxDatabaseSizeMb,
                activePolicyEntity.MaxOutboxBacklogCount);

        var telemetry = new OperationalSlaTelemetryInput(
            LastRehearsalAgeDays: lastPassedAgeDays,
            LastMeasuredRpoSeconds: latestPassedRehearsal?.MeasuredRpoSeconds,
            LastMeasuredRtoSeconds: latestPassedRehearsal?.MeasuredRtoSeconds,
            CurrentDatabaseSizeMb: databaseSizeMb,
            CurrentOutboxBacklogCount: pendingOutboxCount + failedOutboxCount,
            IntegrityIssueCount: integrityIssueCount,
            SchemaCompatible: readiness.SchemaCompatible,
            HoursSinceLastBackup: hoursSinceLastBackup);

        var compliance = OperationsRules.EvaluateSlaCompliance(policyDefinition, telemetry);

        return Success(new EnterpriseHealthCapacitySnapshot(
            CompanyId: companyId,
            DatabaseReachable: readiness.DatabaseReachable,
            SchemaCompatible: readiness.SchemaCompatible,
            ExpectedSchemaVersion: readiness.ExpectedSchemaVersion,
            AppliedSchemaVersion: readiness.AppliedSchemaVersion,
            MaintenanceModeEnabled: maintenanceModeEnabled,
            DatabaseSizeMb: databaseSizeMb,
            IntegrityIssueCount: integrityIssueCount,
            PendingOutboxCount: pendingOutboxCount,
            FailedOutboxCount: failedOutboxCount,
            LatestAuditSealSequenceNo: latestSeal?.SequenceNo,
            LatestAuditSealUtc: latestSeal?.SealedAtUtc,
            LatestRelease: latestReleaseEntity is null ? null : MapReleaseHistoryItem(latestReleaseEntity),
            ActiveSlaPolicy: activePolicyEntity is null ? null : MapSlaPolicy(activePolicyEntity),
            LastPassedRehearsalAgeDays: lastPassedAgeDays,
            LastMeasuredRpoSeconds: latestPassedRehearsal?.MeasuredRpoSeconds,
            LastMeasuredRtoSeconds: latestPassedRehearsal?.MeasuredRtoSeconds,
            ComplianceStatus: compliance.Status,
            ComplianceFindings: compliance.Findings,
            ProductionDeploymentClaim: false,
            DisclaimerEn: OperationsRules.TargetEnvironmentDisclaimerEn,
            DisclaimerAr: OperationsRules.TargetEnvironmentDisclaimerAr,
            GeneratedAtUtc: generatedAtUtc));
    }

    private static async Task<int> QueryDatabaseSizeMbSafeAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        try
        {
            var connection = context.Database.GetDbConnection();
            var shouldClose = connection.State != ConnectionState.Open;
            if (shouldClose)
            {
                await connection.OpenAsync(cancellationToken);
            }

            try
            {
                await using var command = connection.CreateCommand();
                command.CommandText = "SELECT CAST(CEILING(COALESCE(SUM(CAST([size] AS bigint)), 0) * 8.0 / 1024.0) AS int) FROM sys.database_files;";
                command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
                var scalar = await command.ExecuteScalarAsync(cancellationToken);
                return scalar is null or DBNull
                    ? 0
                    : Math.Max(0, Convert.ToInt32(scalar, CultureInfo.InvariantCulture));
            }
            finally
            {
                if (shouldClose)
                {
                    await connection.CloseAsync();
                }
            }
        }
        catch (SqlException)
        {
            return 0;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    private static async Task<int> QueryIntegrityIssueCountAsync(
        LedgerFlowDbContext context,
        CancellationToken cancellationToken)
    {
        var connection = context.Database.GetDbConnection();
        var shouldClose = connection.State != ConnectionState.Open;
        if (shouldClose)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = DatabaseIntegrityDiagnostics.SuiteSql;
            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            long total = 0;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                if (!reader.IsDBNull(1))
                {
                    total += reader.GetInt64(1);
                }
            }

            return total > int.MaxValue ? int.MaxValue : (int)Math.Max(0, total);
        }
        finally
        {
            if (shouldClose)
            {
                await connection.CloseAsync();
            }
        }
    }

    private static OperationalReleaseHistoryItem MapReleaseHistoryItem(ApplicationRelease release)
    {
        var provenance = ParseReleaseProvenance(release.Notes);
        return new OperationalReleaseHistoryItem(
            release.Id,
            release.CompanyId,
            release.ApplicationVersion,
            provenance.ApiVersion,
            release.SchemaVersion,
            provenance.GitCommitSha,
            ToLowerHex(release.BuildSha256),
            release.InstalledAtUtc,
            release.InstalledByUserId,
            OperationsRules.SanitizeDiagnosticsText(provenance.OperatorNotes));
    }

    private static OperationalRehearsalRunSnapshot MapRehearsal(OperationalRehearsalRun entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.RunCode,
            (OperationalRehearsalKind)entity.Kind,
            (OperationalRehearsalOutcome)entity.Outcome,
            entity.ApplicationVersion,
            entity.SchemaVersion,
            entity.GitCommitSha,
            entity.ArtifactSha256,
            entity.MeasuredRpoSeconds,
            entity.MeasuredRtoSeconds,
            entity.IntegrityIssueCount,
            entity.TrialBalanceDiff,
            entity.ArReconciliationDiff,
            entity.ApReconciliationDiff,
            entity.DocumentRecoveryPassed,
            entity.PrivacyReconciliationPassed,
            entity.EvidenceJson,
            ToLowerHex(entity.EvidenceSha256),
            entity.Notes,
            entity.RecordedByUserId,
            entity.RecordedAtUtc,
            entity.CommandId);

    private static OperationalSlaPolicySnapshot MapSlaPolicy(OperationalSlaPolicy entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.PolicyCode,
            (OperationalSlaPolicyStatus)entity.Status,
            entity.TargetRpoSeconds,
            entity.TargetRtoSeconds,
            entity.MaxBackupAgeHours,
            entity.RehearsalCadenceDays,
            entity.MaxDatabaseSizeMb,
            entity.MaxOutboxBacklogCount,
            entity.Notes,
            entity.CreatedByUserId,
            entity.CreatedAtUtc,
            entity.UpdatedByUserId,
            entity.UpdatedAtUtc,
            entity.CommandId,
            entity.RowVersion.ToArray());

    private static OperationalDiagnosticsBundleSummarySnapshot MapBundleSummary(OperationalDiagnosticsBundle entity) =>
        new(
            entity.Id,
            entity.CompanyId,
            entity.BundleCode,
            entity.ApplicationVersion,
            entity.SchemaVersion,
            entity.GitCommitSha,
            (OperationalSlaComplianceStatus)entity.ComplianceStatus,
            ToLowerHex(entity.ManifestSha256),
            entity.Notes,
            entity.GeneratedByUserId,
            entity.GeneratedAtUtc,
            entity.CommandId);

    private static ReleaseProvenance ParseReleaseProvenance(string? notes)
    {
        if (string.IsNullOrWhiteSpace(notes))
        {
            return new ReleaseProvenance(string.Empty, string.Empty, null);
        }

        try
        {
            return JsonSerializer.Deserialize<ReleaseProvenance>(notes)
                   ?? new ReleaseProvenance(string.Empty, string.Empty, notes);
        }
        catch (JsonException)
        {
            return new ReleaseProvenance(string.Empty, string.Empty, notes);
        }
    }

    private static OperationsResult<T>? ValidateIdempotentReplay<T>(
        CommandExecution existing,
        string expectedCommandType,
        byte[] expectedRequestHash)
    {
        if (!string.Equals(existing.CommandType, expectedCommandType, StringComparison.Ordinal) ||
            !existing.RequestHash.AsSpan().SequenceEqual(expectedRequestHash))
        {
            return Conflict<T>(
                OperationsIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with a different operations request payload.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            return Conflict<T>(
                OperationsIssueCodes.CommandInProgress,
                "The operations command is currently in progress.");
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
        OperationsActor actor,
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
        var redactedReason = OperationsRules.SanitizeDiagnosticsText(reason);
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

    private static OperationsResult<T> Success<T>(T value) =>
        new(OperationsOperationStatus.Success, value, []);

    private static OperationsResult<T> NotFound<T>() =>
        new(OperationsOperationStatus.NotFound, default,
            [new OperationsIssue(OperationsIssueCodes.ResourceNotFound, "Requested operations resource was not found.")]);

    private static OperationsResult<T> Conflict<T>(string code, string message) =>
        new(OperationsOperationStatus.Conflict, default, [new OperationsIssue(code, message)]);

    private static OperationsResult<T> ConcurrencyConflict<T>() =>
        new(OperationsOperationStatus.ConcurrencyConflict, default,
            [new OperationsIssue(OperationsIssueCodes.ConcurrencyConflict, "The operations record was modified concurrently.")]);

    private sealed record ReleaseProvenance(
        string ApiVersion,
        string GitCommitSha,
        string? OperatorNotes);
}
