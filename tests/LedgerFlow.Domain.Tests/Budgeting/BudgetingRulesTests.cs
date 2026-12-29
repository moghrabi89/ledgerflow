using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Budgeting;

namespace LedgerFlow.Domain.Tests.Budgeting;

public sealed class BudgetingRulesTests
{
    private static readonly BudgetDimensionSlice AmmanOperationsSlice = new(
        BranchId: 10,
        DepartmentId: 20,
        CostCenterId: 30,
        ProjectId: null,
        ProfitCenterId: 50);

    private static BudgetLineInput CreateBudgetLine(
        long accountId = 501,
        string accountCode = "5100",
        string accountNameEn = "Operating Expenses",
        string accountNameAr = "المصاريف التشغيلية",
        AccountClass accountClass = AccountClass.Expense,
        bool isPostingAccount = true,
        bool isActive = true,
        long accountingPeriodId = 1,
        int periodNo = 1,
        BudgetDimensionSlice? dimensions = null,
        decimal plannedAmount = 1000.000m) =>
        new(
            AccountId: accountId,
            AccountCode: accountCode,
            AccountNameEn: accountNameEn,
            AccountNameAr: accountNameAr,
            AccountClass: accountClass,
            IsPostingAccount: isPostingAccount,
            IsActive: isActive,
            AccountingPeriodId: accountingPeriodId,
            PeriodNo: periodNo,
            Dimensions: dimensions ?? AmmanOperationsSlice,
            PlannedAmount: plannedAmount);

    private static BudgetActualEntryInput CreateActualEntry(
        long accountId = 501,
        string accountCode = "5100",
        string accountNameEn = "Operating Expenses",
        string accountNameAr = "المصاريف التشغيلية",
        AccountClass accountClass = AccountClass.Expense,
        long accountingPeriodId = 1,
        int periodNo = 1,
        bool isPeriodClosed = false,
        BudgetDimensionSlice? dimensions = null,
        decimal actualAmount = 800.000m) =>
        new(
            AccountId: accountId,
            AccountCode: accountCode,
            AccountNameEn: accountNameEn,
            AccountNameAr: accountNameAr,
            AccountClass: accountClass,
            AccountingPeriodId: accountingPeriodId,
            PeriodNo: periodNo,
            IsPeriodClosed: isPeriodClosed,
            Dimensions: dimensions ?? AmmanOperationsSlice,
            ActualAmount: actualAmount);

    [Fact]
    public void BuildDimensionKeyProducesCanonicalFormatAndIdentifiesUnassigned()
    {
        var assignedKey = BudgetingRules.BuildDimensionKey(AmmanOperationsSlice);
        var unassignedKey = BudgetingRules.BuildDimensionKey(BudgetDimensionSlice.Unassigned);

        Assert.Equal("B:10|D:20|C:30|P:0|R:50", assignedKey);
        Assert.Equal("B:0|D:0|C:0|P:0|R:0", unassignedKey);
        Assert.False(AmmanOperationsSlice.IsUnassigned);
        Assert.True(BudgetDimensionSlice.Unassigned.IsUnassigned);
    }

    [Fact]
    public void ValidateBudgetLinesRejectsNonPostingAccount()
    {
        var lines = new[]
        {
            CreateBudgetLine(isPostingAccount: false)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() => BudgetingRules.ValidateBudgetLines(lines));

        Assert.Equal(BudgetingRules.InvalidAccountErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void ValidateBudgetLinesRejectsInactiveAccount()
    {
        var lines = new[]
        {
            CreateBudgetLine(isActive: false)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() => BudgetingRules.ValidateBudgetLines(lines));

        Assert.Equal(BudgetingRules.InvalidAccountErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void ValidateBudgetLinesRejectsDuplicateDimensionKeyInSamePeriod()
    {
        var lines = new[]
        {
            CreateBudgetLine(accountId: 501, accountingPeriodId: 1, dimensions: AmmanOperationsSlice, plannedAmount: 500.000m),
            CreateBudgetLine(accountId: 501, accountingPeriodId: 1, dimensions: new BudgetDimensionSlice(10, 20, 30, null, 50), plannedAmount: 250.000m)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() => BudgetingRules.ValidateBudgetLines(lines));

        Assert.Equal(BudgetingRules.DuplicateLineErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void ValidateBudgetLinesRejectsNegativePlannedAmount()
    {
        var lines = new[]
        {
            CreateBudgetLine(plannedAmount: -0.001m)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() => BudgetingRules.ValidateBudgetLines(lines));

        Assert.Equal(BudgetingRules.NegativeAmountErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void AllocateAnnualAmountEvenPlacesJodRoundingRemainderOnFinalPeriod()
    {
        var allocations = BudgetingRules.AllocateAnnualAmount(
            annualAmount: 100.000m,
            periodCount: 12,
            method: BudgetAllocationMethod.Even);

        Assert.Equal(12, allocations.Count);
        for (var i = 0; i < 11; i++)
        {
            Assert.Equal(8.333m, allocations[i]);
        }

        Assert.Equal(8.337m, allocations[11]);
        Assert.Equal(100.000m, allocations.Sum());
    }

    [Fact]
    public void AllocateAnnualAmountCustomWeightsSumsExactlyToAnnualTotal()
    {
        var weights = new decimal[] { 1m, 2m, 3m, 1m };

        var allocations = BudgetingRules.AllocateAnnualAmount(
            annualAmount: 1000.000m,
            periodCount: 4,
            method: BudgetAllocationMethod.CustomWeights,
            customWeights: weights);

        Assert.Equal(4, allocations.Count);
        Assert.Equal(142.857m, allocations[0]);
        Assert.Equal(285.714m, allocations[1]);
        Assert.Equal(428.571m, allocations[2]);
        Assert.Equal(142.858m, allocations[3]);
        Assert.Equal(1000.000m, allocations.Sum());
    }

    [Fact]
    public void ValidateRevisionTransferSucceedsWhenZeroSumAndNonNegative()
    {
        var lines = new[]
        {
            new BudgetRevisionLineInput(501, 1, AmmanOperationsSlice, CurrentAmount: 1000.000m, DeltaAmount: -250.500m),
            new BudgetRevisionLineInput(502, 1, AmmanOperationsSlice, CurrentAmount: 400.000m, DeltaAmount: 250.500m)
        };

        BudgetingRules.ValidateRevision(BudgetRevisionKind.Transfer, lines);
    }

    [Fact]
    public void ValidateRevisionTransferRejectsNonZeroNetDelta()
    {
        var lines = new[]
        {
            new BudgetRevisionLineInput(501, 1, AmmanOperationsSlice, CurrentAmount: 1000.000m, DeltaAmount: -200.000m),
            new BudgetRevisionLineInput(502, 1, AmmanOperationsSlice, CurrentAmount: 400.000m, DeltaAmount: 250.000m)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() =>
            BudgetingRules.ValidateRevision(BudgetRevisionKind.Transfer, lines));

        Assert.Equal(BudgetingRules.TransferNotBalancedErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void ValidateRevisionRejectsNegativeResultingBalance()
    {
        var lines = new[]
        {
            new BudgetRevisionLineInput(501, 1, AmmanOperationsSlice, CurrentAmount: 100.000m, DeltaAmount: -150.000m),
            new BudgetRevisionLineInput(502, 1, AmmanOperationsSlice, CurrentAmount: 200.000m, DeltaAmount: 150.000m)
        };

        var exception = Assert.Throws<BudgetingDomainException>(() =>
            BudgetingRules.ValidateRevision(BudgetRevisionKind.Transfer, lines));

        Assert.Equal(BudgetingRules.RevisionNegativeResultErrorCode, exception.ErrorCode);
    }

    [Fact]
    public void ValidateRevisionEnforcesSupplementaryAndReductionNetDeltaSigns()
    {
        var positiveLines = new[]
        {
            new BudgetRevisionLineInput(501, 1, AmmanOperationsSlice, CurrentAmount: 500.000m, DeltaAmount: 125.000m)
        };
        var negativeLines = new[]
        {
            new BudgetRevisionLineInput(501, 1, AmmanOperationsSlice, CurrentAmount: 500.000m, DeltaAmount: -125.000m)
        };

        BudgetingRules.ValidateRevision(BudgetRevisionKind.Supplementary, positiveLines);
        BudgetingRules.ValidateRevision(BudgetRevisionKind.Reduction, negativeLines);

        var badSupplementary = Assert.Throws<BudgetingDomainException>(() =>
            BudgetingRules.ValidateRevision(BudgetRevisionKind.Supplementary, negativeLines));
        var badReduction = Assert.Throws<BudgetingDomainException>(() =>
            BudgetingRules.ValidateRevision(BudgetRevisionKind.Reduction, positiveLines));

        Assert.Equal(BudgetingRules.InvalidRevisionSignErrorCode, badSupplementary.ErrorCode);
        Assert.Equal(BudgetingRules.InvalidRevisionSignErrorCode, badReduction.ErrorCode);
    }

    [Fact]
    public void EvaluateBudgetVsActualComputesPolarityThresholdsAndFullOuterUnionReconciliation()
    {
        var budgetLines = new[]
        {
            CreateBudgetLine(
                accountId: 401,
                accountCode: "4100",
                accountNameEn: "Service Revenue",
                accountNameAr: "إيرادات الخدمات",
                accountClass: AccountClass.Revenue,
                accountingPeriodId: 1,
                periodNo: 1,
                plannedAmount: 1000.000m),
            CreateBudgetLine(
                accountId: 501,
                accountCode: "5100",
                accountNameEn: "Utilities Expense",
                accountNameAr: "مصروف المنافع",
                accountClass: AccountClass.Expense,
                accountingPeriodId: 1,
                periodNo: 1,
                plannedAmount: 1000.000m),
            CreateBudgetLine(
                accountId: 502,
                accountCode: "5200",
                accountNameEn: "Travel Expense",
                accountNameAr: "مصروف السفر",
                accountClass: AccountClass.Expense,
                accountingPeriodId: 1,
                periodNo: 1,
                plannedAmount: 500.000m),
            CreateBudgetLine(
                accountId: 201,
                accountCode: "2100",
                accountNameEn: "Accrued Liabilities",
                accountNameAr: "المستحقات",
                accountClass: AccountClass.Liability,
                accountingPeriodId: 1,
                periodNo: 1,
                plannedAmount: 300.000m)
        };

        var actualEntries = new[]
        {
            CreateActualEntry(
                accountId: 401,
                accountCode: "4100",
                accountNameEn: "Service Revenue",
                accountNameAr: "إيرادات الخدمات",
                accountClass: AccountClass.Revenue,
                accountingPeriodId: 1,
                periodNo: 1,
                actualAmount: 1200.000m),
            CreateActualEntry(
                accountId: 501,
                accountCode: "5100",
                accountNameEn: "Utilities Expense",
                accountNameAr: "مصروف المنافع",
                accountClass: AccountClass.Expense,
                accountingPeriodId: 1,
                periodNo: 1,
                actualAmount: 900.000m),
            CreateActualEntry(
                accountId: 502,
                accountCode: "5200",
                accountNameEn: "Travel Expense",
                accountNameAr: "مصروف السفر",
                accountClass: AccountClass.Expense,
                accountingPeriodId: 1,
                periodNo: 1,
                actualAmount: 600.000m),
            CreateActualEntry(
                accountId: 201,
                accountCode: "2100",
                accountNameEn: "Accrued Liabilities",
                accountNameAr: "المستحقات",
                accountClass: AccountClass.Liability,
                accountingPeriodId: 1,
                periodNo: 1,
                actualAmount: 350.000m),
            CreateActualEntry(
                accountId: 599,
                accountCode: "5990",
                accountNameEn: "Unassigned Misc Expense",
                accountNameAr: "مصاريف متنوعة غير مصنفة",
                accountClass: AccountClass.Expense,
                accountingPeriodId: 1,
                periodNo: 1,
                dimensions: BudgetDimensionSlice.Unassigned,
                actualAmount: 175.250m)
        };

        var report = BudgetingRules.EvaluateBudgetVsActual(budgetLines, actualEntries);

        Assert.Equal(5, report.Lines.Count);
        Assert.True(report.IsReconciled);
        Assert.Equal(0.000m, report.ReconciliationDifference);
        Assert.Equal(2800.000m, report.TotalBudget);
        Assert.Equal(3050.000m, report.TotalBudgetedActuals);
        Assert.Equal(175.250m, report.TotalUnbudgetedActuals);
        Assert.Equal(3225.250m, report.TotalGlActuals);
        Assert.Equal(1, report.WarningCount);
        Assert.Equal(1, report.ExceededCount);
        Assert.Equal(1, report.UnbudgetedCount);

        var revenueLine = Assert.Single(report.Lines, line => line.AccountId == 401);
        Assert.Equal(200.000m, revenueLine.FavorableVariance);
        Assert.Equal(VarianceFavorability.Favorable, revenueLine.Favorability);
        Assert.Equal(120.00m, revenueLine.UtilizationPercent);
        Assert.Equal(BudgetThresholdSeverity.WithinBudget, revenueLine.ThresholdSeverity);

        var warningExpenseLine = Assert.Single(report.Lines, line => line.AccountId == 501);
        Assert.Equal(100.000m, warningExpenseLine.FavorableVariance);
        Assert.Equal(VarianceFavorability.Favorable, warningExpenseLine.Favorability);
        Assert.Equal(90.00m, warningExpenseLine.UtilizationPercent);
        Assert.Equal(BudgetThresholdSeverity.Warning, warningExpenseLine.ThresholdSeverity);

        var exceededExpenseLine = Assert.Single(report.Lines, line => line.AccountId == 502);
        Assert.Equal(-100.000m, exceededExpenseLine.FavorableVariance);
        Assert.Equal(VarianceFavorability.Unfavorable, exceededExpenseLine.Favorability);
        Assert.Equal(120.00m, exceededExpenseLine.UtilizationPercent);
        Assert.Equal(BudgetThresholdSeverity.Exceeded, exceededExpenseLine.ThresholdSeverity);

        var liabilityLine = Assert.Single(report.Lines, line => line.AccountId == 201);
        Assert.Null(liabilityLine.FavorableVariance);
        Assert.Equal(VarianceFavorability.Neutral, liabilityLine.Favorability);

        var unbudgetedLine = Assert.Single(report.Lines, line => line.AccountId == 599);
        Assert.True(unbudgetedLine.IsUnbudgetedActual);
        Assert.True(unbudgetedLine.IsUnassignedDimension);
        Assert.Null(unbudgetedLine.UtilizationPercent);
        Assert.Equal(BudgetThresholdSeverity.Unbudgeted, unbudgetedLine.ThresholdSeverity);
        Assert.Equal(-175.250m, unbudgetedLine.FavorableVariance);
        Assert.Equal(VarianceFavorability.Unfavorable, unbudgetedLine.Favorability);
    }

    [Fact]
    public void BuildRollingForecastCombinesClosedActualsWithRemainingPlannedPeriods()
    {
        var budgetLines = new[]
        {
            CreateBudgetLine(accountId: 501, accountingPeriodId: 1, periodNo: 1, plannedAmount: 100.000m),
            CreateBudgetLine(accountId: 501, accountingPeriodId: 2, periodNo: 2, plannedAmount: 100.000m),
            CreateBudgetLine(accountId: 501, accountingPeriodId: 3, periodNo: 3, plannedAmount: 150.000m),
            CreateBudgetLine(accountId: 501, accountingPeriodId: 4, periodNo: 4, plannedAmount: 200.000m)
        };

        var actualEntries = new[]
        {
            CreateActualEntry(accountId: 501, accountingPeriodId: 1, periodNo: 1, isPeriodClosed: true, actualAmount: 110.000m),
            CreateActualEntry(accountId: 501, accountingPeriodId: 2, periodNo: 2, isPeriodClosed: true, actualAmount: 95.000m),
            CreateActualEntry(accountId: 501, accountingPeriodId: 3, periodNo: 3, isPeriodClosed: false, actualAmount: 40.000m)
        };

        var forecast = BudgetingRules.BuildRollingForecast(budgetLines, actualEntries, closedThroughPeriodNo: 2);

        Assert.Equal(4, forecast.Lines.Count);
        Assert.True(forecast.Lines[0].UsesActual);
        Assert.Equal(110.000m, forecast.Lines[0].ForecastAmount);
        Assert.True(forecast.Lines[1].UsesActual);
        Assert.Equal(95.000m, forecast.Lines[1].ForecastAmount);
        Assert.False(forecast.Lines[2].UsesActual);
        Assert.Equal(150.000m, forecast.Lines[2].ForecastAmount);
        Assert.False(forecast.Lines[3].UsesActual);
        Assert.Equal(200.000m, forecast.Lines[3].ForecastAmount);

        Assert.Equal(550.000m, forecast.TotalBudget);
        Assert.Equal(205.000m, forecast.TotalActualToDate);
        Assert.Equal(350.000m, forecast.TotalRemainingForecast);
        Assert.Equal(555.000m, forecast.TotalFullYearForecast);
        Assert.Equal(5.000m, forecast.TotalVarianceToBudget);
    }

    [Fact]
    public void ComputeVersionSha256IsDeterministicAndOrderIndependent()
    {
        var lineA = CreateBudgetLine(accountId: 401, accountCode: "4100", accountClass: AccountClass.Revenue, accountingPeriodId: 1, periodNo: 1, plannedAmount: 1200.000m);
        var lineB = CreateBudgetLine(accountId: 501, accountCode: "5100", accountClass: AccountClass.Expense, accountingPeriodId: 2, periodNo: 2, plannedAmount: 450.500m);

        var hashForward = BudgetingRules.ComputeVersionSha256(
            versionCode: "FY2026-ORIG",
            versionNumber: 1,
            kind: BudgetVersionKind.OriginalBudget,
            fiscalYear: 2026,
            lines: [lineA, lineB]);

        var hashReversed = BudgetingRules.ComputeVersionSha256(
            versionCode: "  FY2026-ORIG  ",
            versionNumber: 1,
            kind: BudgetVersionKind.OriginalBudget,
            fiscalYear: 2026,
            lines: [lineB, lineA]);

        Assert.Equal(64, hashForward.Length);
        Assert.Equal(hashForward, hashReversed);
        Assert.Equal(hashForward.ToLowerInvariant(), hashForward);
    }
}
