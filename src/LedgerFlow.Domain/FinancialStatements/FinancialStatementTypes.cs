using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Domain.FinancialStatements;

public enum FinancialStatementPackageStatus : byte
{
    Draft = 1,
    Published = 2,
    Superseded = 3
}

public enum CashFlowSection : byte
{
    Operating = 1,
    Investing = 2,
    Financing = 3
}

public enum FinancialStatementDimensionKind : byte
{
    None = 0,
    Branch = 1,
    Department = 2,
    CostCenter = 3,
    Project = 4,
    ProfitCenter = 5
}

public sealed record AccountStatementInput(
    long AccountId,
    string AccountCode,
    string AccountNameEn,
    string AccountNameAr,
    AccountClass AccountClass,
    bool IsPostingAccount,
    bool IsCashAccount,
    bool IsBankAccount,
    decimal ClosingDebit,
    decimal ClosingCredit,
    decimal OpeningDebit,
    decimal OpeningCredit,
    decimal PeriodDebitExYec,
    decimal PeriodCreditExYec,
    decimal PeriodDebitInclYec,
    decimal PeriodCreditInclYec);

public sealed record StatementAccountMappingEntry(
    long AccountId,
    string LineCode);

public sealed record StatementPeriodInput(
    string Label,
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsYearClosed,
    IReadOnlyList<AccountStatementInput> Accounts);

public sealed record FinancialStatementBuildRequest(
    long MappingVersionId,
    string MappingCode,
    int MappingVersionNumber,
    string MappingCompletenessSha256,
    IfrsEntityReportingProfile EntityProfile,
    IReadOnlyList<ReportMappingLineSpec> Lines,
    IReadOnlyList<StatementAccountMappingEntry> AccountMappings,
    StatementPeriodInput CurrentPeriod,
    StatementPeriodInput? ComparativePeriod,
    FinancialStatementDimensionKind DimensionKind,
    long? DimensionId,
    string? DimensionLabel,
    bool IsDimensionalSubset,
    bool ComparativeMappingDrifted,
    byte BaseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale);

public sealed record FinancialStatementVariance(
    decimal VarianceAmount,
    decimal? VariancePercent);

public sealed record FinancialStatementLineResult(
    ReportStatementKind StatementKind,
    string SectionCode,
    string LineCode,
    int DisplayOrder,
    string NameEn,
    string? NameAr,
    string? LinkedPolicyCode,
    decimal CurrentAmount,
    decimal? ComparativeAmount,
    decimal? VarianceAmount,
    decimal? VariancePercent,
    bool IsComputedTotal,
    IReadOnlyList<long> MappedAccountIds);

public sealed record StatementOfFinancialPositionResult(
    IReadOnlyList<FinancialStatementLineResult> Lines,
    decimal TotalAssets,
    decimal TotalLiabilities,
    decimal MappedEquity,
    decimal PriorUnclosedEarnings,
    decimal CurrentPeriodUnclosedEarnings,
    decimal TotalEquity,
    decimal AccountingEquationDifference,
    decimal? ComparativeTotalAssets,
    decimal? ComparativeTotalLiabilities,
    decimal? ComparativeTotalEquity,
    bool IsBalanced);

public sealed record StatementOfProfitOrLossResult(
    IReadOnlyList<FinancialStatementLineResult> Lines,
    decimal TotalRevenue,
    decimal TotalExpenses,
    decimal NetIncome,
    decimal OtherComprehensiveIncome,
    decimal TotalComprehensiveIncome,
    decimal? ComparativeTotalRevenue,
    decimal? ComparativeTotalExpenses,
    decimal? ComparativeNetIncome);

public sealed record StatementOfChangesInEquityResult(
    decimal OpeningEquity,
    decimal NetIncome,
    decimal OtherComprehensiveIncome,
    decimal OtherEquityMovements,
    decimal ClosingEquity,
    decimal ReconciliationDifferenceToSofp,
    decimal? ComparativeOpeningEquity,
    decimal? ComparativeNetIncome,
    decimal? ComparativeOtherEquityMovements,
    decimal? ComparativeClosingEquity,
    bool IsReconciled);

public sealed record CashFlowLineResult(
    CashFlowSection Section,
    string LineCode,
    string NameEn,
    string? NameAr,
    decimal CurrentAmount,
    decimal? ComparativeAmount,
    decimal? VarianceAmount,
    decimal? VariancePercent);

public sealed record StatementOfCashFlowsResult(
    IReadOnlyList<CashFlowLineResult> Lines,
    decimal OperatingCashFlow,
    decimal InvestingCashFlow,
    decimal FinancingCashFlow,
    decimal NetChangeInCash,
    decimal OpeningCash,
    decimal ClosingCash,
    decimal ReconciliationDifference,
    decimal SofpCashAndBankTotal,
    decimal CashToSofpDifference,
    decimal? ComparativeOperatingCashFlow,
    decimal? ComparativeInvestingCashFlow,
    decimal? ComparativeFinancingCashFlow,
    decimal? ComparativeOpeningCash,
    decimal? ComparativeClosingCash,
    bool IsReconciled);

public sealed record FinancialStatementPackageResult(
    StatementOfFinancialPositionResult Sofp,
    StatementOfProfitOrLossResult Sopl,
    StatementOfChangesInEquityResult Soce,
    StatementOfCashFlowsResult CashFlows,
    bool HasComparative,
    bool IsDimensionalSubset,
    IReadOnlyList<string> Warnings,
    string ContentSha256,
    string LegalClaimDisclaimer);
