using LedgerFlow.Application.Currencies;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Application.Tests;

public sealed class FxAdministrationServiceTests
{
    [Fact]
    public async Task CurrencyMutationRequiresDedicatedPermission()
    {
        var store = new RecordingStore();
        var service = new FxAdministrationService(
            store,
            new FxRevaluationService(new RecordingRevaluationStore()));
        var actor = Actor(PermissionKeys.CurrenciesView);

        var result = await service.CreateCurrencyAsync(
            actor,
            new CreateCurrencyAdministrationCommand("USD", 2),
            TestContext.Current.CancellationToken);

        Assert.Equal(FxAdministrationStatus.Forbidden, result.Status);
        Assert.False(store.CreateCurrencyCalled);
    }

    [Fact]
    public async Task CurrencyCreateNormalizesCodeAndUsesGovernedPrecisionValidation()
    {
        var store = new RecordingStore();
        var service = new FxAdministrationService(
            store,
            new FxRevaluationService(new RecordingRevaluationStore()));

        var result = await service.CreateCurrencyAsync(
            Actor(PermissionKeys.CurrenciesManage),
            new CreateCurrencyAdministrationCommand(" usd ", 2),
            TestContext.Current.CancellationToken);

        Assert.Equal(FxAdministrationStatus.Success, result.Status);
        Assert.True(store.CreateCurrencyCalled);
        Assert.Equal("USD", store.LastCurrency!.Code);

        var invalid = await service.CreateCurrencyAsync(
            Actor(PermissionKeys.CurrenciesManage),
            new CreateCurrencyAdministrationCommand("EU", 9),
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.ValidationFailed, invalid.Status);
    }

    [Fact]
    public async Task RateWriteRequiresCanonicalQuoteAndPermission()
    {
        var store = new RecordingStore();
        var service = new FxAdministrationService(
            store,
            new FxRevaluationService(new RecordingRevaluationStore()));

        var denied = await service.RecordExchangeRateAsync(
            Actor(PermissionKeys.CurrenciesView),
            new RecordExchangeRateAdministrationCommand(
                Quote("USD", "JOD", 0.71m)),
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.Forbidden, denied.Status);

        var valid = await service.RecordExchangeRateAsync(
            Actor(PermissionKeys.CurrenciesManage),
            new RecordExchangeRateAdministrationCommand(
                Quote(" usd ", " jod ", 0.71m)),
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.Success, valid.Status);
        Assert.Equal("USD", store.LastQuote!.TransactionCurrencyCode);
        Assert.Equal("JOD", store.LastQuote.BaseCurrencyCode);
    }

    [Fact]
    public async Task RevaluationPostAndReverseUseIndependentPermissions()
    {
        var revaluationStore = new RecordingRevaluationStore();
        var service = new FxAdministrationService(
            new RecordingStore(),
            new FxRevaluationService(revaluationStore));

        var command = new PostFxRevaluationCommand(
            Guid.Parse("08b4d42a-a9a1-4ab9-a79f-87189cb71201"),
            "FY2026-USD",
            new DateOnly(2026, 12, 31),
            new DateOnly(2026, 12, 31),
            Quote("USD", "JOD", 0.72m),
            null,
            10,
            11,
            [
                new FxRevaluationExposureCommand(
                    1,
                    FxExposureKind.Receivable,
                    new CurrencyAmount("USD", 100m),
                    new CurrencyAmount("JOD", 70m))
            ]);

        var denied = await service.PostRevaluationAsync(
            Actor(PermissionKeys.FxRevaluationView),
            command,
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.Forbidden, denied.Status);
        Assert.False(revaluationStore.PostCalled);

        var posted = await service.PostRevaluationAsync(
            Actor(PermissionKeys.FxRevaluationPost),
            command,
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.Success, posted.Status);
        Assert.True(revaluationStore.PostCalled);

        var reverseDenied = await service.ReverseRevaluationAsync(
            Actor(PermissionKeys.FxRevaluationPost),
            42,
            new ReverseFxRevaluationCommand(
                Guid.NewGuid(),
                new DateOnly(2027, 1, 1),
                "Reverse",
                Convert.FromHexString("0102030405060708")),
            TestContext.Current.CancellationToken);
        Assert.Equal(FxAdministrationStatus.Forbidden, reverseDenied.Status);
        Assert.False(revaluationStore.ReverseCalled);
    }

    [Fact]
    public async Task RevaluationListValidationRejectsInvalidCursorAndPageSize()
    {
        var service = new FxAdministrationService(
            new RecordingStore(),
            new FxRevaluationService(new RecordingRevaluationStore()));

        var result = await service.ListRevaluationRunsAsync(
            Actor(PermissionKeys.FxRevaluationView),
            0,
            500,
            TestContext.Current.CancellationToken);

        Assert.Equal(FxAdministrationStatus.ValidationFailed, result.Status);
    }

    private static FxAdministrationActor Actor(params string[] permissions) =>
        new(
            1,
            2,
            permissions.ToHashSet(StringComparer.Ordinal),
            Guid.Parse("e1f39eab-a721-4b6f-a3da-28f293b57ceb"),
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc));

    private static ExchangeRateQuote Quote(
        string transactionCurrency,
        string baseCurrency,
        decimal rate) =>
        new(
            transactionCurrency,
            baseCurrency,
            rate,
            new DateOnly(2026, 12, 31),
            "CBJ-DAILY",
            "CBJ-2026-12-31");

    private sealed class RecordingStore : IFxAdministrationStore
    {
        public bool CreateCurrencyCalled { get; private set; }
        public CurrencyDefinition? LastCurrency { get; private set; }
        public ExchangeRateQuote? LastQuote { get; private set; }

        public Task<IReadOnlyList<CurrencyAdministrationSnapshot>> ListCurrenciesAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CurrencyAdministrationSnapshot>>([]);

        public Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> CreateCurrencyAsync(
            FxAdministrationActor actor,
            CurrencyDefinition currency,
            CancellationToken cancellationToken)
        {
            CreateCurrencyCalled = true;
            LastCurrency = currency;
            return Task.FromResult(new FxAdministrationResult<CurrencyAdministrationSnapshot>(
                FxAdministrationStatus.Success,
                new CurrencyAdministrationSnapshot(
                    currency.Code,
                    currency.Scale,
                    true,
                    Convert.FromHexString("0102030405060708")),
                []));
        }

        public Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> SetCurrencyStateAsync(
            FxAdministrationActor actor,
            SetCurrencyStateAdministrationCommand command,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FxAdministrationResult<CurrencyAdministrationSnapshot>(
                FxAdministrationStatus.Success,
                new CurrencyAdministrationSnapshot(
                    command.Code,
                    2,
                    command.IsActive,
                    Convert.FromHexString("0102030405060708")),
                []));

        public Task<IReadOnlyList<ExchangeRateAdministrationSnapshot>> ListExchangeRatesAsync(
            long companyId,
            string? transactionCurrencyCode,
            DateOnly? effectiveFrom,
            DateOnly? effectiveTo,
            int limit,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<ExchangeRateAdministrationSnapshot>>([]);

        public Task<FxAdministrationResult<ExchangeRateAdministrationSnapshot>> RecordExchangeRateAsync(
            FxAdministrationActor actor,
            ExchangeRateQuote quote,
            CancellationToken cancellationToken)
        {
            LastQuote = quote;
            return Task.FromResult(new FxAdministrationResult<ExchangeRateAdministrationSnapshot>(
                FxAdministrationStatus.Success,
                new ExchangeRateAdministrationSnapshot(
                    1,
                    quote.TransactionCurrencyCode,
                    quote.BaseCurrencyCode,
                    quote.Rate,
                    quote.EffectiveDate,
                    quote.Source,
                    quote.SourceReference,
                    actor.OccurredAtUtc,
                    Convert.FromHexString("0102030405060708")),
                []));
        }

        public Task<FxRevaluationPage> ListRevaluationRunsAsync(
            long companyId,
            long? beforeId,
            int pageSize,
            CancellationToken cancellationToken) =>
            Task.FromResult(new FxRevaluationPage([], null));

        public Task<FxRevaluationRunAdministrationSnapshot?> GetRevaluationRunAsync(
            long companyId,
            long runId,
            CancellationToken cancellationToken) =>
            Task.FromResult<FxRevaluationRunAdministrationSnapshot?>(null);
    }

    private sealed class RecordingRevaluationStore : IFxRevaluationStore
    {
        public bool PostCalled { get; private set; }
        public bool ReverseCalled { get; private set; }

        public Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
            FxRevaluationActor actor,
            PostFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            PostCalled = true;
            return Task.FromResult(new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.Success,
                new FxRevaluationPostOutcomeSnapshot(
                    42,
                    command.RunKey,
                    FxRevaluationRunStatus.Posted,
                    100,
                    "FXR-2026-000001",
                    command.PostingDate,
                    2m,
                    2m,
                    actor.UserId,
                    actor.OccurredAtUtc,
                    Convert.FromHexString("0102030405060708")),
                []));
        }

        public Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
            FxRevaluationActor actor,
            long runId,
            ReverseFxRevaluationCommand command,
            CancellationToken cancellationToken)
        {
            ReverseCalled = true;
            return Task.FromResult(new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.Success,
                new FxRevaluationReversalOutcomeSnapshot(
                    runId,
                    "FY2026-USD",
                    FxRevaluationRunStatus.Reversed,
                    100,
                    101,
                    "RX-2027-000001",
                    command.PostingDate,
                    2m,
                    2m,
                    command.Reason,
                    actor.UserId,
                    actor.OccurredAtUtc,
                    Convert.FromHexString("1112131415161718")),
                []));
        }
    }
}
