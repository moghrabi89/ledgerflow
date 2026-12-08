using LedgerFlow.Application.Operations;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class ApplicationReleaseServiceTests
{
    private static readonly ApplicationReleaseExpectedIdentity Expected =
        new("0.1.0", "1.0", "20261206110000_AddPersistenceIntegrityGuards");

    [Fact]
    public async Task SettingsManageRecordsNormalizedReleaseIdentity()
    {
        var store = new RecordingStore();
        var service = new ApplicationReleaseService(store);

        var result = await service.RecordAsync(
            Actor(PermissionKeys.SettingsManage),
            ValidCommand() with
            {
                GitCommitSha = "ABCDEF0123456789ABCDEF0123456789ABCDEF01",
                ArtifactSha256 = new string('A', 64),
                OperatorNotes = "  controlled deployment  "
            },
            Expected,
            TestContext.Current.CancellationToken);

        Assert.Equal(ApplicationReleaseRecordStatus.Recorded, result.Status);
        Assert.NotNull(result.Release);
        Assert.Equal("abcdef0123456789abcdef0123456789abcdef01", store.LastMutation?.GitCommitSha);
        Assert.Equal("controlled deployment", store.LastMutation?.OperatorNotes);
        Assert.Equal(32, store.LastMutation?.ArtifactSha256.Length);
    }

    [Fact]
    public async Task MissingPermissionIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new ApplicationReleaseService(store);

        var result = await service.RecordAsync(
            Actor(),
            ValidCommand(),
            Expected,
            TestContext.Current.CancellationToken);

        Assert.Equal(ApplicationReleaseRecordStatus.Forbidden, result.Status);
        Assert.Equal(0, store.RecordCalls);
    }

    [Fact]
    public async Task RuntimeIdentityMismatchIsRejected()
    {
        var store = new RecordingStore();
        var service = new ApplicationReleaseService(store);

        var result = await service.RecordAsync(
            Actor(PermissionKeys.SettingsManage),
            ValidCommand() with { SchemaVersion = "wrong-schema" },
            Expected,
            TestContext.Current.CancellationToken);

        Assert.Equal(ApplicationReleaseRecordStatus.ValidationFailed, result.Status);
        Assert.Contains(
            "SchemaVersion does not match the ready database schema.",
            result.ValidationErrors);
        Assert.Equal(0, store.RecordCalls);
    }

    [Fact]
    public async Task InvalidProvenanceHashesAreRejected()
    {
        var store = new RecordingStore();
        var service = new ApplicationReleaseService(store);

        var result = await service.RecordAsync(
            Actor(PermissionKeys.SettingsManage),
            ValidCommand() with
            {
                GitCommitSha = "not-a-git-sha",
                ArtifactSha256 = "xyz"
            },
            Expected,
            TestContext.Current.CancellationToken);

        Assert.Equal(ApplicationReleaseRecordStatus.ValidationFailed, result.Status);
        Assert.Equal(2, result.ValidationErrors.Count);
        Assert.Equal(0, store.RecordCalls);
    }

    [Fact]
    public async Task StoreDuplicateIsReturnedAsAlreadyRecorded()
    {
        var store = new RecordingStore
        {
            NextStatus = ApplicationReleaseStoreWriteStatus.AlreadyRecorded
        };
        var service = new ApplicationReleaseService(store);

        var result = await service.RecordAsync(
            Actor(PermissionKeys.SettingsManage),
            ValidCommand(),
            Expected,
            TestContext.Current.CancellationToken);

        Assert.Equal(ApplicationReleaseRecordStatus.AlreadyRecorded, result.Status);
        Assert.NotNull(result.Release);
        Assert.Equal(1, store.RecordCalls);
    }

    private static RecordApplicationReleaseCommand ValidCommand() =>
        new(
            Expected.ApplicationVersion,
            Expected.ApiVersion,
            Expected.SchemaVersion,
            "0123456789abcdef0123456789abcdef01234567",
            new string('1', 64),
            "deployment");

    private static ApplicationReleaseActor Actor(params string[] permissions) =>
        new(
            1,
            7,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("2a57a226-707b-4fd3-a9f1-2b7d07544390"),
            new DateTime(2026, 12, 8, 8, 0, 0, DateTimeKind.Utc));

    private sealed class RecordingStore : IApplicationReleaseStore
    {
        public int RecordCalls { get; private set; }
        public ApplicationReleaseMutation? LastMutation { get; private set; }
        public ApplicationReleaseStoreWriteStatus NextStatus { get; init; } =
            ApplicationReleaseStoreWriteStatus.Recorded;

        public Task<ApplicationReleaseSnapshot?> GetLatestAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<ApplicationReleaseSnapshot?>(null);

        public Task<ApplicationReleaseStoreWriteResult> RecordAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            ApplicationReleaseMutation mutation,
            CancellationToken cancellationToken)
        {
            RecordCalls++;
            LastMutation = mutation;
            var snapshot = new ApplicationReleaseSnapshot(
                10,
                companyId,
                mutation.ApplicationVersion,
                mutation.ApiVersion,
                mutation.SchemaVersion,
                mutation.GitCommitSha,
                mutation.ArtifactSha256.ToArray(),
                occurredAtUtc,
                userId,
                mutation.OperatorNotes);
            return Task.FromResult(new ApplicationReleaseStoreWriteResult(NextStatus, snapshot));
        }
    }
}
