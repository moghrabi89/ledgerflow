using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Budgeting;

public static class BudgetingRules
{
    public const string InvalidInputErrorCode = "BUDGET_INVALID_INPUT";
    public const string InvalidAccountErrorCode = "BUDGET_INVALID_ACCOUNT";
    public const string DuplicateLineErrorCode = "BUDGET_DUPLICATE_LINE";
    public const string NegativeAmountErrorCode = "BUDGET_NEGATIVE_AMOUNT";
    public const string InvalidAllocationErrorCode = "BUDGET_INVALID_ALLOCATION";
    public const string RevisionNegativeResultErrorCode = "BUDGET_REVISION_NEGATIVE_RESULT";
    public const string TransferNotBalancedErrorCode = "BUDGET_TRANSFER_NOT_BALANCED";
    public const string InvalidRevisionSignErrorCode = "BUDGET_INVALID_REVISION_SIGN";

    private sealed class UnionLineAccumulator
    {
        public UnionLineAccumulator(
            long accountId,
            string accountCode,
            string accountNameEn,
            string accountNameAr,
            AccountClass accountClass,
            long accountingPeriodId,
            int periodNo,
            BudgetDimensionSlice dimensions,
            string dimensionKey)
        {
            AccountId = accountId;
            AccountCode = accountCode;
            AccountNameEn = accountNameEn;
            AccountNameAr = accountNameAr;
            AccountClass = accountClass;
            AccountingPeriodId = accountingPeriodId;
            PeriodNo = periodNo;
            Dimensions = dimensions;
            DimensionKey = dimensionKey;
        }

        public long AccountId { get; }
        public string AccountCode { get; }
        public string AccountNameEn { get; }
        public string AccountNameAr { get; }
        public AccountClass AccountClass { get; }
        public long AccountingPeriodId { get; }
        public int PeriodNo { get; }
        public BudgetDimensionSlice Dimensions { get; }
        public string DimensionKey { get; }
        public decimal BudgetAmount { get; set; }
        public decimal ActualAmount { get; set; }
        public bool IsPeriodClosed { get; set; }
    }

    public static string BuildDimensionKey(BudgetDimensionSlice? dimensions)
    {
        var slice = dimensions ?? BudgetDimensionSlice.Unassigned;
        ValidateDimensionSlice(slice);
        return slice.ToDimensionKey();
    }

    public static void ValidateBudgetLines(
        IReadOnlyList<BudgetLineInput> lines,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ValidateScale(baseCurrencyScale);

        var seenKeys = new HashSet<(long AccountId, long AccountingPeriodId, string DimensionKey)>();

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(line.Dimensions);

            if (line.AccountId <= 0)
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    "Budget line account ID must be positive.");
            }

            if (line.AccountingPeriodId <= 0)
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    "Budget line accounting period ID must be positive.");
            }

            if (line.PeriodNo < 1)
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    "Budget line period number must be at least 1.");
            }

            if (!Enum.IsDefined(line.AccountClass))
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    $"Budget line account class '{line.AccountClass}' is invalid.");
            }

            if (!line.IsPostingAccount || !line.IsActive)
            {
                throw new BudgetingDomainException(
                    InvalidAccountErrorCode,
                    $"Account '{line.AccountCode.Trim()}' (ID {line.AccountId}) must be an active posting account to accept budget lines.");
            }

            var roundedAmount = CurrencyRules.RoundMonetary(line.PlannedAmount, baseCurrencyScale);
            if (roundedAmount < 0m)
            {
                throw new BudgetingDomainException(
                    NegativeAmountErrorCode,
                    $"Budget planned amount for account '{line.AccountCode.Trim()}' cannot be negative.");
            }

            var dimensionKey = BuildDimensionKey(line.Dimensions);
            if (!seenKeys.Add((line.AccountId, line.AccountingPeriodId, dimensionKey)))
            {
                throw new BudgetingDomainException(
                    DuplicateLineErrorCode,
                    $"Duplicate budget line detected for account ID {line.AccountId}, period ID {line.AccountingPeriodId}, dimension '{dimensionKey}'.");
            }
        }
    }

    public static IReadOnlyList<decimal> AllocateAnnualAmount(
        decimal annualAmount,
        int periodCount,
        BudgetAllocationMethod method,
        IReadOnlyList<decimal>? customWeights = null,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ValidateScale(baseCurrencyScale);

        if (!Enum.IsDefined(method))
        {
            throw new BudgetingDomainException(
                InvalidAllocationErrorCode,
                $"Budget allocation method '{method}' is invalid.");
        }

        if (periodCount < 1)
        {
            throw new BudgetingDomainException(
                InvalidAllocationErrorCode,
                "Period count must be at least 1.");
        }

        var roundedAnnual = CurrencyRules.RoundMonetary(annualAmount, baseCurrencyScale);
        if (roundedAnnual < 0m)
        {
            throw new BudgetingDomainException(
                NegativeAmountErrorCode,
                "Annual budget amount to allocate cannot be negative.");
        }

        decimal[] weights;
        if (method == BudgetAllocationMethod.Even)
        {
            weights = new decimal[periodCount];
            Array.Fill(weights, 1m);
        }
        else
        {
            if (customWeights is null || customWeights.Count != periodCount)
            {
                throw new BudgetingDomainException(
                    InvalidAllocationErrorCode,
                    $"Custom weights must provide exactly {periodCount} positive weights.");
            }

            weights = new decimal[periodCount];
            for (var i = 0; i < periodCount; i++)
            {
                if (customWeights[i] <= 0m)
                {
                    throw new BudgetingDomainException(
                        InvalidAllocationErrorCode,
                        $"Custom weight at period index {i} must be greater than zero.");
                }

                weights[i] = customWeights[i];
            }
        }

        var totalWeight = 0m;
        for (var i = 0; i < weights.Length; i++)
        {
            totalWeight += weights[i];
        }

        var allocations = new decimal[periodCount];
        var runningAllocated = 0m;

        for (var i = 0; i < periodCount - 1; i++)
        {
            var allocated = CurrencyRules.RoundMonetary(
                roundedAnnual * weights[i] / totalWeight,
                baseCurrencyScale);
            allocations[i] = allocated;
            runningAllocated = CurrencyRules.RoundMonetary(runningAllocated + allocated, baseCurrencyScale);
        }

        allocations[periodCount - 1] = CurrencyRules.RoundMonetary(
            roundedAnnual - runningAllocated,
            baseCurrencyScale);

        return allocations;
    }

    public static void ValidateRevision(
        BudgetRevisionKind kind,
        IReadOnlyList<BudgetRevisionLineInput> lines,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ValidateScale(baseCurrencyScale);

        if (!Enum.IsDefined(kind))
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                $"Budget revision kind '{kind}' is invalid.");
        }

        if (lines.Count == 0)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Budget revision must contain at least one line.");
        }

        if (kind == BudgetRevisionKind.Transfer && lines.Count < 2)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Budget transfer revision must contain at least two lines.");
        }

        var seenKeys = new HashSet<(long AccountId, long AccountingPeriodId, string DimensionKey)>();
        var netDelta = 0m;

        foreach (var line in lines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(line.Dimensions);

            if (line.AccountId <= 0 || line.AccountingPeriodId <= 0)
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    "Budget revision line account ID and accounting period ID must be positive.");
            }

            var dimensionKey = BuildDimensionKey(line.Dimensions);
            if (!seenKeys.Add((line.AccountId, line.AccountingPeriodId, dimensionKey)))
            {
                throw new BudgetingDomainException(
                    DuplicateLineErrorCode,
                    $"Duplicate revision line detected for account ID {line.AccountId}, period ID {line.AccountingPeriodId}, dimension '{dimensionKey}'.");
            }

            var roundedCurrent = CurrencyRules.RoundMonetary(line.CurrentAmount, baseCurrencyScale);
            var roundedDelta = CurrencyRules.RoundMonetary(line.DeltaAmount, baseCurrencyScale);

            if (roundedDelta == 0m)
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    $"Budget revision delta for account ID {line.AccountId} must be non-zero.");
            }

            var resultingAmount = CurrencyRules.RoundMonetary(roundedCurrent + roundedDelta, baseCurrencyScale);
            if (resultingAmount < 0m)
            {
                throw new BudgetingDomainException(
                    RevisionNegativeResultErrorCode,
                    $"Budget revision for account ID {line.AccountId} would produce a negative budget amount ({resultingAmount.ToString(CultureInfo.InvariantCulture)}).");
            }

            netDelta = CurrencyRules.RoundMonetary(netDelta + roundedDelta, baseCurrencyScale);
        }

        if (kind == BudgetRevisionKind.Transfer && netDelta != 0m)
        {
            throw new BudgetingDomainException(
                TransferNotBalancedErrorCode,
                $"Budget transfer revision must conserve total budget (net delta was {netDelta.ToString(CultureInfo.InvariantCulture)}).");
        }

        if (kind == BudgetRevisionKind.Supplementary && netDelta <= 0m)
        {
            throw new BudgetingDomainException(
                InvalidRevisionSignErrorCode,
                $"Supplementary budget revision must have a strictly positive net delta (was {netDelta.ToString(CultureInfo.InvariantCulture)}).");
        }

        if (kind == BudgetRevisionKind.Reduction && netDelta >= 0m)
        {
            throw new BudgetingDomainException(
                InvalidRevisionSignErrorCode,
                $"Budget reduction revision must have a strictly negative net delta (was {netDelta.ToString(CultureInfo.InvariantCulture)}).");
        }
    }

    public static BudgetVarianceReportResult EvaluateBudgetVsActual(
        IReadOnlyList<BudgetLineInput> budgetLines,
        IReadOnlyList<BudgetActualEntryInput> actualEntries,
        decimal warningThresholdPercent = 85m,
        decimal exceededThresholdPercent = 100m,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(budgetLines);
        ArgumentNullException.ThrowIfNull(actualEntries);
        ValidateScale(baseCurrencyScale);

        if (warningThresholdPercent <= 0m || exceededThresholdPercent < warningThresholdPercent)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Warning threshold must be positive and less than or equal to the exceeded threshold.");
        }

        var unionMap = BuildFullOuterUnion(budgetLines, actualEntries, baseCurrencyScale);
        var orderedEntries = OrderUnionEntries(unionMap.Values);

        var resultLines = new List<BudgetVarianceLineResult>(orderedEntries.Count);
        var totalBudget = 0m;
        var totalBudgetedActuals = 0m;
        var totalUnbudgetedActuals = 0m;
        var totalGlActuals = 0m;
        var exceededCount = 0;
        var warningCount = 0;
        var unbudgetedCount = 0;

        foreach (var entry in orderedEntries)
        {
            var budgetAmount = CurrencyRules.RoundMonetary(entry.BudgetAmount, baseCurrencyScale);
            var actualAmount = CurrencyRules.RoundMonetary(entry.ActualAmount, baseCurrencyScale);
            var rawVariance = CurrencyRules.RoundMonetary(actualAmount - budgetAmount, baseCurrencyScale);

            decimal? favorableVariance = entry.AccountClass switch
            {
                AccountClass.Revenue => CurrencyRules.RoundMonetary(actualAmount - budgetAmount, baseCurrencyScale),
                AccountClass.Expense or AccountClass.Asset => CurrencyRules.RoundMonetary(budgetAmount - actualAmount, baseCurrencyScale),
                _ => null
            };

            var favorability = favorableVariance switch
            {
                null => VarianceFavorability.Neutral,
                >= 0m => VarianceFavorability.Favorable,
                _ => VarianceFavorability.Unfavorable
            };

            decimal? utilizationPercent = budgetAmount == 0m
                ? null
                : decimal.Round(
                    (actualAmount / Math.Abs(budgetAmount)) * 100m,
                    2,
                    CurrencyRules.MonetaryRounding);

            var isUnbudgetedActual = budgetAmount == 0m && actualAmount != 0m;
            var isUnassignedDimension = entry.Dimensions.IsUnassigned;

            BudgetThresholdSeverity thresholdSeverity;
            if (isUnbudgetedActual)
            {
                thresholdSeverity = BudgetThresholdSeverity.Unbudgeted;
            }
            else if (entry.AccountClass is AccountClass.Expense or AccountClass.Asset && utilizationPercent.HasValue)
            {
                if (utilizationPercent.Value > exceededThresholdPercent)
                {
                    thresholdSeverity = BudgetThresholdSeverity.Exceeded;
                }
                else if (utilizationPercent.Value >= warningThresholdPercent)
                {
                    thresholdSeverity = BudgetThresholdSeverity.Warning;
                }
                else
                {
                    thresholdSeverity = BudgetThresholdSeverity.WithinBudget;
                }
            }
            else
            {
                thresholdSeverity = BudgetThresholdSeverity.WithinBudget;
            }

            resultLines.Add(new BudgetVarianceLineResult(
                AccountId: entry.AccountId,
                AccountCode: entry.AccountCode,
                AccountNameEn: entry.AccountNameEn,
                AccountNameAr: entry.AccountNameAr,
                AccountClass: entry.AccountClass,
                AccountingPeriodId: entry.AccountingPeriodId,
                PeriodNo: entry.PeriodNo,
                Dimensions: entry.Dimensions,
                DimensionKey: entry.DimensionKey,
                BudgetAmount: budgetAmount,
                ActualAmount: actualAmount,
                RawVariance: rawVariance,
                FavorableVariance: favorableVariance,
                UtilizationPercent: utilizationPercent,
                Favorability: favorability,
                ThresholdSeverity: thresholdSeverity,
                IsUnbudgetedActual: isUnbudgetedActual,
                IsUnassignedDimension: isUnassignedDimension));

            totalBudget = CurrencyRules.RoundMonetary(totalBudget + budgetAmount, baseCurrencyScale);
            totalGlActuals = CurrencyRules.RoundMonetary(totalGlActuals + actualAmount, baseCurrencyScale);

            if (isUnbudgetedActual)
            {
                totalUnbudgetedActuals = CurrencyRules.RoundMonetary(
                    totalUnbudgetedActuals + actualAmount,
                    baseCurrencyScale);
                unbudgetedCount++;
            }
            else
            {
                totalBudgetedActuals = CurrencyRules.RoundMonetary(
                    totalBudgetedActuals + actualAmount,
                    baseCurrencyScale);
            }

            if (thresholdSeverity == BudgetThresholdSeverity.Exceeded)
            {
                exceededCount++;
            }
            else if (thresholdSeverity == BudgetThresholdSeverity.Warning)
            {
                warningCount++;
            }
        }

        var reconciliationDifference = CurrencyRules.RoundMonetary(
            (totalBudgetedActuals + totalUnbudgetedActuals) - totalGlActuals,
            baseCurrencyScale);

        return new BudgetVarianceReportResult(
            Lines: resultLines,
            TotalBudget: totalBudget,
            TotalBudgetedActuals: totalBudgetedActuals,
            TotalUnbudgetedActuals: totalUnbudgetedActuals,
            TotalGlActuals: totalGlActuals,
            ReconciliationDifference: reconciliationDifference,
            ExceededCount: exceededCount,
            WarningCount: warningCount,
            UnbudgetedCount: unbudgetedCount,
            IsReconciled: reconciliationDifference == 0m);
    }

    public static RollingForecastResult BuildRollingForecast(
        IReadOnlyList<BudgetLineInput> budgetLines,
        IReadOnlyList<BudgetActualEntryInput> actualEntries,
        int closedThroughPeriodNo,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(budgetLines);
        ArgumentNullException.ThrowIfNull(actualEntries);
        ValidateScale(baseCurrencyScale);

        if (closedThroughPeriodNo < 0)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Closed-through period number cannot be negative.");
        }

        var unionMap = BuildFullOuterUnion(budgetLines, actualEntries, baseCurrencyScale);
        var orderedEntries = OrderUnionEntries(unionMap.Values);

        var resultLines = new List<RollingForecastLineResult>(orderedEntries.Count);
        var totalBudget = 0m;
        var totalActualToDate = 0m;
        var totalRemainingForecast = 0m;

        foreach (var entry in orderedEntries)
        {
            var budgetAmount = CurrencyRules.RoundMonetary(entry.BudgetAmount, baseCurrencyScale);
            var actualAmount = CurrencyRules.RoundMonetary(entry.ActualAmount, baseCurrencyScale);
            var usesActual = entry.PeriodNo <= closedThroughPeriodNo || entry.IsPeriodClosed;
            var forecastAmount = usesActual ? actualAmount : budgetAmount;
            var varianceToBudget = CurrencyRules.RoundMonetary(forecastAmount - budgetAmount, baseCurrencyScale);

            resultLines.Add(new RollingForecastLineResult(
                AccountId: entry.AccountId,
                AccountCode: entry.AccountCode,
                AccountNameEn: entry.AccountNameEn,
                AccountNameAr: entry.AccountNameAr,
                AccountClass: entry.AccountClass,
                AccountingPeriodId: entry.AccountingPeriodId,
                PeriodNo: entry.PeriodNo,
                Dimensions: entry.Dimensions,
                DimensionKey: entry.DimensionKey,
                UsesActual: usesActual,
                BudgetAmount: budgetAmount,
                ActualAmount: actualAmount,
                ForecastAmount: forecastAmount,
                VarianceToBudget: varianceToBudget));

            totalBudget = CurrencyRules.RoundMonetary(totalBudget + budgetAmount, baseCurrencyScale);

            if (usesActual)
            {
                totalActualToDate = CurrencyRules.RoundMonetary(totalActualToDate + forecastAmount, baseCurrencyScale);
            }
            else
            {
                totalRemainingForecast = CurrencyRules.RoundMonetary(
                    totalRemainingForecast + forecastAmount,
                    baseCurrencyScale);
            }
        }

        var totalFullYearForecast = CurrencyRules.RoundMonetary(
            totalActualToDate + totalRemainingForecast,
            baseCurrencyScale);
        var totalVarianceToBudget = CurrencyRules.RoundMonetary(
            totalFullYearForecast - totalBudget,
            baseCurrencyScale);

        return new RollingForecastResult(
            Lines: resultLines,
            TotalBudget: totalBudget,
            TotalActualToDate: totalActualToDate,
            TotalRemainingForecast: totalRemainingForecast,
            TotalFullYearForecast: totalFullYearForecast,
            TotalVarianceToBudget: totalVarianceToBudget);
    }

    public static string ComputeVersionSha256(
        string versionCode,
        int versionNumber,
        BudgetVersionKind kind,
        int fiscalYear,
        IReadOnlyList<BudgetLineInput> lines,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ValidateScale(baseCurrencyScale);

        if (string.IsNullOrWhiteSpace(versionCode))
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Budget version code is required.");
        }

        if (versionNumber < 1)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Budget version number must be at least 1.");
        }

        if (!Enum.IsDefined(kind))
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                $"Budget version kind '{kind}' is invalid.");
        }

        if (fiscalYear < 1)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Fiscal year must be positive.");
        }

        var builder = new StringBuilder();
        builder.Append("HDR|")
            .Append(versionCode.Trim()).Append('|')
            .Append(versionNumber.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((int)kind).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(fiscalYear.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(baseCurrencyScale.ToString(CultureInfo.InvariantCulture)).Append('\n');

        var canonicalLines = lines
            .Select(line =>
            {
                ArgumentNullException.ThrowIfNull(line);
                var dimensionKey = BuildDimensionKey(line.Dimensions);
                var roundedAmount = CurrencyRules.RoundMonetary(line.PlannedAmount, baseCurrencyScale);
                return (line.AccountId, line.AccountingPeriodId, DimensionKey: dimensionKey, PlannedAmount: roundedAmount);
            })
            .OrderBy(item => item.AccountId)
            .ThenBy(item => item.AccountingPeriodId)
            .ThenBy(item => item.DimensionKey, StringComparer.Ordinal);

        foreach (var line in canonicalLines)
        {
            builder.Append("L|")
                .Append(line.AccountId.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.AccountingPeriodId.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.DimensionKey).Append('|')
                .Append(FormatDecimal(line.PlannedAmount, baseCurrencyScale)).Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }

    private static Dictionary<(long AccountId, long AccountingPeriodId, string DimensionKey), UnionLineAccumulator>
        BuildFullOuterUnion(
            IReadOnlyList<BudgetLineInput> budgetLines,
            IReadOnlyList<BudgetActualEntryInput> actualEntries,
            byte baseCurrencyScale)
    {
        var unionMap = new Dictionary<(long AccountId, long AccountingPeriodId, string DimensionKey), UnionLineAccumulator>();

        foreach (var line in budgetLines)
        {
            ArgumentNullException.ThrowIfNull(line);
            ArgumentNullException.ThrowIfNull(line.Dimensions);

            if (!Enum.IsDefined(line.AccountClass))
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    $"Budget line account class '{line.AccountClass}' is invalid.");
            }

            var dimensionKey = BuildDimensionKey(line.Dimensions);
            var key = (line.AccountId, line.AccountingPeriodId, dimensionKey);

            if (!unionMap.TryGetValue(key, out var accumulator))
            {
                accumulator = new UnionLineAccumulator(
                    accountId: line.AccountId,
                    accountCode: line.AccountCode.Trim(),
                    accountNameEn: line.AccountNameEn.Trim(),
                    accountNameAr: line.AccountNameAr.Trim(),
                    accountClass: line.AccountClass,
                    accountingPeriodId: line.AccountingPeriodId,
                    periodNo: line.PeriodNo,
                    dimensions: line.Dimensions,
                    dimensionKey: dimensionKey);
                unionMap[key] = accumulator;
            }

            var roundedPlanned = CurrencyRules.RoundMonetary(line.PlannedAmount, baseCurrencyScale);
            accumulator.BudgetAmount = CurrencyRules.RoundMonetary(
                accumulator.BudgetAmount + roundedPlanned,
                baseCurrencyScale);
        }

        foreach (var actual in actualEntries)
        {
            ArgumentNullException.ThrowIfNull(actual);
            ArgumentNullException.ThrowIfNull(actual.Dimensions);

            if (!Enum.IsDefined(actual.AccountClass))
            {
                throw new BudgetingDomainException(
                    InvalidInputErrorCode,
                    $"Actual entry account class '{actual.AccountClass}' is invalid.");
            }

            var dimensionKey = BuildDimensionKey(actual.Dimensions);
            var key = (actual.AccountId, actual.AccountingPeriodId, dimensionKey);

            if (!unionMap.TryGetValue(key, out var accumulator))
            {
                accumulator = new UnionLineAccumulator(
                    accountId: actual.AccountId,
                    accountCode: actual.AccountCode.Trim(),
                    accountNameEn: actual.AccountNameEn.Trim(),
                    accountNameAr: actual.AccountNameAr.Trim(),
                    accountClass: actual.AccountClass,
                    accountingPeriodId: actual.AccountingPeriodId,
                    periodNo: actual.PeriodNo,
                    dimensions: actual.Dimensions,
                    dimensionKey: dimensionKey);
                unionMap[key] = accumulator;
            }

            var roundedActual = CurrencyRules.RoundMonetary(actual.ActualAmount, baseCurrencyScale);
            accumulator.ActualAmount = CurrencyRules.RoundMonetary(
                accumulator.ActualAmount + roundedActual,
                baseCurrencyScale);

            if (actual.IsPeriodClosed)
            {
                accumulator.IsPeriodClosed = true;
            }
        }

        return unionMap;
    }

    private static List<UnionLineAccumulator> OrderUnionEntries(IEnumerable<UnionLineAccumulator> entries) =>
        entries
            .OrderBy(item => item.AccountCode, StringComparer.Ordinal)
            .ThenBy(item => item.AccountId)
            .ThenBy(item => item.PeriodNo)
            .ThenBy(item => item.AccountingPeriodId)
            .ThenBy(item => item.DimensionKey, StringComparer.Ordinal)
            .ToList();

    private static void ValidateScale(byte baseCurrencyScale)
    {
        if (baseCurrencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                $"Base currency scale {baseCurrencyScale} exceeds maximum supported scale {CurrencyRules.MaximumCurrencyScale}.");
        }
    }

    private static void ValidateDimensionSlice(BudgetDimensionSlice slice)
    {
        if (slice.BranchId is <= 0 ||
            slice.DepartmentId is <= 0 ||
            slice.CostCenterId is <= 0 ||
            slice.ProjectId is <= 0 ||
            slice.ProfitCenterId is <= 0)
        {
            throw new BudgetingDomainException(
                InvalidInputErrorCode,
                "Non-null budget dimension identifiers must be positive.");
        }
    }

    private static string FormatDecimal(decimal value, byte scale)
    {
        var format = scale == 0
            ? "0"
            : "0." + new string('0', scale);
        return CurrencyRules.RoundMonetary(value, scale).ToString(format, CultureInfo.InvariantCulture);
    }
}
