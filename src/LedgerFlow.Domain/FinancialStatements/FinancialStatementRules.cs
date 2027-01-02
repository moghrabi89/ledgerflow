using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Ifrs;

namespace LedgerFlow.Domain.FinancialStatements;

public static class FinancialStatementRules
{
    public const string InvalidInputErrorCode = "FS_INVALID_INPUT";
    public const string UnmappedActiveAccountErrorCode = "FS_UNMAPPED_ACTIVE_ACCOUNT";
    public const string DuplicateAccountMappingErrorCode = "FS_DUPLICATE_ACCOUNT_MAPPING";
    public const string UnknownMappingLineErrorCode = "FS_UNKNOWN_MAPPING_LINE";
    public const string AccountClassMismatchErrorCode = "FS_ACCOUNT_CLASS_MISMATCH";
    public const string SofpOutOfBalanceErrorCode = "FS_SOFP_OUT_OF_BALANCE";
    public const string SoceReconciliationFailedErrorCode = "FS_SOCE_RECONCILIATION_FAILED";
    public const string CashFlowReconciliationFailedErrorCode = "FS_CASH_FLOW_RECONCILIATION_FAILED";

    public const string CashFlowNetIncomeLineCode = "CF-OP-NET-INCOME";
    public const string CashFlowOciAdjustmentLineCode = "CF-OP-OCI-ADJUSTMENT";
    public const string CashFlowNonCashRevaluationLineCode = "CF-INV-NONCASH-REVALUATION";

    public const string LegalClaimDisclaimer =
        "Financial statements reconcile to posted Trial Balance and governed mappings; external PR-IFRS / PR-MARKET sign-off is required before any statutory IFRS compliance claim.";

    private sealed record PeriodComputation(
        Dictionary<string, decimal> SofpLineAmounts,
        Dictionary<string, List<long>> SofpLineAccountIds,
        decimal TotalAssets,
        decimal TotalLiabilities,
        decimal MappedEquity,
        decimal PriorUnclosedEarnings,
        decimal CurrentPeriodUnclosedEarnings,
        decimal TotalEquity,
        decimal AccountingEquationDifference,
        Dictionary<string, decimal> SoplLineAmounts,
        Dictionary<string, List<long>> SoplLineAccountIds,
        decimal TotalRevenue,
        decimal TotalExpenses,
        decimal NetIncome,
        decimal OtherComprehensiveIncome,
        decimal TotalComprehensiveIncome,
        decimal SoceOpeningEquity,
        decimal SoceOtherEquityMovements,
        decimal SoceClosingEquity,
        decimal SoceReconciliationDifferenceToSofp,
        Dictionary<string, CashFlowLineAccumulator> CashFlowLines,
        decimal OperatingCashFlow,
        decimal InvestingCashFlow,
        decimal FinancingCashFlow,
        decimal NetChangeInCash,
        decimal OpeningCash,
        decimal ClosingCash,
        decimal CashFlowReconciliationDifference,
        decimal SofpCashAndBankTotal,
        decimal CashToSofpDifference);

    private sealed record CashFlowLineAccumulator(
        CashFlowSection Section,
        string LineCode,
        string NameEn,
        string? NameAr,
        decimal Amount);

    public static FinancialStatementPackageResult BuildPackage(FinancialStatementBuildRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        ValidateRequest(request);

        var scale = request.BaseCurrencyScale;
        var isDimensionalSubset = request.IsDimensionalSubset ||
                                  request.DimensionKind != FinancialStatementDimensionKind.None;
        var warnings = new List<string>();

        if (isDimensionalSubset)
        {
            var dimensionDescription = string.IsNullOrWhiteSpace(request.DimensionLabel)
                ? request.DimensionKind.ToString()
                : $"{request.DimensionKind} ({request.DimensionLabel.Trim()})";
            warnings.Add(
                $"Dimensional subset financial statements ({dimensionDescription}) reflect partial entity activity and may not satisfy full-entity balance identities.");
        }

        if (request.ComparativeMappingDrifted)
        {
            warnings.Add(
                "Comparative period mapping drifted from the active current-period mapping version; line-level comparability should be reviewed.");
        }

        var linesByCode = BuildLineIndex(request.Lines);
        var mappingByAccountId = BuildAccountMappingIndex(request.AccountMappings, linesByCode);

        var currentComputation = ComputePeriod(
            request.CurrentPeriod,
            request.Lines,
            mappingByAccountId,
            isDimensionalSubset,
            scale,
            warnings);

        PeriodComputation? comparativeComputation = null;
        if (request.ComparativePeriod is not null)
        {
            comparativeComputation = ComputePeriod(
                request.ComparativePeriod,
                request.Lines,
                mappingByAccountId,
                isDimensionalSubset,
                scale,
                warnings);
        }

        var sofpLines = BuildStatementLines(
            request.Lines,
            ReportStatementKind.StatementOfFinancialPosition,
            currentComputation.SofpLineAmounts,
            currentComputation.SofpLineAccountIds,
            comparativeComputation?.SofpLineAmounts,
            scale);

        var soplLines = BuildStatementLines(
            request.Lines,
            ReportStatementKind.StatementOfProfitOrLossAndOci,
            currentComputation.SoplLineAmounts,
            currentComputation.SoplLineAccountIds,
            comparativeComputation?.SoplLineAmounts,
            scale);

        var cashFlowLines = BuildCashFlowLines(
            currentComputation.CashFlowLines,
            comparativeComputation?.CashFlowLines,
            scale);

        var sofp = new StatementOfFinancialPositionResult(
            Lines: sofpLines,
            TotalAssets: currentComputation.TotalAssets,
            TotalLiabilities: currentComputation.TotalLiabilities,
            MappedEquity: currentComputation.MappedEquity,
            PriorUnclosedEarnings: currentComputation.PriorUnclosedEarnings,
            CurrentPeriodUnclosedEarnings: currentComputation.CurrentPeriodUnclosedEarnings,
            TotalEquity: currentComputation.TotalEquity,
            AccountingEquationDifference: currentComputation.AccountingEquationDifference,
            ComparativeTotalAssets: comparativeComputation?.TotalAssets,
            ComparativeTotalLiabilities: comparativeComputation?.TotalLiabilities,
            ComparativeTotalEquity: comparativeComputation?.TotalEquity,
            IsBalanced: currentComputation.AccountingEquationDifference == 0m);

        var sopl = new StatementOfProfitOrLossResult(
            Lines: soplLines,
            TotalRevenue: currentComputation.TotalRevenue,
            TotalExpenses: currentComputation.TotalExpenses,
            NetIncome: currentComputation.NetIncome,
            OtherComprehensiveIncome: currentComputation.OtherComprehensiveIncome,
            TotalComprehensiveIncome: currentComputation.TotalComprehensiveIncome,
            ComparativeTotalRevenue: comparativeComputation?.TotalRevenue,
            ComparativeTotalExpenses: comparativeComputation?.TotalExpenses,
            ComparativeNetIncome: comparativeComputation?.NetIncome);

        var soce = new StatementOfChangesInEquityResult(
            OpeningEquity: currentComputation.SoceOpeningEquity,
            NetIncome: currentComputation.NetIncome,
            OtherComprehensiveIncome: currentComputation.OtherComprehensiveIncome,
            OtherEquityMovements: currentComputation.SoceOtherEquityMovements,
            ClosingEquity: currentComputation.SoceClosingEquity,
            ReconciliationDifferenceToSofp: currentComputation.SoceReconciliationDifferenceToSofp,
            ComparativeOpeningEquity: comparativeComputation?.SoceOpeningEquity,
            ComparativeNetIncome: comparativeComputation?.NetIncome,
            ComparativeOtherEquityMovements: comparativeComputation?.SoceOtherEquityMovements,
            ComparativeClosingEquity: comparativeComputation?.SoceClosingEquity,
            IsReconciled: currentComputation.SoceReconciliationDifferenceToSofp == 0m);

        var cashFlows = new StatementOfCashFlowsResult(
            Lines: cashFlowLines,
            OperatingCashFlow: currentComputation.OperatingCashFlow,
            InvestingCashFlow: currentComputation.InvestingCashFlow,
            FinancingCashFlow: currentComputation.FinancingCashFlow,
            NetChangeInCash: currentComputation.NetChangeInCash,
            OpeningCash: currentComputation.OpeningCash,
            ClosingCash: currentComputation.ClosingCash,
            ReconciliationDifference: currentComputation.CashFlowReconciliationDifference,
            SofpCashAndBankTotal: currentComputation.SofpCashAndBankTotal,
            CashToSofpDifference: currentComputation.CashToSofpDifference,
            ComparativeOperatingCashFlow: comparativeComputation?.OperatingCashFlow,
            ComparativeInvestingCashFlow: comparativeComputation?.InvestingCashFlow,
            ComparativeFinancingCashFlow: comparativeComputation?.FinancingCashFlow,
            ComparativeOpeningCash: comparativeComputation?.OpeningCash,
            ComparativeClosingCash: comparativeComputation?.ClosingCash,
            IsReconciled: currentComputation.CashFlowReconciliationDifference == 0m &&
                          currentComputation.CashToSofpDifference == 0m);

        var contentSha256 = ComputePackageSha256(
            request,
            sofp,
            sopl,
            soce,
            cashFlows,
            isDimensionalSubset);

        return new FinancialStatementPackageResult(
            Sofp: sofp,
            Sopl: sopl,
            Soce: soce,
            CashFlows: cashFlows,
            HasComparative: comparativeComputation is not null,
            IsDimensionalSubset: isDimensionalSubset,
            Warnings: warnings,
            ContentSha256: contentSha256,
            LegalClaimDisclaimer: LegalClaimDisclaimer);
    }

    public static FinancialStatementVariance ComputeVariance(
        decimal currentAmount,
        decimal priorAmount,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        if (baseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"Base currency scale {baseCurrencyScale} exceeds maximum supported scale {CurrencyRules.MaximumCurrencyScale}.");
        }

        var roundedCurrent = CurrencyRules.RoundMonetary(currentAmount, baseCurrencyScale);
        var roundedPrior = CurrencyRules.RoundMonetary(priorAmount, baseCurrencyScale);
        var varianceAmount = CurrencyRules.RoundMonetary(roundedCurrent - roundedPrior, baseCurrencyScale);

        decimal? variancePercent = roundedPrior == 0m
            ? null
            : decimal.Round(
                (varianceAmount / Math.Abs(roundedPrior)) * 100m,
                2,
                CurrencyRules.MonetaryRounding);

        return new FinancialStatementVariance(varianceAmount, variancePercent);
    }

    public static CashFlowSection ClassifyCashFlowSection(
        AccountClass accountClass,
        ReportMappingLineSpec? lineSpec)
    {
        if (accountClass == AccountClass.Equity)
        {
            return CashFlowSection.Financing;
        }

        var sectionCode = lineSpec?.SectionCode?.Trim() ?? string.Empty;
        var lineCode = lineSpec?.LineCode?.Trim() ?? string.Empty;

        if (ContainsAny(sectionCode, "NON_CURRENT_LIAB", "FINANC", "LONG_TERM_DEBT", "BORROWING"))
        {
            return CashFlowSection.Financing;
        }

        if (accountClass == AccountClass.Asset &&
            ContainsAny(sectionCode, "NON_CURRENT_ASSET", "PPE", "FIXED_ASSET", "INVEST", "INTANGIBLE"))
        {
            var isContraDepreciationOrImpairment =
                (lineSpec?.IsContraAllowed ?? false) ||
                ContainsAny(sectionCode, "ACCUM", "DEPR", "IMPAIR") ||
                ContainsAny(lineCode, "ACCUM", "DEPR", "IMPAIR");

            return isContraDepreciationOrImpairment
                ? CashFlowSection.Operating
                : CashFlowSection.Investing;
        }

        return CashFlowSection.Operating;
    }

    public static string ComputePackageSha256(
        FinancialStatementBuildRequest request,
        StatementOfFinancialPositionResult sofp,
        StatementOfProfitOrLossResult sopl,
        StatementOfChangesInEquityResult soce,
        StatementOfCashFlowsResult cashFlows,
        bool isDimensionalSubset)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(sofp);
        ArgumentNullException.ThrowIfNull(sopl);
        ArgumentNullException.ThrowIfNull(soce);
        ArgumentNullException.ThrowIfNull(cashFlows);

        var scale = request.BaseCurrencyScale;
        var builder = new StringBuilder();

        builder.Append("HDR|")
            .Append(request.MappingVersionId.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(request.MappingCode.Trim()).Append('|')
            .Append(request.MappingVersionNumber.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(request.MappingCompletenessSha256.Trim().ToLowerInvariant()).Append('|')
            .Append(((byte)request.EntityProfile).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((byte)request.DimensionKind).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(request.DimensionId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
            .Append(request.DimensionLabel?.Trim() ?? string.Empty).Append('|')
            .Append(isDimensionalSubset ? '1' : '0').Append('|')
            .Append(request.ComparativeMappingDrifted ? '1' : '0').Append('|')
            .Append(scale.ToString(CultureInfo.InvariantCulture)).Append('\n');

        builder.Append("CUR|")
            .Append(request.CurrentPeriod.Label.Trim()).Append('|')
            .Append(request.CurrentPeriod.FromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(request.CurrentPeriod.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(request.CurrentPeriod.IsYearClosed ? '1' : '0').Append('\n');

        if (request.ComparativePeriod is not null)
        {
            builder.Append("CMP|")
                .Append(request.ComparativePeriod.Label.Trim()).Append('|')
                .Append(request.ComparativePeriod.FromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
                .Append(request.ComparativePeriod.ToDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
                .Append(request.ComparativePeriod.IsYearClosed ? '1' : '0').Append('\n');
        }

        builder.Append("SOFP|")
            .Append(FormatDecimal(sofp.TotalAssets, scale)).Append('|')
            .Append(FormatDecimal(sofp.TotalLiabilities, scale)).Append('|')
            .Append(FormatDecimal(sofp.MappedEquity, scale)).Append('|')
            .Append(FormatDecimal(sofp.PriorUnclosedEarnings, scale)).Append('|')
            .Append(FormatDecimal(sofp.CurrentPeriodUnclosedEarnings, scale)).Append('|')
            .Append(FormatDecimal(sofp.TotalEquity, scale)).Append('|')
            .Append(FormatDecimal(sofp.AccountingEquationDifference, scale)).Append('|')
            .Append(FormatNullableDecimal(sofp.ComparativeTotalAssets, scale)).Append('|')
            .Append(FormatNullableDecimal(sofp.ComparativeTotalLiabilities, scale)).Append('|')
            .Append(FormatNullableDecimal(sofp.ComparativeTotalEquity, scale)).Append('\n');

        foreach (var line in sofp.Lines)
        {
            AppendStatementLine(builder, "SOFP_L", line, scale);
        }

        builder.Append("SOPL|")
            .Append(FormatDecimal(sopl.TotalRevenue, scale)).Append('|')
            .Append(FormatDecimal(sopl.TotalExpenses, scale)).Append('|')
            .Append(FormatDecimal(sopl.NetIncome, scale)).Append('|')
            .Append(FormatDecimal(sopl.OtherComprehensiveIncome, scale)).Append('|')
            .Append(FormatDecimal(sopl.TotalComprehensiveIncome, scale)).Append('|')
            .Append(FormatNullableDecimal(sopl.ComparativeTotalRevenue, scale)).Append('|')
            .Append(FormatNullableDecimal(sopl.ComparativeTotalExpenses, scale)).Append('|')
            .Append(FormatNullableDecimal(sopl.ComparativeNetIncome, scale)).Append('\n');

        foreach (var line in sopl.Lines)
        {
            AppendStatementLine(builder, "SOPL_L", line, scale);
        }

        builder.Append("SOCE|")
            .Append(FormatDecimal(soce.OpeningEquity, scale)).Append('|')
            .Append(FormatDecimal(soce.NetIncome, scale)).Append('|')
            .Append(FormatDecimal(soce.OtherComprehensiveIncome, scale)).Append('|')
            .Append(FormatDecimal(soce.OtherEquityMovements, scale)).Append('|')
            .Append(FormatDecimal(soce.ClosingEquity, scale)).Append('|')
            .Append(FormatDecimal(soce.ReconciliationDifferenceToSofp, scale)).Append('|')
            .Append(FormatNullableDecimal(soce.ComparativeOpeningEquity, scale)).Append('|')
            .Append(FormatNullableDecimal(soce.ComparativeNetIncome, scale)).Append('|')
            .Append(FormatNullableDecimal(soce.ComparativeOtherEquityMovements, scale)).Append('|')
            .Append(FormatNullableDecimal(soce.ComparativeClosingEquity, scale)).Append('\n');

        builder.Append("CF|")
            .Append(FormatDecimal(cashFlows.OperatingCashFlow, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.InvestingCashFlow, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.FinancingCashFlow, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.NetChangeInCash, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.OpeningCash, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.ClosingCash, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.ReconciliationDifference, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.SofpCashAndBankTotal, scale)).Append('|')
            .Append(FormatDecimal(cashFlows.CashToSofpDifference, scale)).Append('|')
            .Append(FormatNullableDecimal(cashFlows.ComparativeOperatingCashFlow, scale)).Append('|')
            .Append(FormatNullableDecimal(cashFlows.ComparativeInvestingCashFlow, scale)).Append('|')
            .Append(FormatNullableDecimal(cashFlows.ComparativeFinancingCashFlow, scale)).Append('|')
            .Append(FormatNullableDecimal(cashFlows.ComparativeOpeningCash, scale)).Append('|')
            .Append(FormatNullableDecimal(cashFlows.ComparativeClosingCash, scale)).Append('\n');

        foreach (var line in cashFlows.Lines)
        {
            builder.Append("CF_L|")
                .Append(((byte)line.Section).ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.LineCode.Trim()).Append('|')
                .Append(FormatDecimal(line.CurrentAmount, scale)).Append('|')
                .Append(FormatNullableDecimal(line.ComparativeAmount, scale)).Append('|')
                .Append(FormatNullableDecimal(line.VarianceAmount, scale)).Append('|')
                .Append(FormatNullableDecimal(line.VariancePercent, 2)).Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static void ValidateRequest(FinancialStatementBuildRequest request)
    {
        if (request.MappingVersionId <= 0)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                "Mapping version ID must be positive.");
        }

        if (string.IsNullOrWhiteSpace(request.MappingCode))
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                "Mapping code is required.");
        }

        if (request.MappingVersionNumber < 1)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                "Mapping version number must be at least 1.");
        }

        if (string.IsNullOrWhiteSpace(request.MappingCompletenessSha256))
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                "Mapping completeness SHA-256 hash is required.");
        }

        if (!Enum.IsDefined(request.EntityProfile))
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"Entity reporting profile '{request.EntityProfile}' is invalid.");
        }

        if (!Enum.IsDefined(request.DimensionKind))
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"Financial statement dimension kind '{request.DimensionKind}' is invalid.");
        }

        if (request.BaseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"Base currency scale {request.BaseCurrencyScale} exceeds maximum supported scale {CurrencyRules.MaximumCurrencyScale}.");
        }

        ArgumentNullException.ThrowIfNull(request.Lines);
        ArgumentNullException.ThrowIfNull(request.AccountMappings);
        ArgumentNullException.ThrowIfNull(request.CurrentPeriod);

        ValidatePeriod(request.CurrentPeriod, "Current");
        if (request.ComparativePeriod is not null)
        {
            ValidatePeriod(request.ComparativePeriod, "Comparative");
        }
    }

    private static void ValidatePeriod(StatementPeriodInput period, string periodRole)
    {
        if (string.IsNullOrWhiteSpace(period.Label))
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"{periodRole} period label is required.");
        }

        if (period.FromDate == default || period.ToDate == default)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"{periodRole} period date boundaries are required.");
        }

        if (period.ToDate < period.FromDate)
        {
            throw new FinancialStatementDomainException(
                InvalidInputErrorCode,
                $"{periodRole} period end date ({period.ToDate:yyyy-MM-dd}) cannot precede start date ({period.FromDate:yyyy-MM-dd}).");
        }

        ArgumentNullException.ThrowIfNull(period.Accounts);
    }

    private static Dictionary<string, ReportMappingLineSpec> BuildLineIndex(
        IReadOnlyList<ReportMappingLineSpec> lines)
    {
        var linesByCode = new Dictionary<string, ReportMappingLineSpec>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            var normalizedCode = line.LineCode.Trim();
            if (string.IsNullOrEmpty(normalizedCode))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    "Report mapping line code is required.");
            }

            if (!Enum.IsDefined(line.StatementKind))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    $"Report statement kind '{line.StatementKind}' is invalid for line '{normalizedCode}'.");
            }

            if (!Enum.IsDefined(line.ExpectedAccountClass))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    $"Expected account class '{line.ExpectedAccountClass}' is invalid for line '{normalizedCode}'.");
            }

            if (!linesByCode.TryAdd(normalizedCode, line))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    $"Duplicate report mapping line code '{normalizedCode}'.");
            }
        }

        return linesByCode;
    }

    private static Dictionary<long, ReportMappingLineSpec> BuildAccountMappingIndex(
        IReadOnlyList<StatementAccountMappingEntry> accountMappings,
        Dictionary<string, ReportMappingLineSpec> linesByCode)
    {
        var mappingByAccountId = new Dictionary<long, ReportMappingLineSpec>();

        foreach (var entry in accountMappings)
        {
            ArgumentNullException.ThrowIfNull(entry);

            var normalizedLineCode = entry.LineCode.Trim();
            if (!linesByCode.TryGetValue(normalizedLineCode, out var lineSpec))
            {
                throw new FinancialStatementDomainException(
                    UnknownMappingLineErrorCode,
                    $"Account ID {entry.AccountId} references unknown report line '{normalizedLineCode}'.");
            }

            if (!mappingByAccountId.TryAdd(entry.AccountId, lineSpec))
            {
                throw new FinancialStatementDomainException(
                    DuplicateAccountMappingErrorCode,
                    $"Account ID {entry.AccountId} is mapped more than once in the same mapping version.");
            }
        }

        return mappingByAccountId;
    }

    private static PeriodComputation ComputePeriod(
        StatementPeriodInput period,
        IReadOnlyList<ReportMappingLineSpec> lines,
        Dictionary<long, ReportMappingLineSpec> mappingByAccountId,
        bool isDimensionalSubset,
        byte scale,
        List<string> warnings)
    {
        var sofpLineAmounts = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var sofpLineAccountIds = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);
        var soplLineAmounts = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        var soplLineAccountIds = new Dictionary<string, List<long>>(StringComparer.OrdinalIgnoreCase);

        foreach (var line in lines)
        {
            var code = line.LineCode.Trim();
            if (line.StatementKind == ReportStatementKind.StatementOfFinancialPosition)
            {
                sofpLineAmounts[code] = 0m;
                sofpLineAccountIds[code] = [];
            }
            else if (line.StatementKind == ReportStatementKind.StatementOfProfitOrLossAndOci)
            {
                soplLineAmounts[code] = 0m;
                soplLineAccountIds[code] = [];
            }
        }

        var seenAccountIds = new HashSet<long>();
        var totalAssets = 0m;
        var totalLiabilities = 0m;
        var mappedEquity = 0m;
        var priorUnclosedEarnings = 0m;
        var currentPeriodUnclosedEarnings = 0m;

        var totalRevenue = 0m;
        var totalExpenses = 0m;
        var otherComprehensiveIncome = 0m;
        var ociFromIncomeStatementAccounts = 0m;
        var ociFromEquityAccounts = 0m;

        var openingEquityAccounts = 0m;
        var otherEquityMovements = 0m;

        var cashAccountIds = new HashSet<long>();
        var openingCash = 0m;
        var closingCash = 0m;
        var sofpCashAndBankTotal = 0m;

        var cashFlowLines = new Dictionary<string, CashFlowLineAccumulator>(StringComparer.OrdinalIgnoreCase);
        var operatingNonNetIncome = 0m;
        var investingCashFlow = 0m;
        var financingCashFlow = 0m;

        foreach (var account in period.Accounts)
        {
            ArgumentNullException.ThrowIfNull(account);

            if (!Enum.IsDefined(account.AccountClass))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    $"Account '{account.AccountCode}' has invalid account class '{account.AccountClass}'.");
            }

            if (!seenAccountIds.Add(account.AccountId))
            {
                throw new FinancialStatementDomainException(
                    InvalidInputErrorCode,
                    $"Account ID {account.AccountId} ({account.AccountCode}) appears multiple times in period '{period.Label.Trim()}'.");
            }

            if (!account.IsPostingAccount)
            {
                continue;
            }

            var closingDebit = CurrencyRules.RoundMonetary(account.ClosingDebit, scale);
            var closingCredit = CurrencyRules.RoundMonetary(account.ClosingCredit, scale);
            var openingDebit = CurrencyRules.RoundMonetary(account.OpeningDebit, scale);
            var openingCredit = CurrencyRules.RoundMonetary(account.OpeningCredit, scale);
            var periodDebitExYec = CurrencyRules.RoundMonetary(account.PeriodDebitExYec, scale);
            var periodCreditExYec = CurrencyRules.RoundMonetary(account.PeriodCreditExYec, scale);
            var periodDebitInclYec = CurrencyRules.RoundMonetary(account.PeriodDebitInclYec, scale);
            var periodCreditInclYec = CurrencyRules.RoundMonetary(account.PeriodCreditInclYec, scale);

            var hasActivity =
                closingDebit != 0m || closingCredit != 0m ||
                openingDebit != 0m || openingCredit != 0m ||
                periodDebitExYec != 0m || periodCreditExYec != 0m ||
                periodDebitInclYec != 0m || periodCreditInclYec != 0m;

            var isMapped = mappingByAccountId.TryGetValue(account.AccountId, out var mappedLine);
            if (isMapped && mappedLine is not null)
            {
                if (account.AccountClass != mappedLine.ExpectedAccountClass)
                {
                    throw new FinancialStatementDomainException(
                        AccountClassMismatchErrorCode,
                        $"Account '{account.AccountCode.Trim()}' has class '{account.AccountClass}', expected '{mappedLine.ExpectedAccountClass}' for line '{mappedLine.LineCode.Trim()}'.");
                }
            }
            else if (hasActivity)
            {
                if (!isDimensionalSubset)
                {
                    throw new FinancialStatementDomainException(
                        UnmappedActiveAccountErrorCode,
                        $"Active posting account '{account.AccountCode.Trim()}' ({account.AccountNameEn.Trim()}) has non-zero balance or movement in period '{period.Label.Trim()}' and is not mapped to any financial statement line.");
                }

                warnings.Add(
                    $"Unmapped active account '{account.AccountCode.Trim()}' ({account.AccountNameEn.Trim()}) encountered in dimensional subset period '{period.Label.Trim()}'.");
            }

            var isCashOrBank = account.IsCashAccount || account.IsBankAccount;
            if (isCashOrBank && cashAccountIds.Add(account.AccountId))
            {
                openingCash = CurrencyRules.RoundMonetary(
                    openingCash + (openingDebit - openingCredit),
                    scale);
                var accountClosingCash = CurrencyRules.RoundMonetary(closingDebit - closingCredit, scale);
                closingCash = CurrencyRules.RoundMonetary(closingCash + accountClosingCash, scale);
                sofpCashAndBankTotal = CurrencyRules.RoundMonetary(
                    sofpCashAndBankTotal + accountClosingCash,
                    scale);
            }

            switch (account.AccountClass)
            {
                case AccountClass.Asset:
                    {
                        var closingBalance = IfrsReadinessRules.ComputeSignedLineBalance(
                            AccountClass.Asset,
                            closingDebit,
                            closingCredit,
                            scale);
                        totalAssets = CurrencyRules.RoundMonetary(totalAssets + closingBalance, scale);

                        if (mappedLine is not null &&
                            mappedLine.StatementKind == ReportStatementKind.StatementOfFinancialPosition)
                        {
                            var key = mappedLine.LineCode.Trim();
                            sofpLineAmounts[key] = CurrencyRules.RoundMonetary(sofpLineAmounts[key] + closingBalance, scale);
                            sofpLineAccountIds[key].Add(account.AccountId);
                        }

                        break;
                    }

                case AccountClass.Liability:
                    {
                        var closingBalance = IfrsReadinessRules.ComputeSignedLineBalance(
                            AccountClass.Liability,
                            closingDebit,
                            closingCredit,
                            scale);
                        totalLiabilities = CurrencyRules.RoundMonetary(totalLiabilities + closingBalance, scale);

                        if (mappedLine is not null &&
                            mappedLine.StatementKind == ReportStatementKind.StatementOfFinancialPosition)
                        {
                            var key = mappedLine.LineCode.Trim();
                            sofpLineAmounts[key] = CurrencyRules.RoundMonetary(sofpLineAmounts[key] + closingBalance, scale);
                            sofpLineAccountIds[key].Add(account.AccountId);
                        }

                        break;
                    }

                case AccountClass.Equity:
                    {
                        var closingBalance = IfrsReadinessRules.ComputeSignedLineBalance(
                            AccountClass.Equity,
                            closingDebit,
                            closingCredit,
                            scale);
                        mappedEquity = CurrencyRules.RoundMonetary(mappedEquity + closingBalance, scale);

                        openingEquityAccounts = CurrencyRules.RoundMonetary(
                            openingEquityAccounts + (openingCredit - openingDebit),
                            scale);

                        var periodEquityMovement = CurrencyRules.RoundMonetary(
                            periodCreditExYec - periodDebitExYec,
                            scale);

                        if (IsOciLine(mappedLine))
                        {
                            otherComprehensiveIncome = CurrencyRules.RoundMonetary(
                                otherComprehensiveIncome + periodEquityMovement,
                                scale);
                            ociFromEquityAccounts = CurrencyRules.RoundMonetary(
                                ociFromEquityAccounts + periodEquityMovement,
                                scale);

                            var key = mappedLine!.LineCode.Trim();
                            soplLineAmounts[key] = CurrencyRules.RoundMonetary(soplLineAmounts[key] + periodEquityMovement, scale);
                            soplLineAccountIds[key].Add(account.AccountId);
                        }
                        else
                        {
                            otherEquityMovements = CurrencyRules.RoundMonetary(
                                otherEquityMovements + periodEquityMovement,
                                scale);

                            if (mappedLine is not null &&
                                mappedLine.StatementKind == ReportStatementKind.StatementOfFinancialPosition)
                            {
                                var key = mappedLine.LineCode.Trim();
                                sofpLineAmounts[key] = CurrencyRules.RoundMonetary(sofpLineAmounts[key] + closingBalance, scale);
                                sofpLineAccountIds[key].Add(account.AccountId);
                            }
                        }

                        break;
                    }

                case AccountClass.Revenue:
                    {
                        var periodBalance = IfrsReadinessRules.ComputeSignedLineBalance(
                            AccountClass.Revenue,
                            periodDebitExYec,
                            periodCreditExYec,
                            scale);

                        priorUnclosedEarnings = CurrencyRules.RoundMonetary(
                            priorUnclosedEarnings + (openingCredit - openingDebit),
                            scale);
                        currentPeriodUnclosedEarnings = CurrencyRules.RoundMonetary(
                            currentPeriodUnclosedEarnings + (periodCreditInclYec - periodDebitInclYec),
                            scale);

                        if (IsOciLine(mappedLine))
                        {
                            otherComprehensiveIncome = CurrencyRules.RoundMonetary(
                                otherComprehensiveIncome + periodBalance,
                                scale);
                            ociFromIncomeStatementAccounts = CurrencyRules.RoundMonetary(
                                ociFromIncomeStatementAccounts + periodBalance,
                                scale);
                        }
                        else
                        {
                            totalRevenue = CurrencyRules.RoundMonetary(totalRevenue + periodBalance, scale);
                        }

                        if (mappedLine is not null &&
                            mappedLine.StatementKind == ReportStatementKind.StatementOfProfitOrLossAndOci)
                        {
                            var key = mappedLine.LineCode.Trim();
                            soplLineAmounts[key] = CurrencyRules.RoundMonetary(soplLineAmounts[key] + periodBalance, scale);
                            soplLineAccountIds[key].Add(account.AccountId);
                        }

                        break;
                    }

                case AccountClass.Expense:
                    {
                        var periodBalance = IfrsReadinessRules.ComputeSignedLineBalance(
                            AccountClass.Expense,
                            periodDebitExYec,
                            periodCreditExYec,
                            scale);

                        priorUnclosedEarnings = CurrencyRules.RoundMonetary(
                            priorUnclosedEarnings + (openingCredit - openingDebit),
                            scale);
                        currentPeriodUnclosedEarnings = CurrencyRules.RoundMonetary(
                            currentPeriodUnclosedEarnings + (periodCreditInclYec - periodDebitInclYec),
                            scale);

                        if (IsOciLine(mappedLine))
                        {
                            otherComprehensiveIncome = CurrencyRules.RoundMonetary(
                                otherComprehensiveIncome - periodBalance,
                                scale);
                            ociFromIncomeStatementAccounts = CurrencyRules.RoundMonetary(
                                ociFromIncomeStatementAccounts - periodBalance,
                                scale);
                        }
                        else
                        {
                            totalExpenses = CurrencyRules.RoundMonetary(totalExpenses + periodBalance, scale);
                        }

                        if (mappedLine is not null &&
                            mappedLine.StatementKind == ReportStatementKind.StatementOfProfitOrLossAndOci)
                        {
                            var key = mappedLine.LineCode.Trim();
                            soplLineAmounts[key] = CurrencyRules.RoundMonetary(soplLineAmounts[key] + periodBalance, scale);
                            soplLineAccountIds[key].Add(account.AccountId);
                        }

                        break;
                    }
            }

            if (account.AccountClass is AccountClass.Asset or AccountClass.Liability or AccountClass.Equity &&
                !isCashOrBank &&
                !(account.AccountClass == AccountClass.Equity && IsOciLine(mappedLine)))
            {
                var cashImpact = CurrencyRules.RoundMonetary(-(periodDebitExYec - periodCreditExYec), scale);
                var section = ClassifyCashFlowSection(account.AccountClass, mappedLine);

                var cfLineCode = mappedLine is not null
                    ? $"CF-{GetSectionPrefix(section)}-{mappedLine.LineCode.Trim()}"
                    : $"CF-{GetSectionPrefix(section)}-UNMAPPED-{account.AccountCode.Trim()}";
                var cfNameEn = mappedLine is not null
                    ? $"Change in {mappedLine.NameEn.Trim()}"
                    : $"Change in {account.AccountNameEn.Trim()}";
                var cfNameAr = mappedLine is not null && !string.IsNullOrWhiteSpace(mappedLine.NameAr)
                    ? $"التغير في {mappedLine.NameAr.Trim()}"
                    : string.IsNullOrWhiteSpace(account.AccountNameAr)
                        ? null
                        : $"التغير في {account.AccountNameAr.Trim()}";

                if (cashFlowLines.TryGetValue(cfLineCode, out var existingCfLine))
                {
                    cashFlowLines[cfLineCode] = existingCfLine with
                    {
                        Amount = CurrencyRules.RoundMonetary(existingCfLine.Amount + cashImpact, scale)
                    };
                }
                else
                {
                    cashFlowLines[cfLineCode] = new CashFlowLineAccumulator(
                        Section: section,
                        LineCode: cfLineCode,
                        NameEn: cfNameEn,
                        NameAr: cfNameAr,
                        Amount: cashImpact);
                }

                switch (section)
                {
                    case CashFlowSection.Operating:
                        operatingNonNetIncome = CurrencyRules.RoundMonetary(operatingNonNetIncome + cashImpact, scale);
                        break;
                    case CashFlowSection.Investing:
                        investingCashFlow = CurrencyRules.RoundMonetary(investingCashFlow + cashImpact, scale);
                        break;
                    case CashFlowSection.Financing:
                        financingCashFlow = CurrencyRules.RoundMonetary(financingCashFlow + cashImpact, scale);
                        break;
                }
            }
        }

        // SOPL
        var netIncome = CurrencyRules.RoundMonetary(totalRevenue - totalExpenses, scale);
        otherComprehensiveIncome = CurrencyRules.RoundMonetary(otherComprehensiveIncome, scale);
        var totalComprehensiveIncome = CurrencyRules.RoundMonetary(netIncome + otherComprehensiveIncome, scale);

        // SOFP
        var totalEquity = CurrencyRules.RoundMonetary(
            mappedEquity + priorUnclosedEarnings + currentPeriodUnclosedEarnings,
            scale);
        var accountingEquationDifference = CurrencyRules.RoundMonetary(
            totalAssets - (totalLiabilities + totalEquity),
            scale);

        if (accountingEquationDifference != 0m)
        {
            if (!isDimensionalSubset)
            {
                throw new FinancialStatementDomainException(
                    SofpOutOfBalanceErrorCode,
                    $"Statement of Financial Position for period '{period.Label.Trim()}' is out of balance by {FormatDecimal(accountingEquationDifference, scale)} (Assets={FormatDecimal(totalAssets, scale)}, Liabilities={FormatDecimal(totalLiabilities, scale)}, Equity={FormatDecimal(totalEquity, scale)}).");
            }

            warnings.Add(
                $"Dimensional subset SOFP for period '{period.Label.Trim()}' has an accounting equation difference of {FormatDecimal(accountingEquationDifference, scale)}.");
        }

        // SOCE
        var soceOpeningEquity = CurrencyRules.RoundMonetary(
            openingEquityAccounts + priorUnclosedEarnings,
            scale);
        var soceClosingEquity = CurrencyRules.RoundMonetary(
            soceOpeningEquity + netIncome + otherComprehensiveIncome + otherEquityMovements,
            scale);
        var soceReconciliationDifferenceToSofp = CurrencyRules.RoundMonetary(
            soceClosingEquity - totalEquity,
            scale);

        if (soceReconciliationDifferenceToSofp != 0m)
        {
            if (!isDimensionalSubset)
            {
                throw new FinancialStatementDomainException(
                    SoceReconciliationFailedErrorCode,
                    $"Statement of Changes in Equity for period '{period.Label.Trim()}' does not reconcile to SOFP Total Equity (difference={FormatDecimal(soceReconciliationDifferenceToSofp, scale)}).");
            }

            warnings.Add(
                $"Dimensional subset SOCE for period '{period.Label.Trim()}' differs from SOFP Total Equity by {FormatDecimal(soceReconciliationDifferenceToSofp, scale)}.");
        }

        // Cash Flows (Indirect Method, IAS 7)
        cashFlowLines[CashFlowNetIncomeLineCode] = new CashFlowLineAccumulator(
            Section: CashFlowSection.Operating,
            LineCode: CashFlowNetIncomeLineCode,
            NameEn: "Net income",
            NameAr: "صافي الربح",
            Amount: netIncome);

        if (ociFromIncomeStatementAccounts != 0m)
        {
            cashFlowLines[CashFlowOciAdjustmentLineCode] = new CashFlowLineAccumulator(
                Section: CashFlowSection.Operating,
                LineCode: CashFlowOciAdjustmentLineCode,
                NameEn: "Other comprehensive income (non-cash)",
                NameAr: "الدخل الشامل الآخر (غير نقدي)",
                Amount: ociFromIncomeStatementAccounts);
            operatingNonNetIncome = CurrencyRules.RoundMonetary(
                operatingNonNetIncome + ociFromIncomeStatementAccounts,
                scale);
        }

        if (ociFromEquityAccounts != 0m)
        {
            cashFlowLines[CashFlowNonCashRevaluationLineCode] = new CashFlowLineAccumulator(
                Section: CashFlowSection.Investing,
                LineCode: CashFlowNonCashRevaluationLineCode,
                NameEn: "Non-cash PPE revaluation / OCI adjustment",
                NameAr: "تسوية إعادة تقييم الممتلكات / الدخل الشامل الآخر (غير نقدي)",
                Amount: ociFromEquityAccounts);
            investingCashFlow = CurrencyRules.RoundMonetary(
                investingCashFlow + ociFromEquityAccounts,
                scale);
        }

        var operatingCashFlow = CurrencyRules.RoundMonetary(netIncome + operatingNonNetIncome, scale);
        var netChangeInCash = CurrencyRules.RoundMonetary(
            operatingCashFlow + investingCashFlow + financingCashFlow,
            scale);
        var cashFlowReconciliationDifference = CurrencyRules.RoundMonetary(
            (openingCash + netChangeInCash) - closingCash,
            scale);
        var cashToSofpDifference = CurrencyRules.RoundMonetary(
            closingCash - sofpCashAndBankTotal,
            scale);

        if (!isDimensionalSubset && cashFlowReconciliationDifference != 0m)
        {
            throw new FinancialStatementDomainException(
                CashFlowReconciliationFailedErrorCode,
                $"Statement of Cash Flows for period '{period.Label.Trim()}' failed zero-plug reconciliation (OpeningCash={FormatDecimal(openingCash, scale)}, NetChange={FormatDecimal(netChangeInCash, scale)}, ClosingCash={FormatDecimal(closingCash, scale)}, Difference={FormatDecimal(cashFlowReconciliationDifference, scale)}).");
        }

        if (isDimensionalSubset && cashFlowReconciliationDifference != 0m)
        {
            warnings.Add(
                $"Dimensional subset Statement of Cash Flows for period '{period.Label.Trim()}' has a reconciliation difference of {FormatDecimal(cashFlowReconciliationDifference, scale)}.");
        }

        return new PeriodComputation(
            SofpLineAmounts: sofpLineAmounts,
            SofpLineAccountIds: sofpLineAccountIds,
            TotalAssets: totalAssets,
            TotalLiabilities: totalLiabilities,
            MappedEquity: mappedEquity,
            PriorUnclosedEarnings: priorUnclosedEarnings,
            CurrentPeriodUnclosedEarnings: currentPeriodUnclosedEarnings,
            TotalEquity: totalEquity,
            AccountingEquationDifference: accountingEquationDifference,
            SoplLineAmounts: soplLineAmounts,
            SoplLineAccountIds: soplLineAccountIds,
            TotalRevenue: totalRevenue,
            TotalExpenses: totalExpenses,
            NetIncome: netIncome,
            OtherComprehensiveIncome: otherComprehensiveIncome,
            TotalComprehensiveIncome: totalComprehensiveIncome,
            SoceOpeningEquity: soceOpeningEquity,
            SoceOtherEquityMovements: otherEquityMovements,
            SoceClosingEquity: soceClosingEquity,
            SoceReconciliationDifferenceToSofp: soceReconciliationDifferenceToSofp,
            CashFlowLines: cashFlowLines,
            OperatingCashFlow: operatingCashFlow,
            InvestingCashFlow: investingCashFlow,
            FinancingCashFlow: financingCashFlow,
            NetChangeInCash: netChangeInCash,
            OpeningCash: openingCash,
            ClosingCash: closingCash,
            CashFlowReconciliationDifference: cashFlowReconciliationDifference,
            SofpCashAndBankTotal: sofpCashAndBankTotal,
            CashToSofpDifference: cashToSofpDifference);
    }

    private static List<FinancialStatementLineResult> BuildStatementLines(
        IReadOnlyList<ReportMappingLineSpec> lines,
        ReportStatementKind statementKind,
        Dictionary<string, decimal> currentAmounts,
        Dictionary<string, List<long>> currentAccountIds,
        Dictionary<string, decimal>? comparativeAmounts,
        byte scale)
    {
        var result = new List<FinancialStatementLineResult>();

        foreach (var line in lines
            .Where(item => item.StatementKind == statementKind)
            .OrderBy(item => item.DisplayOrder)
            .ThenBy(item => item.LineCode.Trim(), StringComparer.Ordinal))
        {
            var code = line.LineCode.Trim();
            var currentAmount = currentAmounts.TryGetValue(code, out var curr)
                ? CurrencyRules.RoundMonetary(curr, scale)
                : CurrencyRules.RoundMonetary(0m, scale);

            decimal? comparativeAmount = null;
            decimal? varianceAmount = null;
            decimal? variancePercent = null;

            if (comparativeAmounts is not null)
            {
                var prior = comparativeAmounts.TryGetValue(code, out var comp)
                    ? CurrencyRules.RoundMonetary(comp, scale)
                    : CurrencyRules.RoundMonetary(0m, scale);
                comparativeAmount = prior;
                var variance = ComputeVariance(currentAmount, prior, scale);
                varianceAmount = variance.VarianceAmount;
                variancePercent = variance.VariancePercent;
            }

            var accountIds = currentAccountIds.TryGetValue(code, out var ids)
                ? ids.OrderBy(static id => id).ToArray()
                : [];

            result.Add(new FinancialStatementLineResult(
                StatementKind: statementKind,
                SectionCode: line.SectionCode.Trim(),
                LineCode: code,
                DisplayOrder: line.DisplayOrder,
                NameEn: line.NameEn.Trim(),
                NameAr: line.NameAr?.Trim(),
                LinkedPolicyCode: line.LinkedPolicyCode?.Trim(),
                CurrentAmount: currentAmount,
                ComparativeAmount: comparativeAmount,
                VarianceAmount: varianceAmount,
                VariancePercent: variancePercent,
                IsComputedTotal: false,
                MappedAccountIds: accountIds));
        }

        return result;
    }

    private static List<CashFlowLineResult> BuildCashFlowLines(
        Dictionary<string, CashFlowLineAccumulator> currentLines,
        Dictionary<string, CashFlowLineAccumulator>? comparativeLines,
        byte scale)
    {
        var allCodes = new HashSet<string>(currentLines.Keys, StringComparer.OrdinalIgnoreCase);
        if (comparativeLines is not null)
        {
            foreach (var key in comparativeLines.Keys)
            {
                allCodes.Add(key);
            }
        }

        var descriptors = new List<(CashFlowSection Section, string LineCode, string NameEn, string? NameAr)>();
        foreach (var code in allCodes)
        {
            var meta = currentLines.TryGetValue(code, out var curr)
                ? curr
                : comparativeLines![code];
            descriptors.Add((meta.Section, meta.LineCode, meta.NameEn, meta.NameAr));
        }

        var ordered = descriptors
            .OrderBy(item => (byte)item.Section)
            .ThenBy(item => string.Equals(item.LineCode, CashFlowNetIncomeLineCode, StringComparison.Ordinal) ? 0 : 1)
            .ThenBy(item => item.LineCode, StringComparer.Ordinal);

        var results = new List<CashFlowLineResult>();
        foreach (var descriptor in ordered)
        {
            var currentAmount = currentLines.TryGetValue(descriptor.LineCode, out var curr)
                ? CurrencyRules.RoundMonetary(curr.Amount, scale)
                : CurrencyRules.RoundMonetary(0m, scale);

            decimal? comparativeAmount = null;
            decimal? varianceAmount = null;
            decimal? variancePercent = null;

            if (comparativeLines is not null)
            {
                var prior = comparativeLines.TryGetValue(descriptor.LineCode, out var comp)
                    ? CurrencyRules.RoundMonetary(comp.Amount, scale)
                    : CurrencyRules.RoundMonetary(0m, scale);
                comparativeAmount = prior;
                var variance = ComputeVariance(currentAmount, prior, scale);
                varianceAmount = variance.VarianceAmount;
                variancePercent = variance.VariancePercent;
            }

            results.Add(new CashFlowLineResult(
                Section: descriptor.Section,
                LineCode: descriptor.LineCode,
                NameEn: descriptor.NameEn,
                NameAr: descriptor.NameAr,
                CurrentAmount: currentAmount,
                ComparativeAmount: comparativeAmount,
                VarianceAmount: varianceAmount,
                VariancePercent: variancePercent));
        }

        return results;
    }

    private static string GetSectionPrefix(CashFlowSection section) =>
        section switch
        {
            CashFlowSection.Operating => "OP",
            CashFlowSection.Investing => "INV",
            CashFlowSection.Financing => "FIN",
            _ => "OP"
        };

    private static bool IsOciLine(ReportMappingLineSpec? lineSpec)
    {
        if (lineSpec is null ||
            lineSpec.StatementKind != ReportStatementKind.StatementOfProfitOrLossAndOci)
        {
            return false;
        }

        var sectionCode = lineSpec.SectionCode.Trim();
        var lineCode = lineSpec.LineCode.Trim();

        return sectionCode.StartsWith("OCI", StringComparison.OrdinalIgnoreCase) ||
               sectionCode.StartsWith("SOPL-OCI", StringComparison.OrdinalIgnoreCase) ||
               sectionCode.StartsWith("SOPL_OCI", StringComparison.OrdinalIgnoreCase) ||
               lineCode.StartsWith("OCI", StringComparison.OrdinalIgnoreCase) ||
               lineCode.StartsWith("SOPL-OCI", StringComparison.OrdinalIgnoreCase);
    }

    private static bool ContainsAny(string value, params string[] tokens)
    {
        foreach (var token in tokens)
        {
            if (value.Contains(token, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void AppendStatementLine(
        StringBuilder builder,
        string prefix,
        FinancialStatementLineResult line,
        byte scale)
    {
        builder.Append(prefix).Append('|')
            .Append(line.SectionCode.Trim()).Append('|')
            .Append(line.DisplayOrder.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(line.LineCode.Trim()).Append('|')
            .Append(FormatDecimal(line.CurrentAmount, scale)).Append('|')
            .Append(FormatNullableDecimal(line.ComparativeAmount, scale)).Append('|')
            .Append(FormatNullableDecimal(line.VarianceAmount, scale)).Append('|')
            .Append(FormatNullableDecimal(line.VariancePercent, 2)).Append('|')
            .Append(line.IsComputedTotal ? '1' : '0').Append('\n');
    }

    private static string FormatDecimal(decimal value, byte scale) =>
        value.ToString($"F{scale}", CultureInfo.InvariantCulture);

    private static string FormatNullableDecimal(decimal? value, byte scale) =>
        value.HasValue ? FormatDecimal(value.Value, scale) : string.Empty;
}
