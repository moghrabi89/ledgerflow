using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Tests;

public sealed class PrivacySubjectRequestServiceTests
{
    [Fact]
    public async Task CreateRequiresManagePermission()
    {
        var store = new RecordingStore();
        var service = new PrivacySubjectRequestService(store);
        var actor = Actor(new HashSet<string>(
            [PermissionKeys.PrivacyRequestsView],
            StringComparer.Ordinal));

        var result = await service.CreateAsync(
            actor,
            ValidCreate(actor.OccurredAtUtc),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacySubjectRequestOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.CreateCalls);
    }

    [Fact]
    public async Task CreateRejectsInvalidDueDateBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new PrivacySubjectRequestService(store);
        var actor = Actor(new HashSet<string>(
            [PermissionKeys.PrivacyRequestsManage],
            StringComparer.Ordinal));

        var result = await service.CreateAsync(
            actor,
            ValidCreate(actor.OccurredAtUtc) with { DueAtUtc = actor.OccurredAtUtc },
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacySubjectRequestOperationStatus.ValidationFailed, result.Status);
        Assert.Contains("DueAtUtc must be later than ReceivedAtUtc.", result.Errors);
        Assert.Equal(0, store.CreateCalls);
    }

    [Fact]
    public async Task DecisionRequiresReasonAndValidRowVersion()
    {
        var store = new RecordingStore();
        var service = new PrivacySubjectRequestService(store);
        var actor = Actor(new HashSet<string>(
            [PermissionKeys.PrivacyRequestsManage],
            StringComparer.Ordinal));

        var result = await service.DecideAsync(
            actor,
            1,
            true,
            " ",
            [1, 2],
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacySubjectRequestOperationStatus.ValidationFailed, result.Status);
        Assert.Contains("Decision reason is required.", result.Errors);
        Assert.Contains("RowVersion must be an 8-byte SQL Server rowversion token.", result.Errors);
        Assert.Equal(0, store.DecideCalls);
    }

    [Fact]
    public async Task CompletionRequiresControlledEvidenceReference()
    {
        var store = new RecordingStore();
        var service = new PrivacySubjectRequestService(store);
        var actor = Actor(new HashSet<string>(
            [PermissionKeys.PrivacyRequestsManage],
            StringComparer.Ordinal));

        var result = await service.CompleteAsync(
            actor,
            1,
            "",
            BitConverter.GetBytes(1L),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacySubjectRequestOperationStatus.ValidationFailed, result.Status);
        Assert.Contains("CompletionReference is required.", result.Errors);
        Assert.Equal(0, store.CompleteCalls);
    }

    private static PrivacySubjectRequestActor Actor(IReadOnlySet<string> permissions) =>
        new(
            1,
            18,
            permissions,
            Guid.Parse("f75fa0bd-8d0a-47f7-bc68-d3f66d0118dd"),
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc));

    private static CreatePrivacySubjectRequestCommand ValidCreate(DateTime receivedAtUtc) =>
        new(
            "DSR-2026-001",
            PrivacySubjectRequestKind.Access,
            "Party",
            42,
            "Access request.",
            receivedAtUtc.AddDays(20),
            [10]);

    private sealed class RecordingStore : IPrivacySubjectRequestStore
    {
        public int CreateCalls { get; private set; }
        public int DecideCalls { get; private set; }
        public int CompleteCalls { get; private set; }

        public Task<PrivacySubjectRequestPage> SearchAsync(
            long companyId,
            PrivacySubjectRequestSearchCriteria criteria,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacySubjectRequestPage([], criteria.Page, criteria.PageSize, 0));

        public Task<PrivacySubjectRequestSnapshot?> GetAsync(
            long companyId,
            long requestId,
            CancellationToken cancellationToken) =>
            Task.FromResult<PrivacySubjectRequestSnapshot?>(null);

        public Task<PrivacySubjectRequestStoreResult> CreateAsync(
            PrivacySubjectRequestActor actor,
            PrivacySubjectRequestDefinition definition,
            CancellationToken cancellationToken)
        {
            CreateCalls++;
            return Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                null));
        }

        public Task<PrivacySubjectRequestStoreResult> StartReviewAsync(
            PrivacySubjectRequestActor actor,
            long requestId,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                null));

        public Task<PrivacySubjectRequestStoreResult> DecideAsync(
            PrivacySubjectRequestActor actor,
            long requestId,
            bool approve,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            DecideCalls++;
            return Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                null));
        }

        public Task<PrivacySubjectRequestStoreResult> CompleteAsync(
            PrivacySubjectRequestActor actor,
            long requestId,
            string completionReference,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            CompleteCalls++;
            return Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                null));
        }
    }
}
