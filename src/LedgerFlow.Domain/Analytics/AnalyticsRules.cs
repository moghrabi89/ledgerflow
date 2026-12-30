using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Analytics;

public static class AnalyticsRules
{
    public const int HashLengthBytes = 32;
    public const string OperationalIndicatorClassification = "OperationalIndicator";

    public const string NonStatutoryDisclaimerEn =
        "Operational management indicators derived from posted ledger balances. " +
        "These KPIs are analytical tools for internal management decision-making and are not statutory IFRS financial statements.";

    public const string NonStatutoryDisclaimerAr =
        "مؤشرات إدارية تشغيلية مشتقة من أرصدة دفتر الأستاذ المرحّلة. " +
        "تُعد هذه المؤشرات أدوات تحليلية لدعم القرار الإداري الداخلي ولا تمثّل قوائم مالية قانونية وفق معايير التقارير المالية الدولية (IFRS).";

    public static IReadOnlyList<AnalyticsKpiEvaluation> EvaluateKpiScorecard(
        AnalyticsFinancialInputs inputs,
        IReadOnlyDictionary<string, AnalyticsKpiTargetDefinition>? targets = null)
    {
        ArgumentNullException.ThrowIfNull(inputs);

        if (inputs.CurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new AnalyticsDomainException(
                "analytics.invalid_currency_scale",
                $"Currency scale {inputs.CurrencyScale} exceeds maximum supported scale {CurrencyRules.MaximumCurrencyScale}.");
        }

        decimal? currentRatio = inputs.CurrentLiabilities <= 0m
            ? null
            : RoundRatio(inputs.CurrentAssets / inputs.CurrentLiabilities);

        decimal? quickRatio = inputs.CurrentLiabilities <= 0m
            ? null
            : RoundRatio((inputs.CurrentAssets - inputs.Inventory) / inputs.CurrentLiabilities);

        decimal workingCapital = CurrencyRules.RoundMonetary(
            inputs.CurrentAssets - inputs.CurrentLiabilities,
            inputs.CurrencyScale);

        decimal? grossMarginPct = inputs.Revenue <= 0m
            ? null
            : RoundRatio(((inputs.Revenue - inputs.CostOfGoodsSold) / inputs.Revenue) * 100m);

        decimal? netProfitMarginPct = inputs.Revenue <= 0m
            ? null
            : RoundRatio((inputs.NetIncome / inputs.Revenue) * 100m);

        decimal? returnOnAssetsPct = inputs.TotalAssets <= 0m
            ? null
            : RoundRatio((inputs.NetIncome / inputs.TotalAssets) * 100m);

        decimal? debtToEquity = inputs.TotalEquity <= 0m
            ? null
            : RoundRatio(inputs.TotalLiabilities / inputs.TotalEquity);

        decimal? dsoDays = inputs.Revenue <= 0m || inputs.PeriodDays <= 0
            ? null
            : RoundRatio((inputs.EndingReceivables / inputs.Revenue) * inputs.PeriodDays);

        decimal? dpoDays = inputs.CostOfGoodsSold <= 0m || inputs.PeriodDays <= 0
            ? null
            : RoundRatio((inputs.EndingPayables / inputs.CostOfGoodsSold) * inputs.PeriodDays);

        decimal? inventoryTurnover = inputs.AverageInventory <= 0m
            ? null
            : RoundRatio(inputs.CostOfGoodsSold / inputs.AverageInventory);

        decimal? budgetUtilizationPct = inputs.BudgetTotal == 0m
            ? null
            : RoundRatio((inputs.BudgetActualTotal / Math.Abs(inputs.BudgetTotal)) * 100m);

        return
        [
            BuildEvaluation(
                AnalyticsKpiCodes.CurrentRatio,
                AnalyticsKpiCategory.Liquidity,
                "Current Ratio",
                "نسبة التداول",
                "Current Assets / Current Liabilities (not computable when Current Liabilities <= 0)",
                "x",
                currentRatio,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.QuickRatio,
                AnalyticsKpiCategory.Liquidity,
                "Quick Ratio",
                "النسبة السريعة",
                "(Current Assets - Inventory) / Current Liabilities (not computable when Current Liabilities <= 0)",
                "x",
                quickRatio,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.WorkingCapital,
                AnalyticsKpiCategory.Liquidity,
                "Working Capital",
                "رأس المال العامل",
                "Current Assets - Current Liabilities (rounded to base currency scale)",
                "Amount",
                workingCapital,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.GrossMarginPct,
                AnalyticsKpiCategory.Profitability,
                "Gross Margin %",
                "نسبة هامش الربح الإجمالي",
                "((Revenue - Cost of Goods Sold) / Revenue) * 100 (not computable when Revenue <= 0)",
                "%",
                grossMarginPct,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.NetProfitMarginPct,
                AnalyticsKpiCategory.Profitability,
                "Net Profit Margin %",
                "نسبة صافي هامش الربح",
                "(Net Income / Revenue) * 100 (not computable when Revenue <= 0)",
                "%",
                netProfitMarginPct,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.ReturnOnAssetsPct,
                AnalyticsKpiCategory.Profitability,
                "Return on Assets %",
                "العائد على الأصول",
                "(Net Income / Total Assets) * 100 (not computable when Total Assets <= 0)",
                "%",
                returnOnAssetsPct,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.DebtToEquity,
                AnalyticsKpiCategory.Leverage,
                "Debt-to-Equity Ratio",
                "نسبة الدين إلى حقوق الملكية",
                "Total Liabilities / Total Equity (not computable when Total Equity <= 0)",
                "x",
                debtToEquity,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.DsoDays,
                AnalyticsKpiCategory.WorkingCapital,
                "Days Sales Outstanding (DSO)",
                "متوسط فترة التحصيل (بالأيام)",
                "(Ending Receivables / Revenue) * Period Days (not computable when Revenue <= 0 or Period Days <= 0)",
                "days",
                dsoDays,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.DpoDays,
                AnalyticsKpiCategory.WorkingCapital,
                "Days Payables Outstanding (DPO)",
                "متوسط فترة السداد (بالأيام)",
                "(Ending Payables / Cost of Goods Sold) * Period Days (not computable when COGS <= 0 or Period Days <= 0)",
                "days",
                dpoDays,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.InventoryTurnover,
                AnalyticsKpiCategory.WorkingCapital,
                "Inventory Turnover",
                "معدل دوران المخزون",
                "Cost of Goods Sold / Average Inventory (not computable when Average Inventory <= 0)",
                "x",
                inventoryTurnover,
                targets),
            BuildEvaluation(
                AnalyticsKpiCodes.BudgetUtilizationPct,
                AnalyticsKpiCategory.BudgetExecution,
                "Budget Utilization %",
                "نسبة استغلال الموازنة",
                "(Budget Actual Total / |Budget Total|) * 100 (not computable when Budget Total == 0)",
                "%",
                budgetUtilizationPct,
                targets)
        ];
    }

    public static AnalyticsKpiAlertStatus EvaluateAlertStatus(
        decimal? value,
        AnalyticsKpiTargetDefinition? target)
    {
        if (!value.HasValue)
        {
            return AnalyticsKpiAlertStatus.NotComputable;
        }

        if (target is null)
        {
            return AnalyticsKpiAlertStatus.Healthy;
        }

        var actual = value.Value;
        if (target.Direction == AnalyticsKpiDirection.HigherIsBetter)
        {
            if (actual < target.CriticalThreshold)
            {
                return AnalyticsKpiAlertStatus.Critical;
            }

            if (actual < target.WarningThreshold)
            {
                return AnalyticsKpiAlertStatus.Warning;
            }

            return AnalyticsKpiAlertStatus.Healthy;
        }

        if (actual > target.CriticalThreshold)
        {
            return AnalyticsKpiAlertStatus.Critical;
        }

        if (actual > target.WarningThreshold)
        {
            return AnalyticsKpiAlertStatus.Warning;
        }

        return AnalyticsKpiAlertStatus.Healthy;
    }

    public static void ValidateKpiTarget(AnalyticsKpiTargetDefinition target)
    {
        ArgumentNullException.ThrowIfNull(target);

        var normalizedCode = target.KpiCode?.Trim();
        if (string.IsNullOrWhiteSpace(normalizedCode) || !AnalyticsKpiCodes.All.Contains(normalizedCode))
        {
            throw new AnalyticsDomainException(
                "analytics.invalid_kpi_code",
                $"KPI code '{target.KpiCode}' is not a recognized canonical KPI code.");
        }

        if (!Enum.IsDefined(target.Direction))
        {
            throw new AnalyticsDomainException(
                "analytics.invalid_kpi_direction",
                $"KPI direction '{target.Direction}' is not valid.");
        }

        if (target.Direction == AnalyticsKpiDirection.HigherIsBetter)
        {
            if (target.CriticalThreshold > target.WarningThreshold ||
                target.WarningThreshold > target.TargetValue)
            {
                throw new AnalyticsDomainException(
                    "analytics.invalid_threshold_order",
                    "For HigherIsBetter KPIs, thresholds must satisfy CriticalThreshold <= WarningThreshold <= TargetValue.");
            }
        }
        else if (target.TargetValue > target.WarningThreshold ||
                 target.WarningThreshold > target.CriticalThreshold)
        {
            throw new AnalyticsDomainException(
                "analytics.invalid_threshold_order",
                "For LowerIsBetter KPIs, thresholds must satisfy TargetValue <= WarningThreshold <= CriticalThreshold.");
        }
    }

    public static string NeutralizeCsvCell(string? rawValue, bool isNumeric = false)
    {
        if (string.IsNullOrEmpty(rawValue))
        {
            return string.Empty;
        }

        var value = rawValue;
        var trimmedStart = value.TrimStart(' ');
        var needsNeutralization = !isNumeric &&
            (IsFormulaTriggerChar(value[0]) ||
             (trimmedStart.Length > 0 && IsFormulaTriggerChar(trimmedStart[0])));

        if (needsNeutralization)
        {
            value = "'" + value;
        }

        if (value.Contains(',') || value.Contains('"') || value.Contains('\r') || value.Contains('\n'))
        {
            return "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
        }

        return value;
    }

    public static byte[] BuildSafeCsvBytes(
        IReadOnlyList<string> headers,
        IReadOnlyList<IReadOnlyList<(string Value, bool IsNumeric)>> rows)
    {
        ArgumentNullException.ThrowIfNull(headers);
        ArgumentNullException.ThrowIfNull(rows);

        var sb = new StringBuilder();
        for (var i = 0; i < headers.Count; i++)
        {
            if (i > 0)
            {
                sb.Append(',');
            }

            sb.Append(NeutralizeCsvCell(headers[i], isNumeric: false));
        }

        sb.Append("\r\n");

        foreach (var row in rows)
        {
            ArgumentNullException.ThrowIfNull(row);
            for (var i = 0; i < row.Count; i++)
            {
                if (i > 0)
                {
                    sb.Append(',');
                }

                sb.Append(NeutralizeCsvCell(row[i].Value, row[i].IsNumeric));
            }

            sb.Append("\r\n");
        }

        var utf8WithBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var preamble = utf8WithBom.GetPreamble();
        var body = utf8WithBom.GetBytes(sb.ToString());
        var result = new byte[preamble.Length + body.Length];
        Buffer.BlockCopy(preamble, 0, result, 0, preamble.Length);
        Buffer.BlockCopy(body, 0, result, preamble.Length, body.Length);
        return result;
    }

    public static byte[] ComputeManifestHashSha256(string canonicalJson)
    {
        if (string.IsNullOrWhiteSpace(canonicalJson))
        {
            throw new AnalyticsDomainException(
                "analytics.empty_manifest",
                "Manifest JSON must not be empty.");
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
    }

    public static bool VerifyManifestHash(string canonicalJson, byte[] expectedSha256)
    {
        if (string.IsNullOrWhiteSpace(canonicalJson) ||
            expectedSha256 is null ||
            expectedSha256.Length != HashLengthBytes)
        {
            return false;
        }

        var computed = ComputeManifestHashSha256(canonicalJson);
        return CryptographicOperations.FixedTimeEquals(computed, expectedSha256);
    }

    private static AnalyticsKpiEvaluation BuildEvaluation(
        string kpiCode,
        AnalyticsKpiCategory category,
        string nameEn,
        string nameAr,
        string formulaDocumentation,
        string unit,
        decimal? value,
        IReadOnlyDictionary<string, AnalyticsKpiTargetDefinition>? targets)
    {
        AnalyticsKpiTargetDefinition? target = null;
        if (targets is not null)
        {
            targets.TryGetValue(kpiCode, out target);
        }

        var alertStatus = EvaluateAlertStatus(value, target);
        return new AnalyticsKpiEvaluation(
            kpiCode,
            category,
            nameEn,
            nameAr,
            formulaDocumentation,
            unit,
            value,
            OperationalIndicatorClassification,
            alertStatus,
            target?.TargetValue,
            target?.WarningThreshold,
            target?.CriticalThreshold);
    }

    private static decimal RoundRatio(decimal value) =>
        decimal.Round(value, 2, CurrencyRules.MonetaryRounding);

    private static bool IsFormulaTriggerChar(char ch) =>
        ch is '=' or '+' or '-' or '@' or '\t' or '\r';
}
