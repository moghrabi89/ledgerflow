using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Sales;

public enum DeferredRevenueRecognitionMethod : byte
{
    StraightLineMonthly = 1,
    ExactDaysProRata = 2,
    MilestoneManual = 3
}

public enum DeferredRevenueContractStatus : byte
{
    Active = 1,
    Completed = 2,
    Cancelled = 3
}

public enum DeferredRevenueScheduleLineStatus : byte
{
    Scheduled = 1,
    Recognized = 2,
    Reversed = 3,
    Cancelled = 4
}

public sealed record DeferredRevenueScheduleRequest(
    decimal TotalAmount,
    DateOnly StartDate,
    DateOnly EndDate,
    DeferredRevenueRecognitionMethod Method,
    byte CurrencyScale,
    IReadOnlyList<(DateOnly RecognitionDate, decimal Amount)>? Milestones = null);

public sealed record DeferredRevenueScheduleAllocation(
    int SequenceNo,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    DateOnly RecognitionDate,
    decimal Amount);

public static class DeferredRevenueScheduleEngine
{
    public const byte MaximumSupportedCurrencyScale = 4;

    public static IReadOnlyList<DeferredRevenueScheduleAllocation> BuildSchedule(
        DeferredRevenueScheduleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        if (request.CurrencyScale > MaximumSupportedCurrencyScale)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.CurrencyScale,
                $"Currency scale must be between 0 and {MaximumSupportedCurrencyScale}.");
        }

        if (request.TotalAmount <= 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.TotalAmount,
                "Total deferred revenue amount must be greater than zero.");
        }

        if (!CurrencyRules.HasScale(request.TotalAmount, request.CurrencyScale))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.TotalAmount,
                $"Total deferred revenue amount must not exceed {request.CurrencyScale} decimal places.");
        }

        if (request.StartDate == default || request.EndDate == default)
        {
            throw new ArgumentException("Contract start and end dates are required.", nameof(request));
        }

        if (request.EndDate < request.StartDate)
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.EndDate,
                "Contract end date must be on or after the start date.");
        }

        if (!Enum.IsDefined(request.Method))
        {
            throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Method,
                "Deferred revenue recognition method is invalid.");
        }

        return request.Method switch
        {
            DeferredRevenueRecognitionMethod.StraightLineMonthly => BuildStraightLineMonthly(request),
            DeferredRevenueRecognitionMethod.ExactDaysProRata => BuildExactDaysProRata(request),
            DeferredRevenueRecognitionMethod.MilestoneManual => BuildMilestoneManual(request),
            _ => throw new ArgumentOutOfRangeException(
                nameof(request),
                request.Method,
                "Deferred revenue recognition method is invalid.")
        };
    }

    public static decimal ValidateCancellation(decimal totalAmount, decimal recognizedAmount)
    {
        if (totalAmount <= 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(totalAmount),
                totalAmount,
                "Total deferred revenue amount must be greater than zero.");
        }

        if (recognizedAmount < 0m)
        {
            throw new ArgumentOutOfRangeException(
                nameof(recognizedAmount),
                recognizedAmount,
                "Recognized amount cannot be negative.");
        }

        if (recognizedAmount >= totalAmount)
        {
            throw new InvalidOperationException(
                "Cannot cancel a deferred revenue contract because the full contract amount has already been recognized.");
        }

        return totalAmount - recognizedAmount;
    }

    private static List<DeferredRevenueScheduleAllocation> BuildStraightLineMonthly(
        DeferredRevenueScheduleRequest request)
    {
        var slices = BuildCalendarMonthSlices(request.StartDate, request.EndDate);
        var periodCount = slices.Count;
        var baseAllocation = CurrencyRules.RoundMonetary(request.TotalAmount / periodCount, request.CurrencyScale);
        var allocations = new List<DeferredRevenueScheduleAllocation>(periodCount);
        var allocated = 0m;

        for (var i = 0; i < periodCount; i++)
        {
            var (sliceStart, sliceEnd) = slices[i];
            var remaining = request.TotalAmount - allocated;
            var amount = i == periodCount - 1
                ? remaining
                : Math.Min(baseAllocation, remaining);

            allocated += amount;
            allocations.Add(
                new DeferredRevenueScheduleAllocation(
                    SequenceNo: i + 1,
                    PeriodStartDate: sliceStart,
                    PeriodEndDate: sliceEnd,
                    RecognitionDate: sliceEnd,
                    Amount: amount));
        }

        return allocations;
    }

    private static List<DeferredRevenueScheduleAllocation> BuildExactDaysProRata(
        DeferredRevenueScheduleRequest request)
    {
        var slices = BuildCalendarMonthSlices(request.StartDate, request.EndDate);
        var totalDays = (request.EndDate.DayNumber - request.StartDate.DayNumber) + 1;
        var allocations = new List<DeferredRevenueScheduleAllocation>(slices.Count);
        var allocated = 0m;

        for (var i = 0; i < slices.Count; i++)
        {
            var (sliceStart, sliceEnd) = slices[i];
            var remaining = request.TotalAmount - allocated;
            decimal amount;

            if (i == slices.Count - 1)
            {
                amount = remaining;
            }
            else
            {
                var sliceDays = (sliceEnd.DayNumber - sliceStart.DayNumber) + 1;
                var rawAmount = request.TotalAmount * sliceDays / totalDays;
                amount = Math.Min(
                    CurrencyRules.RoundMonetary(rawAmount, request.CurrencyScale),
                    remaining);
            }

            allocated += amount;
            allocations.Add(
                new DeferredRevenueScheduleAllocation(
                    SequenceNo: i + 1,
                    PeriodStartDate: sliceStart,
                    PeriodEndDate: sliceEnd,
                    RecognitionDate: sliceEnd,
                    Amount: amount));
        }

        return allocations;
    }

    private static List<DeferredRevenueScheduleAllocation> BuildMilestoneManual(
        DeferredRevenueScheduleRequest request)
    {
        if (request.Milestones is null || request.Milestones.Count == 0)
        {
            throw new ArgumentException(
                "At least one milestone is required for MilestoneManual recognition.",
                nameof(request));
        }

        var ordered = request.Milestones
            .OrderBy(static milestone => milestone.RecognitionDate)
            .ToArray();

        var totalMilestoneAmount = 0m;
        var allocations = new List<DeferredRevenueScheduleAllocation>(ordered.Length);

        for (var i = 0; i < ordered.Length; i++)
        {
            var (recognitionDate, amount) = ordered[i];

            if (recognitionDate == default ||
                recognitionDate < request.StartDate ||
                recognitionDate > request.EndDate)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    recognitionDate,
                    "Every milestone recognition date must fall within the contract start and end dates.");
            }

            if (amount <= 0m)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    amount,
                    "Every milestone amount must be greater than zero.");
            }

            if (!CurrencyRules.HasScale(amount, request.CurrencyScale))
            {
                throw new ArgumentOutOfRangeException(
                    nameof(request),
                    amount,
                    $"Every milestone amount must not exceed {request.CurrencyScale} decimal places.");
            }

            totalMilestoneAmount += amount;
            allocations.Add(
                new DeferredRevenueScheduleAllocation(
                    SequenceNo: i + 1,
                    PeriodStartDate: recognitionDate,
                    PeriodEndDate: recognitionDate,
                    RecognitionDate: recognitionDate,
                    Amount: amount));
        }

        if (totalMilestoneAmount != request.TotalAmount)
        {
            throw new ArgumentException(
                $"Milestone amounts ({totalMilestoneAmount}) must sum exactly to the contract total amount ({request.TotalAmount}).",
                nameof(request));
        }

        return allocations;
    }

    private static List<(DateOnly SliceStart, DateOnly SliceEnd)> BuildCalendarMonthSlices(
        DateOnly startDate,
        DateOnly endDate)
    {
        var slices = new List<(DateOnly SliceStart, DateOnly SliceEnd)>();
        var currentStart = startDate;

        while (currentStart <= endDate)
        {
            var monthEnd = new DateOnly(
                currentStart.Year,
                currentStart.Month,
                DateTime.DaysInMonth(currentStart.Year, currentStart.Month));
            var sliceEnd = monthEnd < endDate ? monthEnd : endDate;
            slices.Add((currentStart, sliceEnd));

            if (sliceEnd == endDate)
            {
                break;
            }

            currentStart = sliceEnd.AddDays(1);
        }

        return slices;
    }
}
