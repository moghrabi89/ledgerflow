using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Domain.Tests.FixedAssets;

public sealed class DepreciationCalculationEngineTests
{
    [Fact]
    public void PeriodBeforeInServiceDateReturnsZeroDepreciation()
    {
        var result = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 2, 1),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 0m,
                UsefulLifeMonths: 12));

        Assert.Equal(0m, result.DepreciationAmount);
        Assert.Equal(0m, result.NewAccumulatedDepreciation);
        Assert.Equal(12000.000m, result.NewNetBookValue);
        Assert.False(result.BecomesFullyDepreciated);
        Assert.False(result.WasProRata);
        Assert.False(result.WasCappedAtSalvage);
    }

    [Fact]
    public void InServiceOnPeriodStartDateAndBeforePeriodStartDateYieldFullPeriodDepreciation()
    {
        var onStart = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1200.000m,
                AccumulatedDepreciationBase: 0m,
                UsefulLifeMonths: 12));

        Assert.Equal(900.000m, onStart.DepreciationAmount);
        Assert.Equal(900.000m, onStart.NewAccumulatedDepreciation);
        Assert.Equal(11100.000m, onStart.NewNetBookValue);
        Assert.False(onStart.WasProRata);
        Assert.False(onStart.WasCappedAtSalvage);
        Assert.False(onStart.BecomesFullyDepreciated);

        var afterStart = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 2, 1),
                PeriodEndDate: new DateOnly(2026, 2, 28),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1200.000m,
                AccumulatedDepreciationBase: 900.000m,
                UsefulLifeMonths: 12));

        Assert.Equal(900.000m, afterStart.DepreciationAmount);
        Assert.Equal(1800.000m, afterStart.NewAccumulatedDepreciation);
        Assert.Equal(10200.000m, afterStart.NewNetBookValue);
        Assert.False(afterStart.WasProRata);
    }

    [Fact]
    public void PartialPeriodProRataByDaysComputesExactJodRoundedAmount()
    {
        // 16 active days (Jan 16..Jan 31 inclusive) out of 31 days in January
        // Monthly base = (3100 - 0) / 10 = 310.000
        // Pro-rata = 310 * (16 / 31) = 160.000 exact
        var midMonth = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 16),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 3100.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 0m,
                UsefulLifeMonths: 10));

        Assert.Equal(160.000m, midMonth.DepreciationAmount);
        Assert.Equal(160.000m, midMonth.NewAccumulatedDepreciation);
        Assert.Equal(2940.000m, midMonth.NewNetBookValue);
        Assert.True(midMonth.WasProRata);
        Assert.False(midMonth.WasCappedAtSalvage);

        // Single-day in-service on PeriodEndDate: 1 / 31 of 310 = 10.000
        var lastDay = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 31),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 3100.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 0m,
                UsefulLifeMonths: 10));

        Assert.Equal(10.000m, lastDay.DepreciationAmount);
        Assert.True(lastDay.WasProRata);
    }

    [Fact]
    public void StraightLineFinalPeriodAbsorbsResidualFilsSoNetBookValueEqualsSalvageExactly()
    {
        // 1000.000 cost, 0.000 salvage, 3 months -> 333.333, 333.333, final absorbs 333.334 (zero residual fils)
        var periods = new (DateOnly Start, DateOnly End)[]
        {
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)),
            (new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
            (new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31))
        };

        var accumDep = 0m;
        var results = new List<DepreciationCalculationResult>();

        foreach (var (start, end) in periods)
        {
            var r = DepreciationCalculationEngine.CalculatePeriodDepreciation(
                new DepreciationCalculationInput(
                    AssetStatus: FixedAssetStatus.Active,
                    DepreciationMethod: DepreciationMethod.StraightLine,
                    InServiceDate: new DateOnly(2026, 1, 1),
                    PeriodStartDate: start,
                    PeriodEndDate: end,
                    AcquisitionCostBase: 1000.000m,
                    SalvageValueBase: 0m,
                    AccumulatedDepreciationBase: accumDep,
                    UsefulLifeMonths: 3));

            results.Add(r);
            accumDep = r.NewAccumulatedDepreciation;
        }

        Assert.Equal(333.333m, results[0].DepreciationAmount);
        Assert.False(results[0].WasCappedAtSalvage);
        Assert.False(results[0].BecomesFullyDepreciated);

        Assert.Equal(333.333m, results[1].DepreciationAmount);
        Assert.False(results[1].WasCappedAtSalvage);
        Assert.False(results[1].BecomesFullyDepreciated);

        Assert.Equal(333.334m, results[2].DepreciationAmount);
        Assert.Equal(1000.000m, results[2].NewAccumulatedDepreciation);
        Assert.Equal(0.000m, results[2].NewNetBookValue);
        Assert.True(results[2].WasCappedAtSalvage);
        Assert.True(results[2].BecomesFullyDepreciated);
    }

    [Fact]
    public void StraightLineWithMidMonthProRataAbsorbsExactRemainderInTrailingPeriod()
    {
        // 3-month life starting Jan 16 -> Jan (pro-rata), Feb (full), Mar (full), Apr (final remainder)
        var periods = new (DateOnly Start, DateOnly End)[]
        {
            (new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31)),
            (new DateOnly(2026, 2, 1), new DateOnly(2026, 2, 28)),
            (new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31)),
            (new DateOnly(2026, 4, 1), new DateOnly(2026, 4, 30))
        };

        var accumDep = 0m;
        DepreciationCalculationResult? lastResult = null;

        foreach (var (start, end) in periods)
        {
            lastResult = DepreciationCalculationEngine.CalculatePeriodDepreciation(
                new DepreciationCalculationInput(
                    AssetStatus: FixedAssetStatus.Active,
                    DepreciationMethod: DepreciationMethod.StraightLine,
                    InServiceDate: new DateOnly(2026, 1, 16),
                    PeriodStartDate: start,
                    PeriodEndDate: end,
                    AcquisitionCostBase: 1000.000m,
                    SalvageValueBase: 100.000m,
                    AccumulatedDepreciationBase: accumDep,
                    UsefulLifeMonths: 3));

            accumDep = lastResult.NewAccumulatedDepreciation;
            Assert.True(lastResult.NewNetBookValue >= 100.000m);
        }

        Assert.NotNull(lastResult);
        Assert.Equal(900.000m, lastResult.NewAccumulatedDepreciation);
        Assert.Equal(100.000m, lastResult.NewNetBookValue);
        Assert.True(lastResult.WasCappedAtSalvage);
        Assert.True(lastResult.BecomesFullyDepreciated);
    }

    [Fact]
    public void DecliningBalanceComputesPeriodDepreciationAndRespectsSalvageFloor()
    {
        // NBV = 12000, Rate = 24% annual -> 2% monthly = 240.000
        var month1 = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.DecliningBalance,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1000.000m,
                AccumulatedDepreciationBase: 0m,
                UsefulLifeMonths: 36,
                DecliningBalanceRatePercent: 24m));

        Assert.Equal(240.000m, month1.DepreciationAmount);
        Assert.Equal(240.000m, month1.NewAccumulatedDepreciation);
        Assert.Equal(11760.000m, month1.NewNetBookValue);
        Assert.False(month1.WasProRata);
        Assert.False(month1.WasCappedAtSalvage);

        // Near salvage floor: NBV = 1050.000, Salvage = 1000.000 (headroom = 50.000)
        // Uncapped declining balance at 60% = 1050 * 0.60 / 12 = 52.500 > 50.000 -> capped at 50.000!
        var capped = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.DecliningBalance,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 6, 1),
                PeriodEndDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1000.000m,
                AccumulatedDepreciationBase: 10950.000m,
                UsefulLifeMonths: 36,
                DecliningBalanceRatePercent: 60m));

        Assert.Equal(50.000m, capped.DepreciationAmount);
        Assert.Equal(11000.000m, capped.NewAccumulatedDepreciation);
        Assert.Equal(1000.000m, capped.NewNetBookValue);
        Assert.True(capped.WasCappedAtSalvage);
        Assert.True(capped.BecomesFullyDepreciated);
    }

    [Theory]
    [InlineData(FixedAssetStatus.Draft)]
    [InlineData(FixedAssetStatus.FullyDepreciated)]
    [InlineData(FixedAssetStatus.Disposed)]
    [InlineData(FixedAssetStatus.Reversed)]
    public void NonActiveAssetStatusReturnsZeroDepreciation(FixedAssetStatus status)
    {
        var result = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: status,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2025, 1, 1),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1000.000m,
                AccumulatedDepreciationBase: 2000.000m,
                UsefulLifeMonths: 36));

        Assert.Equal(0m, result.DepreciationAmount);
        Assert.Equal(2000.000m, result.NewAccumulatedDepreciation);
        Assert.Equal(10000.000m, result.NewNetBookValue);
        Assert.False(result.BecomesFullyDepreciated);
        Assert.False(result.WasProRata);
        Assert.False(result.WasCappedAtSalvage);
    }

    [Fact]
    public void ActiveAssetAlreadyAtSalvageFloorReturnsZeroDepreciation()
    {
        var result = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2024, 1, 1),
                PeriodStartDate: new DateOnly(2026, 1, 1),
                PeriodEndDate: new DateOnly(2026, 1, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 1000.000m,
                AccumulatedDepreciationBase: 11000.000m,
                UsefulLifeMonths: 36));

        Assert.Equal(0m, result.DepreciationAmount);
        Assert.Equal(11000.000m, result.NewAccumulatedDepreciation);
        Assert.Equal(1000.000m, result.NewNetBookValue);
        Assert.False(result.BecomesFullyDepreciated);
    }

    [Fact]
    public void InvalidDepreciationInputsThrowFixedAssetDomainException()
    {
        var ex = Assert.Throws<FixedAssetDomainException>(() =>
            DepreciationCalculationEngine.CalculatePeriodDepreciation(
                new DepreciationCalculationInput(
                    AssetStatus: FixedAssetStatus.Active,
                    DepreciationMethod: DepreciationMethod.DecliningBalance,
                    InServiceDate: new DateOnly(2026, 1, 1),
                    PeriodStartDate: new DateOnly(2026, 2, 1),
                    PeriodEndDate: new DateOnly(2026, 1, 31),
                    AcquisitionCostBase: 0m,
                    SalvageValueBase: -1m,
                    AccumulatedDepreciationBase: -5m,
                    UsefulLifeMonths: 0,
                    DecliningBalanceRatePercent: null)));

        Assert.Equal(DepreciationCalculationEngine.InvalidDepreciationInputErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void StraightLineProspectiveDepreciationAdjustsOverRemainingLifeAfterImpairmentAndRevaluation()
    {
        // Asset: Cost = 12,000, Salvage = 0, UsefulLife = 12 months, InService = 2026-01-01.
        // Baseline standard Straight-Line = 1,000.000 / month.
        // After 2 months (Jan, Feb): AccumDep = 2,000, NBV = 10,000, Remaining life at Mar = 10 months.

        // 1. After 3,000 impairment at end of Feb: AccumDep = 5,000, NBV = 7,000.
        //    Prospective monthly depreciation = (7,000 - 0) / 10 = 700.000 / month.
        var afterImpairmentMonth3 = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 3, 1),
                PeriodEndDate: new DateOnly(2026, 3, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 5000.000m,
                UsefulLifeMonths: 12,
                UseProspectiveRemainingLife: true));

        Assert.Equal(700.000m, afterImpairmentMonth3.DepreciationAmount);
        Assert.Equal(5700.000m, afterImpairmentMonth3.NewAccumulatedDepreciation);
        Assert.Equal(6300.000m, afterImpairmentMonth3.NewNetBookValue);

        // Next month (Apr, remaining life = 9 months): (6,300 - 0) / 9 = 700.000 / month.
        var afterImpairmentMonth4 = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 4, 1),
                PeriodEndDate: new DateOnly(2026, 4, 30),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 5700.000m,
                UsefulLifeMonths: 12,
                UseProspectiveRemainingLife: true));

        Assert.Equal(700.000m, afterImpairmentMonth4.DepreciationAmount);
        Assert.Equal(5600.000m, afterImpairmentMonth4.NewNetBookValue);

        // 2. After upward revaluation at end of Feb to Fair Value = 15,000 (+5,000):
        //    AcquisitionCostBase = 17,000, AccumDep = 2,000, NBV = 15,000, Remaining life at Mar = 10 months.
        //    Prospective monthly depreciation = (15,000 - 0) / 10 = 1,500.000 / month.
        var afterRevaluationMonth3 = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 3, 1),
                PeriodEndDate: new DateOnly(2026, 3, 31),
                AcquisitionCostBase: 17000.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 2000.000m,
                UsefulLifeMonths: 12,
                UseProspectiveRemainingLife: true));

        Assert.Equal(1500.000m, afterRevaluationMonth3.DepreciationAmount);
        Assert.Equal(3500.000m, afterRevaluationMonth3.NewAccumulatedDepreciation);
        Assert.Equal(13500.000m, afterRevaluationMonth3.NewNetBookValue);

        // 3. Standard unimpaired/unrevalued asset (UseProspectiveRemainingLife: false) stays 1,000.000 / month.
        var standardMonth3 = DepreciationCalculationEngine.CalculatePeriodDepreciation(
            new DepreciationCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DepreciationMethod: DepreciationMethod.StraightLine,
                InServiceDate: new DateOnly(2026, 1, 1),
                PeriodStartDate: new DateOnly(2026, 3, 1),
                PeriodEndDate: new DateOnly(2026, 3, 31),
                AcquisitionCostBase: 12000.000m,
                SalvageValueBase: 0m,
                AccumulatedDepreciationBase: 2000.000m,
                UsefulLifeMonths: 12));

        Assert.Equal(1000.000m, standardMonth3.DepreciationAmount);
    }
}
