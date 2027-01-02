using System.Data;
using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.Compliance;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.EInvoicing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Compliance;

public sealed partial class EfAuditComplianceStore
{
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
            .OrderByDescending(j => j.Id)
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
            .OrderByDescending(x => x.Id)
            .ThenByDescending(x => x.Sequence)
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
            .OrderByDescending(e => e.Id)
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
    private sealed record FindingCandidate(
        ComplianceFindingCategory Category,
        ComplianceFindingSeverity Severity,
        string SubjectType,
        long? SubjectId,
        string Title,
        string Details,
        string FingerprintKey);
}
