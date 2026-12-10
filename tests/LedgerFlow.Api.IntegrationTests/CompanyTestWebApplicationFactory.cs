using LedgerFlow.Application.Foundation;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class CompanyTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestCompanySettingsStore CompanyStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<ICompanySettingsStore>();
            services.AddSingleton<ICompanySettingsStore>(CompanyStore);
        });
    }
}

public sealed class TestCompanySettingsStore : ICompanySettingsStore
{
    private readonly object _gate = new();
    private readonly CompanyProfileSnapshot _company = new(
        1,
        "DEMO",
        "Demo Company",
        "الشركة التجريبية",
        null,
        null,
        "JOD",
        3,
        true,
        BitConverter.GetBytes(1L));

    private CompanySettingsSnapshot _settings = new(
        1,
        1,
        1,
        5,
        false,
        false,
        true,
        "Asia/Amman",
        BitConverter.GetBytes(1L));

    private long _rowVersion = 1;
    private int _auditCount;

    public int AuditCount
    {
        get
        {
            lock (_gate)
            {
                return _auditCount;
            }
        }
    }

    public Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<CompanyProfileSnapshot?>(
                companyId == _company.Id ? Clone(_company) : null);
        }
    }

    public Task<CompanySettingsSnapshot?> GetSettingsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<CompanySettingsSnapshot?>(
                companyId == _settings.CompanyId ? Clone(_settings) : null);
        }
    }

    public Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CompanySettingsMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        lock (_gate)
        {
            if (companyId != _settings.CompanyId)
            {
                return Task.FromResult(new CompanySettingsStoreUpdateResult(
                    CompanySettingsStoreUpdateStatus.NotFound,
                    null));
            }

            if (!_settings.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new CompanySettingsStoreUpdateResult(
                    CompanySettingsStoreUpdateStatus.ConcurrencyConflict,
                    null));
            }

            _rowVersion++;
            _settings = new CompanySettingsSnapshot(
                companyId,
                mutation.DefaultFiscalStartMonth,
                mutation.DefaultFiscalStartDay,
                mutation.RetentionYears,
                mutation.LegalHoldEnabled,
                mutation.AllowSoftClose,
                mutation.RequireReversalReason,
                mutation.TimeZoneId,
                BitConverter.GetBytes(_rowVersion),
                mutation.ReportHeaderEn,
                mutation.ReportHeaderAr,
                mutation.ReportLogoAssetName);
            _auditCount++;

            return Task.FromResult(new CompanySettingsStoreUpdateResult(
                CompanySettingsStoreUpdateStatus.Updated,
                Clone(_settings)));
        }
    }

    private static CompanyProfileSnapshot Clone(CompanyProfileSnapshot company) =>
        company with { RowVersion = company.RowVersion.ToArray() };

    private static CompanySettingsSnapshot Clone(CompanySettingsSnapshot settings) =>
        settings with { RowVersion = settings.RowVersion.ToArray() };
}
