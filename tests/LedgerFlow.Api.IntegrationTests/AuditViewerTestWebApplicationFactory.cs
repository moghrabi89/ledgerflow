using LedgerFlow.Application.Audit;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class AuditViewerTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestAuditQueryStore AuditStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAuditQueryStore>();
            services.AddSingleton<IAuditQueryStore>(AuditStore);
        });
    }
}

public sealed class TestAuditQueryStore : IAuditQueryStore
{
    private readonly AuditEventSnapshot[] _events =
    [
        Event(40, 1, 13, "PERIOD_REOPENED", "AccountingPeriod", 20),
        Event(39, 1, 13, "PERIOD_LOCKED", "AccountingPeriod", 20),
        Event(38, 1, 11, "USER_CREATED", "User", 25),
        Event(37, 2, 14, "PERIOD_LOCKED", "AccountingPeriod", 99)
    ];

    public Task<AuditQueryPage> QueryAsync(
        long companyId,
        AuditQueryCriteria criteria,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        IEnumerable<AuditEventSnapshot> query =
            _events.Where(item => item.CompanyId == companyId);

        if (criteria.BeforeId is { } beforeId)
        {
            query = query.Where(item => item.Id < beforeId);
        }

        if (criteria.UserId is { } userId)
        {
            query = query.Where(item => item.UserId == userId);
        }

        if (!string.IsNullOrWhiteSpace(criteria.EventType))
        {
            query = query.Where(item =>
                string.Equals(item.EventType, criteria.EventType, StringComparison.Ordinal));
        }

        if (!string.IsNullOrWhiteSpace(criteria.EntityType))
        {
            query = query.Where(item =>
                string.Equals(item.EntityType, criteria.EntityType, StringComparison.Ordinal));
        }

        if (criteria.EntityId is { } entityId)
        {
            query = query.Where(item => item.EntityId == entityId);
        }

        var rows = query
            .OrderByDescending(item => item.Id)
            .Take(criteria.PageSize + 1)
            .ToArray();

        var hasMore = rows.Length > criteria.PageSize;
        var items = rows.Take(criteria.PageSize).ToArray();

        return Task.FromResult(new AuditQueryPage(
            items,
            hasMore && items.Length > 0 ? items[^1].Id : null));
    }

    private static AuditEventSnapshot Event(
        long id,
        long companyId,
        long userId,
        string eventType,
        string entityType,
        long entityId) =>
        new(
            id,
            companyId,
            userId,
            eventType,
            entityType,
            entityId,
            null,
            new DateTime(2026, 12, 7, 11, (int)(id % 60), 0, DateTimeKind.Utc),
            "TEST-PC",
            Guid.NewGuid(),
            "Test evidence",
            "{}",
            "{}");
}
