using LedgerFlow.Application.Currencies;
using LedgerFlow.Domain.Currencies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FxAdministrationTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public TestFxAdministrationStore FxStore { get; } = new();
    public TestFxRevaluationStore RevaluationStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IFxAdministrationStore>();
            services.AddSingleton<IFxAdministrationStore>(FxStore);
            services.RemoveAll<IFxRevaluationStore>();
            services.AddSingleton<IFxRevaluationStore>(RevaluationStore);
        });
    }
}

public sealed class TestFxAdministrationStore : IFxAdministrationStore
{
    private readonly List<CurrencyAdministrationSnapshot> _currencies =
    [
        new("JOD", 3, true, BitConverter.GetBytes(1L)),
        new("USD", 2, true, BitConverter.GetBytes(2L))
    ];

    private readonly List<ExchangeRateAdministrationSnapshot> _rates =
    [
        new(
            10,
            "USD",
            "JOD",
            0.710m,
            new DateOnly(2026, 12, 30),
            "CBJ-DAILY",
            "CBJ-2026-12-30",
            new DateTime(2026, 12, 30, 18, 0, 0, DateTimeKind.Utc),
            BitConverter.GetBytes(1L))
    ];

    public Task<IReadOnlyList<CurrencyAdministrationSnapshot>> ListCurrenciesAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<CurrencyAdministrationSnapshot>>(
            _currencies.Select(Clone).ToArray());

    public Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> CreateCurrencyAsync(
        FxAdministrationActor actor,
        CurrencyDefinition currency,
        CancellationToken cancellationToken)
    {
        var snapshot = new CurrencyAdministrationSnapshot(
            currency.Code,
            currency.Scale,
            true,
            BitConverter.GetBytes(_currencies.Count + 2L));
        _currencies.Add(snapshot);
        return Task.FromResult(Success(Clone(snapshot)));
    }

    public Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> SetCurrencyStateAsync(
        FxAdministrationActor actor,
        SetCurrencyStateAdministrationCommand command,
        CancellationToken cancellationToken)
    {
        var index = _currencies.FindIndex(item => item.Code == command.Code);
        if (index < 0)
        {
            return Task.FromResult(new FxAdministrationResult<CurrencyAdministrationSnapshot>(
                FxAdministrationStatus.NotFound,
                null,
                [new FxAdministrationIssue("RESOURCE_NOT_FOUND", "Currency was not found.")]));
        }

        var current = _currencies[index];
        if (!current.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Task.FromResult(new FxAdministrationResult<CurrencyAdministrationSnapshot>(
                FxAdministrationStatus.ConcurrencyConflict,
                null,
                [new FxAdministrationIssue("CONCURRENCY_CONFLICT", "Currency changed.")]));
        }

        var updated = current with
        {
            IsActive = command.IsActive,
            RowVersion = BitConverter.GetBytes(BitConverter.ToInt64(current.RowVersion, 0) + 1)
        };
        _currencies[index] = updated;
        return Task.FromResult(Success(Clone(updated)));
    }

    public Task<IReadOnlyList<ExchangeRateAdministrationSnapshot>> ListExchangeRatesAsync(
        long companyId,
        string? transactionCurrencyCode,
        DateOnly? effectiveFrom,
        DateOnly? effectiveTo,
        int limit,
        CancellationToken cancellationToken)
    {
        var query = _rates.AsEnumerable();
        if (transactionCurrencyCode is not null)
        {
            query = query.Where(item => item.TransactionCurrencyCode == transactionCurrencyCode);
        }

        return Task.FromResult<IReadOnlyList<ExchangeRateAdministrationSnapshot>>(
            query.Take(limit).Select(Clone).ToArray());
    }

    public Task<FxAdministrationResult<ExchangeRateAdministrationSnapshot>> RecordExchangeRateAsync(
        FxAdministrationActor actor,
        ExchangeRateQuote quote,
        CancellationToken cancellationToken)
    {
        var existing = _rates.FirstOrDefault(item =>
            item.TransactionCurrencyCode == quote.TransactionCurrencyCode &&
            item.BaseCurrencyCode == quote.BaseCurrencyCode &&
            item.EffectiveDate == quote.EffectiveDate &&
            item.Source == quote.Source &&
            item.SourceReference == quote.SourceReference);
        if (existing is not null)
        {
            return Task.FromResult(
                existing.Rate == quote.Rate
                    ? Success(Clone(existing))
                    : new FxAdministrationResult<ExchangeRateAdministrationSnapshot>(
                        FxAdministrationStatus.Conflict,
                        null,
                        [new FxAdministrationIssue(
                            "EXCHANGE_RATE_IDENTITY_CONFLICT",
                            "Rate identity conflict.")]));
        }

        var snapshot = new ExchangeRateAdministrationSnapshot(
            _rates.Count + 20,
            quote.TransactionCurrencyCode,
            quote.BaseCurrencyCode,
            quote.Rate,
            quote.EffectiveDate,
            quote.Source,
            quote.SourceReference,
            actor.OccurredAtUtc,
            BitConverter.GetBytes(_rates.Count + 2L));
        _rates.Insert(0, snapshot);
        return Task.FromResult(Success(Clone(snapshot)));
    }

    public Task<FxRevaluationPage> ListRevaluationRunsAsync(
        long companyId,
        long? beforeId,
        int pageSize,
        CancellationToken cancellationToken) =>
        Task.FromResult(new FxRevaluationPage([Run()], null));

    public Task<FxRevaluationRunAdministrationSnapshot?> GetRevaluationRunAsync(
        long companyId,
        long runId,
        CancellationToken cancellationToken) =>
        Task.FromResult<FxRevaluationRunAdministrationSnapshot?>(
            runId == 42 ? Run() : null);

    private static FxRevaluationRunAdministrationSnapshot Run() =>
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
            FxRevaluationRunStatus.Posted,
            100,
            "FXR-2026-000001",
            null,
            null,
            1,
            new DateTime(2026, 12, 31, 20, 0, 0, DateTimeKind.Utc),
            null,
            null,
            BitConverter.GetBytes(1L),
            [
                new FxRevaluationLineSnapshot(
                    55,
                    FxExposureKind.Receivable,
                    100m,
                    70m,
                    72m,
                    2m,
                    true)
            ]);

    private static CurrencyAdministrationSnapshot Clone(CurrencyAdministrationSnapshot item) =>
        item with { RowVersion = item.RowVersion.ToArray() };

    private static ExchangeRateAdministrationSnapshot Clone(ExchangeRateAdministrationSnapshot item) =>
        item with { RowVersion = item.RowVersion.ToArray() };

    private static FxAdministrationResult<T> Success<T>(T value) =>
        new(FxAdministrationStatus.Success, value, []);
}

public sealed class TestFxRevaluationStore : IFxRevaluationStore
{
    public int PostCalls { get; private set; }
    public int ReverseCalls { get; private set; }

    public Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
        FxRevaluationActor actor,
        PostFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        PostCalls++;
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
                BitConverter.GetBytes(1L)),
            []));
    }

    public Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
        FxRevaluationActor actor,
        long runId,
        ReverseFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        ReverseCalls++;
        return Task.FromResult(new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
            FxRevaluationOperationStatus.Success,
            new FxRevaluationReversalOutcomeSnapshot(
                runId,
                "FY2026-USD-AR",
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
                BitConverter.GetBytes(2L)),
            []));
    }
}
