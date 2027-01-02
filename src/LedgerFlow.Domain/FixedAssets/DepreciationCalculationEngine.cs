using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.FixedAssets;

public sealed record DepreciationCalculationInput(
    FixedAssetStatus AssetStatus,
    DepreciationMethod DepreciationMethod,
    DateOnly InServiceDate,
    DateOnly PeriodStartDate,
    DateOnly PeriodEndDate,
    decimal AcquisitionCostBase,
    decimal SalvageValueBase,
    decimal AccumulatedDepreciationBase,
    int UsefulLifeMonths,
    decimal? DecliningBalanceRatePercent = null,
    byte BaseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale,
    bool UseProspectiveRemainingLife = false);

public sealed record DepreciationCalculationResult(
    decimal DepreciationAmount,
    decimal NewAccumulatedDepreciation,
    decimal NewNetBookValue,
    bool BecomesFullyDepreciated,
    bool WasProRata,
    bool WasCappedAtSalvage);

public static class DepreciationCalculationEngine
{
    public const string InvalidDepreciationInputErrorCode = "FA_INVALID_DEPRECIATION_INPUT";

    public static DepreciationCalculationResult CalculatePeriodDepreciation(
        DepreciationCalculationInput input)
    {
        ArgumentNullException.ThrowIfNull(input);

        ValidateInput(input);

        var currentNetBookValue = input.AcquisitionCostBase - input.AccumulatedDepreciationBase;

        if (input.AssetStatus != FixedAssetStatus.Active || input.InServiceDate > input.PeriodEndDate)
        {
            return new DepreciationCalculationResult(
                DepreciationAmount: 0m,
                NewAccumulatedDepreciation: input.AccumulatedDepreciationBase,
                NewNetBookValue: currentNetBookValue,
                BecomesFullyDepreciated: false,
                WasProRata: false,
                WasCappedAtSalvage: false);
        }

        var remainingDepreciable = currentNetBookValue - input.SalvageValueBase;
        if (remainingDepreciable <= 0m)
        {
            return new DepreciationCalculationResult(
                DepreciationAmount: 0m,
                NewAccumulatedDepreciation: input.AccumulatedDepreciationBase,
                NewNetBookValue: currentNetBookValue,
                BecomesFullyDepreciated: false,
                WasProRata: false,
                WasCappedAtSalvage: false);
        }

        var wasProRata = input.InServiceDate > input.PeriodStartDate;
        decimal proRataFactor;
        if (wasProRata)
        {
            var activeDays = input.PeriodEndDate.DayNumber - input.InServiceDate.DayNumber + 1;
            var totalPeriodDays = input.PeriodEndDate.DayNumber - input.PeriodStartDate.DayNumber + 1;
            proRataFactor = activeDays / (decimal)totalPeriodDays;
        }
        else
        {
            proRataFactor = 1m;
        }

        decimal monthlyBase = input.DepreciationMethod switch
        {
            DepreciationMethod.StraightLine =>
                input.UseProspectiveRemainingLife
                    ? remainingDepreciable / CalculateRemainingUsefulLifeMonths(input)
                    : (input.AcquisitionCostBase - input.SalvageValueBase) / input.UsefulLifeMonths,
            DepreciationMethod.DecliningBalance =>
                currentNetBookValue * (input.DecliningBalanceRatePercent!.Value / 100m) / 12m,
            _ => throw new FixedAssetDomainException(
                InvalidDepreciationInputErrorCode,
                $"Depreciation method '{input.DepreciationMethod}' is not supported.")
        };

        var rawAmount = monthlyBase * proRataFactor;
        var rounded = CurrencyRules.RoundMonetary(rawAmount, input.BaseCurrencyScale);

        var usefulLifeEndExclusive = input.InServiceDate.AddMonths(input.UsefulLifeMonths);
        var isFinalOrPastUsefulLife = input.PeriodEndDate.AddDays(1) >= usefulLifeEndExclusive;

        decimal depreciationAmount;
        bool wasCappedAtSalvage;

        if (remainingDepreciable <= rounded || isFinalOrPastUsefulLife)
        {
            depreciationAmount = remainingDepreciable;
            wasCappedAtSalvage = true;
        }
        else
        {
            depreciationAmount = rounded;
            wasCappedAtSalvage = false;
        }

        var newAccumulatedDepreciation = input.AccumulatedDepreciationBase + depreciationAmount;
        var newNetBookValue = input.AcquisitionCostBase - newAccumulatedDepreciation;
        var becomesFullyDepreciated = depreciationAmount > 0m && newNetBookValue == input.SalvageValueBase;

        return new DepreciationCalculationResult(
            DepreciationAmount: depreciationAmount,
            NewAccumulatedDepreciation: newAccumulatedDepreciation,
            NewNetBookValue: newNetBookValue,
            BecomesFullyDepreciated: becomesFullyDepreciated,
            WasProRata: wasProRata,
            WasCappedAtSalvage: wasCappedAtSalvage);
    }

    private static int CalculateRemainingUsefulLifeMonths(DepreciationCalculationInput input)
    {
        var elapsedMonthsBeforeCurrentPeriod = Math.Max(
            0,
            ((input.PeriodStartDate.Year - input.InServiceDate.Year) * 12) +
            (input.PeriodStartDate.Month - input.InServiceDate.Month));
        return Math.Max(1, input.UsefulLifeMonths - elapsedMonthsBeforeCurrentPeriod);
    }

    private static void ValidateInput(DepreciationCalculationInput input)
    {
        var errors = new List<string>();

        if (!Enum.IsDefined(input.AssetStatus))
        {
            errors.Add($"Fixed asset status '{input.AssetStatus}' is not supported.");
        }

        if (!Enum.IsDefined(input.DepreciationMethod))
        {
            errors.Add($"Depreciation method '{input.DepreciationMethod}' is not supported.");
        }

        if (input.InServiceDate == default)
        {
            errors.Add("In-service date is required.");
        }

        if (input.PeriodStartDate == default)
        {
            errors.Add("Period start date is required.");
        }

        if (input.PeriodEndDate == default)
        {
            errors.Add("Period end date is required.");
        }

        if (input.PeriodStartDate != default &&
            input.PeriodEndDate != default &&
            input.PeriodStartDate > input.PeriodEndDate)
        {
            errors.Add("Period start date must be on or before period end date.");
        }

        if (input.AcquisitionCostBase <= 0m)
        {
            errors.Add("Acquisition cost in base currency must be greater than zero.");
        }

        if (input.SalvageValueBase < 0m)
        {
            errors.Add("Salvage value in base currency must be non-negative.");
        }
        else if (input.AcquisitionCostBase > 0m && input.SalvageValueBase > input.AcquisitionCostBase)
        {
            errors.Add("Salvage value in base currency must not exceed acquisition cost.");
        }

        if (input.AccumulatedDepreciationBase < 0m)
        {
            errors.Add("Accumulated depreciation in base currency must be non-negative.");
        }
        else if (input.AcquisitionCostBase > 0m && input.AccumulatedDepreciationBase > input.AcquisitionCostBase)
        {
            errors.Add("Accumulated depreciation must not exceed acquisition cost.");
        }

        if (input.UsefulLifeMonths <= 0)
        {
            errors.Add("Useful life in months must be greater than zero.");
        }

        if (input.DepreciationMethod == DepreciationMethod.DecliningBalance)
        {
            if (!input.DecliningBalanceRatePercent.HasValue ||
                input.DecliningBalanceRatePercent.Value <= 0m ||
                input.DecliningBalanceRatePercent.Value > 100m)
            {
                errors.Add(
                    "Declining balance rate percent must be greater than 0 and less than or equal to 100.");
            }
        }

        if (input.BaseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            errors.Add($"Base currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidDepreciationInputErrorCode,
                string.Join(" ", errors));
        }
    }
}
