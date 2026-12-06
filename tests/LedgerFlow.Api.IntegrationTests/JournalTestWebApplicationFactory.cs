using LedgerFlow.Application.Accounting;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Parties;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class JournalTestWebApplicationFactory : SecurityTestWebApplicationFactory
{
    public JournalTestWebApplicationFactory()
    {
        var year = FiscalStore.CreateFiscalYearAsync(
                1,
                1,
                Guid.Parse("105f6811-2ab8-48e5-89ff-81384125fd31"),
                new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
                new CreateFiscalYearCommand(
                    "FY2026",
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31),
                    true),
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        FiscalYearId = year.FiscalYear?.Id
            ?? throw new InvalidOperationException("Journal API test fiscal year was not created.");

        var periods = FiscalStore.CreatePeriodsAsync(
                1,
                FiscalYearId,
                1,
                Guid.Parse("2554e303-b16d-44b3-9354-c086e1211814"),
                new DateTime(2026, 1, 1, 0, 0, 1, DateTimeKind.Utc),
                FiscalPeriodRules.GeneratePeriods(
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 12, 31)),
                CancellationToken.None)
            .GetAwaiter()
            .GetResult();

        PeriodId = periods.Periods
            .Single(period => period.PeriodNo == 12)
            .Id;
    }

    public TestAccountStore AccountStore { get; } = new();

    public TestPartyStore PartyStore { get; } = new();

    public TestFiscalPeriodStore FiscalStore { get; } = new();

    public TestJournalStore JournalStore { get; } = new();

    public long FiscalYearId { get; }

    public long PeriodId { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IAccountStore>();
            services.AddSingleton<IAccountStore>(AccountStore);

            services.RemoveAll<IPartyStore>();
            services.AddSingleton<IPartyStore>(PartyStore);

            services.RemoveAll<IFiscalPeriodStore>();
            services.AddSingleton<IFiscalPeriodStore>(FiscalStore);

            services.RemoveAll<IJournalStore>();
            services.AddSingleton<IJournalStore>(JournalStore);
        });
    }
}

public sealed class TestJournalStore : IJournalStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, JournalSnapshot> _journals = [];
    private readonly HashSet<Guid> _commands = [];
    private long _nextJournalId = 1000;
    private long _rowVersion = 100;
    private long _nextJournalNumber = 1;

    public Task<JournalSnapshot?> GetAsync(
        long companyId,
        long journalId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<JournalSnapshot?>(
                _journals.TryGetValue(journalId, out var journal) &&
                journal.CompanyId == companyId
                    ? Clone(journal)
                    : null);
        }
    }

    public Task<JournalStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var id = ++_nextJournalId;
            var snapshot = Snapshot(
                id,
                companyId,
                userId,
                occurredAtUtc,
                mutation,
                NextRowVersion());
            _journals[id] = snapshot;

            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                Clone(snapshot)));
        }
    }

    public Task<JournalStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        JournalDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            var updated = Snapshot(
                journalId,
                companyId,
                existing.CreatedByUserId,
                existing.CreatedAtUtc,
                mutation,
                NextRowVersion());
            _journals[journalId] = updated;

            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                Clone(updated)));
        }
    }

    public Task<JournalStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.NotFound,
                    null));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.LifecycleConflict,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalStoreWriteResult(
                    JournalStoreWriteStatus.ConcurrencyConflict,
                    null));
            }

            _journals.Remove(journalId);
            return Task.FromResult(new JournalStoreWriteResult(
                JournalStoreWriteStatus.Success,
                null));
        }
    }

    public Task<JournalPostStoreResult> PostDraftAsync(
        long companyId,
        long journalId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_commands.Contains(commandId))
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.CommandConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.CommandIdReuseMismatch,
                        "CommandId has already been used.")]));
            }

            if (!_journals.TryGetValue(journalId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.NotFound,
                    null,
                    []));
            }

            if (existing.Status != JournalStatus.Draft)
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.LifecycleConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.JournalAlreadyPosted,
                        "Only a Draft Journal may be posted.")]));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new JournalPostStoreResult(
                    JournalPostStoreStatus.ConcurrencyConflict,
                    null,
                    [new JournalIssue(
                        JournalIssueCodes.ConcurrencyConflict,
                        "Journal rowversion is stale.")]));
            }

            _commands.Add(commandId);
            var posted = existing with
            {
                JournalNo = $"JV-2026-{(_nextJournalNumber++).ToString("D6", System.Globalization.CultureInfo.InvariantCulture)}",
                Status = JournalStatus.Posted,
                PostedByUserId = userId,
                PostedAtUtc = occurredAtUtc,
                RowVersion = NextRowVersion()
            };
            _journals[journalId] = posted;

            return Task.FromResult(new JournalPostStoreResult(
                JournalPostStoreStatus.Success,
                Clone(posted),
                []));
        }
    }

    private byte[] NextRowVersion()
    {
        _rowVersion++;
        return BitConverter.GetBytes(_rowVersion);
    }

    private static JournalSnapshot Snapshot(
        long id,
        long companyId,
        long createdByUserId,
        DateTime createdAtUtc,
        JournalDraftMutation mutation,
        byte[] rowVersion) =>
        new(
            id,
            companyId,
            null,
            mutation.JournalType,
            mutation.DocumentDate,
            mutation.PostingDate,
            mutation.FiscalYearId,
            mutation.AccountingPeriodId,
            mutation.ReferenceNo,
            mutation.Description,
            JournalStatus.Draft,
            mutation.TotalDebit,
            mutation.TotalCredit,
            createdByUserId,
            createdAtUtc,
            null,
            null,
            rowVersion,
            mutation.Lines
                .Select(line => new JournalLineSnapshot(
                    line.LineNo,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Debit,
                    line.Credit,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private static JournalSnapshot Clone(JournalSnapshot journal) =>
        journal with
        {
            RowVersion = journal.RowVersion.ToArray(),
            Lines = journal.Lines
                .Select(line => line with { })
                .ToArray()
        };
}
