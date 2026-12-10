using System.Text.Json;
using LedgerFlow.Application.Foundation;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Foundation;

public sealed class EfCompanySettingsStore(string? connectionString) : ICompanySettingsStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<CompanyProfileSnapshot?> GetCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == companyId, cancellationToken);
        if (company is null)
        {
            return null;
        }

        var settings = await context.CompanySettings
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.CompanyId == companyId, cancellationToken);

        return ToSnapshot(company, settings);
    }

    public async Task<CompanySettingsSnapshot?> GetSettingsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var settings = await context.CompanySettings
            .AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.CompanyId == companyId, cancellationToken);

        return settings is null ? null : ToSnapshot(settings);
    }

    public async Task<CompanySettingsStoreUpdateResult> UpdateSettingsAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CompanySettingsMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();

        var settings = await context.CompanySettings
            .SingleOrDefaultAsync(candidate => candidate.CompanyId == companyId, cancellationToken);

        if (settings is null)
        {
            return new CompanySettingsStoreUpdateResult(
                CompanySettingsStoreUpdateStatus.NotFound,
                null);
        }

        var before = AuditState(settings);

        context.Entry(settings)
            .Property(candidate => candidate.RowVersion)
            .OriginalValue = expectedRowVersion;

        settings.DefaultFiscalStartMonth = mutation.DefaultFiscalStartMonth;
        settings.DefaultFiscalStartDay = mutation.DefaultFiscalStartDay;
        settings.RetentionYears = mutation.RetentionYears;
        settings.LegalHoldEnabled = mutation.LegalHoldEnabled;
        settings.AllowSoftClose = mutation.AllowSoftClose;
        settings.RequireReversalReason = mutation.RequireReversalReason;
        settings.TimeZoneId = mutation.TimeZoneId;
        settings.ReportHeaderEn = mutation.ReportHeaderEn;
        settings.ReportHeaderAr = mutation.ReportHeaderAr;
        settings.ReportLogoAssetName = mutation.ReportLogoAssetName;
        settings.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "COMPANY_SETTINGS_CHANGED",
            EntityType = "CompanySettings",
            EntityId = companyId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(AuditState(settings))
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
            when (exception.Entries.Any(entry => entry.Entity is CompanySettings))
        {
            return new CompanySettingsStoreUpdateResult(
                CompanySettingsStoreUpdateStatus.ConcurrencyConflict,
                null);
        }

        return new CompanySettingsStoreUpdateResult(
            CompanySettingsStoreUpdateStatus.Updated,
            ToSnapshot(settings));
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for company settings access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static CompanyProfileSnapshot ToSnapshot(
        Company company,
        CompanySettings? settings) =>
        new(
            company.Id,
            company.Code,
            company.NameEn,
            company.NameAr,
            company.TaxRegistrationNo,
            company.NationalOrCompanyNo,
            company.BaseCurrencyCode,
            company.CurrencyScale,
            company.IsActive,
            company.RowVersion.ToArray(),
            settings?.ReportHeaderEn,
            settings?.ReportHeaderAr,
            settings?.ReportLogoAssetName);

    private static CompanySettingsSnapshot ToSnapshot(CompanySettings settings) =>
        new(
            settings.CompanyId,
            settings.DefaultFiscalStartMonth,
            settings.DefaultFiscalStartDay,
            settings.RetentionYears,
            settings.LegalHoldEnabled,
            settings.AllowSoftClose,
            settings.RequireReversalReason,
            settings.TimeZoneId,
            settings.RowVersion.ToArray(),
            settings.ReportHeaderEn,
            settings.ReportHeaderAr,
            settings.ReportLogoAssetName);

    private static CompanySettingsAuditState AuditState(CompanySettings settings) =>
        new(
            settings.DefaultFiscalStartMonth,
            settings.DefaultFiscalStartDay,
            settings.RetentionYears,
            settings.LegalHoldEnabled,
            settings.AllowSoftClose,
            settings.RequireReversalReason,
            settings.TimeZoneId,
            settings.ReportHeaderEn,
            settings.ReportHeaderAr,
            settings.ReportLogoAssetName);

    private sealed record CompanySettingsAuditState(
        byte DefaultFiscalStartMonth,
        byte DefaultFiscalStartDay,
        short RetentionYears,
        bool LegalHoldEnabled,
        bool AllowSoftClose,
        bool RequireReversalReason,
        string TimeZoneId,
        string? ReportHeaderEn,
        string? ReportHeaderAr,
        string? ReportLogoAssetName);
}
