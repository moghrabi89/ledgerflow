namespace LedgerFlow.Domain.Analytics;

public enum AnalyticsKpiCategory : byte
{
    Liquidity = 1,
    Profitability = 2,
    Leverage = 3,
    WorkingCapital = 4,
    BudgetExecution = 5
}

public enum AnalyticsKpiDirection : byte
{
    HigherIsBetter = 1,
    LowerIsBetter = 2
}

public enum AnalyticsKpiAlertStatus : byte
{
    NotComputable = 0,
    Healthy = 1,
    Warning = 2,
    Critical = 3
}

public enum AnalyticsKpiTargetStatus : byte
{
    Active = 1,
    Archived = 2
}

public enum AnalyticsSavedReportKind : byte
{
    ExecutiveKpiScorecard = 1,
    MultiPeriodTrend = 2,
    DimensionalBreakdown = 3,
    WorkingCapitalSummary = 4
}

public enum AnalyticsSavedReportStatus : byte
{
    Active = 1,
    Locked = 2
}

public static class AnalyticsKpiCodes
{
    public const string CurrentRatio = "CURRENT_RATIO";
    public const string QuickRatio = "QUICK_RATIO";
    public const string WorkingCapital = "WORKING_CAPITAL";
    public const string GrossMarginPct = "GROSS_MARGIN_PCT";
    public const string NetProfitMarginPct = "NET_PROFIT_MARGIN_PCT";
    public const string ReturnOnAssetsPct = "RETURN_ON_ASSETS_PCT";
    public const string DebtToEquity = "DEBT_TO_EQUITY";
    public const string DsoDays = "DSO_DAYS";
    public const string DpoDays = "DPO_DAYS";
    public const string InventoryTurnover = "INVENTORY_TURNOVER";
    public const string BudgetUtilizationPct = "BUDGET_UTILIZATION_PCT";

    public static IReadOnlySet<string> All { get; } = new HashSet<string>(StringComparer.Ordinal)
    {
        CurrentRatio,
        QuickRatio,
        WorkingCapital,
        GrossMarginPct,
        NetProfitMarginPct,
        ReturnOnAssetsPct,
        DebtToEquity,
        DsoDays,
        DpoDays,
        InventoryTurnover,
        BudgetUtilizationPct
    };
}

public sealed class AnalyticsDomainException : Exception
{
    public AnalyticsDomainException(string errorCode, string message)
        : base(ValidateMessage(message))
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public AnalyticsDomainException(string errorCode, string message, Exception innerException)
        : base(ValidateMessage(message), innerException)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(errorCode);
        ErrorCode = errorCode.Trim();
    }

    public string ErrorCode { get; }

    private static string ValidateMessage(string message)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(message);
        return message;
    }
}

public sealed record AnalyticsFinancialInputs(
    decimal CurrentAssets,
    decimal Inventory,
    decimal TotalAssets,
    decimal CurrentLiabilities,
    decimal TotalLiabilities,
    decimal TotalEquity,
    decimal Revenue,
    decimal CostOfGoodsSold,
    decimal OperatingExpenses,
    decimal NetIncome,
    decimal EndingReceivables,
    decimal EndingPayables,
    decimal AverageInventory,
    int PeriodDays,
    decimal BudgetTotal,
    decimal BudgetActualTotal,
    byte CurrencyScale = 3);

public sealed record AnalyticsKpiEvaluation(
    string KpiCode,
    AnalyticsKpiCategory Category,
    string NameEn,
    string NameAr,
    string FormulaDocumentation,
    string Unit,
    decimal? Value,
    string IndicatorClassification,
    AnalyticsKpiAlertStatus AlertStatus,
    decimal? TargetValue,
    decimal? WarningThreshold,
    decimal? CriticalThreshold);

public sealed record AnalyticsKpiTargetDefinition(
    string KpiCode,
    AnalyticsKpiDirection Direction,
    decimal TargetValue,
    decimal WarningThreshold,
    decimal CriticalThreshold);
