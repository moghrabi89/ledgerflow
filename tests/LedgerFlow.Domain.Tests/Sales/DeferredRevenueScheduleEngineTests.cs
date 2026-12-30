using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Domain.Tests.Sales;

public sealed class DeferredRevenueScheduleEngineTests
{
    [Fact]
    public void StraightLineMonthlyIndivisibleJodAmountPutsExactResidualOnFinalPeriodWithZeroDrift()
    {
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 100.000m,
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 3, 31),
            Method: DeferredRevenueRecognitionMethod.StraightLineMonthly,
            CurrencyScale: 3);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(3, schedule.Count);
        Assert.Equal(
            [
                new DeferredRevenueScheduleAllocation(1, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), new DateOnly(2026, 1, 31), 33.333m),
                new DeferredRevenueScheduleAllocation(2, new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28), new DateOnly(2026, 2, 28), 33.333m),
                new DeferredRevenueScheduleAllocation(3, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31), new DateOnly(2026, 3, 31), 33.334m)
            ],
            schedule);
        Assert.Equal(request.TotalAmount, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void StraightLineMonthlyPartialStartAndEndMonthsSlicesByCalendarMonth()
    {
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 250.00m,
            StartDate: new DateOnly(2026, 1, 15),
            EndDate: new DateOnly(2026, 3, 10),
            Method: DeferredRevenueRecognitionMethod.StraightLineMonthly,
            CurrencyScale: 2);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(3, schedule.Count);
        Assert.Equal(new DateOnly(2026, 1, 15), schedule[0].PeriodStartDate);
        Assert.Equal(new DateOnly(2026, 1, 31), schedule[0].PeriodEndDate);
        Assert.Equal(new DateOnly(2026, 1, 31), schedule[0].RecognitionDate);
        Assert.Equal(83.33m, schedule[0].Amount);

        Assert.Equal(new DateOnly(2026, 2, 1), schedule[1].PeriodStartDate);
        Assert.Equal(new DateOnly(2026, 2, 28), schedule[1].PeriodEndDate);
        Assert.Equal(83.33m, schedule[1].Amount);

        Assert.Equal(new DateOnly(2026, 3, 1), schedule[2].PeriodStartDate);
        Assert.Equal(new DateOnly(2026, 3, 10), schedule[2].PeriodEndDate);
        Assert.Equal(new DateOnly(2026, 3, 10), schedule[2].RecognitionDate);
        Assert.Equal(83.34m, schedule[2].Amount);
        Assert.Equal(250.00m, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void StraightLineMonthlySingleDayContractProducesSingleExactAllocation()
    {
        var singleDate = new DateOnly(2026, 6, 15);
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 500.000m,
            StartDate: singleDate,
            EndDate: singleDate,
            Method: DeferredRevenueRecognitionMethod.StraightLineMonthly,
            CurrencyScale: 3);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        var allocation = Assert.Single(schedule);
        Assert.Equal(1, allocation.SequenceNo);
        Assert.Equal(singleDate, allocation.PeriodStartDate);
        Assert.Equal(singleDate, allocation.PeriodEndDate);
        Assert.Equal(singleDate, allocation.RecognitionDate);
        Assert.Equal(500.000m, allocation.Amount);
    }

    [Fact]
    public void StraightLineMonthlyTinyAmountAcrossManyMonthsNeverProducesNegativeAllocations()
    {
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 0.006m,
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 10, 31),
            Method: DeferredRevenueRecognitionMethod.StraightLineMonthly,
            CurrencyScale: 3);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(10, schedule.Count);
        Assert.All(schedule, static line => Assert.True(line.Amount >= 0m));
        Assert.Equal(0.006m, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void ExactDaysProRataLeapYearQuarterWeightsFebruary29AccuratelyWithZeroDrift()
    {
        // 2024 is a leap year: Jan (31) + Feb (29) + Mar (31) = 91 inclusive days.
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 1000.000m,
            StartDate: new DateOnly(2024, 1, 1),
            EndDate: new DateOnly(2024, 3, 31),
            Method: DeferredRevenueRecognitionMethod.ExactDaysProRata,
            CurrencyScale: 3);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(3, schedule.Count);
        Assert.Equal(new DateOnly(2024, 2, 29), schedule[1].PeriodEndDate);
        Assert.Equal(new DateOnly(2024, 2, 29), schedule[1].RecognitionDate);

        // 1000 * 31 / 91 = 340.65934... -> 340.659
        // 1000 * 29 / 91 = 318.68131... -> 318.681
        // Residual = 1000.000 - 340.659 - 318.681 = 340.660
        Assert.Equal(340.659m, schedule[0].Amount);
        Assert.Equal(318.681m, schedule[1].Amount);
        Assert.Equal(340.660m, schedule[2].Amount);
        Assert.Equal(1000.000m, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void ExactDaysProRataPartialMonthsUsesInclusiveDayWeightsAndExactFinalResidual()
    {
        // Jan 15..31 = 17 days, Feb 1..28 = 28 days, Mar 1..10 = 10 days -> total = 55 days.
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 550.000m,
            StartDate: new DateOnly(2026, 1, 15),
            EndDate: new DateOnly(2026, 3, 10),
            Method: DeferredRevenueRecognitionMethod.ExactDaysProRata,
            CurrencyScale: 3);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(3, schedule.Count);
        Assert.Equal(170.000m, schedule[0].Amount);
        Assert.Equal(280.000m, schedule[1].Amount);
        Assert.Equal(100.000m, schedule[2].Amount);
        Assert.Equal(550.000m, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void MilestoneManualValidMilestonesOrdersChronologicallyAndPreservesExactTotal()
    {
        var request = new DeferredRevenueScheduleRequest(
            TotalAmount: 1200.000m,
            StartDate: new DateOnly(2026, 1, 1),
            EndDate: new DateOnly(2026, 12, 31),
            Method: DeferredRevenueRecognitionMethod.MilestoneManual,
            CurrencyScale: 3,
            Milestones:
            [
                (new DateOnly(2026, 9, 15), 500.000m),
                (new DateOnly(2026, 3, 1), 300.000m),
                (new DateOnly(2026, 12, 31), 400.000m)
            ]);

        var schedule = DeferredRevenueScheduleEngine.BuildSchedule(request);

        Assert.Equal(3, schedule.Count);
        Assert.Equal(
            [
                new DeferredRevenueScheduleAllocation(1, new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 1), 300.000m),
                new DeferredRevenueScheduleAllocation(2, new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 15), new DateOnly(2026, 9, 15), 500.000m),
                new DeferredRevenueScheduleAllocation(3, new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 31), 400.000m)
            ],
            schedule);
        Assert.Equal(1200.000m, schedule.Sum(static line => line.Amount));
    }

    [Fact]
    public void MilestoneManualRejectsMissingOutOfRangeNonPositiveOrMismatchedSum()
    {
        var start = new DateOnly(2026, 1, 1);
        var end = new DateOnly(2026, 6, 30);

        // Missing milestones
        Assert.Throws<ArgumentException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, null)));
        Assert.Throws<ArgumentException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [])));

        // Date out of range
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [(new DateOnly(2025, 12, 31), 100.000m)])));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [(new DateOnly(2026, 7, 1), 100.000m)])));

        // Non-positive milestone amount
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [(new DateOnly(2026, 2, 1), 0m), (new DateOnly(2026, 3, 1), 100.000m)])));

        // Excess decimal places
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [(new DateOnly(2026, 2, 1), 50.0005m), (new DateOnly(2026, 3, 1), 49.9995m)])));

        // Sum mismatch
        Assert.Throws<ArgumentException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, start, end, DeferredRevenueRecognitionMethod.MilestoneManual, 3, [(new DateOnly(2026, 2, 1), 60.000m), (new DateOnly(2026, 3, 1), 39.999m)])));
    }

    [Fact]
    public void ValidateCancellationReturnsUnrecognizedResidualAndRejectsFullyRecognizedOrInvalidAmounts()
    {
        Assert.Equal(100.000m, DeferredRevenueScheduleEngine.ValidateCancellation(100.000m, 0m));
        Assert.Equal(66.667m, DeferredRevenueScheduleEngine.ValidateCancellation(100.000m, 33.333m));

        Assert.Throws<InvalidOperationException>(() => DeferredRevenueScheduleEngine.ValidateCancellation(100.000m, 100.000m));
        Assert.Throws<InvalidOperationException>(() => DeferredRevenueScheduleEngine.ValidateCancellation(100.000m, 100.001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.ValidateCancellation(0m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.ValidateCancellation(-10.000m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.ValidateCancellation(100.000m, -0.001m));
    }

    [Fact]
    public void BuildScheduleRejectsInvalidRequestParameters()
    {
        Assert.Throws<ArgumentNullException>(() => DeferredRevenueScheduleEngine.BuildSchedule(null!));

        // Non-positive total amount
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(0m, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 3)));
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(-50.000m, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 3)));

        // Scale > 4
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 5)));

        // TotalAmount exceeds CurrencyScale
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.0005m, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 3)));

        // EndDate < StartDate
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, new DateOnly(2026, 2, 1), new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 3)));

        // Default dates
        Assert.Throws<ArgumentException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, default, new DateOnly(2026, 1, 31), DeferredRevenueRecognitionMethod.StraightLineMonthly, 3)));

        // Invalid method
        Assert.Throws<ArgumentOutOfRangeException>(() => DeferredRevenueScheduleEngine.BuildSchedule(
            new DeferredRevenueScheduleRequest(100.000m, new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31), (DeferredRevenueRecognitionMethod)99, 3)));
    }
}
