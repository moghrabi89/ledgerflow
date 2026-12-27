using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Closing;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;

namespace LedgerFlow.Domain.Tests.Closing;

public sealed class PeriodCloseRulesTests
{
    private static readonly RetainedEarningsAccountSpec ValidRetainedEarnings = new(
        AccountId: 3200,
        AccountCode: "3200",
        AccountName: "Retained Earnings",
        AccountClass: AccountClass.Equity,
        IsPostable: true,
        IsActive: true);

    private static CloseChecklistEvaluationResult PassingChecklist() =>
        PeriodCloseRules.EvaluateChecklist(
        [
            new CloseReconciliationCheckInput(
                CloseChecklistCategory.TrialBalance,
                "TB-01",
                "Trial Balance",
                IsMandatoryBlocker: true,
                VarianceAmount: 0m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "Balanced")
        ]);

    private static IReadOnlyList<PeriodSequenceSnapshot> ThreePeriods(
        AccountingPeriodStatus p1,
        AccountingPeriodStatus p2,
        AccountingPeriodStatus p3,
        bool isYearClosed = false,
        bool hasActiveYearEndClose = false) =>
    [
        new PeriodSequenceSnapshot(101, 1, p1, isYearClosed, hasActiveYearEndClose),
        new PeriodSequenceSnapshot(102, 2, p2, isYearClosed, hasActiveYearEndClose),
        new PeriodSequenceSnapshot(103, 3, p3, isYearClosed, hasActiveYearEndClose)
    ];

    [Fact]
    public void YearEndCloseEnumAndPrefixAreDefined()
    {
        Assert.Equal((byte)19, (byte)JournalType.YearEndClose);
        Assert.Equal((byte)19, (byte)FinancialDocumentType.YearEndClose);
        Assert.Equal("YEC", PeriodCloseRules.YearEndClosingDocumentPrefix);
    }

    [Fact]
    public void SoftCloseFromOpenSucceedsWhenAllowedAndPriorPeriodsAreNotOpen()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
            TargetPeriodId: 102,
            TargetMode: PeriodCloseMode.SoftClose,
            AllowSoftClose: true,
            ChecklistEvaluation: PassingChecklist(),
            FiscalYearPeriods: periods));
    }

    [Fact]
    public void SoftCloseFailsWhenSoftCloseDisabled()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                TargetPeriodId: 101,
                TargetMode: PeriodCloseMode.SoftClose,
                AllowSoftClose: false,
                ChecklistEvaluation: PassingChecklist(),
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.SoftCloseDisabledErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void SoftCloseFailsWhenEarlierPeriodIsStillOpen()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                TargetPeriodId: 102,
                TargetMode: PeriodCloseMode.SoftClose,
                AllowSoftClose: true,
                ChecklistEvaluation: PassingChecklist(),
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.ChronologicalOrderViolationErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void HardCloseFromOpenAndSoftClosedSucceedsWhenPriorPeriodsLockedAndChecklistPasses()
    {
        var fromOpenPeriods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
            TargetPeriodId: 102,
            TargetMode: PeriodCloseMode.HardClose,
            AllowSoftClose: false,
            ChecklistEvaluation: PassingChecklist(),
            FiscalYearPeriods: fromOpenPeriods));

        var fromSoftClosedPeriods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open);

        PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
            TargetPeriodId: 102,
            TargetMode: PeriodCloseMode.HardClose,
            AllowSoftClose: true,
            ChecklistEvaluation: PassingChecklist(),
            FiscalYearPeriods: fromSoftClosedPeriods));
    }

    [Fact]
    public void HardCloseFailsWhenEarlierPeriodIsOnlySoftClosed()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                TargetPeriodId: 102,
                TargetMode: PeriodCloseMode.HardClose,
                AllowSoftClose: true,
                ChecklistEvaluation: PassingChecklist(),
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.ChronologicalOrderViolationErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void HardCloseFailsWhenChecklistDoesNotAllowHardClose()
    {
        var blockedChecklist = PeriodCloseRules.EvaluateChecklist(
        [
            new CloseReconciliationCheckInput(
                CloseChecklistCategory.AccountsReceivable,
                "AR-01",
                "AR Control Reconciliation",
                IsMandatoryBlocker: true,
                VarianceAmount: 12.500m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "Variance detected")
        ]);

        var periods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodCloseTransition(new PeriodCloseTransitionRequest(
                TargetPeriodId: 102,
                TargetMode: PeriodCloseMode.HardClose,
                AllowSoftClose: true,
                ChecklistEvaluation: blockedChecklist,
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.ChecklistBlockedErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ReopenEnforcesStrictLifoAndAllowsLatestClosedPeriod()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Open);

        // Latest closed period (P2) can be reopened when P3 is Open
        PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
            TargetPeriodId: 102,
            ReopenReason: "Audit adjustment approved by controller",
            HasApprovedReopenWorkflow: true,
            FiscalYearPeriods: periods));

        // Earlier period (P1) cannot be reopened while P2 is Locked
        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 101,
                ReopenReason: "Audit adjustment approved by controller",
                HasApprovedReopenWorkflow: true,
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.LifoReopenViolationErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ReopenBlocksWhenLaterPeriodIsSoftClosed()
    {
        var periods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 101,
                ReopenReason: "Need to post missed accrual",
                HasApprovedReopenWorkflow: true,
                FiscalYearPeriods: periods)));

        Assert.Equal(PeriodCloseRules.LifoReopenViolationErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ReopenBlocksWhenFiscalYearIsClosedOrHasActiveYearEndClose()
    {
        var closedYearPeriods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            isYearClosed: true);

        var closedEx = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 103,
                ReopenReason: "Attempt reopen on closed year",
                HasApprovedReopenWorkflow: true,
                FiscalYearPeriods: closedYearPeriods)));

        Assert.Equal(PeriodCloseRules.FiscalYearClosedErrorCode, closedEx.ErrorCode);

        var activeYecPeriods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            isYearClosed: false,
            hasActiveYearEndClose: true);

        var yecEx = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 103,
                ReopenReason: "Attempt reopen while YEC active",
                HasApprovedReopenWorkflow: true,
                FiscalYearPeriods: activeYecPeriods)));

        Assert.Equal(PeriodCloseRules.ActiveYearEndCloseErrorCode, yecEx.ErrorCode);
    }

    [Fact]
    public void ReopenLockedRequiresMinLengthReasonAndWorkflowApprovalWhileSoftClosedRequiresReasonOnly()
    {
        var lockedPeriods = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        var shortReasonEx = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 101,
                ReopenReason: "Too short",
                HasApprovedReopenWorkflow: true,
                FiscalYearPeriods: lockedPeriods)));
        Assert.Equal(PeriodCloseRules.ReopenReasonRequiredErrorCode, shortReasonEx.ErrorCode);

        var noApprovalEx = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 101,
                ReopenReason: "Valid detailed audit adjustment reason",
                HasApprovedReopenWorkflow: false,
                FiscalYearPeriods: lockedPeriods)));
        Assert.Equal(PeriodCloseRules.ReopenApprovalRequiredErrorCode, noApprovalEx.ErrorCode);

        var softClosedPeriods = ThreePeriods(
            AccountingPeriodStatus.SoftClosed,
            AccountingPeriodStatus.Open,
            AccountingPeriodStatus.Open);

        // SoftClosed reopen succeeds with short non-empty reason and without workflow approval
        PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
            TargetPeriodId: 101,
            ReopenReason: "Fix",
            HasApprovedReopenWorkflow: false,
            FiscalYearPeriods: softClosedPeriods));

        // SoftClosed reopen rejects empty reason
        var emptyReasonEx = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidatePeriodReopenTransition(new PeriodReopenTransitionRequest(
                TargetPeriodId: 101,
                ReopenReason: "   ",
                HasApprovedReopenWorkflow: false,
                FiscalYearPeriods: softClosedPeriods)));
        Assert.Equal(PeriodCloseRules.ReopenReasonRequiredErrorCode, emptyReasonEx.ErrorCode);
    }

    [Fact]
    public void EvaluateChecklistCoversAllReconciliationCategoriesAndBlockerSemantics()
    {
        var checks = new[]
        {
            new CloseReconciliationCheckInput(CloseChecklistCategory.TrialBalance, "TB-01", "Trial Balance", true, 0m, 0, true, "OK"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.AccountsReceivable, "AR-01", "AR Control", true, 0.005m, 0, true, "Variance"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.AccountsPayable, "AP-01", "AP Control", true, 0m, 2, true, "2 unposted bills"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.BankingAndTreasury, "BNK-01", "Bank Rec", false, 0m, 1, true, "1 uncleared item"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.Inventory, "INV-01", "Inventory GL", true, 0m, 0, true, "OK"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.FixedAssets, "FA-01", "Depreciation Run", true, 0m, 0, false, "Not run"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.Tax, "TAX-01", "Tax Control", true, 0m, 0, true, "OK"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.EInvoicing, "EINV-01", "JoFotara Queue", false, 0m, 3, true, "3 pending"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.PendingWorkflows, "WF-01", "Pending Approvals", true, 0m, 0, true, "OK"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.ManualChecklist, "MAN-01", "Accruals Review", false, 0m, 0, false, "Pending review")
        };

        var result = PeriodCloseRules.EvaluateChecklist(checks);

        Assert.True(result.CanSoftClose);
        Assert.False(result.CanHardClose);
        Assert.Equal(3, result.BlockingCount);
        Assert.Equal(3, result.WarningCount);
        Assert.Equal(CloseChecklistItemStatus.Passed, result.Items[0].Status);
        Assert.Equal(CloseChecklistItemStatus.Blocked, result.Items[1].Status);
        Assert.Equal(CloseChecklistItemStatus.Blocked, result.Items[2].Status);
        Assert.Equal(CloseChecklistItemStatus.Warning, result.Items[3].Status);
        Assert.Equal(CloseChecklistItemStatus.Passed, result.Items[4].Status);
        Assert.Equal(CloseChecklistItemStatus.Blocked, result.Items[5].Status);
        Assert.Equal(CloseChecklistItemStatus.Warning, result.Items[7].Status);
        Assert.Equal(CloseChecklistItemStatus.PendingManual, result.Items[9].Status);
    }

    [Fact]
    public void EvaluateChecklistTrialBalanceVarianceBlocksBothSoftCloseAndHardClose()
    {
        var result = PeriodCloseRules.EvaluateChecklist(
        [
            new CloseReconciliationCheckInput(
                CloseChecklistCategory.TrialBalance,
                "TB-01",
                "Trial Balance",
                IsMandatoryBlocker: true,
                VarianceAmount: 0.001m,
                OpenExceptionCount: 0,
                IsCompleted: true,
                Summary: "Out of balance by 1 fils")
        ]);

        Assert.False(result.CanSoftClose);
        Assert.False(result.CanHardClose);
        Assert.Equal(1, result.BlockingCount);
        Assert.Equal(CloseChecklistItemStatus.Blocked, result.Items[0].Status);
    }

    [Fact]
    public void EvaluateChecklistWarningsAloneDoNotBlockHardClose()
    {
        var result = PeriodCloseRules.EvaluateChecklist(
        [
            new CloseReconciliationCheckInput(CloseChecklistCategory.TrialBalance, "TB-01", "Trial Balance", true, 0m, 0, true, "OK"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.BankingAndTreasury, "BNK-01", "Bank Rec", false, 0m, 4, true, "4 warning items"),
            new CloseReconciliationCheckInput(CloseChecklistCategory.ManualChecklist, "MAN-01", "Optional Signoff", false, 0m, 0, true, "Done")
        ]);

        Assert.True(result.CanSoftClose);
        Assert.True(result.CanHardClose);
        Assert.Equal(0, result.BlockingCount);
        Assert.Equal(1, result.WarningCount);
        Assert.Equal(CloseChecklistItemStatus.CompletedManual, result.Items[2].Status);
    }

    [Fact]
    public void ValidateYearEndCloseEligibilityRequiresAllPeriodsLocked()
    {
        var allLocked = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked);
        PeriodCloseRules.ValidateYearEndCloseEligibility(allLocked);

        var oneSoftClosed = ThreePeriods(
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.Locked,
            AccountingPeriodStatus.SoftClosed);

        var ex = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.ValidateYearEndCloseEligibility(oneSoftClosed));
        Assert.Equal(PeriodCloseRules.YearEndEligibilityErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void BuildYearEndClosingJournalPlanForProfitYearCreditsRetainedEarnings()
    {
        var pnl = new[]
        {
            new ProfitAndLossAccountBalance(4001, "4001", "Sales Revenue", AccountClass.Revenue, 500.000m, 15500.000m), // net -15000 (credit)
            new ProfitAndLossAccountBalance(5001, "5001", "COGS", AccountClass.Expense, 9000.000m, 0m),                 // net +9000 (debit)
            new ProfitAndLossAccountBalance(5002, "5002", "Payroll", AccountClass.Expense, 2500.250m, 0m)               // net +2500.250 (debit)
        };

        var plan = PeriodCloseRules.BuildYearEndClosingJournalPlan(pnl, ValidRetainedEarnings);

        Assert.True(plan.HasClosingJournal);
        Assert.Equal(3499.750m, plan.NetIncome);
        Assert.Equal(15000.000m, plan.TotalDebit);
        Assert.Equal(15000.000m, plan.TotalCredit);
        Assert.Equal(4, plan.Lines.Count);

        var reLine = Assert.Single(plan.Lines, l => l.IsRetainedEarningsLine);
        Assert.Equal(ValidRetainedEarnings.AccountId, reLine.AccountId);
        Assert.Equal(0m, reLine.Debit);
        Assert.Equal(3499.750m, reLine.Credit);
    }

    [Fact]
    public void BuildYearEndClosingJournalPlanForLossYearDebitsRetainedEarnings()
    {
        var pnl = new[]
        {
            new ProfitAndLossAccountBalance(4001, "4001", "Sales Revenue", AccountClass.Revenue, 0m, 4000.000m),
            new ProfitAndLossAccountBalance(5001, "5001", "Operating Expense", AccountClass.Expense, 6500.500m, 0m)
        };

        var plan = PeriodCloseRules.BuildYearEndClosingJournalPlan(pnl, ValidRetainedEarnings);

        Assert.True(plan.HasClosingJournal);
        Assert.Equal(-2500.500m, plan.NetIncome);
        Assert.Equal(6500.500m, plan.TotalDebit);
        Assert.Equal(6500.500m, plan.TotalCredit);
        Assert.Equal(3, plan.Lines.Count);

        var reLine = Assert.Single(plan.Lines, l => l.IsRetainedEarningsLine);
        Assert.Equal(2500.500m, reLine.Debit);
        Assert.Equal(0m, reLine.Credit);
    }

    [Fact]
    public void BuildYearEndClosingJournalPlanForBreakEvenYearOmitsRetainedEarningsLine()
    {
        var pnl = new[]
        {
            new ProfitAndLossAccountBalance(4001, "4001", "Sales Revenue", AccountClass.Revenue, 0m, 10000.000m),
            new ProfitAndLossAccountBalance(5001, "5001", "Operating Expense", AccountClass.Expense, 10000.000m, 0m)
        };

        var plan = PeriodCloseRules.BuildYearEndClosingJournalPlan(pnl, ValidRetainedEarnings);

        Assert.True(plan.HasClosingJournal);
        Assert.Equal(0m, plan.NetIncome);
        Assert.Equal(10000.000m, plan.TotalDebit);
        Assert.Equal(10000.000m, plan.TotalCredit);
        Assert.Equal(2, plan.Lines.Count);
        Assert.DoesNotContain(plan.Lines, l => l.IsRetainedEarningsLine);
        Assert.All(plan.Lines, l => Assert.True(l.Debit > 0m || l.Credit > 0m));
    }

    [Fact]
    public void BuildYearEndClosingJournalPlanForZeroPnlYearReturnsNoClosingJournal()
    {
        var pnl = new[]
        {
            new ProfitAndLossAccountBalance(4001, "4001", "Sales Revenue", AccountClass.Revenue, 100.000m, 100.000m),
            new ProfitAndLossAccountBalance(5001, "5001", "Expense", AccountClass.Expense, 0m, 0m)
        };

        var plan = PeriodCloseRules.BuildYearEndClosingJournalPlan(pnl, ValidRetainedEarnings);

        Assert.False(plan.HasClosingJournal);
        Assert.Equal(0m, plan.NetIncome);
        Assert.Equal(0m, plan.TotalDebit);
        Assert.Equal(0m, plan.TotalCredit);
        Assert.Empty(plan.Lines);
    }

    [Fact]
    public void BuildYearEndClosingJournalPlanRejectsNonEquityOrInactiveRetainedEarningsAndBalanceSheetAccounts()
    {
        var nonEquityRe = ValidRetainedEarnings with { AccountClass = AccountClass.Liability };
        var ex1 = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.BuildYearEndClosingJournalPlan([], nonEquityRe));
        Assert.Equal(PeriodCloseRules.InvalidRetainedEarningsAccountErrorCode, ex1.ErrorCode);

        var inactiveRe = ValidRetainedEarnings with { IsActive = false };
        var ex2 = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.BuildYearEndClosingJournalPlan([], inactiveRe));
        Assert.Equal(PeriodCloseRules.InvalidRetainedEarningsAccountErrorCode, ex2.ErrorCode);

        var invalidPnl = new[]
        {
            new ProfitAndLossAccountBalance(1001, "1001", "Cash", AccountClass.Asset, 1000m, 0m)
        };
        var ex3 = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.BuildYearEndClosingJournalPlan(invalidPnl, ValidRetainedEarnings));
        Assert.Equal(PeriodCloseRules.InvalidAccountClassErrorCode, ex3.ErrorCode);
    }

    [Fact]
    public void BuildOpeningBalanceSnapshotBalancesAndProducesDeterministicSha256RegardlessOfInputOrder()
    {
        var bsOrderA = new[]
        {
            new BalanceSheetAccountBalance(1001, "1001", "Cash", AccountClass.Asset, 25000.000m, 5000.000m),          // +20000 D
            new BalanceSheetAccountBalance(2001, "2001", "AP Control", AccountClass.Liability, 1000.000m, 9000.000m), // -8000 C
            new BalanceSheetAccountBalance(3200, "3200", "Retained Earnings", AccountClass.Equity, 0m, 12000.000m),   // -12000 C
            new BalanceSheetAccountBalance(1100, "1100", "Zero Account", AccountClass.Asset, 500.000m, 500.000m)      // 0 skipped
        };

        var bsOrderB = bsOrderA.Reverse().ToArray();

        var snapA = PeriodCloseRules.BuildOpeningBalanceSnapshot(1, 2, bsOrderA);
        var snapB = PeriodCloseRules.BuildOpeningBalanceSnapshot(1, 2, bsOrderB);

        Assert.Equal(20000.000m, snapA.TotalOpeningDebit);
        Assert.Equal(20000.000m, snapA.TotalOpeningCredit);
        Assert.Equal(3, snapA.AccountCount);
        Assert.Equal(64, snapA.ContentSha256.Length);
        Assert.Equal(snapA.ContentSha256, snapB.ContentSha256);
        Assert.Equal(snapA.Lines, snapB.Lines);
    }

    [Fact]
    public void BuildOpeningBalanceSnapshotRejectsUnbalancedOrPnlAccounts()
    {
        var unbalanced = new[]
        {
            new BalanceSheetAccountBalance(1001, "1001", "Cash", AccountClass.Asset, 1000.000m, 0m),
            new BalanceSheetAccountBalance(3200, "3200", "Retained Earnings", AccountClass.Equity, 0m, 999.000m)
        };

        var ex1 = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.BuildOpeningBalanceSnapshot(1, 2, unbalanced));
        Assert.Equal(PeriodCloseRules.UnbalancedClosingErrorCode, ex1.ErrorCode);

        var withRevenue = new[]
        {
            new BalanceSheetAccountBalance(4001, "4001", "Revenue", AccountClass.Revenue, 0m, 1000.000m)
        };

        var ex2 = Assert.Throws<PeriodCloseDomainException>(() =>
            PeriodCloseRules.BuildOpeningBalanceSnapshot(1, 2, withRevenue));
        Assert.Equal(PeriodCloseRules.InvalidAccountClassErrorCode, ex2.ErrorCode);
    }
}
