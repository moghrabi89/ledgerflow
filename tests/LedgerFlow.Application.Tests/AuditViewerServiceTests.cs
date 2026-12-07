using LedgerFlow.Application.Audit;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class AuditViewerServiceTests
{
    [Fact]
    public async Task QueryRequiresAuditViewPermissionBeforeStoreAccess()
    {
        var store = new RecordingAuditQueryStore();
        var service = new AuditViewerService(store);

        var result = await service.QueryAsync(
            Actor(),
            Criteria(),
            TestContext.Current.CancellationToken);

        Assert.Equal(AuditViewerStatus.Forbidden, result.Status);
        Assert.Equal(0, store.QueryCalls);
    }

    [Fact]
    public async Task QueryRejectsInvalidPagingAndTimeRange()
    {
        var store = new RecordingAuditQueryStore();
        var service = new AuditViewerService(store);

        var result = await service.QueryAsync(
            Actor(PermissionKeys.AuditView),
            Criteria(
                pageSize: 0,
                fromUtc: new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc),
                toUtc: new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc)),
            TestContext.Current.CancellationToken);

        Assert.Equal(AuditViewerStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Errors, error => error.Contains("PageSize", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Contains("FromUtc", StringComparison.Ordinal));
        Assert.Equal(0, store.QueryCalls);
    }

    [Fact]
    public async Task QueryNormalizesFiltersAndUsesActorCompanyScope()
    {
        var store = new RecordingAuditQueryStore();
        var service = new AuditViewerService(store);

        var result = await service.QueryAsync(
            Actor(PermissionKeys.AuditView),
            Criteria(eventType: " PERIOD_LOCKED ", entityType: " AccountingPeriod "),
            TestContext.Current.CancellationToken);

        Assert.Equal(AuditViewerStatus.Success, result.Status);
        Assert.Equal(1, store.QueryCalls);
        Assert.Equal(41, store.LastCompanyId);
        Assert.Equal("PERIOD_LOCKED", store.LastCriteria?.EventType);
        Assert.Equal("AccountingPeriod", store.LastCriteria?.EntityType);
        Assert.NotNull(result.Page);
        Assert.Single(result.Page.Items);
    }

    private static AuditViewerActor Actor(params string[] permissions) =>
        new(
            41,
            permissions.ToHashSet(StringComparer.Ordinal));

    private static AuditQueryCriteria Criteria(
        int pageSize = 100,
        DateTime? fromUtc = null,
        DateTime? toUtc = null,
        string? eventType = null,
        string? entityType = null) =>
        new(
            null,
            fromUtc,
            toUtc,
            null,
            eventType,
            entityType,
            null,
            pageSize);

    private sealed class RecordingAuditQueryStore : IAuditQueryStore
    {
        public int QueryCalls { get; private set; }

        public long? LastCompanyId { get; private set; }

        public AuditQueryCriteria? LastCriteria { get; private set; }

        public Task<AuditQueryPage> QueryAsync(
            long companyId,
            AuditQueryCriteria criteria,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            QueryCalls++;
            LastCompanyId = companyId;
            LastCriteria = criteria;

            IReadOnlyList<AuditEventSnapshot> items =
            [
                new(
                    10,
                    companyId,
                    3,
                    "PERIOD_LOCKED",
                    "AccountingPeriod",
                    9,
                    null,
                    new DateTime(2026, 12, 7, 11, 0, 0, DateTimeKind.Utc),
                    null,
                    Guid.Parse("1c69b47d-f21c-46ca-a9be-c42771c20877"),
                    "Month close",
                    "{}",
                    "{}")
            ];

            return Task.FromResult(new AuditQueryPage(items, null));
        }
    }
}
