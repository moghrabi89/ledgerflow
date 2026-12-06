namespace LedgerFlow.Contracts;

public sealed record FiscalYearResponse(
    long Id,
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    bool IsCurrent,
    string RowVersion);

public sealed record AccountingPeriodResponse(
    long Id,
    long FiscalYearId,
    short PeriodNo,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate,
    string Status,
    DateTime? LockedAtUtc,
    long? LockedByUserId,
    string? LockReason,
    string RowVersion);

public sealed record CreateFiscalYearRequest(
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsCurrent);

public sealed record PeriodStateChangeRequest(
    string RowVersion,
    string Reason);
