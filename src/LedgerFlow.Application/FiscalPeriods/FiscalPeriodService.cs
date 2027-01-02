using LedgerFlow.Application.Security;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Application.FiscalPeriods;

public sealed record FiscalYearSnapshot(
    long Id,
    long CompanyId,
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    FiscalYearStatus Status,
    bool IsCurrent,
    byte[] RowVersion);

public sealed record AccountingPeriodSnapshot(
    long Id,
    long CompanyId,
    long FiscalYearId,
    short PeriodNo,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    AccountingPeriodStatus Status,
    DateTime? LockedAtUtc,
    long? LockedByUserId,
    string? LockReason,
    byte[] RowVersion);

public sealed record FiscalPeriodActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record CreateFiscalYearCommand(
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsCurrent);

public enum FiscalPeriodStoreStatus
{
    Success = 0,
    NotFound = 1,
    DuplicateCode = 2,
    ConcurrencyConflict = 3,
    Conflict = 4
}

public sealed record FiscalYearStoreResult(
    FiscalPeriodStoreStatus Status,
    FiscalYearSnapshot? FiscalYear,
    string? ConflictReason = null);

public sealed record PeriodSetStoreResult(
    FiscalPeriodStoreStatus Status,
    IReadOnlyList<AccountingPeriodSnapshot> Periods,
    string? ConflictReason = null);

public sealed record PeriodStoreResult(
    FiscalPeriodStoreStatus Status,
    AccountingPeriodSnapshot? Period,
    string? ConflictReason = null);

public sealed record PostingPeriodCandidate(
    AccountingPeriodSnapshot Period,
    FiscalYearStatus FiscalYearStatus);

public interface IFiscalPeriodStore
{
    Task<IReadOnlyList<FiscalYearSnapshot>> ListFiscalYearsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<AccountingPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<FiscalYearSnapshot?> GetFiscalYearAsync(
        long companyId,
        long fiscalYearId,
        CancellationToken cancellationToken);

    Task<FiscalYearStoreResult> CreateFiscalYearAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        CreateFiscalYearCommand command,
        CancellationToken cancellationToken);

    Task<PeriodSetStoreResult> CreatePeriodsAsync(
        long companyId,
        long fiscalYearId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        IReadOnlyList<AccountingPeriodDefinition> periods,
        CancellationToken cancellationToken);

    Task<AccountingPeriodSnapshot?> GetPeriodAsync(
        long companyId,
        long periodId,
        CancellationToken cancellationToken);

    Task<PeriodStoreResult> SetPeriodLockStateAsync(
        long companyId,
        long periodId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        bool locked,
        string reason,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<PostingPeriodCandidate>> FindPostingPeriodCandidatesAsync(
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken);

    Task<bool> RequiresGovernedReopenAsync(
        long companyId,
        long periodId,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

public enum FiscalPeriodOperationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    ConcurrencyConflict = 4,
    Conflict = 5,
    PeriodLocked = 6
}

public sealed record FiscalPeriodReadResult<T>(
    FiscalPeriodOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed record FiscalPeriodWriteResult<T>(
    FiscalPeriodOperationStatus Status,
    T? Value,
    IReadOnlyList<string> Errors);

public sealed class FiscalPeriodService(IFiscalPeriodStore store)
{
    public async Task<FiscalPeriodReadResult<IReadOnlyList<FiscalYearSnapshot>>> ListFiscalYearsAsync(
        FiscalPeriodActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        var years = await store.ListFiscalYearsAsync(actor.CompanyId, cancellationToken);
        return SuccessRead<IReadOnlyList<FiscalYearSnapshot>>(years);
    }

    public async Task<FiscalPeriodReadResult<IReadOnlyList<AccountingPeriodSnapshot>>> ListPeriodsAsync(
        FiscalPeriodActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var fiscalYear = await store.GetFiscalYearAsync(actor.CompanyId, fiscalYearId, cancellationToken);
        if (fiscalYear is null)
        {
            return NotFoundRead<IReadOnlyList<AccountingPeriodSnapshot>>();
        }

        var periods = await store.ListPeriodsAsync(actor.CompanyId, fiscalYearId, cancellationToken);
        return SuccessRead<IReadOnlyList<AccountingPeriodSnapshot>>(periods);
    }

    public async Task<FiscalPeriodWriteResult<FiscalYearSnapshot>> CreateFiscalYearAsync(
        FiscalPeriodActor actor,
        CreateFiscalYearCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        if (!HasPermission(actor, PermissionKeys.SettingsManage))
        {
            return ForbiddenWrite<FiscalYearSnapshot>();
        }

        var definition = new FiscalYearDefinition(
            command.Code,
            command.StartDate,
            command.EndDate,
            command.IsCurrent);
        var errors = FiscalPeriodRules.ValidateFiscalYear(definition);
        if (errors.Count > 0)
        {
            return InvalidWrite<FiscalYearSnapshot>(errors);
        }

        var normalized = command with { Code = command.Code.Trim() };
        var result = await store.CreateFiscalYearAsync(
            actor.CompanyId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            normalized,
            cancellationToken);

        return MapFiscalYearWrite(result);
    }

    public async Task<FiscalPeriodWriteResult<IReadOnlyList<AccountingPeriodSnapshot>>> GeneratePeriodsAsync(
        FiscalPeriodActor actor,
        long fiscalYearId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        if (!HasPermission(actor, PermissionKeys.SettingsManage))
        {
            return ForbiddenWrite<IReadOnlyList<AccountingPeriodSnapshot>>();
        }

        var fiscalYear = await store.GetFiscalYearAsync(actor.CompanyId, fiscalYearId, cancellationToken);
        if (fiscalYear is null)
        {
            return NotFoundWrite<IReadOnlyList<AccountingPeriodSnapshot>>();
        }

        if (fiscalYear.Status != FiscalYearStatus.Open)
        {
            return ConflictWrite<IReadOnlyList<AccountingPeriodSnapshot>>(
                "Periods cannot be generated for a closed fiscal year.");
        }

        IReadOnlyList<AccountingPeriodDefinition> definitions;
        try
        {
            definitions = FiscalPeriodRules.GeneratePeriods(
                fiscalYear.StartDate,
                fiscalYear.EndDate);
        }
        catch (ArgumentException exception)
        {
            return InvalidWrite<IReadOnlyList<AccountingPeriodSnapshot>>([exception.Message]);
        }

        var errors = FiscalPeriodRules.ValidatePeriodSet(
            fiscalYear.StartDate,
            fiscalYear.EndDate,
            definitions);
        if (errors.Count > 0)
        {
            return InvalidWrite<IReadOnlyList<AccountingPeriodSnapshot>>(errors);
        }

        var result = await store.CreatePeriodsAsync(
            actor.CompanyId,
            fiscalYearId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            definitions,
            cancellationToken);

        return result.Status switch
        {
            FiscalPeriodStoreStatus.Success =>
                new FiscalPeriodWriteResult<IReadOnlyList<AccountingPeriodSnapshot>>(
                    FiscalPeriodOperationStatus.Success,
                    result.Periods,
                    []),
            FiscalPeriodStoreStatus.NotFound =>
                NotFoundWrite<IReadOnlyList<AccountingPeriodSnapshot>>(),
            FiscalPeriodStoreStatus.Conflict =>
                ConflictWrite<IReadOnlyList<AccountingPeriodSnapshot>>(
                    result.ConflictReason ?? "Accounting periods conflict with existing fiscal data."),
            _ => throw new InvalidOperationException("Unknown accounting-period store result.")
        };
    }

    public Task<FiscalPeriodWriteResult<AccountingPeriodSnapshot>> LockPeriodAsync(
        FiscalPeriodActor actor,
        long periodId,
        byte[] expectedRowVersion,
        string reason,
        CancellationToken cancellationToken) =>
        SetPeriodLockStateAsync(
            actor,
            periodId,
            true,
            expectedRowVersion,
            reason,
            PermissionKeys.PeriodsLock,
            cancellationToken);

    public Task<FiscalPeriodWriteResult<AccountingPeriodSnapshot>> ReopenPeriodAsync(
        FiscalPeriodActor actor,
        long periodId,
        byte[] expectedRowVersion,
        string reason,
        CancellationToken cancellationToken) =>
        SetPeriodLockStateAsync(
            actor,
            periodId,
            false,
            expectedRowVersion,
            reason,
            PermissionKeys.PeriodsReopen,
            cancellationToken);

    public Task<FiscalPeriodReadResult<AccountingPeriodSnapshot>> ResolveDraftPeriodAsync(
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken) =>
        ResolvePeriodAsync(
            companyId,
            postingDate,
            requirePostingEligibility: false,
            cancellationToken);

    public Task<FiscalPeriodReadResult<AccountingPeriodSnapshot>> ResolvePostingPeriodAsync(
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken) =>
        ResolvePeriodAsync(
            companyId,
            postingDate,
            requirePostingEligibility: true,
            cancellationToken);

    private async Task<FiscalPeriodReadResult<AccountingPeriodSnapshot>> ResolvePeriodAsync(
        long companyId,
        DateOnly postingDate,
        bool requirePostingEligibility,
        CancellationToken cancellationToken)
    {
        var candidates = await store.FindPostingPeriodCandidatesAsync(
            companyId,
            postingDate,
            cancellationToken);

        if (candidates.Count == 0)
        {
            return new FiscalPeriodReadResult<AccountingPeriodSnapshot>(
                FiscalPeriodOperationStatus.NotFound,
                null,
                ["Posting date does not belong to an accounting period."]);
        }

        if (candidates.Count != 1)
        {
            return new FiscalPeriodReadResult<AccountingPeriodSnapshot>(
                FiscalPeriodOperationStatus.Conflict,
                null,
                ["Posting date resolves to more than one accounting period."]);
        }

        var candidate = candidates[0];
        if (candidate.FiscalYearStatus != FiscalYearStatus.Open)
        {
            return new FiscalPeriodReadResult<AccountingPeriodSnapshot>(
                FiscalPeriodOperationStatus.Conflict,
                null,
                ["Posting date belongs to a closed fiscal year."]);
        }

        if (requirePostingEligibility &&
            candidate.Period.Status != AccountingPeriodStatus.Open)
        {
            return new FiscalPeriodReadResult<AccountingPeriodSnapshot>(
                FiscalPeriodOperationStatus.PeriodLocked,
                null,
                [
                    candidate.Period.Status == AccountingPeriodStatus.SoftClosed
                        ? "Posting period is soft-closed."
                        : "Posting period is locked."
                ]);
        }

        return SuccessRead(candidate.Period);
    }

    private async Task<FiscalPeriodWriteResult<AccountingPeriodSnapshot>> SetPeriodLockStateAsync(
        FiscalPeriodActor actor,
        long periodId,
        bool locked,
        byte[] expectedRowVersion,
        string reason,
        string permission,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!HasPermission(actor, permission))
        {
            return ForbiddenWrite<AccountingPeriodSnapshot>();
        }

        if (expectedRowVersion.Length != 8)
        {
            return InvalidWrite<AccountingPeriodSnapshot>(
                ["RowVersion must be an 8-byte SQL Server rowversion token."]);
        }

        var reasonErrors = FiscalPeriodRules.ValidateReason(reason);
        if (reasonErrors.Count > 0)
        {
            return InvalidWrite<AccountingPeriodSnapshot>(reasonErrors);
        }

        var existing = await store.GetPeriodAsync(actor.CompanyId, periodId, cancellationToken);
        if (existing is null)
        {
            return NotFoundWrite<AccountingPeriodSnapshot>();
        }

        if (!existing.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new FiscalPeriodWriteResult<AccountingPeriodSnapshot>(
                FiscalPeriodOperationStatus.ConcurrencyConflict,
                null,
                []);
        }

        if (locked && existing.Status == AccountingPeriodStatus.Locked)
        {
            return ConflictWrite<AccountingPeriodSnapshot>("Accounting period is already locked.");
        }

        if (!locked && existing.Status != AccountingPeriodStatus.Locked)
        {
            return ConflictWrite<AccountingPeriodSnapshot>("Only a locked accounting period can be reopened.");
        }

        if (!locked &&
            await store.RequiresGovernedReopenAsync(
                actor.CompanyId,
                periodId,
                actor.OccurredAtUtc,
                cancellationToken))
        {
            return ConflictWrite<AccountingPeriodSnapshot>(
                "Cannot directly reopen a formally closed accounting period or a period governed by a reopen approval policy. Use governed Period Close reopen instead.");
        }

        var result = await store.SetPeriodLockStateAsync(
            actor.CompanyId,
            periodId,
            actor.UserId,
            actor.CorrelationId,
            actor.OccurredAtUtc,
            locked,
            reason.Trim(),
            expectedRowVersion,
            cancellationToken);

        return result.Status switch
        {
            FiscalPeriodStoreStatus.Success when result.Period is not null =>
                new FiscalPeriodWriteResult<AccountingPeriodSnapshot>(
                    FiscalPeriodOperationStatus.Success,
                    result.Period,
                    []),
            FiscalPeriodStoreStatus.NotFound =>
                NotFoundWrite<AccountingPeriodSnapshot>(),
            FiscalPeriodStoreStatus.ConcurrencyConflict =>
                new FiscalPeriodWriteResult<AccountingPeriodSnapshot>(
                    FiscalPeriodOperationStatus.ConcurrencyConflict,
                    null,
                    []),
            FiscalPeriodStoreStatus.Conflict =>
                ConflictWrite<AccountingPeriodSnapshot>(
                    result.ConflictReason ?? "Accounting-period state conflict."),
            _ => throw new InvalidOperationException("Unknown period store result.")
        };
    }

    private static FiscalPeriodWriteResult<FiscalYearSnapshot> MapFiscalYearWrite(
        FiscalYearStoreResult result) =>
        result.Status switch
        {
            FiscalPeriodStoreStatus.Success when result.FiscalYear is not null =>
                new FiscalPeriodWriteResult<FiscalYearSnapshot>(
                    FiscalPeriodOperationStatus.Success,
                    result.FiscalYear,
                    []),
            FiscalPeriodStoreStatus.DuplicateCode =>
                ConflictWrite<FiscalYearSnapshot>("Fiscal year code already exists."),
            FiscalPeriodStoreStatus.Conflict =>
                ConflictWrite<FiscalYearSnapshot>(
                    result.ConflictReason ?? "Fiscal year conflicts with existing fiscal data."),
            _ => throw new InvalidOperationException("Unknown fiscal-year store result.")
        };

    private static bool HasPermission(FiscalPeriodActor actor, string permission) =>
        actor.Permissions.Contains(permission);

    private static FiscalPeriodReadResult<T> SuccessRead<T>(T value) =>
        new(FiscalPeriodOperationStatus.Success, value, []);

    private static FiscalPeriodReadResult<T> NotFoundRead<T>() =>
        new(FiscalPeriodOperationStatus.NotFound, default, []);

    private static FiscalPeriodWriteResult<T> ForbiddenWrite<T>() =>
        new(FiscalPeriodOperationStatus.Forbidden, default, []);

    private static FiscalPeriodWriteResult<T> NotFoundWrite<T>() =>
        new(FiscalPeriodOperationStatus.NotFound, default, []);

    private static FiscalPeriodWriteResult<T> InvalidWrite<T>(IReadOnlyList<string> errors) =>
        new(FiscalPeriodOperationStatus.ValidationFailed, default, errors);

    private static FiscalPeriodWriteResult<T> ConflictWrite<T>(string error) =>
        new(FiscalPeriodOperationStatus.Conflict, default, [error]);
}
