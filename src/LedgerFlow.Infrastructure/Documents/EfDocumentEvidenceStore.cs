using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Documents;
using LedgerFlow.Domain.Documents;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Documents;

public sealed class EfDocumentEvidenceStore(string? connectionString)
    : IDocumentEvidenceStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<LinkedRecordEvidencePolicy?> ResolveLinkedRecordPolicyAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var row = await (
                from record in context.PrivacyGovernedRecords.AsNoTracking()
                join policy in context.PrivacyRetentionPolicies.AsNoTracking()
                    on new { record.CompanyId, Id = record.RetentionPolicyId }
                    equals new { policy.CompanyId, policy.Id }
                where record.CompanyId == companyId &&
                      record.RecordType == recordType &&
                      record.RecordId == recordId &&
                      policy.IsActive
                select new
                {
                    record.Id,
                    record.RecordType,
                    record.RecordId,
                    record.Classification,
                    policy.RetentionDays,
                    record.RecordDate,
                    record.RetentionUntil,
                    record.RowVersion
                })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : new LinkedRecordEvidencePolicy(
                row.Id,
                row.RecordType,
                row.RecordId,
                (DataClassification)row.Classification,
                row.RetentionDays,
                row.RecordDate,
                row.RetentionUntil,
                row.RowVersion.ToArray());
    }

    public async Task<IReadOnlyList<DocumentEvidenceSnapshot>> ListAsync(
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var rows = await (
                from evidence in context.DocumentEvidences.AsNoTracking()
                join record in context.PrivacyGovernedRecords.AsNoTracking()
                    on new { evidence.CompanyId, Id = evidence.PrivacyGovernedRecordId }
                    equals new { record.CompanyId, record.Id }
                join version in context.DocumentEvidenceVersions.AsNoTracking()
                    on new
                    {
                        evidence.CompanyId,
                        DocumentEvidenceId = evidence.Id,
                        VersionNumber = evidence.CurrentVersionNumber
                    }
                    equals new
                    {
                        version.CompanyId,
                        version.DocumentEvidenceId,
                        version.VersionNumber
                    }
                where evidence.CompanyId == companyId &&
                      record.RecordType == recordType &&
                      record.RecordId == recordId &&
                      evidence.DeletionRequestedAtUtc == null &&
                      evidence.DeletedAtUtc == null
                orderby evidence.CreatedAtUtc descending, evidence.Id descending
                select new { evidence, record, version })
            .ToArrayAsync(cancellationToken);

        return rows
            .Select(row => ToSnapshot(row.evidence, row.record, row.version))
            .ToArray();
    }

    public async Task<DocumentEvidenceSnapshot?> GetAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var row = await (
                from evidence in context.DocumentEvidences.AsNoTracking()
                join record in context.PrivacyGovernedRecords.AsNoTracking()
                    on new { evidence.CompanyId, Id = evidence.PrivacyGovernedRecordId }
                    equals new { record.CompanyId, record.Id }
                join version in context.DocumentEvidenceVersions.AsNoTracking()
                    on new
                    {
                        evidence.CompanyId,
                        DocumentEvidenceId = evidence.Id,
                        VersionNumber = evidence.CurrentVersionNumber
                    }
                    equals new
                    {
                        version.CompanyId,
                        version.DocumentEvidenceId,
                        version.VersionNumber
                    }
                where evidence.CompanyId == companyId &&
                      evidence.Id == documentEvidenceId &&
                      evidence.DeletionRequestedAtUtc == null &&
                      evidence.DeletedAtUtc == null
                select new { evidence, record, version })
            .SingleOrDefaultAsync(cancellationToken);

        return row is null
            ? null
            : ToSnapshot(row.evidence, row.record, row.version);
    }

    public async Task<IReadOnlyList<DocumentEvidenceVersionSnapshot>> ListVersionsAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var exists = await context.DocumentEvidences
            .AsNoTracking()
            .AnyAsync(
                evidence =>
                    evidence.CompanyId == companyId &&
                    evidence.Id == documentEvidenceId &&
                    evidence.DeletionRequestedAtUtc == null &&
                    evidence.DeletedAtUtc == null,
                cancellationToken);
        if (!exists)
        {
            return [];
        }

        var rows = await context.DocumentEvidenceVersions
            .AsNoTracking()
            .Where(version =>
                version.CompanyId == companyId &&
                version.DocumentEvidenceId == documentEvidenceId)
            .OrderBy(version => version.VersionNumber)
            .ToArrayAsync(cancellationToken);

        return rows.Select(ToVersionSnapshot).ToArray();
    }

    public async Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> CreateAsync(
        DocumentEvidenceActor actor,
        CreateDocumentEvidencePersistenceCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var parent = await context.PrivacyGovernedRecords
            .SingleOrDefaultAsync(
                record =>
                    record.CompanyId == actor.CompanyId &&
                    record.Id == command.PrivacyGovernedRecordId &&
                    record.RecordType == command.RecordType &&
                    record.RecordId == command.RecordId,
                cancellationToken);

        if (parent is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.InvalidReference, null);
        }

        if (!parent.RowVersion.SequenceEqual(command.ExpectedRecordRowVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.ConcurrencyConflict, null);
        }

        if ((DataClassification)parent.Classification > command.Classification ||
            parent.RetentionUntil > command.RetentionUntil)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.Conflict, null);
        }

        var evidence = new DocumentEvidence
        {
            CompanyId = actor.CompanyId,
            PrivacyGovernedRecordId = parent.Id,
            DocumentType = command.DocumentType,
            Classification = (byte)command.Classification,
            RetentionUntil = command.RetentionUntil,
            CurrentVersionNumber = 1,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.DocumentEvidences.Add(evidence);

        DocumentEvidenceVersion version;
        try
        {
            await context.SaveChangesAsync(cancellationToken);

            version = new DocumentEvidenceVersion
            {
                CompanyId = actor.CompanyId,
                DocumentEvidenceId = evidence.Id,
                VersionNumber = 1,
                FileName = command.FileName,
                ContentType = command.ContentType,
                ContentLengthBytes = command.ContentLengthBytes,
                ContentHashSha256 = command.ContentHashSha256,
                StorageKey = command.StorageKey,
                MalwareScanStatus = (byte)DocumentMalwareScanVerdict.Clean,
                MalwareScanEngine = command.MalwareScanEngine,
                MalwareScanSignatureVersion = command.MalwareScanSignatureVersion,
                MalwareScannedAtUtc = command.MalwareScannedAtUtc,
                UploadedByUserId = actor.UserId,
                UploadedAtUtc = actor.OccurredAtUtc
            };
            context.DocumentEvidenceVersions.Add(version);
            context.AuditEvents.Add(NewAudit(
                actor,
                "DOCUMENT_EVIDENCE_UPLOADED",
                evidence.Id,
                null,
                new
                {
                    parent.RecordType,
                    parent.RecordId,
                    evidence.DocumentType,
                    VersionNumber = 1,
                    command.ContentHashSha256,
                    Classification = (byte)command.Classification,
                    command.RetentionUntil,
                    command.MalwareScanEngine
                }));

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.Conflict, null);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.InvalidReference, null);
        }

        return new(
            DocumentEvidenceStoreStatus.Success,
            ToSnapshot(evidence, parent, version));
    }

    public async Task<DocumentEvidenceStoreResult<DocumentEvidenceSnapshot>> AddVersionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        AddDocumentEvidenceVersionPersistenceCommand command,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var evidence = await context.DocumentEvidences
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == actor.CompanyId &&
                    row.Id == documentEvidenceId &&
                    row.DeletionRequestedAtUtc == null &&
                    row.DeletedAtUtc == null,
                cancellationToken);
        if (evidence is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.NotFound, null);
        }

        var record = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .SingleAsync(
                row =>
                    row.CompanyId == actor.CompanyId &&
                    row.Id == evidence.PrivacyGovernedRecordId,
                cancellationToken);

        if ((DataClassification)record.Classification >
                (DataClassification)evidence.Classification ||
            record.RetentionUntil > evidence.RetentionUntil)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.Conflict, null);
        }

        var priorVersionNumber = evidence.CurrentVersionNumber;
        var nextVersion = checked(priorVersionNumber + 1);
        if (!DocumentEvidenceRules.IsValidNextVersion(
                priorVersionNumber,
                nextVersion))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.Conflict, null);
        }

        var version = new DocumentEvidenceVersion
        {
            CompanyId = actor.CompanyId,
            DocumentEvidenceId = evidence.Id,
            VersionNumber = nextVersion,
            FileName = command.FileName,
            ContentType = command.ContentType,
            ContentLengthBytes = command.ContentLengthBytes,
            ContentHashSha256 = command.ContentHashSha256,
            StorageKey = command.StorageKey,
            MalwareScanStatus = (byte)DocumentMalwareScanVerdict.Clean,
            MalwareScanEngine = command.MalwareScanEngine,
            MalwareScanSignatureVersion = command.MalwareScanSignatureVersion,
            MalwareScannedAtUtc = command.MalwareScannedAtUtc,
            UploadedByUserId = actor.UserId,
            UploadedAtUtc = actor.OccurredAtUtc
        };

        evidence.CurrentVersionNumber = nextVersion;
        context.DocumentEvidenceVersions.Add(version);
        context.AuditEvents.Add(NewAudit(
            actor,
            "DOCUMENT_EVIDENCE_VERSION_ADDED",
            evidence.Id,
            new { CurrentVersionNumber = priorVersionNumber },
            new
            {
                CurrentVersionNumber = nextVersion,
                command.ContentHashSha256,
                command.MalwareScanEngine
            }));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.ConcurrencyConflict, null);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.Conflict, null);
        }
        catch (DbUpdateException)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.InvalidReference, null);
        }

        return new(
            DocumentEvidenceStoreStatus.Success,
            ToSnapshot(evidence, record, version));
    }

    public async Task<DocumentEvidenceBinaryDescriptor?> GetBinaryDescriptorAsync(
        long companyId,
        long documentEvidenceId,
        int? versionNumber,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var evidence = await context.DocumentEvidences
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == companyId &&
                    row.Id == documentEvidenceId &&
                    row.DeletionRequestedAtUtc == null &&
                    row.DeletedAtUtc == null,
                cancellationToken);
        if (evidence is null)
        {
            return null;
        }

        var record = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .SingleAsync(
                row =>
                    row.CompanyId == companyId &&
                    row.Id == evidence.PrivacyGovernedRecordId,
                cancellationToken);

        var targetVersion = versionNumber ?? evidence.CurrentVersionNumber;
        var version = await context.DocumentEvidenceVersions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == companyId &&
                    row.DocumentEvidenceId == documentEvidenceId &&
                    row.VersionNumber == targetVersion,
                cancellationToken);
        if (version is null)
        {
            return null;
        }

        return new(
            evidence.Id,
            version.VersionNumber,
            DataGovernanceRules.InheritClassification(
                (DataClassification)record.Classification,
                (DataClassification)evidence.Classification),
            version.FileName,
            version.ContentType,
            version.ContentLengthBytes,
            version.ContentHashSha256,
            version.StorageKey,
            version.MalwareScanEngine,
            version.MalwareScanSignatureVersion,
            version.MalwareScannedAtUtc);
    }

    public async Task<DocumentEvidenceDeletionCandidate?> GetDeletionCandidateAsync(
        long companyId,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var row = await (
                from evidence in context.DocumentEvidences.AsNoTracking()
                join record in context.PrivacyGovernedRecords.AsNoTracking()
                    on new { evidence.CompanyId, Id = evidence.PrivacyGovernedRecordId }
                    equals new { record.CompanyId, record.Id }
                where evidence.CompanyId == companyId &&
                      evidence.Id == documentEvidenceId &&
                      evidence.DeletedAtUtc == null
                select new { evidence, record })
            .SingleOrDefaultAsync(cancellationToken);

        if (row is null)
        {
            return null;
        }

        return new(
            row.evidence.Id,
            DataGovernanceRules.InheritClassification(
                (DataClassification)row.record.Classification,
                (DataClassification)row.evidence.Classification),
            row.evidence.DeletionRequestedAtUtc is not null,
            row.evidence.RowVersion.ToArray());
    }

    public async Task<DocumentEvidenceStoreResult<DocumentEvidenceDeletionPlan>> BeginDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var evidence = await context.DocumentEvidences
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == actor.CompanyId &&
                    row.Id == documentEvidenceId &&
                    row.DeletedAtUtc == null,
                cancellationToken);
        if (evidence is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.NotFound, null);
        }

        var record = await context.PrivacyGovernedRecords
            .AsNoTracking()
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == actor.CompanyId &&
                    row.Id == evidence.PrivacyGovernedRecordId,
                cancellationToken);
        if (record is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.InvalidReference, null);
        }

        var legalHoldActive = await context.PrivacyLegalHolds
            .AsNoTracking()
            .AnyAsync(
                hold =>
                    hold.CompanyId == actor.CompanyId &&
                    hold.PrivacyGovernedRecordId == evidence.PrivacyGovernedRecordId &&
                    hold.PlacedAtUtc <= actor.OccurredAtUtc &&
                    (hold.ReleasedAtUtc == null ||
                     hold.ReleasedAtUtc > actor.OccurredAtUtc),
                cancellationToken);

        var retentionUntil = record.RetentionUntil > evidence.RetentionUntil
            ? record.RetentionUntil
            : evidence.RetentionUntil;
        var decision = DocumentEvidenceRules.ResolveDeletion(
            retentionUntil,
            legalHoldActive,
            DateOnly.FromDateTime(actor.OccurredAtUtc));

        if (decision == DocumentDeletionDecision.BlockedByLegalHold)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.BlockedByLegalHold, null);
        }

        if (decision == DocumentDeletionDecision.BlockedByRetention)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new(DocumentEvidenceStoreStatus.BlockedByRetention, null);
        }

        if (evidence.DeletionRequestedAtUtc is null)
        {
            if (!evidence.RowVersion.SequenceEqual(expectedRowVersion))
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(DocumentEvidenceStoreStatus.ConcurrencyConflict, null);
            }

            context.Entry(evidence)
                .Property(row => row.RowVersion)
                .OriginalValue = expectedRowVersion;

            evidence.DeletionRequestedAtUtc = actor.OccurredAtUtc;
            evidence.DeletionRequestedByUserId = actor.UserId;
            evidence.DeletionReason = reason;

            context.AuditEvents.Add(NewAudit(
                actor,
                "DOCUMENT_EVIDENCE_DELETION_AUTHORIZED",
                evidence.Id,
                new { State = "Active", retentionUntil },
                new { State = "DeletionPending", retentionUntil },
                reason));

            try
            {
                await context.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                await transaction.RollbackAsync(cancellationToken);
                return new(DocumentEvidenceStoreStatus.ConcurrencyConflict, null);
            }
        }

        var storageKeys = await context.DocumentEvidenceVersions
            .AsNoTracking()
            .Where(version =>
                version.CompanyId == actor.CompanyId &&
                version.DocumentEvidenceId == evidence.Id)
            .OrderBy(version => version.VersionNumber)
            .Select(version => version.StorageKey)
            .ToArrayAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return new(
            DocumentEvidenceStoreStatus.Success,
            new DocumentEvidenceDeletionPlan(
                evidence.Id,
                storageKeys));
    }

    public async Task<DocumentEvidenceStoreStatus> CompleteDeletionAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var evidence = await context.DocumentEvidences
            .SingleOrDefaultAsync(
                row =>
                    row.CompanyId == actor.CompanyId &&
                    row.Id == documentEvidenceId &&
                    row.DeletionRequestedAtUtc != null &&
                    row.DeletedAtUtc == null,
                cancellationToken);
        if (evidence is null)
        {
            return DocumentEvidenceStoreStatus.NotFound;
        }

        var before = new
        {
            State = "DeletionPending",
            evidence.DeletionRequestedAtUtc,
            evidence.DeletionRequestedByUserId
        };

        evidence.DeletedAtUtc = actor.OccurredAtUtc;
        context.AuditEvents.Add(NewAudit(
            actor,
            "DOCUMENT_EVIDENCE_DELETED",
            evidence.Id,
            before,
            new
            {
                State = "Deleted",
                evidence.DeletedAtUtc
            },
            evidence.DeletionReason));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            return DocumentEvidenceStoreStatus.Success;
        }
        catch (DbUpdateConcurrencyException)
        {
            return DocumentEvidenceStoreStatus.ConcurrencyConflict;
        }
    }

    public async Task RecordRestrictedAccessAsync(
        DocumentEvidenceActor actor,
        long documentEvidenceId,
        DocumentEvidenceRestrictedAccessKind kind,
        int? versionNumber,
        string? contentHashSha256,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var exists = await context.DocumentEvidences
            .AsNoTracking()
            .AnyAsync(
                evidence =>
                    evidence.CompanyId == actor.CompanyId &&
                    evidence.Id == documentEvidenceId &&
                    evidence.DeletionRequestedAtUtc == null &&
                    evidence.DeletedAtUtc == null,
                cancellationToken);
        if (!exists)
        {
            return;
        }

        var eventType = kind switch
        {
            DocumentEvidenceRestrictedAccessKind.MetadataView =>
                "DOCUMENT_EVIDENCE_RESTRICTED_VIEWED",
            DocumentEvidenceRestrictedAccessKind.Download =>
                "DOCUMENT_EVIDENCE_RESTRICTED_DOWNLOADED",
            _ => throw new ArgumentOutOfRangeException(nameof(kind))
        };

        context.AuditEvents.Add(NewAudit(
            actor,
            eventType,
            documentEvidenceId,
            null,
            new
            {
                VersionNumber = versionNumber,
                ContentHashSha256 = contentHashSha256
            }));

        await context.SaveChangesAsync(cancellationToken);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for document evidence.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }

    private static AuditEvent NewAudit(
        DocumentEvidenceActor actor,
        string eventType,
        long documentEvidenceId,
        object? before,
        object after,
        string? reason = null) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = "DocumentEvidence",
            EntityId = documentEvidenceId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            Reason = reason,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static DocumentEvidenceSnapshot ToSnapshot(
        DocumentEvidence evidence,
        PrivacyGovernedRecord record,
        DocumentEvidenceVersion version) =>
        new(
            evidence.Id,
            evidence.PrivacyGovernedRecordId,
            record.RecordType,
            record.RecordId,
            evidence.DocumentType,
            DataGovernanceRules.InheritClassification(
                (DataClassification)record.Classification,
                (DataClassification)evidence.Classification),
            record.RetentionUntil > evidence.RetentionUntil
                ? record.RetentionUntil
                : evidence.RetentionUntil,
            evidence.CurrentVersionNumber,
            ToVersionSnapshot(version),
            evidence.RowVersion.ToArray());

    private static DocumentEvidenceVersionSnapshot ToVersionSnapshot(
        DocumentEvidenceVersion version) =>
        new(
            version.Id,
            version.VersionNumber,
            version.FileName,
            version.ContentType,
            version.ContentLengthBytes,
            version.ContentHashSha256,
            version.MalwareScanEngine,
            version.MalwareScanSignatureVersion,
            version.MalwareScannedAtUtc,
            version.UploadedAtUtc);

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
