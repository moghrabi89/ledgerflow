using LedgerFlow.Application.Privacy;
using LedgerFlow.Domain.Privacy;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class PrivacySubjectRequestTestWebApplicationFactory
    : SecurityTestWebApplicationFactory
{
    public TestPrivacySubjectRequestStore PrivacyStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IPrivacySubjectRequestStore>();
            services.AddSingleton<IPrivacySubjectRequestStore>(PrivacyStore);
        });
    }
}

public sealed class TestPrivacySubjectRequestStore : IPrivacySubjectRequestStore
{
    private readonly object _gate = new();
    private PrivacySubjectRequestSnapshot? _request;
    private long _version = 1;

    public Task<PrivacySubjectRequestPage> SearchAsync(
        long companyId,
        PrivacySubjectRequestSearchCriteria criteria,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            IReadOnlyList<PrivacySubjectRequestSnapshot> items =
                _request is { } request &&
                request.CompanyId == companyId &&
                (criteria.Status is null || request.Status == criteria.Status)
                    ? [Clone(request)]
                    : [];

            return Task.FromResult(new PrivacySubjectRequestPage(
                items,
                criteria.Page,
                criteria.PageSize,
                items.Count));
        }
    }

    public Task<PrivacySubjectRequestSnapshot?> GetAsync(
        long companyId,
        long requestId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            return Task.FromResult<PrivacySubjectRequestSnapshot?>(
                _request is { } request &&
                request.CompanyId == companyId &&
                request.Id == requestId
                    ? Clone(request)
                    : null);
        }
    }

    public Task<PrivacySubjectRequestStoreResult> CreateAsync(
        PrivacySubjectRequestActor actor,
        PrivacySubjectRequestDefinition definition,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_request is not null &&
                string.Equals(_request.RequestKey, definition.RequestKey, StringComparison.Ordinal))
            {
                return Task.FromResult(new PrivacySubjectRequestStoreResult(
                    PrivacySubjectRequestStoreStatus.DuplicateKey,
                    Clone(_request)));
            }

            _version = 1;
            _request = new PrivacySubjectRequestSnapshot(
                1,
                actor.CompanyId,
                definition.RequestKey,
                definition.RequestKind,
                definition.SubjectType,
                definition.SubjectId,
                definition.RequestScope,
                definition.ReceivedAtUtc,
                definition.DueAtUtc,
                PrivacySubjectRequestStatus.Open,
                null,
                null,
                null,
                null,
                definition.TargetGovernedRecordIds.ToArray(),
                BitConverter.GetBytes(_version));

            return Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                Clone(_request)));
        }
    }

    public Task<PrivacySubjectRequestStoreResult> StartReviewAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        Mutate(
            actor,
            requestId,
            expectedRowVersion,
            request => request with
            {
                Status = PrivacySubjectRequestStatus.InReview,
                ReviewedAtUtc = actor.OccurredAtUtc,
                DecisionReason = null
            },
            cancellationToken);

    public Task<PrivacySubjectRequestStoreResult> DecideAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        bool approve,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        Mutate(
            actor,
            requestId,
            expectedRowVersion,
            request => request with
            {
                Status = approve
                    ? PrivacySubjectRequestStatus.Approved
                    : PrivacySubjectRequestStatus.Rejected,
                ReviewedAtUtc = actor.OccurredAtUtc,
                DecisionReason = reason
            },
            cancellationToken);

    public Task<PrivacySubjectRequestStoreResult> CompleteAsync(
        PrivacySubjectRequestActor actor,
        long requestId,
        string completionReference,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        Mutate(
            actor,
            requestId,
            expectedRowVersion,
            request => request with
            {
                Status = PrivacySubjectRequestStatus.Completed,
                CompletedAtUtc = actor.OccurredAtUtc,
                CompletionReference = completionReference
            },
            cancellationToken);

    private Task<PrivacySubjectRequestStoreResult> Mutate(
        PrivacySubjectRequestActor actor,
        long requestId,
        byte[] expectedRowVersion,
        Func<PrivacySubjectRequestSnapshot, PrivacySubjectRequestSnapshot> mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_request is null ||
                _request.CompanyId != actor.CompanyId ||
                _request.Id != requestId)
            {
                return Task.FromResult(new PrivacySubjectRequestStoreResult(
                    PrivacySubjectRequestStoreStatus.NotFound,
                    null));
            }

            if (!_request.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PrivacySubjectRequestStoreResult(
                    PrivacySubjectRequestStoreStatus.ConcurrencyConflict,
                    null));
            }

            _version++;
            _request = mutation(_request) with
            {
                RowVersion = BitConverter.GetBytes(_version)
            };

            return Task.FromResult(new PrivacySubjectRequestStoreResult(
                PrivacySubjectRequestStoreStatus.Success,
                Clone(_request)));
        }
    }

    private static PrivacySubjectRequestSnapshot Clone(
        PrivacySubjectRequestSnapshot request) =>
        request with
        {
            TargetGovernedRecordIds = request.TargetGovernedRecordIds.ToArray(),
            RowVersion = request.RowVersion.ToArray()
        };
}
