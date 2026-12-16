using LedgerFlow.Application.Foundation;
using LedgerFlow.Application.Security;

namespace LedgerFlow.Application.Tests;

public sealed class CompanySettingsServiceTests
{
    [Fact]
    public async Task UpdateRequiresSettingsManagePermissionBeforePersistence()
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal)),
            ValidCommand(),
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.Forbidden, result.Status);
        Assert.Equal(0, store.UpdateCalls);
    }

    [Fact]
    public async Task InvalidSettingsAreRejectedBeforePersistence()
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.SettingsManage }),
            ValidCommand() with
            {
                DefaultFiscalStartMonth = 2,
                DefaultFiscalStartDay = 30,
                RetentionYears = -1,
                TimeZoneId = " "
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("DefaultFiscalStartDay", StringComparison.Ordinal));
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("RetentionYears", StringComparison.Ordinal));
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("TimeZoneId", StringComparison.Ordinal));
        Assert.Equal(0, store.UpdateCalls);
    }

    [Fact]
    public async Task ValidSettingsAreNormalizedAndForwardedToPersistence()
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.SettingsManage }),
            ValidCommand() with { TimeZoneId = "  Asia/Amman  " },
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.Updated, result.Status);
        Assert.Equal(1, store.UpdateCalls);
        Assert.Equal("Asia/Amman", store.LastMutation?.TimeZoneId);
    }

    [Fact]
    public async Task PresentationSettingsAreNormalizedWithoutRedefiningCompanyIdentity()
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.SettingsManage }),
            ValidCommand() with
            {
                ReportHeaderEn = "  Financial Reports  ",
                ReportHeaderAr = "  التقارير المالية  ",
                ReportLogoAssetName = "  company-logo.png  "
            },
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.Updated, result.Status);
        Assert.Equal("Financial Reports", store.LastMutation?.ReportHeaderEn);
        Assert.Equal("التقارير المالية", store.LastMutation?.ReportHeaderAr);
        Assert.Equal("company-logo.png", store.LastMutation?.ReportLogoAssetName);
    }

    [Theory]
    [InlineData("../company.png")]
    [InlineData("folder/company.png")]
    [InlineData("https:logo.png")]
    [InlineData("company.svg")]
    public async Task UnsafeLogoAssetNamesAreRejectedBeforePersistence(string assetName)
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.SettingsManage }),
            ValidCommand() with { ReportLogoAssetName = assetName },
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("ReportLogoAssetName", StringComparison.Ordinal));
        Assert.Equal(0, store.UpdateCalls);
    }

    [Fact]
    public async Task OverlongPresentationHeadersAreRejectedBeforePersistence()
    {
        var store = new RecordingCompanySettingsStore();
        var service = new CompanySettingsService(store);

        var result = await service.UpdateSettingsAsync(
            Actor(new HashSet<string>(StringComparer.Ordinal) { PermissionKeys.SettingsManage }),
            ValidCommand() with { ReportHeaderEn = new string('X', 201) },
            TestContext.Current.CancellationToken);

        Assert.Equal(CompanySettingsUpdateStatus.ValidationFailed, result.Status);
        Assert.Contains(
            result.ValidationErrors,
            error => error.Contains("ReportHeaderEn", StringComparison.Ordinal));
        Assert.Equal(0, store.UpdateCalls);
    }

    private static CompanySettingsActor Actor(IReadOnlySet<string> permissions) =>
        new(
            1,
            10,
            permissions,
            Guid.Parse("2b61b83e-83c1-4cef-8860-3c2afc469c02"),
            new DateTime(2026, 12, 6, 12, 0, 0, DateTimeKind.Utc));

    private static UpdateCompanySettingsCommand ValidCommand() =>
        new(
            1,
            1,
            5,
            false,
            false,
            true,
            "Asia/Amman",
            BitConverter.GetBytes(1L));

    private sealed class RecordingCompanySettingsStore : ICompanySettingsStore
    {
        public int UpdateCalls { get; private set; }

        public CompanySettingsMutation? LastMutation { get; private set; }

        public Task<CompanyProfileSnapshot?> GetCompanyAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<CompanyProfileSnapshot?>(null);

        public Task<CompanySettingsSnapshot?> GetSettingsAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<CompanySettingsSnapshot?>(null);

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
            UpdateCalls++;
            LastMutation = mutation;

            return Task.FromResult(new CompanySettingsStoreUpdateResult(
                CompanySettingsStoreUpdateStatus.Updated,
                new CompanySettingsSnapshot(
                    companyId,
                    mutation.DefaultFiscalStartMonth,
                    mutation.DefaultFiscalStartDay,
                    mutation.RetentionYears,
                    mutation.LegalHoldEnabled,
                    mutation.AllowSoftClose,
                    mutation.RequireReversalReason,
                    mutation.TimeZoneId,
                    BitConverter.GetBytes(2L),
                    mutation.ReportHeaderEn,
                    mutation.ReportHeaderAr,
                    mutation.ReportLogoAssetName)));
        }
    }
}
