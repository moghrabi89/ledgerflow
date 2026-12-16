using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Domain.Tests;

public sealed class FiscalPeriodRulesTests
{
    [Fact]
    public void GeneratesTwelveContiguousPeriodsForNonCalendarFiscalYear()
    {
        var start = new DateOnly(2026, 4, 1);
        var end = new DateOnly(2027, 3, 31);

        var periods = FiscalPeriodRules.GeneratePeriods(start, end);

        Assert.Equal(12, periods.Count);
        Assert.Equal(start, periods[0].StartDate);
        Assert.Equal(end, periods[^1].EndDate);

        for (var index = 1; index < periods.Count; index++)
        {
            Assert.Equal(periods[index - 1].EndDate.AddDays(1), periods[index].StartDate);
        }

        Assert.Empty(FiscalPeriodRules.ValidatePeriodSet(start, end, periods));
    }

    [Fact]
    public void RejectsFiscalYearThatIsNotTwelveConsecutiveMonths()
    {
        var errors = FiscalPeriodRules.ValidateFiscalYear(new FiscalYearDefinition(
            "FY",
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 11, 30),
            false));

        Assert.Contains(
            errors,
            error => error.Contains("twelve consecutive months", StringComparison.Ordinal));
    }

    [Fact]
    public void LockAndReopenReasonIsRequired()
    {
        Assert.NotEmpty(FiscalPeriodRules.ValidateReason(" "));
        Assert.Empty(FiscalPeriodRules.ValidateReason("Month-end close completed"));
    }
}
