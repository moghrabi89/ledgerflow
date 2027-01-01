using System.Data;
using System.Text.Json;
using LedgerFlow.Application.Closing;
using LedgerFlow.Application.FiscalPeriods;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.FiscalPeriods;

public sealed class EfFiscalPeriodStore(string? connectionString) : IFiscalPeriodStore
{
    private readonly string? _connectionString = connectionString;

    public async Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entities = await context.FiscalYears
            .AsNoTracking()
            .Where(year => year.CompanyId == companyId)
            .OrderByDescending(year => year.StartDate)
            .ThenBy(year => year.Code)
            .ToArrayAsync(cancellationToken);

        return entities.Select(ToSnapshot).ToArray();
    }

    public async Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entities = await context.AccountingPeriods
            .AsNoTracking()
            .Where(period =>
                period.CompanyId == companyId &&
                period.FiscalYearId == fiscalYearId)
            .OrderBy(period => period.PeriodNo)
            .ToArrayAsync(cancellationToken);

        return entities.Select(ToSnapshot).ToArray();
    }

    public async Task<FiscalYearSnapshot?> GetFiscalYearAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entity = await context.FiscalYears
            .AsNoTracking()
            .SingleOrDefaultAsync(
                year => year.CompanyId == companyId && year.Id == fiscalYearId,
                cancellationToken);

        return entity is null ? null : ToSnapshot(entity);
    }

    public async Task<FiscalYearStoreResult> CreateFiscalYearAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CreateFiscalYearCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        if (await context.FiscalYears.AnyAsync(
                year =>
                    year.CompanyId == companyId &&
                    year.StartDate <= command.EndDate &&
                    year.EndDate >= command.StartDate,
                cancellationToken))
        {
            return new FiscalYearStoreResult(
                FiscalPeriodStoreStatus.Conflict,
                null,
                "Fiscal year overlaps an existing fiscal year.");
        }

        if (command.IsCurrent &&
            await context.FiscalYears.AnyAsync(
                year => year.CompanyId == companyId && year.IsCurrent,
                cancellationToken))
        {
            return new FiscalYearStoreResult(
                FiscalPeriodStoreStatus.Conflict,
                null,
                "A current fiscal year already exists for the company.");
        }

        var entity = new FiscalYear
        {
            CompanyId = companyId,
            Code = command.Code,
            StartDate = command.StartDate,
            EndDate = command.EndDate,
            Status = (byte)FiscalYearStatus.Open,
            IsCurrent = command.IsCurrent,
            CreatedAtUtc = occurredAtUtc
        };

        context.FiscalYears.Add(entity);

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new FiscalYearStoreResult(
                FiscalPeriodStoreStatus.DuplicateCode,
                null);
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "FISCAL_YEAR_CREATED",
            EntityType = "FiscalYear",
            EntityId = entity.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = JsonSerializer.Serialize(new FiscalYearAuditState(
                entity.Code,
                entity.StartDate,
                entity.EndDate,
                entity.Status,
                entity.IsCurrent))
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new FiscalYearStoreResult(
            FiscalPeriodStoreStatus.Success,
            ToSnapshot(entity));
    }

    public async Task<PeriodSetStoreResult> CreatePeriodsAsync(
        long companyId,
        long fiscalYearId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        IReadOnlyList<AccountingPeriodDefinition> periods,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(periods);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var fiscalYear = await context.FiscalYears.SingleOrDefaultAsync(
            year => year.CompanyId == companyId && year.Id == fiscalYearId,
            cancellationToken);

        if (fiscalYear is null)
        {
            return new PeriodSetStoreResult(
                FiscalPeriodStoreStatus.NotFound,
                []);
        }

        if (await context.AccountingPeriods.AnyAsync(
                period =>
                    period.CompanyId == companyId &&
                    period.FiscalYearId == fiscalYearId,
                cancellationToken))
        {
            return new PeriodSetStoreResult(
                FiscalPeriodStoreStatus.Conflict,
                [],
                "Accounting periods have already been generated for this fiscal year.");
        }

        foreach (var definition in periods)
        {
            var overlaps = await context.AccountingPeriods.AnyAsync(
                period =>
                    period.CompanyId == companyId &&
                    period.StartDate <= definition.EndDate &&
                    period.EndDate >= definition.StartDate,
                cancellationToken);

            if (overlaps)
            {
                return new PeriodSetStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    [],
                    $"Period {definition.PeriodNo} overlaps an existing accounting period.");
            }
        }

        var entities = periods.Select(definition => new AccountingPeriod
        {
            CompanyId = companyId,
            FiscalYearId = fiscalYearId,
            PeriodNo = definition.PeriodNo,
            Name = definition.Name,
            StartDate = definition.StartDate,
            EndDate = definition.EndDate,
            Status = (byte)AccountingPeriodStatus.Open
        }).ToArray();

        context.AccountingPeriods.AddRange(entities);
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "ACCOUNTING_PERIODS_GENERATED",
            EntityType = "FiscalYear",
            EntityId = fiscalYearId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = JsonSerializer.Serialize(
                periods.Select(period => new PeriodDefinitionAuditState(
                    period.PeriodNo,
                    period.Name,
                    period.StartDate,
                    period.EndDate)).ToArray())
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return new PeriodSetStoreResult(
                FiscalPeriodStoreStatus.Conflict,
                [],
                "Generated accounting periods conflict with persisted fiscal data.");
        }

        await transaction.CommitAsync(cancellationToken);

        return new PeriodSetStoreResult(
            FiscalPeriodStoreStatus.Success,
            entities.Select(ToSnapshot).ToArray());
    }

    public async Task<AccountingPeriodSnapshot?> GetPeriodAsync(
        long companyId,
        long periodId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var entity = await context.AccountingPeriods
            .AsNoTracking()
            .SingleOrDefaultAsync(
                period => period.CompanyId == companyId && period.Id == periodId,
                cancellationToken);

        return entity is null ? null : ToSnapshot(entity);
    }

    public async Task<PeriodStoreResult> SetPeriodLockStateAsync(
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
        ArgumentNullException.ThrowIfNull(expectedRowVersion);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var entity = await context.AccountingPeriods.SingleOrDefaultAsync(
            period => period.CompanyId == companyId && period.Id == periodId,
            cancellationToken);

        if (entity is null)
        {
            return new PeriodStoreResult(FiscalPeriodStoreStatus.NotFound, null);
        }

        if (!entity.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new PeriodStoreResult(
                FiscalPeriodStoreStatus.ConcurrencyConflict,
                null);
        }

        if (!locked)
        {
            var fiscalYear = await context.FiscalYears
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    year => year.CompanyId == companyId && year.Id == entity.FiscalYearId,
                    cancellationToken);

            if (fiscalYear is not null &&
                (fiscalYear.ClosedAtUtc.HasValue || fiscalYear.Status != (byte)FiscalYearStatus.Open))
            {
                return new PeriodStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "Cannot reopen an accounting period in a closed fiscal year.");
            }

            var hasActiveYearEndClose = await context.YearEndCloseRuns
                .AsNoTracking()
                .AnyAsync(
                    run =>
                        run.CompanyId == companyId &&
                        run.FiscalYearId == entity.FiscalYearId &&
                        run.Status == (byte)YearEndCloseStatus.Completed,
                    cancellationToken);

            if (hasActiveYearEndClose)
            {
                return new PeriodStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "Cannot reopen an accounting period while an active year-end close exists.");
            }

            var hasClosedLaterPeriod = await context.AccountingPeriods
                .AsNoTracking()
                .AnyAsync(
                    period =>
                        period.CompanyId == companyId &&
                        period.FiscalYearId == entity.FiscalYearId &&
                        period.PeriodNo > entity.PeriodNo &&
                        period.Status != (byte)AccountingPeriodStatus.Open,
                    cancellationToken);

            if (hasClosedLaterPeriod)
            {
                return new PeriodStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    $"Cannot reopen period {entity.PeriodNo} while a later period is still SoftClosed or Locked.");
            }

            var hasCompletedPeriodClose = await context.PeriodCloseRuns
                .AsNoTracking()
                .AnyAsync(
                    run =>
                        run.CompanyId == companyId &&
                        run.AccountingPeriodId == entity.Id &&
                        run.Status == (byte)PeriodCloseRunStatus.Completed,
                    cancellationToken);

            if (hasCompletedPeriodClose)
            {
                return new PeriodStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "Cannot directly reopen a formally closed accounting period. Use the governed Period Close reopen workflow (PeriodCloseService.ReopenPeriodAsync).");
            }

            var hasReopenWorkflowPolicy = await context.WorkflowPolicies
                .AsNoTracking()
                .AnyAsync(
                    policy =>
                        policy.CompanyId == companyId &&
                        policy.PolicyKey == PeriodCloseService.PeriodReopenWorkflowPolicyKey &&
                        policy.IsActive &&
                        policy.EffectiveFromUtc <= occurredAtUtc &&
                        (policy.EffectiveToUtc == null || policy.EffectiveToUtc > occurredAtUtc),
                    cancellationToken);

            if (hasReopenWorkflowPolicy)
            {
                return new PeriodStoreResult(
                    FiscalPeriodStoreStatus.Conflict,
                    null,
                    "An active period-reopen workflow approval policy is configured. Use the governed Period Close reopen workflow (PeriodCloseService.ReopenPeriodAsync).");
            }
        }

        var before = PeriodAuditState.From(entity);
        context.Entry(entity).Property(period => period.RowVersion).OriginalValue = expectedRowVersion;

        entity.Status = locked
            ? (byte)AccountingPeriodStatus.Locked
            : (byte)AccountingPeriodStatus.Open;
        entity.LockedAtUtc = locked ? occurredAtUtc : null;
        entity.LockedByUserId = locked ? userId : null;
        entity.LockReason = locked ? reason : null;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = locked ? "PERIOD_LOCKED" : "PERIOD_REOPENED",
            EntityType = "AccountingPeriod",
            EntityId = entity.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            Reason = reason,
            BeforeJson = JsonSerializer.Serialize(before),
            AfterJson = JsonSerializer.Serialize(PeriodAuditState.From(entity))
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new PeriodStoreResult(
                FiscalPeriodStoreStatus.ConcurrencyConflict,
                null);
        }

        return new PeriodStoreResult(
            FiscalPeriodStoreStatus.Success,
            ToSnapshot(entity));
    }

    public async Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var candidates = await (
            from period in context.AccountingPeriods.AsNoTracking()
            join year in context.FiscalYears.AsNoTracking()
                on new { period.CompanyId, Id = period.FiscalYearId }
                equals new { year.CompanyId, year.Id }
            where period.CompanyId == companyId &&
                  period.StartDate <= postingDate &&
                  period.EndDate >= postingDate
            orderby period.StartDate, period.Id
            select new { Period = period, YearStatus = year.Status })
            .ToArrayAsync(cancellationToken);

        return candidates
            .Select(candidate => new PostingPeriodCandidate(
                ToSnapshot(candidate.Period),
                (FiscalYearStatus)candidate.YearStatus))
            .ToArray();
    }

    public async Task<bool> RequiresGovernedReopenAsync(
        long companyId,
        long periodId,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();

        var hasCompletedPeriodClose = await context.PeriodCloseRuns
            .AsNoTracking()
            .AnyAsync(
                run =>
                    run.CompanyId == companyId &&
                    run.AccountingPeriodId == periodId &&
                    run.Status == (byte)PeriodCloseRunStatus.Completed,
                cancellationToken);

        if (hasCompletedPeriodClose)
        {
            return true;
        }

        return await context.WorkflowPolicies
            .AsNoTracking()
            .AnyAsync(
                policy =>
                    policy.CompanyId == companyId &&
                    policy.PolicyKey == PeriodCloseService.PeriodReopenWorkflowPolicyKey &&
                    policy.IsActive &&
                    policy.EffectiveFromUtc <= occurredAtUtc &&
                    (policy.EffectiveToUtc == null || policy.EffectiveToUtc > occurredAtUtc),
                cancellationToken);
    }

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException(
                "The LedgerFlow database connection string is not configured for fiscal-period access.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;

        return new LedgerFlowDbContext(options);
    }

    private static FiscalYearSnapshot ToSnapshot(FiscalYear year) =>
        new(
            year.Id,
            year.CompanyId,
            year.Code,
            year.StartDate,
            year.EndDate,
            (FiscalYearStatus)year.Status,
            year.IsCurrent,
            year.RowVersion.ToArray());

    private static AccountingPeriodSnapshot ToSnapshot(AccountingPeriod period) =>
        new(
            period.Id,
            period.CompanyId,
            period.FiscalYearId,
            period.PeriodNo,
            period.Name,
            period.StartDate,
            period.EndDate,
            (AccountingPeriodStatus)period.Status,
            period.LockedAtUtc,
            period.LockedByUserId,
            period.LockReason,
            period.RowVersion.ToArray());

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };

    private sealed record FiscalYearAuditState(
        string Code,
        DateOnly StartDate,
        DateOnly EndDate,
        byte Status,
        bool IsCurrent);

    private sealed record PeriodDefinitionAuditState(
        short PeriodNo,
        string Name,
        DateOnly StartDate,
        DateOnly EndDate);

    private sealed record PeriodAuditState(
        short PeriodNo,
        string Name,
        DateOnly StartDate,
        DateOnly EndDate,
        byte Status,
        DateTime? LockedAtUtc,
        long? LockedByUserId,
        string? LockReason)
    {
        public static PeriodAuditState From(AccountingPeriod period) =>
            new(
                period.PeriodNo,
                period.Name,
                period.StartDate,
                period.EndDate,
                period.Status,
                period.LockedAtUtc,
                period.LockedByUserId,
                period.LockReason);
    }
}
