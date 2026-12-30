using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Domain.Tests.FixedAssets;

public sealed class AssetRevaluationCalculatorTests
{
    [Fact]
    public void CalculateRevaluationUpwardWithNoPriorLossCreditsOciSurplus()
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: 1000.000m,
            FairValue: 1350.000m,
            ExistingRevaluationSurplus: 0.000m,
            PriorRevaluationLossInPnl: 0.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateRevaluation(request);

        Assert.Equal(1350.000m, result.NewCarryingAmount);
        Assert.Equal(350.000m, result.NewRevaluationSurplus);
        Assert.Equal(0.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal(350.000m, result.OciSurplusIncrease);
        Assert.Equal(0.000m, result.OciSurplusDecrease);
        Assert.Equal(0.000m, result.ProfitOrLossGain);
        Assert.Equal(0.000m, result.ProfitOrLossLoss);
        Assert.Equal(350.000m, result.OciDelta);
        Assert.Equal(0.000m, result.PnlDelta);
        Assert.True(result.IsBalanced);
    }

    [Fact]
    public void CalculateRevaluationUpwardReversesPriorPnlLossFirstThenCreditsOci()
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: 800.000m,
            FairValue: 1200.000m,
            ExistingRevaluationSurplus: 50.000m,
            PriorRevaluationLossInPnl: 150.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateRevaluation(request);

        Assert.Equal(1200.000m, result.NewCarryingAmount);
        Assert.Equal(150.000m, result.ProfitOrLossGain);
        Assert.Equal(250.000m, result.OciSurplusIncrease);
        Assert.Equal(300.000m, result.NewRevaluationSurplus);
        Assert.Equal(0.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal(250.000m, result.OciDelta);
        Assert.Equal(150.000m, result.PnlDelta);
        Assert.True(result.IsBalanced);
    }

    [Fact]
    public void CalculateRevaluationUpwardFullyAbsorbedByPriorPnlLossPostsZeroOci()
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: 800.000m,
            FairValue: 900.000m,
            ExistingRevaluationSurplus: 0.000m,
            PriorRevaluationLossInPnl: 250.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateRevaluation(request);

        Assert.Equal(900.000m, result.NewCarryingAmount);
        Assert.Equal(100.000m, result.ProfitOrLossGain);
        Assert.Equal(0.000m, result.OciSurplusIncrease);
        Assert.Equal(0.000m, result.NewRevaluationSurplus);
        Assert.Equal(150.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal(0.000m, result.OciDelta);
        Assert.Equal(100.000m, result.PnlDelta);
        Assert.True(result.IsBalanced);
    }

    [Fact]
    public void CalculateRevaluationDownwardReducesExistingOciFirstThenRecognizesPnlLoss()
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: 1300.000m,
            FairValue: 900.000m,
            ExistingRevaluationSurplus: 250.000m,
            PriorRevaluationLossInPnl: 0.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateRevaluation(request);

        Assert.Equal(900.000m, result.NewCarryingAmount);
        Assert.Equal(250.000m, result.OciSurplusDecrease);
        Assert.Equal(150.000m, result.ProfitOrLossLoss);
        Assert.Equal(0.000m, result.NewRevaluationSurplus);
        Assert.Equal(150.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal(-250.000m, result.OciDelta);
        Assert.Equal(-150.000m, result.PnlDelta);
        Assert.True(result.IsBalanced);
    }

    [Fact]
    public void CalculateRevaluationDownwardFullyAbsorbedByOciSurplusPostsZeroPnlLoss()
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: 1300.000m,
            FairValue: 1150.000m,
            ExistingRevaluationSurplus: 300.000m,
            PriorRevaluationLossInPnl: 0.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateRevaluation(request);

        Assert.Equal(1150.000m, result.NewCarryingAmount);
        Assert.Equal(150.000m, result.OciSurplusDecrease);
        Assert.Equal(0.000m, result.ProfitOrLossLoss);
        Assert.Equal(150.000m, result.NewRevaluationSurplus);
        Assert.Equal(0.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal(-150.000m, result.OciDelta);
        Assert.Equal(0.000m, result.PnlDelta);
        Assert.True(result.IsBalanced);
    }

    [Fact]
    public void CalculateImpairmentReversalCapsAtUndepreciatedHistoricalCarryingCeiling()
    {
        // Current carrying = 600, recoverable = 950, historical depreciated ceiling = 820,
        // cumulative impairment = 300 -> max reversal is 820 - 600 = 220 (not 300 or 350).
        var request = new AssetImpairmentReversalRequest(
            CurrentCarryingAmount: 600.000m,
            RecoverableAmount: 950.000m,
            CumulativeImpairmentBalance: 300.000m,
            UndepreciatedHistoricalCarryingCeiling: 820.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateImpairmentReversal(request);

        Assert.Equal(220.000m, result.ReversalAmount);
        Assert.Equal(820.000m, result.NewCarryingAmount);
        Assert.Equal(80.000m, result.RemainingImpairmentBalance);
    }

    [Fact]
    public void CalculateImpairmentReversalCapsAtRecoverableAmountWhenBelowHistoricalCeiling()
    {
        var request = new AssetImpairmentReversalRequest(
            CurrentCarryingAmount: 600.000m,
            RecoverableAmount: 740.000m,
            CumulativeImpairmentBalance: 300.000m,
            UndepreciatedHistoricalCarryingCeiling: 820.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateImpairmentReversal(request);

        Assert.Equal(140.000m, result.ReversalAmount);
        Assert.Equal(740.000m, result.NewCarryingAmount);
        Assert.Equal(160.000m, result.RemainingImpairmentBalance);
    }

    [Fact]
    public void CalculateImpairmentReversalCapsAtCumulativeImpairmentBalance()
    {
        var request = new AssetImpairmentReversalRequest(
            CurrentCarryingAmount: 600.000m,
            RecoverableAmount: 900.000m,
            CumulativeImpairmentBalance: 120.000m,
            UndepreciatedHistoricalCarryingCeiling: 850.000m,
            CurrencyScale: 3);

        var result = AssetRevaluationCalculator.CalculateImpairmentReversal(request);

        Assert.Equal(120.000m, result.ReversalAmount);
        Assert.Equal(720.000m, result.NewCarryingAmount);
        Assert.Equal(0.000m, result.RemainingImpairmentBalance);
    }

    [Theory]
    [InlineData(-1, 100, 0, 0)]
    [InlineData(100, -1, 0, 0)]
    [InlineData(100, 120, -5, 0)]
    [InlineData(100, 120, 0, -5)]
    [InlineData(100, 100, 0, 0)]
    public void CalculateRevaluationRejectsInvalidInputs(
        decimal carrying,
        decimal fairValue,
        decimal existingSurplus,
        decimal priorLoss)
    {
        var request = new AssetRevaluationRequest(
            CurrentCarryingAmount: carrying,
            FairValue: fairValue,
            ExistingRevaluationSurplus: existingSurplus,
            PriorRevaluationLossInPnl: priorLoss,
            CurrencyScale: 3);

        var ex = Assert.Throws<FixedAssetDomainException>(() =>
            AssetRevaluationCalculator.CalculateRevaluation(request));

        Assert.Equal(AssetRevaluationCalculator.InvalidRevaluationInputErrorCode, ex.ErrorCode);
    }

    [Theory]
    [InlineData(600, 800, 0, 850)]
    [InlineData(600, 800, -10, 850)]
    [InlineData(600, 600, 100, 850)]
    [InlineData(600, 550, 100, 850)]
    [InlineData(600, 800, 100, 590)]
    [InlineData(-1, 800, 100, 850)]
    public void CalculateImpairmentReversalRejectsInvalidInputs(
        decimal carrying,
        decimal recoverable,
        decimal cumulativeImpairment,
        decimal historicalCeiling)
    {
        var request = new AssetImpairmentReversalRequest(
            CurrentCarryingAmount: carrying,
            RecoverableAmount: recoverable,
            CumulativeImpairmentBalance: cumulativeImpairment,
            UndepreciatedHistoricalCarryingCeiling: historicalCeiling,
            CurrencyScale: 3);

        var ex = Assert.Throws<FixedAssetDomainException>(() =>
            AssetRevaluationCalculator.CalculateImpairmentReversal(request));

        Assert.Equal(AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode, ex.ErrorCode);
    }
}
