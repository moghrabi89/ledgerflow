using LedgerFlow.Application.Operations;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class ApplicationReleaseTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestApplicationReleaseStore ReleaseStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IApplicationReleaseStore>();
            services.AddSingleton<IApplicationReleaseStore>(ReleaseStore);
        });
    }
}

public sealed class TestApplicationReleaseStore : IApplicationReleaseStore
{
    private readonly object _gate = new();
    private ApplicationReleaseSnapshot? _release;
    private int _recordCount;

    public int RecordCount
    {
        get
        {
            lock (_gate)
            {
                return _recordCount;
            }
        }
    }

    public Task<ApplicationReleaseSnapshot?> GetLatestAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult(
                _release is { CompanyId: var releaseCompany } && releaseCompany == companyId
                    ? Clone(_release)
                    : null);
        }
    }

    public Task<ApplicationReleaseStoreWriteResult> RecordAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        ApplicationReleaseMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_release is not null &&
                _release.CompanyId == companyId &&
                _release.ApplicationVersion == mutation.ApplicationVersion &&
                _release.SchemaVersion == mutation.SchemaVersion &&
                _release.ApiVersion == mutation.ApiVersion &&
                _release.GitCommitSha == mutation.GitCommitSha &&
                _release.ArtifactSha256.SequenceEqual(mutation.ArtifactSha256))
            {
                return Task.FromResult(new ApplicationReleaseStoreWriteResult(
                    ApplicationReleaseStoreWriteStatus.AlreadyRecorded,
                    Clone(_release)));
            }

            _recordCount++;
            _release = new ApplicationReleaseSnapshot(
                _recordCount,
                companyId,
                mutation.ApplicationVersion,
                mutation.ApiVersion,
                mutation.SchemaVersion,
                mutation.GitCommitSha,
                mutation.ArtifactSha256.ToArray(),
                occurredAtUtc,
                userId,
                mutation.OperatorNotes);

            return Task.FromResult(new ApplicationReleaseStoreWriteResult(
                ApplicationReleaseStoreWriteStatus.Recorded,
                Clone(_release)));
        }
    }

    private static ApplicationReleaseSnapshot Clone(ApplicationReleaseSnapshot release) =>
        release with { ArtifactSha256 = release.ArtifactSha256.ToArray() };
}
