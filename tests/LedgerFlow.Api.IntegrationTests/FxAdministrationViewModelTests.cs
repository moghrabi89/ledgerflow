using System.Net;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.ViewModels;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FxAdministrationViewModelTests
{
    [Fact]
    public async Task LoadPopulatesCurrenciesRatesAndRevaluationHistory()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new FxAdministrationViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Equal(2, viewModel.Currencies.Count);
        Assert.Single(viewModel.ExchangeRates);
        Assert.Single(viewModel.Revaluations);
        Assert.Equal("USD", viewModel.RateTransactionCurrencyCode);
        Assert.Contains("2 currencies", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    [Fact]
    public async Task CreateCurrencyRejectsInvalidScaleBeforeApiCallAndNormalizesValidCode()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new FxAdministrationViewModel(client)
        {
            NewCurrencyCode = " eur ",
            NewCurrencyScale = "not-a-number"
        };

        await viewModel.CreateCurrencyAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.CreateCurrencyCalls);
        Assert.Contains("whole number", viewModel.StatusMessage, StringComparison.OrdinalIgnoreCase);

        viewModel.NewCurrencyScale = "2";
        await viewModel.CreateCurrencyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.CreateCurrencyCalls);
        Assert.NotNull(client.LastCreateCurrency);
        Assert.Equal("EUR", client.LastCreateCurrency.Code);
        Assert.Contains(viewModel.Currencies, item => item.Code == "EUR");
    }

    [Fact]
    public async Task RecordRateUsesLocaleAwareNumberParsingAndPreservesProvenance()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var localization = new LocalizationService("ar-JO");
        var viewModel = new FxAdministrationViewModel(client, localization)
        {
            RateTransactionCurrencyCode = "usd",
            RateBaseCurrencyCode = "jod",
            RateValue = localization.FormatNumber(0.72m, 2),
            RateEffectiveDate = new DateTime(2026, 12, 31),
            RateSource = " CBJ-DAILY ",
            RateSourceReference = " CBJ-2026-12-31 "
        };

        await viewModel.RecordRateAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.RecordRateCalls);
        Assert.NotNull(client.LastRate);
        Assert.Equal("USD", client.LastRate.TransactionCurrencyCode);
        Assert.Equal("JOD", client.LastRate.BaseCurrencyCode);
        Assert.Equal(0.72m, client.LastRate.Rate);
        Assert.Equal("CBJ-DAILY", client.LastRate.Source);
        Assert.Equal("CBJ-2026-12-31", client.LastRate.SourceReference);
    }

    [Fact]
    public async Task ReverseRequiresPostedSelectionDateAndReasonBeforeApiCall()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient();
        var viewModel = new FxAdministrationViewModel(client);

        await viewModel.ReverseSelectedAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.ReverseCalls);

        viewModel.SelectedRevaluation = Run("NoEffect");
        viewModel.ReversalReason = "Reverse";
        await viewModel.ReverseSelectedAsync(TestContext.Current.CancellationToken);
        Assert.Equal(0, client.ReverseCalls);
        Assert.Contains("Posted", viewModel.StatusMessage, StringComparison.Ordinal);

        viewModel.SelectedRevaluation = Run("Posted");
        viewModel.ReversalPostingDate = new DateTime(2027, 1, 1);
        viewModel.ReversalReason = "Period-end reversal";
        await viewModel.ReverseSelectedAsync(TestContext.Current.CancellationToken);

        Assert.Equal(1, client.ReverseCalls);
        Assert.NotNull(client.LastReverse);
        Assert.Equal("Period-end reversal", client.LastReverse.Reason);
    }

    [Fact]
    public async Task ServerRejectionIsRepresentedWithoutEscapingTheViewModel()
    {
        await WpfTestApplicationHost.EnsureStartedAsync();
        var client = new RecordingClient { Reject = true };
        var viewModel = new FxAdministrationViewModel(client);

        await viewModel.LoadAsync(TestContext.Current.CancellationToken);

        Assert.Contains("Server rejected", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.False(viewModel.IsBusy);
    }

    private static FxRevaluationRunResponse Run(string status) =>
        new(
            42,
            "FY2026-USD-AR",
            new DateOnly(2026, 12, 31),
            new DateOnly(2026, 12, 31),
            "USD",
            "JOD",
            0.720m,
            new DateOnly(2026, 12, 31),
            "CBJ-DAILY",
            "CBJ-2026-12-31",
            10,
            400,
            500,
            status,
            status == "Posted" ? 100 : null,
            status == "Posted" ? "FXR-2026-000001" : null,
            null,
            null,
            1,
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc),
            null,
            null,
            Convert.ToBase64String(BitConverter.GetBytes(1L)),
            []);

    private sealed class RecordingClient : IFxAdministrationApiClient
    {
        public int CreateCurrencyCalls { get; private set; }
        public int RecordRateCalls { get; private set; }
        public int ReverseCalls { get; private set; }
        public CreateCurrencyRequest? LastCreateCurrency { get; private set; }
        public RecordExchangeRateRequest? LastRate { get; private set; }
        public ReverseFxRevaluationRequest? LastReverse { get; private set; }
        public bool Reject { get; init; }

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<IReadOnlyList<CurrencyResponse>> ListCurrenciesAsync(
            CancellationToken cancellationToken)
        {
            RejectIfRequired();
            return Task.FromResult<IReadOnlyList<CurrencyResponse>>(
                [
                    new("JOD", 3, true, RowVersion(1)),
                    new("USD", 2, true, RowVersion(2))
                ]);
        }

        public Task<CurrencyResponse> CreateCurrencyAsync(
            CreateCurrencyRequest request,
            CancellationToken cancellationToken)
        {
            CreateCurrencyCalls++;
            LastCreateCurrency = request;
            RejectIfRequired();
            return Task.FromResult(new CurrencyResponse(
                request.Code,
                request.Scale,
                true,
                RowVersion(3)));
        }

        public Task<CurrencyResponse> SetCurrencyStateAsync(
            string code,
            SetCurrencyStateRequest request,
            CancellationToken cancellationToken)
        {
            RejectIfRequired();
            return Task.FromResult(new CurrencyResponse(
                code,
                2,
                request.IsActive,
                RowVersion(4)));
        }

        public Task<IReadOnlyList<ExchangeRateResponse>> ListExchangeRatesAsync(
            CancellationToken cancellationToken)
        {
            RejectIfRequired();
            return Task.FromResult<IReadOnlyList<ExchangeRateResponse>>(
                [
                    new(
                        10,
                        "USD",
                        "JOD",
                        0.710m,
                        new DateOnly(2026, 12, 30),
                        "CBJ-DAILY",
                        "CBJ-2026-12-30",
                        DateTime.UtcNow,
                        RowVersion(1))
                ]);
        }

        public Task<ExchangeRateResponse> RecordExchangeRateAsync(
            RecordExchangeRateRequest request,
            CancellationToken cancellationToken)
        {
            RecordRateCalls++;
            LastRate = request;
            RejectIfRequired();
            return Task.FromResult(new ExchangeRateResponse(
                11,
                request.TransactionCurrencyCode,
                request.BaseCurrencyCode,
                request.Rate,
                request.EffectiveDate,
                request.Source,
                request.SourceReference,
                DateTime.UtcNow,
                RowVersion(2)));
        }

        public Task<FxRevaluationPageResponse> ListRevaluationsAsync(
            CancellationToken cancellationToken)
        {
            RejectIfRequired();
            return Task.FromResult(new FxRevaluationPageResponse([Run("Posted")], null));
        }

        public Task<FxRevaluationMutationResponse> ReverseRevaluationAsync(
            long runId,
            ReverseFxRevaluationRequest request,
            CancellationToken cancellationToken)
        {
            ReverseCalls++;
            LastReverse = request;
            RejectIfRequired();
            return Task.FromResult(new FxRevaluationMutationResponse(
                runId,
                "FY2026-USD-AR",
                "Reversed",
                100,
                "FXR-2026-000001",
                101,
                "RX-2027-000001",
                request.PostingDate,
                2m,
                2m,
                RowVersion(2)));
        }

        private void RejectIfRequired()
        {
            if (Reject)
            {
                throw new FxAdministrationApiException(HttpStatusCode.Forbidden, "{}");
            }
        }

        private static string RowVersion(long value) =>
            Convert.ToBase64String(BitConverter.GetBytes(value));
    }
}
