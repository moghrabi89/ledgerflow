using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Printing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Printing;

public sealed class EfOutputDeliveryAuditStore(string? connectionString)
    : IOutputDeliveryAuditStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<bool> HasPriorPrintAsync(
        long companyId,
        string entityType,
        long entityId,
        CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityType);

        await using var context = CreateContext();
        return await context.AuditEvents
            .AsNoTracking()
            .AnyAsync(
                entry =>
                    entry.CompanyId == companyId &&
                    entry.EntityType == entityType &&
                    entry.EntityId == entityId &&
                    (entry.EventType == OutputDeliveryAuditEventTypes.PrintSubmitted ||
                     entry.EventType == OutputDeliveryAuditEventTypes.ReprintSubmitted),
                cancellationToken);
    }

    public async Task<OutputDeliveryAuditStoreResult> RecordAsync(
        OutputDeliveryAuditWrite write,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(write);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var canonical = Canonical(write);
        var payloadHash = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));

        var existing = await context.AuditEvents
            .AsNoTracking()
            .Where(entry =>
                entry.CompanyId == write.CompanyId &&
                entry.CorrelationId == write.DeliveryId)
            .OrderBy(entry => entry.Id)
            .Take(2)
            .ToArrayAsync(cancellationToken);

        if (existing.Length > 0)
        {
            if (existing.Length != 1 ||
                !Matches(existing[0], write, payloadHash))
            {
                return new OutputDeliveryAuditStoreResult(
                    OutputDeliveryAuditStoreStatus.DeliveryIdConflict,
                    null);
            }

            return new OutputDeliveryAuditStoreResult(
                OutputDeliveryAuditStoreStatus.Success,
                ToSnapshot(existing[0], write.TraceIdentity));
        }

        var isReprint = write.Kind == OutputDeliveryKind.Print &&
            await context.AuditEvents
                .AsNoTracking()
                .AnyAsync(
                    entry =>
                        entry.CompanyId == write.CompanyId &&
                        entry.EntityType == write.EntityType &&
                        entry.EntityId == write.EntityId &&
                        (entry.EventType == OutputDeliveryAuditEventTypes.PrintSubmitted ||
                         entry.EventType == OutputDeliveryAuditEventTypes.ReprintSubmitted),
                    cancellationToken);

        var eventType = write.Kind switch
        {
            OutputDeliveryKind.Print when isReprint =>
                OutputDeliveryAuditEventTypes.ReprintSubmitted,
            OutputDeliveryKind.Print =>
                OutputDeliveryAuditEventTypes.PrintSubmitted,
            OutputDeliveryKind.PdfExport =>
                OutputDeliveryAuditEventTypes.PdfExported,
            _ => throw new ArgumentOutOfRangeException(
                nameof(write),
                write.Kind,
                "Unsupported output delivery kind.")
        };

        var afterJson = JsonSerializer.Serialize(
            new OutputDeliveryAuditPayload(
                write.Kind.ToString(),
                write.TraceIdentity,
                write.ApplicationVersion,
                write.ArtifactSha256,
                isReprint));

        var auditEvent = new AuditEvent
        {
            CompanyId = write.CompanyId,
            UserId = write.UserId,
            EventType = eventType,
            EntityType = write.EntityType,
            EntityId = write.EntityId,
            DocumentNo = write.DocumentNo,
            OccurredAtUtc = write.OccurredAtUtc,
            ClientMachine = write.ClientMachine,
            CorrelationId = write.DeliveryId,
            Reason = write.Kind == OutputDeliveryKind.Print
                ? "Printer spool submission confirmed by the Desktop output workflow."
                : "PDF export completion confirmed by the Desktop output workflow.",
            AfterJson = afterJson,
            PayloadHash = payloadHash
        };

        context.AuditEvents.Add(auditEvent);
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new OutputDeliveryAuditStoreResult(
            OutputDeliveryAuditStoreStatus.Success,
            new OutputDeliveryAuditSnapshot(
                auditEvent.Id,
                eventType,
                isReprint,
                write.DeliveryId,
                write.EntityType,
                write.EntityId,
                write.DocumentNo,
                write.OccurredAtUtc,
                write.TraceIdentity));
    }

    private static bool Matches(
        AuditEvent existing,
        OutputDeliveryAuditWrite write,
        byte[] payloadHash) =>
        existing.EntityType == write.EntityType &&
        existing.EntityId == write.EntityId &&
        string.Equals(existing.DocumentNo, write.DocumentNo, StringComparison.Ordinal) &&
        existing.PayloadHash is not null &&
        existing.PayloadHash.SequenceEqual(payloadHash) &&
        existing.EventType is
            OutputDeliveryAuditEventTypes.PrintSubmitted or
            OutputDeliveryAuditEventTypes.ReprintSubmitted or
            OutputDeliveryAuditEventTypes.PdfExported;

    private static OutputDeliveryAuditSnapshot ToSnapshot(
        AuditEvent auditEvent,
        string traceIdentity) =>
        new(
            auditEvent.Id,
            auditEvent.EventType,
            string.Equals(
                auditEvent.EventType,
                OutputDeliveryAuditEventTypes.ReprintSubmitted,
                StringComparison.Ordinal),
            auditEvent.CorrelationId,
            auditEvent.EntityType,
            auditEvent.EntityId
                ?? throw new InvalidOperationException(
                    "Output-delivery audit event is missing EntityId."),
            auditEvent.DocumentNo
                ?? throw new InvalidOperationException(
                    "Output-delivery audit event is missing DocumentNo."),
            auditEvent.OccurredAtUtc,
            traceIdentity);

    private static string Canonical(OutputDeliveryAuditWrite write) =>
        JsonSerializer.Serialize(
            new CanonicalOutputDeliveryAudit(
                write.CompanyId,
                write.UserId,
                write.EntityType,
                write.EntityId,
                write.DocumentNo,
                write.Kind.ToString(),
                write.TraceIdentity,
                write.ApplicationVersion,
                write.ArtifactSha256,
                write.ClientMachine));

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for output audit.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private sealed record CanonicalOutputDeliveryAudit(
        long CompanyId,
        long UserId,
        string EntityType,
        long EntityId,
        string DocumentNo,
        string OutputKind,
        string TraceIdentity,
        string ApplicationVersion,
        string? ArtifactSha256,
        string? ClientMachine);

    private sealed record OutputDeliveryAuditPayload(
        string OutputKind,
        string TraceIdentity,
        string ApplicationVersion,
        string? ArtifactSha256,
        bool IsReprint);
}
