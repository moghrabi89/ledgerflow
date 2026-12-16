using LedgerFlow.Application.Audit;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Audit;

public sealed class EfAuditQueryStore(string? connectionString) : IAuditQueryStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<AuditQueryPage> QueryAsync(
        long companyId,
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(criteria);

        await using var context = CreateContext();

        IQueryable<AuditEvent> query = context.AuditEvents
            .AsNoTracking()
            .Where(entry => entry.CompanyId == companyId);

        if (criteria.BeforeId is { } beforeId)
        {
            query = query.Where(entry => entry.Id < beforeId);
        }

        if (criteria.FromUtc is { } fromUtc)
        {
            query = query.Where(entry => entry.OccurredAtUtc >= fromUtc);
        }

        if (criteria.ToUtc is { } toUtc)
        {
            query = query.Where(entry => entry.OccurredAtUtc <= toUtc);
        }

        if (criteria.UserId is { } userId)
        {
            query = query.Where(entry => entry.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(criteria.EventType))
        {
            query = query.Where(entry => entry.EventType == criteria.EventType);
        }

        if (!string.IsNullOrWhiteSpace(criteria.EntityType))
        {
            query = query.Where(entry => entry.EntityType == criteria.EntityType);
        }

        if (criteria.EntityId is { } entityId)
        {
            query = query.Where(entry => entry.EntityId == entityId);
        }

        var rows = await query
            .OrderByDescending(entry => entry.Id)
            .Take(criteria.PageSize + 1)
            .ToArrayAsync(cancellationToken);

        var hasMore = rows.Length > criteria.PageSize;
        var visible = rows
            .Take(criteria.PageSize)
            .Select(ToSnapshot)
            .ToArray();

        return new AuditQueryPage(
            visible,
            hasMore && visible.Length > 0
                ? visible[^1].Id
                : null);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for audit viewing.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static AuditEventSnapshot ToSnapshot(AuditEvent entry) =>
        new(
            entry.Id,
            entry.CompanyId,
            entry.UserId,
            entry.EventType,
            entry.EntityType,
            entry.EntityId,
            entry.DocumentNo,
            entry.OccurredAtUtc,
            entry.ClientMachine,
            entry.CorrelationId,
            entry.Reason,
            entry.BeforeJson,
            entry.AfterJson);
}
