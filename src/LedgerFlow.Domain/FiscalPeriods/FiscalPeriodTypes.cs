namespace LedgerFlow.Domain.FiscalPeriods;

public enum FiscalYearStatus : byte
{
    Open = 0,
    Closed = 1
}

public enum AccountingPeriodStatus : byte
{
    Open = 0,
    SoftClosed = 1,
    Locked = 2
}

public sealed record FiscalYearDefinition(
    string Code,
    DateOnly StartDate,
    DateOnly EndDate,
    bool IsCurrent);

public sealed record AccountingPeriodDefinition(
    short PeriodNo,
    string Name,
    DateOnly StartDate,
    DateOnly EndDate);

public static class FiscalPeriodRules
{
    public const int ExpectedPeriodCount = 12;

    public static IReadOnlyList<string> ValidateFiscalYear(FiscalYearDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = new List<string>();
        var codeLength = definition.Code?.Trim().Length ?? 0;

        if (codeLength is < 1 or > 20)
        {
            errors.Add("Code is required and must not exceed 20 characters.");
        }

        if (definition.EndDate < definition.StartDate)
        {
            errors.Add("EndDate must be on or after StartDate.");
        }
        else if (definition.EndDate != definition.StartDate.AddYears(1).AddDays(-1))
        {
            errors.Add("A configured fiscal year must span twelve consecutive months.");
        }

        return errors;
    }

    public static IReadOnlyList<AccountingPeriodDefinition> GeneratePeriods(
        DateOnly fiscalYearStart,
        DateOnly fiscalYearEnd)
    {
        if (fiscalYearEnd != fiscalYearStart.AddYears(1).AddDays(-1))
        {
            throw new ArgumentException(
                "Fiscal year must span twelve consecutive months.",
                nameof(fiscalYearEnd));
        }

        var periods = new List<AccountingPeriodDefinition>(ExpectedPeriodCount);
        for (var index = 0; index < ExpectedPeriodCount; index++)
        {
            var start = fiscalYearStart.AddMonths(index);
            var end = index == ExpectedPeriodCount - 1
                ? fiscalYearEnd
                : fiscalYearStart.AddMonths(index + 1).AddDays(-1);

            periods.Add(new AccountingPeriodDefinition(
                checked((short)(index + 1)),
                $"Period {index + 1:00}",
                start,
                end));
        }

        return periods;
    }

    public static IReadOnlyList<string> ValidatePeriodSet(
        DateOnly fiscalYearStart,
        DateOnly fiscalYearEnd,
        IReadOnlyList<AccountingPeriodDefinition> periods)
    {
        ArgumentNullException.ThrowIfNull(periods);

        var errors = new List<string>();
        if (periods.Count != ExpectedPeriodCount)
        {
            errors.Add($"Exactly {ExpectedPeriodCount} accounting periods are required.");
            return errors;
        }

        var ordered = periods.OrderBy(period => period.PeriodNo).ToArray();
        var expectedStart = fiscalYearStart;

        for (var index = 0; index < ordered.Length; index++)
        {
            var period = ordered[index];

            if (period.PeriodNo != index + 1)
            {
                errors.Add("Period numbers must be sequential from 1 through 12.");
            }

            if (period.Name.Trim().Length is < 1 or > 50)
            {
                errors.Add($"Period {period.PeriodNo} name is required and must not exceed 50 characters.");
            }

            if (period.StartDate != expectedStart)
            {
                errors.Add($"Period {period.PeriodNo} does not begin immediately after the previous period.");
            }

            if (period.EndDate < period.StartDate)
            {
                errors.Add($"Period {period.PeriodNo} has an invalid date range.");
            }

            if (period.StartDate < fiscalYearStart || period.EndDate > fiscalYearEnd)
            {
                errors.Add($"Period {period.PeriodNo} falls outside its fiscal year.");
            }

            expectedStart = period.EndDate.AddDays(1);
        }

        if (ordered[^1].EndDate != fiscalYearEnd)
        {
            errors.Add("Accounting periods must cover the fiscal year through its final date.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateReason(string? reason)
    {
        var normalized = reason?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return ["Reason is required."];
        }

        return normalized.Length > 500
            ? ["Reason must not exceed 500 characters."]
            : [];
    }
}
