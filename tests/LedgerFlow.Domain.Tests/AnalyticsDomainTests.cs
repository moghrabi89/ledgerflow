using System.Text;
using LedgerFlow.Domain.Analytics;
using Xunit;

namespace LedgerFlow.Domain.Tests;

public sealed class AnalyticsDomainTests
{
    private static AnalyticsFinancialInputs CreateHealthyInputs() =>
        new(
            CurrentAssets: 250_000.000m,
            Inventory: 50_000.000m,
            TotalAssets: 500_000.000m,
            CurrentLiabilities: 100_000.000m,
            TotalLiabilities: 200_000.000m,
            TotalEquity: 300_000.000m,
            Revenue: 400_000.000m,
            CostOfGoodsSold: 240_000.000m,
            OperatingExpenses: 80_000.000m,
            NetIncome: 60_000.000m,
            EndingReceivables: 40_000.000m,
            EndingPayables: 30_000.000m,
            AverageInventory: 60_000.000m,
            PeriodDays: 365,
            BudgetTotal: 320_000.000m,
            BudgetActualTotal: 288_000.000m,
            CurrencyScale: 3);

    [Fact]
    public void EvaluateKpiScorecardComputesAllElevenCanonicalKpisAccurately()
    {
        var inputs = CreateHealthyInputs();

        var scorecard = AnalyticsRules.EvaluateKpiScorecard(inputs);

        Assert.Equal(11, scorecard.Count);
        Assert.Equal(AnalyticsKpiCodes.All.Count, scorecard.Count);

        var byCode = scorecard.ToDictionary(k => k.KpiCode);
        foreach (var code in AnalyticsKpiCodes.All)
        {
            Assert.True(byCode.ContainsKey(code));
            Assert.Equal(AnalyticsRules.OperationalIndicatorClassification, byCode[code].IndicatorClassification);
            Assert.Equal(AnalyticsKpiAlertStatus.Healthy, byCode[code].AlertStatus);
            Assert.False(string.IsNullOrWhiteSpace(byCode[code].NameEn));
            Assert.False(string.IsNullOrWhiteSpace(byCode[code].NameAr));
            Assert.False(string.IsNullOrWhiteSpace(byCode[code].FormulaDocumentation));
            Assert.Null(byCode[code].TargetValue);
            Assert.Null(byCode[code].WarningThreshold);
            Assert.Null(byCode[code].CriticalThreshold);
        }

        Assert.Equal(2.50m, byCode[AnalyticsKpiCodes.CurrentRatio].Value);
        Assert.Equal(2.00m, byCode[AnalyticsKpiCodes.QuickRatio].Value);
        Assert.Equal(150_000.000m, byCode[AnalyticsKpiCodes.WorkingCapital].Value);
        Assert.Equal(40.00m, byCode[AnalyticsKpiCodes.GrossMarginPct].Value);
        Assert.Equal(15.00m, byCode[AnalyticsKpiCodes.NetProfitMarginPct].Value);
        Assert.Equal(12.00m, byCode[AnalyticsKpiCodes.ReturnOnAssetsPct].Value);
        Assert.Equal(0.67m, byCode[AnalyticsKpiCodes.DebtToEquity].Value);
        Assert.Equal(36.50m, byCode[AnalyticsKpiCodes.DsoDays].Value);
        Assert.Equal(45.62m, byCode[AnalyticsKpiCodes.DpoDays].Value);
        Assert.Equal(4.00m, byCode[AnalyticsKpiCodes.InventoryTurnover].Value);
        Assert.Equal(90.00m, byCode[AnalyticsKpiCodes.BudgetUtilizationPct].Value);

        Assert.Contains("not statutory IFRS", AnalyticsRules.NonStatutoryDisclaimerEn, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("IFRS", AnalyticsRules.NonStatutoryDisclaimerAr, StringComparison.Ordinal);
    }

    [Fact]
    public void EvaluateKpiScorecardReturnsNullAndNotComputableForAllZeroOrNegativeDenominators()
    {
        var zeroInputs = new AnalyticsFinancialInputs(
            CurrentAssets: 100_000.000m,
            Inventory: 20_000.000m,
            TotalAssets: 0m,
            CurrentLiabilities: 0m,
            TotalLiabilities: 50_000.000m,
            TotalEquity: 0m,
            Revenue: 0m,
            CostOfGoodsSold: 0m,
            OperatingExpenses: 10_000.000m,
            NetIncome: -10_000.000m,
            EndingReceivables: 15_000.000m,
            EndingPayables: 12_000.000m,
            AverageInventory: 0m,
            PeriodDays: 365,
            BudgetTotal: 0m,
            BudgetActualTotal: 50_000.000m,
            CurrencyScale: 3);

        var scorecard = AnalyticsRules.EvaluateKpiScorecard(zeroInputs).ToDictionary(k => k.KpiCode);

        Assert.Null(scorecard[AnalyticsKpiCodes.CurrentRatio].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.CurrentRatio].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.QuickRatio].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.QuickRatio].AlertStatus);

        // Working capital is always computable (subtraction, no denominator).
        Assert.Equal(100_000.000m, scorecard[AnalyticsKpiCodes.WorkingCapital].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.Healthy, scorecard[AnalyticsKpiCodes.WorkingCapital].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.GrossMarginPct].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.GrossMarginPct].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.NetProfitMarginPct].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.NetProfitMarginPct].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.ReturnOnAssetsPct].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.ReturnOnAssetsPct].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.DebtToEquity].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.DebtToEquity].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.DsoDays].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.DsoDays].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.DpoDays].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.DpoDays].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.InventoryTurnover].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.InventoryTurnover].AlertStatus);

        Assert.Null(scorecard[AnalyticsKpiCodes.BudgetUtilizationPct].Value);
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, scorecard[AnalyticsKpiCodes.BudgetUtilizationPct].AlertStatus);
    }

    [Fact]
    public void EvaluateKpiScorecardReturnsNullForNegativeDenominatorsAndZeroPeriodDays()
    {
        var negativeInputs = CreateHealthyInputs() with
        {
            CurrentLiabilities = -10m,
            TotalAssets = -100m,
            TotalEquity = -50m,
            Revenue = -1m,
            CostOfGoodsSold = -5m,
            AverageInventory = -2m,
            PeriodDays = 0,
            BudgetTotal = -200_000.000m,
            BudgetActualTotal = 100_000.000m
        };

        var scorecard = AnalyticsRules.EvaluateKpiScorecard(negativeInputs).ToDictionary(k => k.KpiCode);

        Assert.Null(scorecard[AnalyticsKpiCodes.CurrentRatio].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.QuickRatio].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.GrossMarginPct].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.NetProfitMarginPct].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.ReturnOnAssetsPct].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.DebtToEquity].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.DsoDays].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.DpoDays].Value);
        Assert.Null(scorecard[AnalyticsKpiCodes.InventoryTurnover].Value);
        // Negative budget total uses Math.Abs(BudgetTotal) so utilization is computable.
        Assert.Equal(50.00m, scorecard[AnalyticsKpiCodes.BudgetUtilizationPct].Value);

        // Also test positive revenue/COGS with PeriodDays <= 0 for DSO/DPO guard.
        var zeroPeriodInputs = CreateHealthyInputs() with { PeriodDays = 0 };
        var zeroPeriodScorecard = AnalyticsRules.EvaluateKpiScorecard(zeroPeriodInputs).ToDictionary(k => k.KpiCode);
        Assert.Null(zeroPeriodScorecard[AnalyticsKpiCodes.DsoDays].Value);
        Assert.Null(zeroPeriodScorecard[AnalyticsKpiCodes.DpoDays].Value);
    }

    [Fact]
    public void EvaluateKpiScorecardAppliesTargetsAndPopulatesAlertStatuses()
    {
        var inputs = CreateHealthyInputs();
        var targets = new Dictionary<string, AnalyticsKpiTargetDefinition>
        {
            [AnalyticsKpiCodes.CurrentRatio] = new(
                AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiDirection.HigherIsBetter,
                TargetValue: 2.00m,
                WarningThreshold: 1.50m,
                CriticalThreshold: 1.00m),
            [AnalyticsKpiCodes.GrossMarginPct] = new(
                AnalyticsKpiCodes.GrossMarginPct,
                AnalyticsKpiDirection.HigherIsBetter,
                TargetValue: 50.00m,
                WarningThreshold: 45.00m,
                CriticalThreshold: 35.00m),
            [AnalyticsKpiCodes.DsoDays] = new(
                AnalyticsKpiCodes.DsoDays,
                AnalyticsKpiDirection.LowerIsBetter,
                TargetValue: 20.00m,
                WarningThreshold: 30.00m,
                CriticalThreshold: 35.00m)
        };

        var scorecard = AnalyticsRules.EvaluateKpiScorecard(inputs, targets).ToDictionary(k => k.KpiCode);

        Assert.Equal(AnalyticsKpiAlertStatus.Healthy, scorecard[AnalyticsKpiCodes.CurrentRatio].AlertStatus);
        Assert.Equal(2.00m, scorecard[AnalyticsKpiCodes.CurrentRatio].TargetValue);
        Assert.Equal(1.50m, scorecard[AnalyticsKpiCodes.CurrentRatio].WarningThreshold);
        Assert.Equal(1.00m, scorecard[AnalyticsKpiCodes.CurrentRatio].CriticalThreshold);

        // GrossMarginPct = 40.00 (< 45 warning, >= 35 critical) => Warning
        Assert.Equal(AnalyticsKpiAlertStatus.Warning, scorecard[AnalyticsKpiCodes.GrossMarginPct].AlertStatus);

        // DsoDays = 36.50 (> 35 critical) => Critical
        Assert.Equal(AnalyticsKpiAlertStatus.Critical, scorecard[AnalyticsKpiCodes.DsoDays].AlertStatus);

        // Unconfigured KPI remains Healthy with null thresholds
        Assert.Equal(AnalyticsKpiAlertStatus.Healthy, scorecard[AnalyticsKpiCodes.QuickRatio].AlertStatus);
        Assert.Null(scorecard[AnalyticsKpiCodes.QuickRatio].TargetValue);
    }

    [Fact]
    public void EvaluateKpiScorecardRejectsInvalidCurrencyScaleAndNullInputs()
    {
        Assert.Throws<ArgumentNullException>(() => AnalyticsRules.EvaluateKpiScorecard(null!));

        var badScale = CreateHealthyInputs() with { CurrencyScale = 7 };
        var ex = Assert.Throws<AnalyticsDomainException>(() => AnalyticsRules.EvaluateKpiScorecard(badScale));
        Assert.Equal("analytics.invalid_currency_scale", ex.ErrorCode);
    }

    [Theory]
    [InlineData(2.50, AnalyticsKpiAlertStatus.Healthy)]
    [InlineData(1.50, AnalyticsKpiAlertStatus.Healthy)]
    [InlineData(1.49, AnalyticsKpiAlertStatus.Warning)]
    [InlineData(1.00, AnalyticsKpiAlertStatus.Warning)]
    [InlineData(0.99, AnalyticsKpiAlertStatus.Critical)]
    public void EvaluateAlertStatusHandlesHigherIsBetterThresholds(decimal value, AnalyticsKpiAlertStatus expected)
    {
        var target = new AnalyticsKpiTargetDefinition(
            AnalyticsKpiCodes.CurrentRatio,
            AnalyticsKpiDirection.HigherIsBetter,
            TargetValue: 2.00m,
            WarningThreshold: 1.50m,
            CriticalThreshold: 1.00m);

        Assert.Equal(expected, AnalyticsRules.EvaluateAlertStatus(value, target));
    }

    [Theory]
    [InlineData(20.00, AnalyticsKpiAlertStatus.Healthy)]
    [InlineData(30.00, AnalyticsKpiAlertStatus.Healthy)]
    [InlineData(30.01, AnalyticsKpiAlertStatus.Warning)]
    [InlineData(45.00, AnalyticsKpiAlertStatus.Warning)]
    [InlineData(45.01, AnalyticsKpiAlertStatus.Critical)]
    public void EvaluateAlertStatusHandlesLowerIsBetterThresholds(decimal value, AnalyticsKpiAlertStatus expected)
    {
        var target = new AnalyticsKpiTargetDefinition(
            AnalyticsKpiCodes.DsoDays,
            AnalyticsKpiDirection.LowerIsBetter,
            TargetValue: 25.00m,
            WarningThreshold: 30.00m,
            CriticalThreshold: 45.00m);

        Assert.Equal(expected, AnalyticsRules.EvaluateAlertStatus(value, target));
    }

    [Fact]
    public void EvaluateAlertStatusHandlesNullValueAndNullTarget()
    {
        var target = new AnalyticsKpiTargetDefinition(
            AnalyticsKpiCodes.CurrentRatio,
            AnalyticsKpiDirection.HigherIsBetter,
            2.00m,
            1.50m,
            1.00m);

        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, AnalyticsRules.EvaluateAlertStatus(null, target));
        Assert.Equal(AnalyticsKpiAlertStatus.NotComputable, AnalyticsRules.EvaluateAlertStatus(null, null));
        Assert.Equal(AnalyticsKpiAlertStatus.Healthy, AnalyticsRules.EvaluateAlertStatus(1.25m, null));
    }

    [Fact]
    public void ValidateKpiTargetAcceptsValidHigherAndLowerTargets()
    {
        AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
            AnalyticsKpiCodes.CurrentRatio,
            AnalyticsKpiDirection.HigherIsBetter,
            TargetValue: 2.00m,
            WarningThreshold: 1.50m,
            CriticalThreshold: 1.00m));

        AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
            AnalyticsKpiCodes.DsoDays,
            AnalyticsKpiDirection.LowerIsBetter,
            TargetValue: 30.00m,
            WarningThreshold: 45.00m,
            CriticalThreshold: 60.00m));
    }

    [Fact]
    public void ValidateKpiTargetRejectsInvalidCodeDirectionAndThresholdOrdering()
    {
        Assert.Throws<ArgumentNullException>(() => AnalyticsRules.ValidateKpiTarget(null!));

        var exBlank = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                " ",
                AnalyticsKpiDirection.HigherIsBetter,
                2.0m, 1.5m, 1.0m)));
        Assert.Equal("analytics.invalid_kpi_code", exBlank.ErrorCode);

        var exUnknown = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                "UNKNOWN_KPI",
                AnalyticsKpiDirection.HigherIsBetter,
                2.0m, 1.5m, 1.0m)));
        Assert.Equal("analytics.invalid_kpi_code", exUnknown.ErrorCode);

        var exDirection = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                AnalyticsKpiCodes.CurrentRatio,
                (AnalyticsKpiDirection)99,
                2.0m, 1.5m, 1.0m)));
        Assert.Equal("analytics.invalid_kpi_direction", exDirection.ErrorCode);

        // HigherIsBetter: Critical > Warning
        var exHigher1 = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiDirection.HigherIsBetter,
                TargetValue: 2.0m,
                WarningThreshold: 1.0m,
                CriticalThreshold: 1.5m)));
        Assert.Equal("analytics.invalid_threshold_order", exHigher1.ErrorCode);

        // HigherIsBetter: Warning > Target
        var exHigher2 = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiDirection.HigherIsBetter,
                TargetValue: 1.5m,
                WarningThreshold: 2.0m,
                CriticalThreshold: 1.0m)));
        Assert.Equal("analytics.invalid_threshold_order", exHigher2.ErrorCode);

        // LowerIsBetter: Target > Warning
        var exLower1 = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                AnalyticsKpiCodes.DsoDays,
                AnalyticsKpiDirection.LowerIsBetter,
                TargetValue: 50.0m,
                WarningThreshold: 40.0m,
                CriticalThreshold: 60.0m)));
        Assert.Equal("analytics.invalid_threshold_order", exLower1.ErrorCode);

        // LowerIsBetter: Warning > Critical
        var exLower2 = Assert.Throws<AnalyticsDomainException>(() =>
            AnalyticsRules.ValidateKpiTarget(new AnalyticsKpiTargetDefinition(
                AnalyticsKpiCodes.DsoDays,
                AnalyticsKpiDirection.LowerIsBetter,
                TargetValue: 30.0m,
                WarningThreshold: 70.0m,
                CriticalThreshold: 60.0m)));
        Assert.Equal("analytics.invalid_threshold_order", exLower2.ErrorCode);
    }

    [Theory]
    [InlineData("=SUM(A1:A10)", "'=SUM(A1:A10)")]
    [InlineData("+CMD|' /C calc'!A0", "'+CMD|' /C calc'!A0")]
    [InlineData("-2+3+cmd|' /C calc'!A0", "'-2+3+cmd|' /C calc'!A0")]
    [InlineData("@SUM(1+1)*cmd|' /C calc'!A0", "'@SUM(1+1)*cmd|' /C calc'!A0")]
    [InlineData("\t=1+1", "'\t=1+1")]
    [InlineData("\r=1+1", "\"'\r=1+1\"")]
    [InlineData("  =HYPERLINK(\"http://evil\")", "\"'  =HYPERLINK(\"\"http://evil\"\")\"")]
    public void NeutralizeCsvCellPrefixesAllFormulaTriggerCharacters(string raw, string expected)
    {
        var neutralized = AnalyticsRules.NeutralizeCsvCell(raw, isNumeric: false);
        Assert.Equal(expected, neutralized);
    }

    [Fact]
    public void NeutralizeCsvCellPreservesNumericNegativesAndEscapesRfc4180()
    {
        Assert.Equal(string.Empty, AnalyticsRules.NeutralizeCsvCell(null));
        Assert.Equal(string.Empty, AnalyticsRules.NeutralizeCsvCell(string.Empty));
        Assert.Equal("-125.500", AnalyticsRules.NeutralizeCsvCell("-125.500", isNumeric: true));
        Assert.Equal("+12.34", AnalyticsRules.NeutralizeCsvCell("+12.34", isNumeric: true));
        Assert.Equal("Plain Text", AnalyticsRules.NeutralizeCsvCell("Plain Text", isNumeric: false));
        Assert.Equal("   ", AnalyticsRules.NeutralizeCsvCell("   ", isNumeric: false));
        Assert.Equal("\"Alpha, Beta\"", AnalyticsRules.NeutralizeCsvCell("Alpha, Beta", isNumeric: false));
        Assert.Equal("\"Say \"\"Hello\"\"\"", AnalyticsRules.NeutralizeCsvCell("Say \"Hello\"", isNumeric: false));
        Assert.Equal("\"Line1\nLine2\"", AnalyticsRules.NeutralizeCsvCell("Line1\nLine2", isNumeric: false));
    }

    [Fact]
    public void BuildSafeCsvBytesEmitsUtf8BomWithCrlfAndFormulaNeutralization()
    {
        var headers = new[] { "KPI", "Label", "Value" };
        var rows = new IReadOnlyList<(string Value, bool IsNumeric)>[]
        {
            new (string, bool)[]
            {
                ("CURRENT_RATIO", false),
                ("=HYPERLINK(\"x\")", false),
                ("-125.500", true)
            },
            new (string, bool)[]
            {
                ("WORKING_CAPITAL", false),
                ("رأس المال العامل, صافي", false),
                ("150000.000", true)
            }
        };

        var bytes = AnalyticsRules.BuildSafeCsvBytes(headers, rows);

        Assert.True(bytes.Length > 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);

        var text = Encoding.UTF8.GetString(bytes, 3, bytes.Length - 3);
        var expected =
            "KPI,Label,Value\r\n" +
            "CURRENT_RATIO,\"'=HYPERLINK(\"\"x\"\")\",-125.500\r\n" +
            "WORKING_CAPITAL,\"رأس المال العامل, صافي\",150000.000\r\n";

        Assert.Equal(expected, text);
    }

    [Fact]
    public void ComputeAndVerifyManifestHashDetectsTamperingAndInvalidInputs()
    {
        const string canonicalJson = "{\"packCode\":\"MGT-2026-01\",\"kpiCount\":11}";
        var hash = AnalyticsRules.ComputeManifestHashSha256(canonicalJson);

        Assert.Equal(AnalyticsRules.HashLengthBytes, hash.Length);
        Assert.True(AnalyticsRules.VerifyManifestHash(canonicalJson, hash));

        // Tampered JSON
        Assert.False(AnalyticsRules.VerifyManifestHash("{\"packCode\":\"MGT-2026-01\",\"kpiCount\":12}", hash));

        // Tampered hash byte
        var tamperedHash = (byte[])hash.Clone();
        tamperedHash[0] ^= 0xFF;
        Assert.False(AnalyticsRules.VerifyManifestHash(canonicalJson, tamperedHash));

        // Invalid inputs
        Assert.False(AnalyticsRules.VerifyManifestHash("", hash));
        Assert.False(AnalyticsRules.VerifyManifestHash("   ", hash));
        Assert.False(AnalyticsRules.VerifyManifestHash(canonicalJson, null!));
        Assert.False(AnalyticsRules.VerifyManifestHash(canonicalJson, new byte[16]));

        var ex = Assert.Throws<AnalyticsDomainException>(() => AnalyticsRules.ComputeManifestHashSha256("  "));
        Assert.Equal("analytics.empty_manifest", ex.ErrorCode);
    }

    [Fact]
    public void AnalyticsDomainExceptionSupportsInnerExceptionAndTrimsErrorCode()
    {
        var inner = new InvalidOperationException("root");
        var ex = new AnalyticsDomainException("  analytics.test  ", "Test failure", inner);

        Assert.Equal("analytics.test", ex.ErrorCode);
        Assert.Equal("Test failure", ex.Message);
        Assert.Same(inner, ex.InnerException);
    }
}
