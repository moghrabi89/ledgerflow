using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Tests;

public sealed class PrivacyIncidentServiceTests
{
    [Fact]
    public async Task CreateRequiresGovernanceManagePermission()
    {
        var store = new RecordingIncidentStore();
        var service = new PrivacyIncidentService(store);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PrivacyGovernanceView),
            new("INC-001", "Incident", Utc(17)),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.CreateCalls);
    }

    [Fact]
    public async Task SeriousIncidentCannotCloseBeforeNotifications()
    {
        var store = new RecordingIncidentStore
        {
            Current = Snapshot(
                PrivacyIncidentStatus.Assessed,
                true,
                null,
                null)
        };
        var service = new PrivacyIncidentService(store);

        var result = await service.CloseAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            7,
            "CLOSE-001",
            BitConverter.GetBytes(1L),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Conflict, result.Status);
        Assert.Equal(0, store.CloseCalls);
    }

    [Fact]
    public async Task NotificationEvidenceRejectsMismatchedTimestampAndReference()
    {
        var store = new RecordingIncidentStore
        {
            Current = Snapshot(
                PrivacyIncidentStatus.Assessed,
                true,
                null,
                null)
        };
        var service = new PrivacyIncidentService(store);

        var result = await service.RecordNotificationsAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            7,
            new(Utc(18), null, null, null),
            BitConverter.GetBytes(1L),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("SubjectNotificationReference", StringComparison.Ordinal));
        Assert.Equal(0, store.NotificationCalls);
    }


    [Fact]
    public async Task SearchAndGetCoverAuthorizedReadPaths()
    {
        var current = Snapshot(
            PrivacyIncidentStatus.Assessed,
            false,
            null,
            null);
        var store = new RecordingIncidentStore { Current = current };
        var service = new PrivacyIncidentService(store);
        var actor = Actor(PermissionKeys.PrivacyGovernanceView);

        var search = await service.SearchAsync(
            actor,
            PrivacyIncidentStatus.Assessed,
            1,
            25,
            TestContext.Current.CancellationToken);
        var get = await service.GetAsync(
            actor,
            current.Id,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, search.Status);
        Assert.Equal(PrivacyGovernanceOperationStatus.Success, get.Status);
        Assert.NotNull(get.Value);
    }

    [Fact]
    public async Task SearchRejectsInvalidPagingBeforeStoreAccess()
    {
        var store = new RecordingIncidentStore();
        var service = new PrivacyIncidentService(store);

        var result = await service.SearchAsync(
            Actor(PermissionKeys.PrivacyGovernanceView),
            null,
            0,
            201,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.ValidationFailed, result.Status);
        Assert.Contains(result.Errors, error => error.Contains("Page", StringComparison.Ordinal));
        Assert.Contains(result.Errors, error => error.Contains("PageSize", StringComparison.Ordinal));
    }

    [Fact]
    public async Task CreateValidIncidentReachesStore()
    {
        var current = Snapshot(
            PrivacyIncidentStatus.Open,
            false,
            null,
            null);
        var store = new RecordingIncidentStore { Current = current };
        var service = new PrivacyIncidentService(store);

        var result = await service.CreateAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            new("INC-VALID", "Operational privacy incident.", Utc(17)),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.CreateCalls);
    }

    [Fact]
    public async Task AssessmentValidIncidentReachesStore()
    {
        var current = Snapshot(
            PrivacyIncidentStatus.Open,
            false,
            null,
            null);
        var store = new RecordingIncidentStore { Current = current };
        var service = new PrivacyIncidentService(store);

        var result = await service.AssessAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            current.Id,
            new(
                PrivacyIncidentSeverity.High,
                true,
                3,
                "Sensitive financial records.",
                "Contained and access revoked."),
            current.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.AssessCalls);
    }

    [Fact]
    public async Task ValidNotificationEvidenceReachesStore()
    {
        var current = Snapshot(
            PrivacyIncidentStatus.Assessed,
            true,
            null,
            null);
        var store = new RecordingIncidentStore { Current = current };
        var service = new PrivacyIncidentService(store);

        var result = await service.RecordNotificationsAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            current.Id,
            new(
                Utc(18),
                "SUBJECT-NOTICE",
                Utc(19),
                "AUTHORITY-NOTICE"),
            current.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.NotificationCalls);
    }

    [Fact]
    public async Task FullyNotifiedSeriousIncidentCanClose()
    {
        var current = Snapshot(
            PrivacyIncidentStatus.NotificationsRecorded,
            true,
            Utc(18),
            Utc(19));
        var store = new RecordingIncidentStore { Current = current };
        var service = new PrivacyIncidentService(store);

        var result = await service.CloseAsync(
            Actor(PermissionKeys.PrivacyGovernanceManage),
            current.Id,
            "CLOSE-EVIDENCE",
            current.RowVersion,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.CloseCalls);
    }

    [Fact]
    public async Task MissingIncidentMapsToNotFound()
    {
        var service = new PrivacyIncidentService(new RecordingIncidentStore());

        var result = await service.GetAsync(
            Actor(PermissionKeys.PrivacyGovernanceView),
            999,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.NotFound, result.Status);
    }

    private static PrivacyGovernanceActor Actor(params string[] permissions) =>
        new(
            1,
            18,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("ff14c81d-69b1-4d43-a985-e09ddd039dbe"),
            Utc(20));

    private static PrivacyIncidentSnapshot Snapshot(
        PrivacyIncidentStatus status,
        bool serious,
        DateTime? subjects,
        DateTime? authority) =>
        new(
            7,
            "INC-001",
            "Incident",
            Utc(12),
            status,
            PrivacyIncidentSeverity.High,
            serious,
            1,
            "Affected data",
            "Mitigation",
            Utc(12).AddHours(24),
            Utc(12).AddHours(72),
            subjects,
            subjects.HasValue ? "SUBJECT-NOTICE" : null,
            authority,
            authority.HasValue ? "AUTHORITY-NOTICE" : null,
            Utc(13),
            null,
            null,
            BitConverter.GetBytes(1L));

    private static DateTime Utc(int hour) =>
        new(2026, 12, 9, hour, 0, 0, DateTimeKind.Utc);

    private sealed class RecordingIncidentStore : IPrivacyIncidentStore
    {
        public int CreateCalls { get; private set; }
        public int AssessCalls { get; private set; }
        public int NotificationCalls { get; private set; }
        public int CloseCalls { get; private set; }
        public PrivacyIncidentSnapshot? Current { get; init; }

        public Task<PrivacyIncidentPage> SearchAsync(
            long companyId,
            PrivacyIncidentStatus? status,
            int page,
            int pageSize,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacyIncidentPage(
                Current is null ? [] : [Current],
                page,
                pageSize,
                Current is null ? 0 : 1));

        public Task<PrivacyIncidentSnapshot?> GetAsync(
            long companyId,
            long incidentId,
            CancellationToken cancellationToken) =>
            Task.FromResult(Current);

        public Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CreateAsync(
            PrivacyGovernanceActor actor,
            PrivacyIncidentDefinition definition,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                Current));
        }

        public Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> AssessAsync(
            PrivacyGovernanceActor actor,
            long incidentId,
            PrivacyIncidentAssessmentDefinition definition,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            AssessCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                Current));
        }

        public Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> RecordNotificationsAsync(
            PrivacyGovernanceActor actor,
            long incidentId,
            PrivacyIncidentNotificationEvidence evidence,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            NotificationCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                Current));
        }

        public Task<PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>> CloseAsync(
            PrivacyGovernanceActor actor,
            long incidentId,
            string closureReference,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            CloseCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyIncidentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                Current));
        }
    }
}
