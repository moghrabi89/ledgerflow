using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Domain.FiscalPeriods;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FiscalPeriodTestWebApplicationFactory : AccountTestWebApplicationFactory
{
    public TestFiscalPeriodStore FiscalStore { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IFiscalPeriodStore>();
            services.AddSingleton<IFiscalPeriodStore>(FiscalStore);
        });
    }
}

public sealed class TestFiscalPeriodStore : IFiscalPeriodStore
{
    private readonly object _gate = new();
    private readonly Dictionary<long, FiscalYearSnapshot> _years = [];
    private readonly Dictionary<long, AccountingPeriodSnapshot> _periods = [];
    private long _nextYearId = 100;
    private long _nextPeriodId = 1000;
    private long _rowVersion = 500;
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

    public Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<FiscalYearSnapshot>>(
                _years.Values
                    .Where(year => year.CompanyId == companyId)
                    .OrderByDescending(year => year.StartDate)
                    .Select(Clone)
                    .ToArray());
        }
    }

    public Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<IReadOnlyList<AccountingPeriodSnapshot>>(
                _periods.Values
                    .Where(period =>
                        period.CompanyId == companyId &&
                        period.FiscalYearId == fiscalYearId)
                    .OrderBy(period => period.PeriodNo)
                    .Select(Clone)
                    .ToArray());
        }
    }

    public Task<FiscalYearSnapshot?> GetFiscalYearAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<FiscalYearSnapshot?>(
                _years.TryGetValue(fiscalYearId, out var year) &&
                year.CompanyId == companyId
                    ? Clone(year)
                    : null);
        }
    }

    public Task<FiscalYearStoreResult> CreateFiscalYearAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CreateFiscalYearCommand command,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (_years.Values.Any(year =>
                    year.CompanyId == companyId &&
                    string.Equals(year.Code, command.Code, StringComparison.Ordinal)))
            {
                return Task.FromResult(new FiscalYearStoreResult(
                    FiscalPeriodStoreStatus.DuplicateCode,
                    null));
            }

            if (_years.Values.Any(year =>
                    year.CompanyId == companyId &&
                    year.StartDate <= command.EndDate &&
                    year.EndDate >= command.StartDate))
            {
                return Task.FromResult(new FiscalYearStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "Fiscal year overlaps an existing fiscal year."));
            }

            if (command.IsCurrent &&
                _years.Values.Any(year => year.CompanyId == companyId && year.IsCurrent))
            {
                return Task.FromResult(new FiscalYearStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "A current fiscal year already exists."));
            }

            var id = ++_nextYearId;
            var year = new FiscalYearSnapshot(
                id,
                companyId,
                command.Code,
                command.StartDate,
                command.EndDate,
                FiscalYearStatus.Open,
                command.IsCurrent,
                NextRowVersion());
            _years[id] = year;
            _auditCount++;

            return Task.FromResult(new FiscalYearStoreResult(
                FiscalPeriodStoreStatus.Success,
                Clone(year)));
        }
    }

    public Task<PeriodSetStoreResult> CreatePeriodsAsync(
        long companyId,
        long fiscalYearId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        IReadOnlyList<AccountingPeriodDefinition> periods,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_years.TryGetValue(fiscalYearId, out var year) ||
                year.CompanyId != companyId)
            {
                return Task.FromResult(new PeriodSetStoreResult(
                    FiscalPeriodStoreStatus.NotFound,
                    []));
            }

            if (_periods.Values.Any(period =>
                    period.CompanyId == companyId &&
                    period.FiscalYearId == fiscalYearId))
            {
                return Task.FromResult(new PeriodSetStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    [],
                    "Accounting periods already exist."));
            }

            var created = periods.Select(definition =>
            {
                var id = ++_nextPeriodId;
                var period = new AccountingPeriodSnapshot(
                    id,
                    companyId,
                    fiscalYearId,
                    definition.PeriodNo,
                    definition.Name,
                    definition.StartDate,
                    definition.EndDate,
                    AccountingPeriodStatus.Open,
                    null,
                    null,
                    null,
                    NextRowVersion());
                _periods[id] = period;
                return Clone(period);
            }).ToArray();

            _auditCount++;
            return Task.FromResult(new PeriodSetStoreResult(
                FiscalPeriodStoreStatus.Success,
                created));
        }
    }

    public Task<AccountingPeriodSnapshot?> GetPeriodAsync(
        long companyId,
        long periodId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            return Task.FromResult<AccountingPeriodSnapshot?>(
                _periods.TryGetValue(periodId, out var period) &&
                period.CompanyId == companyId
                    ? Clone(period)
                    : null);
        }
    }

    public Task<PeriodStoreResult> SetPeriodLockStateAsync(
        long companyId,
        long periodId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool locked,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (!_periods.TryGetValue(periodId, out var existing) ||
                existing.CompanyId != companyId)
            {
                return Task.FromResult(new PeriodStoreResult(
                    FiscalPeriodStoreStatus.NotFound,
                    null));
            }

            if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
            {
                return Task.FromResult(new PeriodStoreResult(
                    FiscalPeriodStoreStatus.ConcurrencyConflict,
                    null));
            }

            var updated = existing with
            {
                Status = locked
                    ? AccountingPeriodStatus.Locked
                    : AccountingPeriodStatus.Open,
                LockedAtUtc = locked ? occurredAtUtc : null,
                LockedByUserId = locked ? userId : null,
                LockReason = locked ? reason : null,
                RowVersion = NextRowVersion()
            };
            _periods[periodId] = updated;
            _auditCount++;

            return Task.FromResult(new PeriodStoreResult(
                FiscalPeriodStoreStatus.Success,
                Clone(updated)));
        }
    }

    public Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            var result = (
                from period in _periods.Values
                join year in _years.Values on period.FiscalYearId equals year.Id
                where period.CompanyId == companyId &&
                      year.CompanyId == companyId &&
                      period.StartDate <= postingDate &&
                      period.EndDate >= postingDate
                orderby period.StartDate, period.Id
                select new PostingPeriodCandidate(Clone(period), year.Status))
                .ToArray();

            return Task.FromResult<IReadOnlyList<PostingPeriodCandidate>>(result);
        }
    }

    private byte[] NextRowVersion()
    {
        _rowVersion++;
        return BitConverter.GetBytes(_rowVersion);
    }

    private static FiscalYearSnapshot Clone(FiscalYearSnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };

    private static AccountingPeriodSnapshot Clone(AccountingPeriodSnapshot value) =>
        value with { RowVersion = value.RowVersion.ToArray() };
}
