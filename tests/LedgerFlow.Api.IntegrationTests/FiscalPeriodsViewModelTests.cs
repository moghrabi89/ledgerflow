using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FiscalPeriodsViewModelTests
{
    [Fact]
    public async Task LoadsYearsAndPeriodsAndPreservesLockedState()
    {
        var client = new RecordingFiscalPeriodsApiClient();
        var viewModel = new FiscalPeriodsViewModel(client);

        await viewModel.LoadFiscalYearsAsync(TestContext.Current.CancellationToken);
        viewModel.SelectedFiscalYear = Assert.Single(viewModel.FiscalYears);
        await viewModel.LoadSelectedPeriodsAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, viewModel.Periods.Count);
        Assert.Contains(viewModel.Periods, period => period.Status == "Locked");
    }

    [Fact]
    public async Task ServerFailureIsRepresentedAsUiStatus()
    {
        var client = new RecordingFiscalPeriodsApiClient { FailListYears = true };
        var viewModel = new FiscalPeriodsViewModel(client);

        await viewModel.LoadFiscalYearsAsync(TestContext.Current.CancellationToken);

        Assert.Empty(viewModel.FiscalYears);
        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private sealed class RecordingFiscalPeriodsApiClient : IFiscalPeriodsApiClient
    {
        public bool FailListYears { get; init; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<IReadOnlyList<FiscalYearResponse>> ListFiscalYearsAsync(
            CancellationToken cancellationToken)
        {
            if (FailListYears)
            {
                throw new FiscalPeriodApiException(HttpStatusCode.Unauthorized, "{}");
            }

            return Task.FromResult<IReadOnlyList<FiscalYearResponse>>(
                [
                    new FiscalYearResponse(
                        1,
                        "FY2026",
                        new DateOnly(2026, 1, 1),
                        new DateOnly(2026, 12, 31),
                        "Open",
                        true,
                        RowVersion(1))
                ]);
        }

        public Task<FiscalYearResponse> CreateFiscalYearAsync(
            CreateFiscalYearRequest request,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<IReadOnlyList<AccountingPeriodResponse>> ListPeriodsAsync(
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountingPeriodResponse>>(
                [
                    Period(10, 1, "Open"),
                    Period(11, 2, "Locked")
                ]);

        public Task<IReadOnlyList<AccountingPeriodResponse>> GeneratePeriodsAsync(
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPeriodResponse> LockPeriodAsync(
            long periodId,
            string rowVersion,
            string reason,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPeriodResponse> ReopenPeriodAsync(
            long periodId,
            string rowVersion,
            string reason,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        private static AccountingPeriodResponse Period(
            long id,
            short periodNo,
            string status) =>
            new(
                id,
                1,
                periodNo,
                $"Period {periodNo:00}",
                new DateOnly(2026, periodNo, 1),
                new DateOnly(2026, periodNo, DateTime.DaysInMonth(2026, periodNo)),
                status,
                status == "Locked" ? DateTime.UtcNow : null,
                status == "Locked" ? 1 : null,
                status == "Locked" ? "Closed" : null,
                RowVersion(id));

        private static string RowVersion(long value) =>
            Convert.ToBase64String(BitConverter.GetBytes(value));
    }
}
