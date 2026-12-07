using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class CompanySettingsViewModelTests
{
    [Fact]
    public async Task LoadPopulatesCompanyAndEditableSettings()
    {
        var client = new RecordingCompanySettingsApiClient();
        var viewModel = new CompanySettingsViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal("DEMO", viewModel.CompanyCode);
        Assert.Contains("Demo Company", viewModel.CompanyName, StringComparison.Ordinal);
        Assert.Equal("JOD / 3 decimals", viewModel.MonetaryPolicy);
        Assert.Equal("Asia/Amman", viewModel.TimeZoneId);
        Assert.Equal("5", viewModel.RetentionYears);
        Assert.Equal("Company settings loaded.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task InvalidNumericInputIsRejectedBeforeServerCall()
    {
        var client = new RecordingCompanySettingsApiClient();
        var viewModel = new CompanySettingsViewModel(client);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        viewModel.RetentionYears = "not-a-number";
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, client.UpdateCalls);
        Assert.Contains("whole numbers", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task SaveUsesCurrentRowVersionAndAppliesReturnedVersion()
    {
        var client = new RecordingCompanySettingsApiClient();
        var viewModel = new CompanySettingsViewModel(client);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        viewModel.RetentionYears = "7";
        viewModel.AllowSoftClose = true;
        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.UpdateCalls);
        Assert.NotNull(client.LastUpdate);
        Assert.Equal((short)7, client.LastUpdate.RetentionYears);
        Assert.True(client.LastUpdate.AllowSoftClose);
        Assert.Equal(
            Convert.ToBase64String(BitConverter.GetBytes(1L)),
            client.LastUpdate.RowVersion);
        Assert.Equal("7", viewModel.RetentionYears);
        Assert.Equal("Company settings saved.", viewModel.StatusMessage);
    }

    [Fact]
    public async Task ServerRejectionIsRepresentedWithoutThrowingFromTheViewModel()
    {
        var client = new RecordingCompanySettingsApiClient { RejectUpdate = true };
        var viewModel = new CompanySettingsViewModel(client);
        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        await viewModel.SaveAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private sealed class RecordingCompanySettingsApiClient : ICompanySettingsApiClient
    {
        public int UpdateCalls { get; private set; }

        public UpdateCompanySettingsRequest? LastUpdate { get; private set; }

        public bool RejectUpdate { get; init; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<CompanyResponse> GetCompanyAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new CompanyResponse(
                1,
                "DEMO",
                "Demo Company",
                "الشركة التجريبية",
                null,
                null,
                "JOD",
                3,
                true,
                Convert.ToBase64String(BitConverter.GetBytes(1L))));
        }

        public Task<CompanySettingsResponse> GetSettingsAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(Settings(5, false, 1));
        }

        public Task<CompanySettingsResponse> UpdateSettingsAsync(
            UpdateCompanySettingsRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            UpdateCalls++;
            LastUpdate = request;

            if (RejectUpdate)
            {
                throw new CompanySettingsApiException(HttpStatusCode.Conflict, "{}");
            }

            return Task.FromResult(Settings(
                request.RetentionYears,
                request.AllowSoftClose,
                2));
        }

        private static CompanySettingsResponse Settings(
            short retentionYears,
            bool allowSoftClose,
            long rowVersion) =>
            new(
                1,
                1,
                retentionYears,
                false,
                allowSoftClose,
                true,
                "Asia/Amman",
                Convert.ToBase64String(BitConverter.GetBytes(rowVersion)));
    }
}
