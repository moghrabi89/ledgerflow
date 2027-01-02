using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Application.Tests;

public sealed class FiscalPeriodServiceTests
{
    [Fact]
    public async Task ResolvePostingPeriodIsDeterministicForSingleOpenCandidate()
    {
        var period = Period(10, AccountingPeriodStatus.Open);
        var service = new FiscalPeriodService(new ResolverStore(
            [new PostingPeriodCandidate(period, FiscalYearStatus.Open)]));

        var result = await service.ResolvePostingPeriodAsync(
            1,
            new DateOnly(2026, 6, 15),
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.Success, result.Status);
        Assert.Equal(10, result.Value?.Id);
    }

    [Fact]
    public async Task LockedPeriodRejectsPostingDateResolution()
    {
        var period = Period(10, AccountingPeriodStatus.Locked);
        var service = new FiscalPeriodService(new ResolverStore(
            [new PostingPeriodCandidate(period, FiscalYearStatus.Open)]));

        var result = await service.ResolvePostingPeriodAsync(
            1,
            new DateOnly(2026, 6, 15),
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.PeriodLocked, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task SoftClosedPeriodRejectsPostingDateResolution()
    {
        var period = Period(10, AccountingPeriodStatus.SoftClosed);
        var service = new FiscalPeriodService(new ResolverStore(
            [new PostingPeriodCandidate(period, FiscalYearStatus.Open)]));

        var result = await service.ResolvePostingPeriodAsync(
            1,
            new DateOnly(2026, 6, 15),
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.PeriodLocked, result.Status);
        Assert.Null(result.Value);
    }

    [Fact]
    public async Task MultipleMatchingPeriodsAreIntegrityConflict()
    {
        var service = new FiscalPeriodService(new ResolverStore(
            [
                new PostingPeriodCandidate(Period(10, AccountingPeriodStatus.Open), FiscalYearStatus.Open),
                new PostingPeriodCandidate(Period(11, AccountingPeriodStatus.Open), FiscalYearStatus.Open)
            ]));

        var result = await service.ResolvePostingPeriodAsync(
            1,
            new DateOnly(2026, 6, 15),
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.Conflict, result.Status);
    }

    [Fact]
    public async Task StructuralAndLockPermissionsAreIndependent()
    {
        var store = new ResolverStore([]);
        var service = new FiscalPeriodService(store);

        var create = await service.CreateFiscalYearAsync(
            Actor(PermissionKeys.PeriodsLock),
            new CreateFiscalYearCommand(
                "FY2026",
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 12, 31),
                false),
            TestContext.Current.CancellationToken);

        var lockResult = await service.LockPeriodAsync(
            Actor(PermissionKeys.SettingsManage),
            1,
            BitConverter.GetBytes(1L),
            "Close",
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.Forbidden, create.Status);
        Assert.Equal(FiscalPeriodOperationStatus.Forbidden, lockResult.Status);
    }

    [Fact]
    public async Task ReopenPeriodRejectsFormallyClosedPeriodRequiringGovernedReopen()
    {
        var lockedPeriod = Period(10, AccountingPeriodStatus.Locked);
        var store = new ReopenGuardStore(lockedPeriod, requiresGovernedReopen: true);
        var service = new FiscalPeriodService(store);

        var result = await service.ReopenPeriodAsync(
            Actor(PermissionKeys.PeriodsReopen),
            lockedPeriod.Id,
            lockedPeriod.RowVersion,
            "Bypass attempt",
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.Conflict, result.Status);
        Assert.Contains(
            result.Errors,
            error => error.Contains("Period Close reopen", StringComparison.Ordinal));
        Assert.Equal(0, store.SetLockStateCalls);
    }

    [Fact]
    public async Task ReopenPeriodAllowsLegacyLockedPeriodWithoutCompletedCloseRun()
    {
        var lockedPeriod = Period(10, AccountingPeriodStatus.Locked);
        var store = new ReopenGuardStore(lockedPeriod, requiresGovernedReopen: false);
        var service = new FiscalPeriodService(store);

        var result = await service.ReopenPeriodAsync(
            Actor(PermissionKeys.PeriodsReopen),
            lockedPeriod.Id,
            lockedPeriod.RowVersion,
            "Manual unlock",
            TestContext.Current.CancellationToken);

        Assert.Equal(FiscalPeriodOperationStatus.Success, result.Status);
        Assert.Equal(AccountingPeriodStatus.Open, result.Value?.Status);
        Assert.Equal(1, store.SetLockStateCalls);
    }

    private static FiscalPeriodActor Actor(params string[] permissions) =>
        new(
            1,
            10,
            new HashSet<string>(permissions, StringComparer.Ordinal),
            Guid.Parse("361ed987-c22f-4635-9cf8-6c7c07616d2c"),
            new DateTime(2026, 12, 6, 15, 0, 0, DateTimeKind.Utc));

    private static AccountingPeriodSnapshot Period(
        long id,
        AccountingPeriodStatus status) =>
        new(
            id,
            1,
            1,
            6,
            "Period 06",
            new DateOnly(2026, 6, 1),
            new DateOnly(2026, 6, 30),
            status,
            status == AccountingPeriodStatus.Locked
                ? new DateTime(2026, 7, 1, 0, 0, 0, DateTimeKind.Utc)
                : null,
            status == AccountingPeriodStatus.Locked ? 10 : null,
            status == AccountingPeriodStatus.Locked ? "Closed" : null,
            BitConverter.GetBytes(id));

    private sealed class ResolverStore(
        IReadOnlyList<PostingPeriodCandidate> candidates) : IFiscalPeriodStore
    {
        public Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
            long companyId,
            DateOnly postingDate,
            CancellationToken cancellationToken) =>
            Task.FromResult(candidates);

        public Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FiscalYearSnapshot>>([]);

        public Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountingPeriodSnapshot>>([]);

        public Task<FiscalYearSnapshot?> GetFiscalYearAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<FiscalYearSnapshot?>(null);

        public Task<FiscalYearStoreResult> CreateFiscalYearAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CreateFiscalYearCommand command,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Create should not reach the store without Settings.Manage.");

        public Task<PeriodSetStoreResult> CreatePeriodsAsync(
            long companyId,
            long fiscalYearId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            IReadOnlyList<AccountingPeriodDefinition> periods,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPeriodSnapshot?> GetPeriodAsync(
            long companyId,
            long periodId,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Lock should not reach the store without Periods.Lock.");

        public Task<PeriodStoreResult> SetPeriodLockStateAsync(
            long companyId,
            long periodId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            bool locked,
            string reason,
            byte[] expectedRowVersion,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class ReopenGuardStore(
        AccountingPeriodSnapshot period,
        bool requiresGovernedReopen) : IFiscalPeriodStore
    {
        public int SetLockStateCalls { get; private set; }

        public Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
            long companyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FiscalYearSnapshot>>([]);

        public Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<AccountingPeriodSnapshot>>([period]);

        public Task<FiscalYearSnapshot?> GetFiscalYearAsync(
            long companyId,
            long fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<FiscalYearSnapshot?>(null);

        public Task<FiscalYearStoreResult> CreateFiscalYearAsync(
            long companyId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            CreateFiscalYearCommand command,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<PeriodSetStoreResult> CreatePeriodsAsync(
            long companyId,
            long fiscalYearId,
            long userId,
            Guid correlationId,
            DateTime occurredAtUtc,
            IReadOnlyList<AccountingPeriodDefinition> periods,
            CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<AccountingPeriodSnapshot?> GetPeriodAsync(
            long companyId,
            long periodId,
            CancellationToken cancellationToken) =>
            Task.FromResult<AccountingPeriodSnapshot?>(periodId == period.Id ? period : null);

        public Task<bool> RequiresGovernedReopenAsync(
            long companyId,
            long periodId,
            DateTime occurredAtUtc,
            CancellationToken cancellationToken) =>
            Task.FromResult(requiresGovernedReopen);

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
            SetLockStateCalls++;
            var updated = period with
            {
                Status = locked ? AccountingPeriodStatus.Locked : AccountingPeriodStatus.Open,
                LockedAtUtc = locked ? occurredAtUtc : null,
                LockedByUserId = locked ? userId : null,
                LockReason = locked ? reason : null
            };
            return Task.FromResult(new PeriodStoreResult(FiscalPeriodStoreStatus.Success, updated));
        }

        public Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
            long companyId,
            DateOnly postingDate,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<PostingPeriodCandidate>>([]);
    }
}
