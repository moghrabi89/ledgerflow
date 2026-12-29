using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Documents;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Payroll;
using LedgerFlow.Domain.Privacy;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Documents;

public sealed class EfDocumentEvidenceGovernanceProvisioner(
    string? connectionString,
    DocumentEvidenceGovernanceOptions options)
    : IDocumentEvidenceGovernanceProvisioner
{
    private readonly string? _connectionString = connectionString;
    private readonly DocumentEvidenceGovernanceOptions _options =
        ValidateOptions(options);

    public async Task<DocumentEvidenceGovernanceProvisionResult> EnsureAsync(
        DocumentEvidenceActor actor,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var normalizedType = recordType.Trim();
        if (normalizedType is not "JournalEntry" and not "Voucher" and not "FixedAsset" and not "PayrollRun")
        {
            return Result(
                DocumentEvidenceGovernanceProvisionStatus.UnsupportedRecordType,
                "Automatic evidence-governance provisioning is not defined for this record type.");
        }

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var source = await ResolveSourceAsync(
            context,
            actor.CompanyId,
            normalizedType,
            recordId,
            cancellationToken);
        if (source is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result(
                DocumentEvidenceGovernanceProvisionStatus.SourceNotFound,
                "The linked accounting record does not exist.");
        }

        if (!source.IsDurable)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result(
                DocumentEvidenceGovernanceProvisionStatus.SourceNotEligible,
                "Supporting evidence is available only after the accounting record is posted or reversed so that evidence cannot outlive a discarded Draft.");
        }

        var existing = await context.PrivacyGovernedRecords
            .SingleOrDefaultAsync(
                record =>
                    record.CompanyId == actor.CompanyId &&
                    record.RecordType == normalizedType &&
                    record.RecordId == recordId,
                cancellationToken);

        if (existing is not null)
        {
            var existingPolicy = await context.PrivacyRetentionPolicies
                .SingleOrDefaultAsync(
                    policy =>
                        policy.CompanyId == actor.CompanyId &&
                        policy.Id == existing.RetentionPolicyId,
                    cancellationToken);

            if (!Enum.IsDefined((DataClassification)existing.Classification) ||
                existingPolicy is null ||
                !TryDefinition(existingPolicy, source.RecordDate, out var definition))
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result(
                    DocumentEvidenceGovernanceProvisionStatus.PolicyUnavailable,
                    "The linked governed record does not reference an active retention policy applicable to the accounting record date.");
            }

            if (existing.RecordDate != source.RecordDate)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result(
                    DocumentEvidenceGovernanceProvisionStatus.Conflict,
                    "The governed record date conflicts with the canonical accounting record date.");
            }

            var requiredClassification = RequiredClassification(
                definition,
                source.PartyLinked);
            var effectiveClassification = DataGovernanceRules.InheritClassification(
                (DataClassification)existing.Classification,
                requiredClassification);
            var policyRetentionUntil = DataGovernanceRules.ResolveRetentionUntil(
                source.RecordDate,
                definition);
            var effectiveRetentionUntil = existing.RetentionUntil >= policyRetentionUntil
                ? existing.RetentionUntil
                : policyRetentionUntil;

            if ((DataClassification)existing.Classification != effectiveClassification ||
                existing.RetentionUntil != effectiveRetentionUntil)
            {
                var before = new
                {
                    existing.Classification,
                    existing.RetentionPolicyId,
                    existing.RecordDate,
                    existing.RetentionUntil
                };

                existing.Classification = (byte)effectiveClassification;
                existing.RetentionUntil = effectiveRetentionUntil;
                existing.UpdatedByUserId = actor.UserId;
                existing.UpdatedAtUtc = actor.OccurredAtUtc;

                context.AuditEvents.Add(NewAudit(
                    actor,
                    "PRIVACY_GOVERNED_RECORD_EVIDENCE_POLICY_STRENGTHENED",
                    existing.Id,
                    before,
                    new
                    {
                        existing.RecordType,
                        existing.RecordId,
                        Classification = (byte)effectiveClassification,
                        existing.RetentionPolicyId,
                        existing.RecordDate,
                        existing.RetentionUntil
                    }));

                await context.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);
            return Success(existing, existingPolicy);
        }

        if (string.IsNullOrWhiteSpace(_options.RetentionPolicyKey))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result(
                DocumentEvidenceGovernanceProvisionStatus.PolicyUnavailable,
                "DocumentGovernance:RetentionPolicyKey is not configured.");
        }

        var policies = await context.PrivacyRetentionPolicies
            .Where(policy =>
                policy.CompanyId == actor.CompanyId &&
                policy.PolicyKey == _options.RetentionPolicyKey &&
                policy.IsActive &&
                source.RecordDate >= policy.EffectiveFrom &&
                (policy.EffectiveTo == null || source.RecordDate <= policy.EffectiveTo))
            .OrderByDescending(policy => policy.EffectiveFrom)
            .ToArrayAsync(cancellationToken);

        if (policies.Length != 1 ||
            !TryDefinition(policies[0], source.RecordDate, out var selectedDefinition))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result(
                DocumentEvidenceGovernanceProvisionStatus.PolicyUnavailable,
                policies.Length == 0
                    ? "No active configured evidence-retention policy applies to the accounting record date."
                    : "Multiple active configured evidence-retention policies overlap the accounting record date.");
        }

        var selectedPolicy = policies[0];
        var classification = RequiredClassification(
            selectedDefinition,
            source.PartyLinked);
        var governed = new PrivacyGovernedRecord
        {
            CompanyId = actor.CompanyId,
            RecordType = normalizedType,
            RecordId = recordId,
            Classification = (byte)classification,
            RetentionPolicyId = selectedPolicy.Id,
            RecordDate = source.RecordDate,
            RetentionUntil = DataGovernanceRules.ResolveRetentionUntil(
                source.RecordDate,
                selectedDefinition),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        context.PrivacyGovernedRecords.Add(governed);
        try
        {
            await context.SaveChangesAsync(cancellationToken);

            context.AuditEvents.Add(NewAudit(
                actor,
                "PRIVACY_GOVERNED_RECORD_PROVISIONED_FOR_EVIDENCE",
                governed.Id,
                null,
                new
                {
                    governed.RecordType,
                    governed.RecordId,
                    governed.Classification,
                    governed.RetentionPolicyId,
                    governed.RecordDate,
                    governed.RetentionUntil,
                    source.PartyLinked
                }));

            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return Success(governed, selectedPolicy);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            await transaction.RollbackAsync(cancellationToken);
            return await EnsureAsync(
                actor,
                normalizedType,
                recordId,
                cancellationToken);
        }
    }

    private static async Task<SourceRecord?> ResolveSourceAsync(
        LedgerFlowDbContext context,
        long companyId,
        string recordType,
        long recordId,
        CancellationToken cancellationToken)
    {
        if (recordType == "JournalEntry")
        {
            var journal = await context.JournalEntries
                .AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == recordId)
                .Select(row => new
                {
                    row.DocumentDate,
                    row.Status
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (journal is null)
            {
                return null;
            }

            var partyLinked = await context.JournalEntryLines
                .AsNoTracking()
                .AnyAsync(
                    line =>
                        line.CompanyId == companyId &&
                        line.JournalEntryId == recordId &&
                        line.PartyId != null,
                    cancellationToken);

            return new(
                journal.DocumentDate,
                (JournalStatus)journal.Status is JournalStatus.Posted or JournalStatus.Reversed,
                partyLinked);
        }

        if (recordType == "FixedAsset")
        {
            var asset = await context.FixedAssets
                .AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == recordId)
                .Select(row => new
                {
                    row.AcquisitionDate,
                    row.Status
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (asset is null)
            {
                return null;
            }

            return new(
                asset.AcquisitionDate,
                (FixedAssetStatus)asset.Status is not FixedAssetStatus.Draft,
                PartyLinked: false);
        }

        if (recordType == "PayrollRun")
        {
            var payrollRun = await context.PayrollRuns
                .AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Id == recordId)
                .Select(row => new
                {
                    row.PayDate,
                    row.Status
                })
                .SingleOrDefaultAsync(cancellationToken);
            if (payrollRun is null)
            {
                return null;
            }

            return new(
                payrollRun.PayDate,
                (PayrollRunStatus)payrollRun.Status is PayrollRunStatus.Posted or PayrollRunStatus.Reversed,
                PartyLinked: true);
        }

        var voucher = await context.Vouchers
            .AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Id == recordId)
            .Select(row => new
            {
                row.VoucherDate,
                row.Status,
                row.PrimaryPartyId,
                row.CounterpartyName
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (voucher is null)
        {
            return null;
        }

        var voucherPartyLinked =
            voucher.PrimaryPartyId is not null ||
            !string.IsNullOrWhiteSpace(voucher.CounterpartyName) ||
            await context.VoucherLines
                .AsNoTracking()
                .AnyAsync(
                    line =>
                        line.CompanyId == companyId &&
                        line.VoucherId == recordId &&
                        line.PartyId != null,
                    cancellationToken);

        return new(
            voucher.VoucherDate,
            (VoucherStatus)voucher.Status is VoucherStatus.Posted or VoucherStatus.Reversed,
            voucherPartyLinked);
    }

    private DataClassification RequiredClassification(
        RetentionPolicyDefinition definition,
        bool partyLinked)
    {
        var sourceClassification = partyLinked
            ? _options.PartyLinkedClassification
            : _options.BaselineClassification;
        return DataGovernanceRules.InheritClassification(
            definition.MinimumClassification,
            sourceClassification);
    }

    private static bool TryDefinition(
        PrivacyRetentionPolicy policy,
        DateOnly recordDate,
        out RetentionPolicyDefinition definition)
    {
        definition = new(
            policy.PolicyKey,
            (DataClassification)policy.MinimumClassification,
            policy.EffectiveFrom,
            policy.EffectiveTo,
            policy.RetentionDays);

        return policy.IsActive &&
               DataGovernanceRules.Validate(definition).Count == 0 &&
               DataGovernanceRules.IsPolicyApplicable(definition, recordDate);
    }

    private static DocumentEvidenceGovernanceOptions ValidateOptions(
        DocumentEvidenceGovernanceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (!Enum.IsDefined(options.BaselineClassification) ||
            !Enum.IsDefined(options.PartyLinkedClassification))
        {
            throw new ArgumentException(
                "Document evidence governance classifications are invalid.",
                nameof(options));
        }

        return options with
        {
            RetentionPolicyKey = options.RetentionPolicyKey?.Trim() ?? string.Empty
        };
    }

    private static AuditEvent NewAudit(
        DocumentEvidenceActor actor,
        string eventType,
        long entityId,
        object? before,
        object after) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = "PrivacyGovernedRecord",
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = before is null ? null : JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(after)
        };

    private static DocumentEvidenceGovernanceProvisionResult Success(
        PrivacyGovernedRecord record,
        PrivacyRetentionPolicy policy) =>
        new(
            DocumentEvidenceGovernanceProvisionStatus.Success,
            new LinkedRecordEvidencePolicy(
                record.Id,
                record.RecordType,
                record.RecordId,
                (DataClassification)record.Classification,
                policy.RetentionDays,
                record.RecordDate,
                record.RetentionUntil,
                record.RowVersion.ToArray()),
            []);

    private static DocumentEvidenceGovernanceProvisionResult Result(
        DocumentEvidenceGovernanceProvisionStatus status,
        string error) =>
        new(status, null, [error]);

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for document evidence governance.");
        }

        var dbOptions = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(dbOptions);
    }

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record SourceRecord(
        DateOnly RecordDate,
        bool IsDurable,
        bool PartyLinked);
}
