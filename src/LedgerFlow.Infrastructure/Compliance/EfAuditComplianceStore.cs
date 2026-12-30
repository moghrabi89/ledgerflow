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

public sealed class EfAuditComplianceStore : IAuditComplianceStore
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

    public async Task<ComplianceResult<ComplianceScanSummarySnapshot>> RunComplianceScanAsync(
        ComplianceActor actor,
        RunComplianceScanCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var scanUtc = actor.OccurredAtUtc.UtcDateTime;
        var evaluationDate = DateOnly.FromDateTime(scanUtc);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var candidates = new List<FindingCandidate>();

        // 1. Audit Chain Integrity & Audit Gap checks
        var (chainVerification, totalSeals, _, unsealedCount) =
            await VerifyAuditChainCoreAsync(context, actor.CompanyId, cancellationToken);

        if (!chainVerification.IsValid)
        {
            candidates.Add(new FindingCandidate(
                ComplianceFindingCategory.AuditGap,
                ComplianceFindingSeverity.Critical,
                TargetTypeAuditChainSeal,
                chainVerification.BrokenSequenceNo,
                "Audit Chain Integrity Verification Failed",
                chainVerification.FailureReason ?? "One or more audit chain seals failed cryptographic verification.",
                $"AUDIT_CHAIN_BROKEN|{chainVerification.BrokenSequenceNo?.ToString(CultureInfo.InvariantCulture) ?? "0"}"));
        }
        else if (totalSeals == 0 && unsealedCount > 0)
        {
            candidates.Add(new FindingCandidate(
                ComplianceFindingCategory.AuditGap,
                ComplianceFindingSeverity.Warning,
                TargetTypeAuditChainSeal,
                null,
                "Audit Log Has Never Been Sealed",
                $"Detected {unsealedCount} unsealed audit event(s) with zero cryptographic audit chain seals.",
                "AUDIT_CHAIN_UNSEALED_INITIAL"));
        }

        // 2. Segregation of Duties — Toxic Permission Pairs (UserRole + RolePermissionAssignment + PermissionDefinition)
        var userPermissionRows = await (
            from user in context.Users.AsNoTracking()
            where user.CompanyId == actor.CompanyId && user.IsActive
            join userRole in context.UserRoles.AsNoTracking() on user.Id equals userRole.UserId
            join rolePerm in context.RolePermissionAssignments.AsNoTracking() on userRole.RoleId equals rolePerm.RoleId
            join permDef in context.PermissionDefinitions.AsNoTracking() on rolePerm.PermissionId equals permDef.Id
            select new { user.Id, user.Username, permDef.PermissionKey })
            .ToArrayAsync(cancellationToken);

        foreach (var userGroup in userPermissionRows.GroupBy(r => new { r.Id, r.Username }))
        {
            var permSet = new HashSet<string>(
                userGroup.Select(x => x.PermissionKey),
                StringComparer.OrdinalIgnoreCase);

            var toxicPairs = ComplianceRules.IsToxicPermissionPair(permSet);
            foreach (var pair in toxicPairs)
            {
                candidates.Add(new FindingCandidate(
                    ComplianceFindingCategory.SegregationOfDuties,
                    ComplianceFindingSeverity.High,
                    "ApplicationUser",
                    userGroup.Key.Id,
                    $"Toxic Permission Pair ({pair.RuleCode})",
                    $"Active user '{userGroup.Key.Username}' holds conflicting permissions '{pair.PermissionA}' and '{pair.PermissionB}': {pair.Rationale}",
                    $"SOD_TOXIC_PAIR|{userGroup.Key.Id.ToString(CultureInfo.InvariantCulture)}|{pair.RuleCode}"));
            }
        }

        // 3. Segregation of Duties — Journal Entry Self-Posting (CreatedByUserId == PostedByUserId)
        var journalQuery = context.JournalEntries
            .AsNoTracking()
            .Where(j => j.CompanyId == actor.CompanyId &&
                        j.Status != (byte)JournalStatus.Draft &&
                        j.PostedByUserId.HasValue &&
                        j.PostedByUserId.Value == j.CreatedByUserId);

        if (command.FromUtc.HasValue)
        {
            journalQuery = journalQuery.Where(j => j.PostedAtUtc >= command.FromUtc.Value);
        }

        if (command.ToUtc.HasValue)
        {
            journalQuery = journalQuery.Where(j => j.PostedAtUtc <= command.ToUtc.Value);
        }

        var selfPostedJournals = await journalQuery
            .OrderBy(j => j.Id)
            .Select(j => new { j.Id, j.JournalNo, j.CreatedByUserId })
            .Take(200)
            .ToArrayAsync(cancellationToken);

        foreach (var journal in selfPostedJournals)
        {
            candidates.Add(new FindingCandidate(
                ComplianceFindingCategory.SegregationOfDuties,
                ComplianceFindingSeverity.High,
                "JournalEntry",
                journal.Id,
                "Journal Entry Self-Posted by Creator",
                $"Journal entry '{journal.JournalNo ?? journal.Id.ToString(CultureInfo.InvariantCulture)}' was both created and posted by user ID {journal.CreatedByUserId}.",
                $"SOD_JOURNAL_SELF_POST|{journal.Id.ToString(CultureInfo.InvariantCulture)}"));
        }

        // 4. Segregation of Duties — Workflow Self-Approval / Delegation Loop (WorkflowInstance + WorkflowInstanceStep)
        var workflowSodQuery =
            from instance in context.WorkflowInstances.AsNoTracking()
            join step in context.WorkflowInstanceSteps.AsNoTracking()
                on new { instance.CompanyId, WorkflowInstanceId = instance.Id }
                equals new { step.CompanyId, step.WorkflowInstanceId }
            where instance.CompanyId == actor.CompanyId &&
                  step.DecidedByUserId.HasValue &&
                  (step.DecidedByUserId.Value == instance.MakerUserId ||
                   step.DelegatedFromUserId == instance.MakerUserId)
            select new
            {
                instance.Id,
                instance.PolicyKey,
                instance.SubjectType,
                instance.SubjectId,
                instance.MakerUserId,
                step.Sequence,
                step.DecidedByUserId,
                step.DelegatedFromUserId,
                step.DecidedAtUtc
            };

        if (command.FromUtc.HasValue)
        {
            workflowSodQuery = workflowSodQuery.Where(x => x.DecidedAtUtc >= command.FromUtc.Value);
        }

        if (command.ToUtc.HasValue)
        {
            workflowSodQuery = workflowSodQuery.Where(x => x.DecidedAtUtc <= command.ToUtc.Value);
        }

        var workflowSodRows = await workflowSodQuery
            .OrderBy(x => x.Id)
            .ThenBy(x => x.Sequence)
            .Take(200)
            .ToArrayAsync(cancellationToken);

        foreach (var row in workflowSodRows)
        {
            var isDelegationLoop = row.DelegatedFromUserId == row.MakerUserId && row.DecidedByUserId != row.MakerUserId;
            candidates.Add(new FindingCandidate(
                ComplianceFindingCategory.SegregationOfDuties,
                ComplianceFindingSeverity.Critical,
                "WorkflowInstance",
                row.Id,
                isDelegationLoop ? "Workflow Approval via Maker Delegation" : "Workflow Maker-Checker Violation",
                $"Workflow instance {row.Id} ({row.PolicyKey} / {row.SubjectType}:{row.SubjectId}) step {row.Sequence} was decided by user {row.DecidedByUserId} (delegated from {row.DelegatedFromUserId?.ToString(CultureInfo.InvariantCulture) ?? "none"}) for maker {row.MakerUserId}.",
                $"SOD_WORKFLOW_MAKER_CHECKER|{row.Id.ToString(CultureInfo.InvariantCulture)}|{row.Sequence.ToString(CultureInfo.InvariantCulture)}"));
        }

        // 5. Workflow Overrides in Audit Log
        var overrideQuery = context.AuditEvents
            .AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId &&
                        e.EntityType == "WorkflowInstance" &&
                        e.EventType.Contains("OVERRIDE"));

        if (command.FromUtc.HasValue)
        {
            overrideQuery = overrideQuery.Where(e => e.OccurredAtUtc >= command.FromUtc.Value);
        }

        if (command.ToUtc.HasValue)
        {
            overrideQuery = overrideQuery.Where(e => e.OccurredAtUtc <= command.ToUtc.Value);
        }

        var workflowOverrides = await overrideQuery
            .OrderBy(e => e.Id)
            .Select(e => new { e.Id, e.EntityId, e.EventType, e.UserId, e.OccurredAtUtc })
            .Take(200)
            .ToArrayAsync(cancellationToken);

        foreach (var ov in workflowOverrides)
        {
            candidates.Add(new FindingCandidate(
                ComplianceFindingCategory.WorkflowOverride,
                ComplianceFindingSeverity.Warning,
                "WorkflowInstance",
                ov.EntityId,
                "Workflow Approval Override Recorded",
                $"Workflow override event '{ov.EventType}' (audit event {ov.Id}) was executed by user {ov.UserId?.ToString(CultureInfo.InvariantCulture) ?? "system"} at {ov.OccurredAtUtc:O}.",
                $"WORKFLOW_OVERRIDE|{ov.Id.ToString(CultureInfo.InvariantCulture)}"));
        }

        // 6. Period Close Reopen Anomaly & Maker-Checker SoD (PeriodCloseRunRecord)
        var periodCloseQuery = context.PeriodCloseRuns
            .AsNoTracking()
            .Where(p => p.CompanyId == actor.CompanyId);

        if (command.FromUtc.HasValue)
        {
            var fromOffset = new DateTimeOffset(DateTime.SpecifyKind(command.FromUtc.Value, DateTimeKind.Utc));
            periodCloseQuery = periodCloseQuery.Where(p => p.InitiatedAtUtc >= fromOffset || p.ReopenedAtUtc >= fromOffset);
        }

        if (command.ToUtc.HasValue)
        {
            var toOffset = new DateTimeOffset(DateTime.SpecifyKind(command.ToUtc.Value, DateTimeKind.Utc));
            periodCloseQuery = periodCloseQuery.Where(p => p.InitiatedAtUtc <= toOffset);
        }

        var periodCloseRuns = await periodCloseQuery
            .OrderBy(p => p.Id)
            .ToArrayAsync(cancellationToken);

        foreach (var run in periodCloseRuns)
        {
            if (run.ReopenedAtUtc.HasValue)
            {
                var severity = run.ReopenWorkflowRequestId.HasValue
                    ? ComplianceFindingSeverity.Warning
                    : ComplianceFindingSeverity.High;

                candidates.Add(new FindingCandidate(
                    ComplianceFindingCategory.PeriodReopenAnomaly,
                    severity,
                    "PeriodCloseRun",
                    run.Id,
                    run.ReopenWorkflowRequestId.HasValue
                        ? "Closed Accounting Period Reopened"
                        : "Closed Accounting Period Reopened Without Workflow Reference",
                    $"Period close run {run.Id} (period {run.AccountingPeriodId}) was reopened at {run.ReopenedAtUtc:O}.",
                    $"PERIOD_REOPEN|{run.Id.ToString(CultureInfo.InvariantCulture)}"));
            }

            if (run.CompletedByUserId.HasValue && run.CompletedByUserId.Value == run.InitiatedByUserId)
            {
                candidates.Add(new FindingCandidate(
                    ComplianceFindingCategory.SegregationOfDuties,
                    ComplianceFindingSeverity.Warning,
                    "PeriodCloseRun",
                    run.Id,
                    "Period Close Initiated and Completed by Same User",
                    $"Period close run {run.Id} (period {run.AccountingPeriodId}) was both initiated and completed by user ID {run.InitiatedByUserId}.",
                    $"SOD_PERIOD_CLOSE_SAME_USER|{run.Id.ToString(CultureInfo.InvariantCulture)}"));
            }
        }

        // 7. Authority Freshness across regulatory checkpoints
        var checkpoints = await BuildCheckpointStatusesAsync(context, actor.CompanyId, evaluationDate, cancellationToken);
        foreach (var checkpoint in checkpoints)
        {
            if (checkpoint.Readiness == ComplianceCheckpointReadiness.Expired)
            {
                candidates.Add(new FindingCandidate(
                    ComplianceFindingCategory.AuthorityFreshness,
                    ComplianceFindingSeverity.High,
                    "ComplianceCheckpoint",
                    null,
                    $"Regulatory Checkpoint Expired ({checkpoint.CheckpointKey})",
                    $"Checkpoint '{checkpoint.CheckpointKey}' ({checkpoint.Title}) expired on {checkpoint.ValidUntil:yyyy-MM-dd}.",
                    $"AUTHORITY_EXPIRED|{checkpoint.CheckpointKey}"));
            }
            else if (checkpoint.Readiness == ComplianceCheckpointReadiness.ExpiringSoon)
            {
                candidates.Add(new FindingCandidate(
                    ComplianceFindingCategory.AuthorityFreshness,
                    ComplianceFindingSeverity.Warning,
                    "ComplianceCheckpoint",
                    null,
                    $"Regulatory Checkpoint Expiring Soon ({checkpoint.CheckpointKey})",
                    $"Checkpoint '{checkpoint.CheckpointKey}' ({checkpoint.Title}) expires on {checkpoint.ValidUntil:yyyy-MM-dd}.",
                    $"AUTHORITY_EXPIRING|{checkpoint.CheckpointKey}"));
            }
        }

        // Deduplicate against existing Open/Acknowledged findings by FingerprintSha256
        var existingOpenFingerprints = await context.ComplianceFindings
            .AsNoTracking()
            .Where(f => f.CompanyId == actor.CompanyId && f.Status != (byte)ComplianceFindingStatus.Resolved)
            .Select(f => f.FingerprintSha256)
            .ToArrayAsync(cancellationToken);

        var openFingerprintSet = new HashSet<string>(
            existingOpenFingerprints.Select(ToLowerHex),
            StringComparer.Ordinal);

        var existingCount = await context.ComplianceFindings
            .AsNoTracking()
            .CountAsync(f => f.CompanyId == actor.CompanyId, cancellationToken);

        var nextSequence = existingCount + 1;
        var newFindingsCreated = 0;
        var existingOpenMatched = 0;
        var dateStamp = scanUtc.ToString("yyyyMMdd", CultureInfo.InvariantCulture);

        foreach (var candidate in candidates)
        {
            var fingerprintBytes = ComputeSha256Bytes(
                string.Concat(
                    actor.CompanyId.ToString(CultureInfo.InvariantCulture),
                    "|",
                    ((byte)candidate.Category).ToString(CultureInfo.InvariantCulture),
                    "|",
                    candidate.FingerprintKey));
            var fingerprintHex = ToLowerHex(fingerprintBytes);

            if (!openFingerprintSet.Add(fingerprintHex))
            {
                existingOpenMatched++;
                continue;
            }

            var entity = new ComplianceFinding
            {
                CompanyId = actor.CompanyId,
                FindingCode = $"FND-{dateStamp}-{nextSequence:D5}",
                Category = (byte)candidate.Category,
                Severity = (byte)candidate.Severity,
                Status = (byte)ComplianceFindingStatus.Open,
                SubjectType = candidate.SubjectType,
                SubjectId = candidate.SubjectId,
                Title = Truncate(candidate.Title, 200),
                Details = Truncate(ComplianceRules.RedactSensitiveText(candidate.Details) ?? candidate.Details, 2000),
                FingerprintSha256 = fingerprintBytes,
                DetectedAtUtc = scanUtc,
                DetectedByUserId = actor.UserId
            };

            context.ComplianceFindings.Add(entity);
            nextSequence++;
            newFindingsCreated++;
        }

        if (newFindingsCreated > 0)
        {
            await context.SaveChangesAsync(cancellationToken);
        }

        var openFindings = await context.ComplianceFindings
            .AsNoTracking()
            .Where(f => f.CompanyId == actor.CompanyId && f.Status != (byte)ComplianceFindingStatus.Resolved)
            .OrderByDescending(f => f.Severity)
            .ThenByDescending(f => f.DetectedAtUtc)
            .ThenBy(f => f.Id)
            .ToArrayAsync(cancellationToken);

        var openSnapshots = openFindings.Select(MapFinding).ToArray();

        AddRedactedAuditEvent(
            context,
            actor,
            "COMPLIANCE_SCAN_EXECUTED",
            TargetTypeComplianceScan,
            entityId: null,
            reason: command.Notes,
            before: null,
            after: new
            {
                ScannedAtUtc = scanUtc,
                NewFindingsCreated = newFindingsCreated,
                ExistingOpenFindingsMatched = existingOpenMatched,
                TotalOpenFindings = openSnapshots.Length
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(new ComplianceScanSummarySnapshot(
            CompanyId: actor.CompanyId,
            ScannedAtUtc: scanUtc,
            NewFindingsCreated: newFindingsCreated,
            ExistingOpenFindingsMatched: existingOpenMatched,
            TotalOpenFindings: openSnapshots.Length,
            CriticalOpenCount: openSnapshots.Count(f => f.Severity == ComplianceFindingSeverity.Critical),
            HighOpenCount: openSnapshots.Count(f => f.Severity == ComplianceFindingSeverity.High),
            WarningOpenCount: openSnapshots.Count(f => f.Severity == ComplianceFindingSeverity.Warning),
            InfoOpenCount: openSnapshots.Count(f => f.Severity == ComplianceFindingSeverity.Info),
            Findings: openSnapshots));
    }

    public async Task<IReadOnlyList<ComplianceFindingSnapshot>> ListFindingsAsync(
        long companyId,
        ComplianceFindingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        await using var context = _contextFactory();
        var q = context.ComplianceFindings
            .AsNoTracking()
            .Where(f => f.CompanyId == companyId);

        if (query.Category.HasValue)
        {
            var categoryByte = (byte)query.Category.Value;
            q = q.Where(f => f.Category == categoryByte);
        }

        if (query.Severity.HasValue)
        {
            var severityByte = (byte)query.Severity.Value;
            q = q.Where(f => f.Severity == severityByte);
        }

        if (query.Status.HasValue)
        {
            var statusByte = (byte)query.Status.Value;
            q = q.Where(f => f.Status == statusByte);
        }

        var rows = await q
            .OrderByDescending(f => f.Severity)
            .ThenByDescending(f => f.DetectedAtUtc)
            .ThenBy(f => f.Id)
            .ToArrayAsync(cancellationToken);

        return rows.Select(MapFinding).ToArray();
    }

    public async Task<ComplianceResult<ComplianceFindingSnapshot>> AcknowledgeFindingAsync(
        ComplianceActor actor,
        long findingId,
        AcknowledgeComplianceFindingCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.ComplianceFindings
            .SingleOrDefaultAsync(
                f => f.CompanyId == actor.CompanyId && f.Id == findingId,
                cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<ComplianceFindingSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceFindingSnapshot>();
        }

        var currentStatus = (ComplianceFindingStatus)entity.Status;
        if (currentStatus == ComplianceFindingStatus.Resolved)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<ComplianceFindingSnapshot>(
                ComplianceIssueCodes.FindingAlreadyResolved,
                "Resolved compliance findings are immutable and cannot be acknowledged.");
        }

        if (currentStatus != ComplianceFindingStatus.Open)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<ComplianceFindingSnapshot>(
                ComplianceIssueCodes.InvalidStatusTransition,
                "Only open compliance findings can be acknowledged.");
        }

        var beforeState = new
        {
            entity.Id,
            entity.FindingCode,
            Status = currentStatus.ToString()
        };

        entity.Status = (byte)ComplianceFindingStatus.Acknowledged;
        entity.AcknowledgedByUserId = actor.UserId;
        entity.AcknowledgedAtUtc = actor.OccurredAtUtc.UtcDateTime;
        if (!string.IsNullOrWhiteSpace(command.Notes))
        {
            entity.ResolutionNotes = ComplianceRules.RedactSensitiveText(command.Notes);
        }

        AddRedactedAuditEvent(
            context,
            actor,
            "COMPLIANCE_FINDING_ACKNOWLEDGED",
            TargetTypeComplianceFinding,
            entity.Id,
            reason: command.Notes,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.FindingCode,
                Status = ComplianceFindingStatus.Acknowledged.ToString(),
                entity.AcknowledgedByUserId,
                entity.AcknowledgedAtUtc
            });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceFindingSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapFinding(entity));
    }

    public async Task<ComplianceResult<ComplianceFindingSnapshot>> ResolveFindingAsync(
        ComplianceActor actor,
        long findingId,
        ResolveComplianceFindingCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.ComplianceFindings
            .SingleOrDefaultAsync(
                f => f.CompanyId == actor.CompanyId && f.Id == findingId,
                cancellationToken);

        if (entity is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return NotFound<ComplianceFindingSnapshot>();
        }

        if (!entity.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceFindingSnapshot>();
        }

        var currentStatus = (ComplianceFindingStatus)entity.Status;
        if (currentStatus == ComplianceFindingStatus.Resolved)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<ComplianceFindingSnapshot>(
                ComplianceIssueCodes.FindingAlreadyResolved,
                "This compliance finding is already resolved.");
        }

        var beforeState = new
        {
            entity.Id,
            entity.FindingCode,
            Status = currentStatus.ToString()
        };

        var redactedNotes = ComplianceRules.RedactSensitiveText(command.ResolutionNotes) ?? command.ResolutionNotes.Trim();
        entity.Status = (byte)ComplianceFindingStatus.Resolved;
        entity.ResolutionNotes = Truncate(redactedNotes, 1000);
        entity.ResolvedByUserId = actor.UserId;
        entity.ResolvedAtUtc = actor.OccurredAtUtc.UtcDateTime;

        AddRedactedAuditEvent(
            context,
            actor,
            "COMPLIANCE_FINDING_RESOLVED",
            TargetTypeComplianceFinding,
            entity.Id,
            reason: redactedNotes,
            before: beforeState,
            after: new
            {
                entity.Id,
                entity.FindingCode,
                Status = ComplianceFindingStatus.Resolved.ToString(),
                entity.ResolvedByUserId,
                entity.ResolvedAtUtc
            });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return ConcurrencyConflict<ComplianceFindingSnapshot>();
        }

        await transaction.CommitAsync(cancellationToken);
        return Success(MapFinding(entity));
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

    public async Task<IReadOnlyList<AuditEvidencePackSummarySnapshot>> ListEvidencePacksAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var packs = await context.AuditEvidencePacks
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .OrderByDescending(p => p.GeneratedAtUtc)
            .ThenByDescending(p => p.Id)
            .ToArrayAsync(cancellationToken);

        return packs.Select(MapPackSummary).ToArray();
    }

    public async Task<AuditEvidencePackDetailSnapshot?> GetEvidencePackAsync(
        long companyId,
        long packId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var pack = await context.AuditEvidencePacks
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == packId,
                cancellationToken);

        return pack is null ? null : new AuditEvidencePackDetailSnapshot(MapPackSummary(pack), pack.ManifestJson);
    }

    public async Task<ComplianceResult<AuditEvidencePackDetailSnapshot>> GenerateEvidencePackAsync(
        ComplianceActor actor,
        GenerateAuditEvidencePackCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var fromUtc = NormalizeUtc(command.FromUtc);
        var toUtc = NormalizeUtc(command.ToUtc);
        var normalizedNotes = NormalizeOptional(command.Notes);

        var requestHashBytes = ComputeSha256Bytes(
            string.Concat(
                CommandTypeGenerateEvidencePack,
                "|",
                actor.CompanyId.ToString(CultureInfo.InvariantCulture),
                "|",
                command.CommandId.ToString("D"),
                "|",
                command.FiscalYearId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                "|",
                fromUtc.ToString("O", CultureInfo.InvariantCulture),
                "|",
                toUtc.ToString("O", CultureInfo.InvariantCulture),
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
            var replayError = ValidateIdempotentReplay<AuditEvidencePackDetailSnapshot>(
                existingCommand,
                CommandTypeGenerateEvidencePack,
                requestHashBytes);
            if (replayError is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                return replayError;
            }

            var existingPack = await context.AuditEvidencePacks
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    p => p.CompanyId == actor.CompanyId && p.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);

            await transaction.CommitAsync(cancellationToken);
            return existingPack is null
                ? NotFound<AuditEvidencePackDetailSnapshot>()
                : Success(new AuditEvidencePackDetailSnapshot(MapPackSummary(existingPack), existingPack.ManifestJson));
        }

        if (command.FiscalYearId.HasValue)
        {
            var fiscalYearExists = await context.FiscalYears
                .AsNoTracking()
                .AnyAsync(
                    fy => fy.CompanyId == actor.CompanyId && fy.Id == command.FiscalYearId.Value,
                    cancellationToken);
            if (!fiscalYearExists)
            {
                await transaction.RollbackAsync(cancellationToken);
                return ValidationFailed<AuditEvidencePackDetailSnapshot>(
                    ComplianceIssueCodes.InvalidFiscalYear,
                    $"FiscalYearId {command.FiscalYearId.Value} was not found in the authenticated company.");
            }
        }

        var auditEvents = await context.AuditEvents
            .AsNoTracking()
            .Where(e => e.CompanyId == actor.CompanyId &&
                        e.OccurredAtUtc >= fromUtc &&
                        e.OccurredAtUtc <= toUtc)
            .OrderBy(e => e.Id)
            .ToArrayAsync(cancellationToken);

        var seals = await context.AuditChainSeals
            .AsNoTracking()
            .Where(s => s.CompanyId == actor.CompanyId && s.SealedAtUtc <= toUtc)
            .OrderBy(s => s.SequenceNo)
            .ToArrayAsync(cancellationToken);

        var findings = await context.ComplianceFindings
            .AsNoTracking()
            .Where(f => f.CompanyId == actor.CompanyId && f.DetectedAtUtc <= toUtc)
            .OrderBy(f => f.Id)
            .ToArrayAsync(cancellationToken);

        var attestations = await context.ComplianceAttestations
            .AsNoTracking()
            .Where(a => a.CompanyId == actor.CompanyId && a.RecordedAtUtc <= toUtc)
            .OrderBy(a => a.Id)
            .ToArrayAsync(cancellationToken);

        var documentEvidence = await context.DocumentEvidenceVersions
            .AsNoTracking()
            .Where(v => v.CompanyId == actor.CompanyId &&
                        v.UploadedAtUtc >= fromUtc &&
                        v.UploadedAtUtc <= toUtc)
            .OrderBy(v => v.Id)
            .Select(v => new
            {
                v.Id,
                v.DocumentEvidenceId,
                v.VersionNumber,
                v.ContentType,
                v.ContentLengthBytes,
                v.ContentHashSha256,
                v.UploadedByUserId,
                v.UploadedAtUtc
            })
            .ToArrayAsync(cancellationToken);

        // PDPL-compliant aggregate-only payroll summary: NEVER query or emit PayrollEmployee or PayrollRunLine rows.
        var fromDate = DateOnly.FromDateTime(fromUtc);
        var toDate = DateOnly.FromDateTime(toUtc);
        var payrollRunAggregates = await context.PayrollRuns
            .AsNoTracking()
            .Where(r => r.CompanyId == actor.CompanyId &&
                        r.PayDate >= fromDate &&
                        r.PayDate <= toDate)
            .OrderBy(r => r.Id)
            .Select(r => new
            {
                r.Id,
                r.RunNo,
                Status = ((PayrollRunStatus)r.Status).ToString(),
                r.PayDate,
                r.CurrencyCode,
                r.EmployeeCount,
                r.TotalGrossSalary,
                r.TotalEmployeeSsc,
                r.TotalEmployerSsc,
                r.TotalIncomeTax,
                r.TotalOtherDeductions,
                r.TotalNetPay
            })
            .ToArrayAsync(cancellationToken);

        var redactedAuditEvents = auditEvents.Select(e => new
        {
            e.Id,
            e.UserId,
            e.EventType,
            e.EntityType,
            e.EntityId,
            e.DocumentNo,
            e.OccurredAtUtc,
            e.CorrelationId,
            Reason = ComplianceRules.RedactSensitiveText(e.Reason),
            BeforeJson = ComplianceRules.RedactSensitiveJson(e.BeforeJson),
            AfterJson = ComplianceRules.RedactSensitiveJson(e.AfterJson),
            PayloadHashHex = e.PayloadHash is { Length: > 0 } ? ToLowerHex(e.PayloadHash) : null
        }).ToArray();

        var manifestPayload = new
        {
            SchemaVersion = "1.0",
            CompanyId = actor.CompanyId,
            command.FiscalYearId,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            GeneratedByUserId = actor.UserId,
            GeneratedAtUtc = actor.OccurredAtUtc.UtcDateTime,
            Notes = ComplianceRules.RedactSensitiveText(normalizedNotes),
            AuditChainSeals = seals.Select(s => new
            {
                s.SequenceNo,
                s.FromAuditEventId,
                s.ToAuditEventId,
                s.EventCount,
                PreviousSealHashSha256Hex = ToLowerHex(s.PreviousSealHashSha256),
                ChainRootSha256Hex = ToLowerHex(s.ChainRootSha256),
                SealHashSha256Hex = ToLowerHex(s.SealHashSha256),
                s.SealedByUserId,
                s.SealedAtUtc
            }).ToArray(),
            AuditEvents = redactedAuditEvents,
            ComplianceFindings = findings.Select(f => new
            {
                f.FindingCode,
                Category = ((ComplianceFindingCategory)f.Category).ToString(),
                Severity = ((ComplianceFindingSeverity)f.Severity).ToString(),
                Status = ((ComplianceFindingStatus)f.Status).ToString(),
                f.SubjectType,
                f.SubjectId,
                f.Title,
                Details = ComplianceRules.RedactSensitiveText(f.Details),
                FingerprintSha256Hex = ToLowerHex(f.FingerprintSha256),
                f.DetectedAtUtc,
                f.ResolvedAtUtc
            }).ToArray(),
            ComplianceAttestations = attestations.Select(a => new
            {
                a.AttestationCode,
                a.CheckpointKey,
                a.AuthorityReference,
                a.AttestedBy,
                a.AttestedOn,
                a.ValidUntil,
                Status = ((ComplianceAttestationStatus)a.Status).ToString(),
                a.IsExternalProfessionalSignOff
            }).ToArray(),
            DocumentEvidenceVersions = documentEvidence,
            PayrollRunAggregates = payrollRunAggregates
        };

        var manifestJson = JsonSerializer.Serialize(manifestPayload, CanonicalJsonOptions);
        var manifestSha256 = ComplianceRules.ComputeManifestHashSha256(manifestJson);

        var existingPackCount = await context.AuditEvidencePacks
            .AsNoTracking()
            .CountAsync(p => p.CompanyId == actor.CompanyId, cancellationToken);
        var dateStamp = actor.OccurredAtUtc.UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        var packCode = $"EVP-{dateStamp}-{existingPackCount + 1:D5}";

        var pack = new AuditEvidencePack
        {
            CompanyId = actor.CompanyId,
            PackCode = packCode,
            FiscalYearId = command.FiscalYearId,
            FromUtc = fromUtc,
            ToUtc = toUtc,
            AuditEventCount = redactedAuditEvents.Length,
            SealCount = seals.Length,
            FindingCount = findings.Length,
            DocumentEvidenceCount = documentEvidence.Length,
            ManifestJson = manifestJson,
            ManifestSha256 = manifestSha256,
            GeneratedByUserId = actor.UserId,
            GeneratedAtUtc = actor.OccurredAtUtc.UtcDateTime,
            Notes = ComplianceRules.RedactSensitiveText(normalizedNotes),
            CommandId = command.CommandId
        };

        context.AuditEvidencePacks.Add(pack);
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (IsUniqueViolation(ex))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Conflict<AuditEvidencePackDetailSnapshot>(
                ComplianceIssueCodes.Conflict,
                "An audit evidence pack code or command conflict occurred.");
        }

        AddCommandExecution(
            context,
            actor.CompanyId,
            command.CommandId,
            CommandTypeGenerateEvidencePack,
            TargetTypeAuditEvidencePack,
            pack.Id,
            requestHashBytes,
            actor.UserId,
            actor.OccurredAtUtc);

        AddRedactedAuditEvent(
            context,
            actor,
            "AUDIT_EVIDENCE_PACK_GENERATED",
            TargetTypeAuditEvidencePack,
            pack.Id,
            reason: normalizedNotes,
            before: null,
            after: new
            {
                pack.Id,
                pack.PackCode,
                pack.FiscalYearId,
                pack.FromUtc,
                pack.ToUtc,
                pack.AuditEventCount,
                pack.SealCount,
                pack.FindingCount,
                pack.DocumentEvidenceCount,
                ManifestSha256Hex = ToLowerHex(pack.ManifestSha256)
            },
            payloadHash: pack.ManifestSha256);

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Success(new AuditEvidencePackDetailSnapshot(MapPackSummary(pack), pack.ManifestJson));
    }

    public async Task<AuditEvidencePackVerificationSnapshot?> VerifyEvidencePackAsync(
        long companyId,
        long packId,
        DateTime verifiedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var pack = await context.AuditEvidencePacks
            .AsNoTracking()
            .SingleOrDefaultAsync(
                p => p.CompanyId == companyId && p.Id == packId,
                cancellationToken);

        if (pack is null)
        {
            return null;
        }

        var isValid = ComplianceRules.VerifyManifestHash(pack.ManifestJson, pack.ManifestSha256);
        var computedHash = string.IsNullOrWhiteSpace(pack.ManifestJson)
            ? []
            : ComplianceRules.ComputeManifestHashSha256(pack.ManifestJson);

        return new AuditEvidencePackVerificationSnapshot(
            PackId: pack.Id,
            CompanyId: pack.CompanyId,
            PackCode: pack.PackCode,
            IsManifestHashValid: isValid,
            ExpectedManifestSha256Hex: ToLowerHex(pack.ManifestSha256),
            ComputedManifestSha256Hex: ToLowerHex(computedHash),
            VerifiedAtUtc: verifiedAtUtc,
            FailureReason: isValid ? null : "Stored manifest SHA-256 hash does not match the recomputed manifest digest.");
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

    private sealed record FindingCandidate(
        ComplianceFindingCategory Category,
        ComplianceFindingSeverity Severity,
        string SubjectType,
        long? SubjectId,
        string Title,
        string Details,
        string FingerprintKey);
}
