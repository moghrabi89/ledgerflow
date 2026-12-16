using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Privacy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacyGovernanceTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    public TestPrivacyGovernanceStore GovernanceStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPrivacyGovernanceAdministrationStore>();
            services.AddSingleton<IPrivacyGovernanceAdministrationStore>(GovernanceStore);
        });
    }
}

public sealed class TestPrivacyGovernanceStore : IPrivacyGovernanceAdministrationStore
{
    private readonly object _gate = new();
    private long _nextId = 1;
    private readonly List<PrivacyRetentionPolicySnapshot> _retention = [];
    private readonly List<PrivacyLegalHoldSnapshot> _holds = [];
    private readonly List<PrivacyNoticeVersionSnapshot> _notices = [];
    private readonly List<PrivacyProcessingActivitySnapshot> _activities = [];
    private readonly List<PrivacyConsentSnapshot> _consents = [];

    public Task<IReadOnlyList<PrivacyRetentionPolicySnapshot>> ListRetentionPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PrivacyRetentionPolicySnapshot>>(
                _retention.Select(Clone).ToArray());
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyRetentionPolicySnapshot>> CreateRetentionPolicyAsync(
        PrivacyGovernanceActor actor,
        RetentionPolicyDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var value = new PrivacyRetentionPolicySnapshot(
                _nextId++,
                definition.PolicyKey,
                definition.MinimumClassification,
                definition.EffectiveFrom,
                definition.EffectiveTo,
                definition.RetentionDays,
                true,
                BitConverter.GetBytes(1L));
            _retention.Add(value);
            return Success(Clone(value));
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> PlaceLegalHoldAsync(
        PrivacyGovernanceActor actor,
        PlacePrivacyLegalHoldCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var value = new PrivacyLegalHoldSnapshot(
                _nextId++,
                command.PrivacyGovernedRecordId,
                command.HoldKey,
                command.Reason,
                actor.OccurredAtUtc,
                null,
                null,
                BitConverter.GetBytes(1L));
            _holds.Add(value);
            return Success(Clone(value));
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>> ReleaseLegalHoldAsync(
        PrivacyGovernanceActor actor,
        long legalHoldId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var index = _holds.FindIndex(value => value.Id == legalHoldId);
            if (index < 0)
            {
                return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>(
                    PrivacyGovernanceStoreStatus.NotFound,
                    null));
            }

            var current = _holds[index];
            if (!current.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyLegalHoldSnapshot>(
                    PrivacyGovernanceStoreStatus.ConcurrencyConflict,
                    null));
            }

            var updated = current with
            {
                ReleasedAtUtc = actor.OccurredAtUtc,
                ReleaseReason = reason,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _holds[index] = updated;
            return Success(Clone(updated));
        }
    }

    public Task<IReadOnlyList<PrivacyNoticeVersionSnapshot>> ListNoticeVersionsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PrivacyNoticeVersionSnapshot>>(
                _notices.Select(Clone).ToArray());
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyNoticeVersionSnapshot>> CreateNoticeVersionAsync(
        PrivacyGovernanceActor actor,
        PrivacyNoticeVersionDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var value = new PrivacyNoticeVersionSnapshot(
                _nextId++,
                definition.NoticeKey,
                definition.Version,
                definition.ContentHashSha256,
                definition.PublishedAtUtc,
                definition.EffectiveFrom,
                definition.EffectiveTo,
                BitConverter.GetBytes(1L));
            _notices.Add(value);
            return Success(Clone(value));
        }
    }

    public Task<IReadOnlyList<PrivacyProcessingActivitySnapshot>> ListProcessingActivitiesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PrivacyProcessingActivitySnapshot>>(
                _activities.Select(Clone).ToArray());
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyProcessingActivitySnapshot>> CreateProcessingActivityAsync(
        PrivacyGovernanceActor actor,
        PrivacyProcessingActivityDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var value = new PrivacyProcessingActivitySnapshot(
                _nextId++,
                definition.ActivityKey,
                definition.ActivityName,
                definition.Purpose,
                definition.LegalBasisKey,
                definition.DataCategorySummary,
                definition.DataSubjectCategorySummary,
                definition.RecipientSummary,
                definition.CrossBorderTransfer,
                definition.TransferDestinationSummary,
                definition.SecurityMeasureSummary,
                definition.Classification,
                definition.RetentionPolicyId,
                definition.PrivacyNoticeVersionId,
                definition.ConsentRequired,
                definition.ControllerName,
                definition.ControllerContactReference,
                definition.ProcessorName,
                definition.ProcessorContactReference,
                definition.DpoName,
                definition.DpoContactReference,
                definition.RiskLevel,
                definition.DpiaStatus,
                definition.DpiaReference,
                definition.EffectiveFrom,
                definition.EffectiveTo,
                BitConverter.GetBytes(1L));
            _activities.Add(value);
            return Success(Clone(value));
        }
    }

    public Task<IReadOnlyList<PrivacyConsentSnapshot>> ListConsentsAsync(
        long companyId,
        string subjectType,
        long subjectId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<PrivacyConsentSnapshot>>(
                _consents
                    .Where(value =>
                        string.Equals(value.SubjectType, subjectType, StringComparison.Ordinal) &&
                        value.SubjectId == subjectId)
                    .Select(Clone)
                    .ToArray());
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> GrantConsentAsync(
        PrivacyGovernanceActor actor,
        PrivacyConsentGrantDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var value = new PrivacyConsentSnapshot(
                _nextId++,
                definition.ProcessingActivityId,
                definition.PrivacyNoticeVersionId,
                definition.SubjectType,
                definition.SubjectId,
                definition.EvidenceReference,
                definition.GrantedAtUtc,
                null,
                null,
                BitConverter.GetBytes(1L));
            _consents.Add(value);
            return Success(Clone(value));
        }
    }

    public Task<PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>> WithdrawConsentAsync(
        PrivacyGovernanceActor actor,
        long consentId,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            var index = _consents.FindIndex(value => value.Id == consentId);
            if (index < 0)
            {
                return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>(
                    PrivacyGovernanceStoreStatus.NotFound,
                    null));
            }

            var current = _consents[index];
            if (!current.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PrivacyGovernanceStoreResult<PrivacyConsentSnapshot>(
                    PrivacyGovernanceStoreStatus.ConcurrencyConflict,
                    null));
            }

            var updated = current with
            {
                WithdrawnAtUtc = actor.OccurredAtUtc,
                WithdrawalReason = reason,
                RowVersion = BitConverter.GetBytes(2L)
            };
            _consents[index] = updated;
            return Success(Clone(updated));
        }
    }

    private static Task<PrivacyGovernanceStoreResult<T>> Success<T>(T value) =>
        Task.FromResult(new PrivacyGovernanceStoreResult<T>(
            PrivacyGovernanceStoreStatus.Success,
            value));

    private static PrivacyRetentionPolicySnapshot Clone(PrivacyRetentionPolicySnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };

    private static PrivacyLegalHoldSnapshot Clone(PrivacyLegalHoldSnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };

    private static PrivacyNoticeVersionSnapshot Clone(PrivacyNoticeVersionSnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };

    private static PrivacyProcessingActivitySnapshot Clone(PrivacyProcessingActivitySnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };

    private static PrivacyConsentSnapshot Clone(PrivacyConsentSnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };
}
