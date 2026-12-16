using LedgerFlow.Application.Privacy;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Privacy;

namespace LedgerFlow.Application.Tests;

public sealed class PrivacyGovernanceAdministrationServiceTests
{
    [Fact]
    public async Task ReadRequiresGovernanceViewPermission()
    {
        var store = new RecordingStore();
        var service = new PrivacyGovernanceAdministrationService(store);
        var actor = Actor([]);

        var result = await service.ListNoticeVersionsAsync(
            actor,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Forbidden, result.Status);
        Assert.Equal(0, store.ListNoticeCalls);
    }

    [Fact]
    public async Task ManagePermissionAlsoAllowsGovernanceRead()
    {
        var store = new RecordingStore();
        var service = new PrivacyGovernanceAdministrationService(store);
        var actor = Actor([PermissionKeys.PrivacyGovernanceManage]);

        var result = await service.ListRetentionPoliciesAsync(
            actor,
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.ListRetentionCalls);
    }

    [Fact]
    public async Task HighRiskProcessingWithoutDpiaIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new PrivacyGovernanceAdministrationService(store);
        var actor = Actor([PermissionKeys.PrivacyGovernanceManage]);

        var result = await service.CreateProcessingActivityAsync(
            actor,
            ValidActivity() with
            {
                RiskLevel = PrivacyProcessingRiskLevel.High,
                DpiaStatus = PrivacyDpiaStatus.NotRequired
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.ValidationFailed, result.Status);
        Assert.Contains("High-risk processing must trigger DPIA governance.", result.Errors);
        Assert.Equal(0, store.CreateActivityCalls);
    }

    [Fact]
    public async Task InvalidConsentWithdrawalIsRejectedBeforePersistence()
    {
        var store = new RecordingStore();
        var service = new PrivacyGovernanceAdministrationService(store);
        var actor = Actor([PermissionKeys.PrivacyGovernanceManage]);

        var result = await service.WithdrawConsentAsync(
            actor,
            1,
            " ",
            [1, 2],
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.ValidationFailed, result.Status);
        Assert.Contains("WithdrawalReason is required.", result.Errors);
        Assert.Contains("RowVersion must be an 8-byte SQL Server rowversion token.", result.Errors);
        Assert.Equal(0, store.WithdrawCalls);
    }

    [Fact]
    public async Task ValidNoticeIsNormalizedAndForwarded()
    {
        var store = new RecordingStore();
        var service = new PrivacyGovernanceAdministrationService(store);
        var actor = Actor([PermissionKeys.PrivacyGovernanceManage]);

        var result = await service.CreateNoticeVersionAsync(
            actor,
            new CreatePrivacyNoticeVersionCommand(
                " notice ",
                " 1.0 ",
                new string('a', 64),
                new DateOnly(2026, 12, 9),
                null),
            TestContext.Current.CancellationToken);

        Assert.Equal(PrivacyGovernanceOperationStatus.Success, result.Status);
        Assert.Equal(1, store.CreateNoticeCalls);
        Assert.Equal("notice", store.LastNotice?.NoticeKey);
        Assert.Equal(new string('A', 64), store.LastNotice?.ContentHashSha256);
    }

    private static PrivacyGovernanceActor Actor(IEnumerable<string> permissions) =>
        new(
            1,
            18,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("c5d94117-e58d-4201-9381-d04d647a11b4"),
            new DateTime(2026, 12, 9, 16, 0, 0, DateTimeKind.Utc));

    private static CreatePrivacyProcessingActivityCommand ValidActivity() =>
        new(
            "CUSTOMER-BILLING",
            "Customer billing",
            "Generate and reconcile customer billing.",
            "DEPLOYMENT-CONFIGURED-BASIS",
            "Identity and financial billing data.",
            "Natural-person customers.",
            null,
            false,
            null,
            "Access control, encryption and audit.",
            DataClassification.SensitivePersonal,
            1,
            2,
            true,
            "LedgerFlow Controller",
            "controller-ref",
            null,
            null,
            null,
            null,
            PrivacyProcessingRiskLevel.Elevated,
            PrivacyDpiaStatus.NotRequired,
            null,
            new DateOnly(2026, 12, 9),
            null);

    private sealed class RecordingStore : IPrivacyGovernanceAdministrationStore
    {
        public int ListNoticeCalls { get; private set; }
        public int ListRetentionCalls { get; private set; }
        public int CreateActivityCalls { get; private set; }
        public int CreateNoticeCalls { get; private set; }
        public int WithdrawCalls { get; private set; }
        public PrivacyNoticeVersionDefinition? LastNotice { get; private set; }

        public Task<IReadOnlyList<PrivacyRetentionPolicySnapshot>> ListRetentionPoliciesAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            ListRetentionCalls++;
            return Task.FromResult<IReadOnlyList<PrivacyRetentionPolicySnapshot>>([]);
        }

        public Task<PrivacyGovernanceStoreResult<PrivacyRetentionPolicySnapshot>> CreateRetentionPolicyAsync(
            PrivacyGovernanceActor actor,
            RetentionPolicyDefinition definition,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyRetentionPolicySnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));

        public Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> PlaceLegalHoldAsync(
            PrivacyGovernanceActor actor,
            PlacePrivacyLegalHoldCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));

        public Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> ReleaseLegalHoldAsync(
            PrivacyGovernanceActor actor,
            long legalHoldId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));

        public Task<IReadOnlyList<PrivacyNoticeVersionSnapshot>> ListNoticeVersionsAsync(
            long companyId,
            CancellationToken cancellationToken)
        {
            ListNoticeCalls++;
            return Task.FromResult<IReadOnlyList<PrivacyNoticeVersionSnapshot>>([]);
        }

        public Task<PrivacyGovernanceStoreResult<PrivacyNoticeVersionSnapshot>> CreateNoticeVersionAsync(
            PrivacyGovernanceActor actor,
            PrivacyNoticeVersionDefinition definition,
            CancellationToken cancellationToken)
        {
            CreateNoticeCalls++;
            LastNotice = definition;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyNoticeVersionSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                new PrivacyNoticeVersionSnapshot(
                    1,
                    definition.NoticeKey,
                    definition.Version,
                    definition.ContentHashSha256,
                    definition.PublishedAtUtc,
                    definition.EffectiveFrom,
                    definition.EffectiveTo,
                    BitConverter.GetBytes(1L))));
        }

        public Task<IReadOnlyList<PrivacyProcessingActivitySnapshot>> ListProcessingActivitiesAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PrivacyProcessingActivitySnapshot>>([]);

        public Task<PrivacyGovernanceStoreResult<PrivacyProcessingActivitySnapshot>> CreateProcessingActivityAsync(
            PrivacyGovernanceActor actor,
            PrivacyProcessingActivityDefinition definition,
            CancellationToken cancellationToken)
        {
            CreateActivityCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyProcessingActivitySnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));
        }

        public Task<IReadOnlyList<PrivacyConsentSnapshot>> ListConsentsAsync(
            long companyId,
            string subjectType,
            long subjectId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PrivacyConsentSnapshot>>([]);

        public Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> GrantConsentAsync(
            PrivacyGovernanceActor actor,
            PrivacyConsentGrantDefinition definition,
            CancellationToken cancellationToken) =>
            Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));

        public Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> WithdrawConsentAsync(
            PrivacyGovernanceActor actor,
            long consentId,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken)
        {
            WithdrawCalls++;
            return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>(
                PrivacyGovernanceStoreStatus.Success,
                null));
        }
    }
}
