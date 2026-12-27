using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FiscalPeriods;

namespace LedgerFlow.Domain.Closing;

public static class PeriodCloseRules
{
    public const string YearEndClosingDocumentPrefix = "YEC";
    public const int MinimumLockedReopenReasonLength = 10;
    public const int MaximumReopenReasonLength = 500;

    public const string InvalidInputErrorCode = "CLOSE_INVALID_INPUT";
    public const string InvalidTransitionErrorCode = "CLOSE_INVALID_TRANSITION";
    public const string SoftCloseDisabledErrorCode = "CLOSE_SOFT_CLOSE_DISABLED";
    public const string ChronologicalOrderViolationErrorCode = "CLOSE_CHRONOLOGICAL_ORDER_VIOLATION";
    public const string ChecklistBlockedErrorCode = "CLOSE_CHECKLIST_BLOCKED";
    public const string LifoReopenViolationErrorCode = "CLOSE_LIFO_REOPEN_VIOLATION";
    public const string FiscalYearClosedErrorCode = "CLOSE_FISCAL_YEAR_CLOSED";
    public const string ActiveYearEndCloseErrorCode = "CLOSE_ACTIVE_YEAR_END_CLOSE";
    public const string ReopenReasonRequiredErrorCode = "CLOSE_REOPEN_REASON_REQUIRED";
    public const string ReopenApprovalRequiredErrorCode = "CLOSE_REOPEN_APPROVAL_REQUIRED";
    public const string YearEndEligibilityErrorCode = "CLOSE_YEAR_END_NOT_ELIGIBLE";
    public const string InvalidRetainedEarningsAccountErrorCode = "CLOSE_INVALID_RETAINED_EARNINGS_ACCOUNT";
    public const string InvalidAccountClassErrorCode = "CLOSE_INVALID_ACCOUNT_CLASS";
    public const string UnbalancedClosingErrorCode = "CLOSE_UNBALANCED";

    public static void ValidatePeriodCloseTransition(PeriodCloseTransitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.FiscalYearPeriods);

        if (!Enum.IsDefined(request.TargetMode))
        {
            throw new PeriodCloseDomainException(
                InvalidInputErrorCode,
                $"Period close mode '{request.TargetMode}' is invalid.");
        }

        var target = FindTargetPeriod(request.TargetPeriodId, request.FiscalYearPeriods);

        if (target.IsYearClosed)
        {
            throw new PeriodCloseDomainException(
                FiscalYearClosedErrorCode,
                "Cannot close an accounting period in a fiscal year that is already closed.");
        }

        if (target.HasActiveYearEndClose)
        {
            throw new PeriodCloseDomainException(
                ActiveYearEndCloseErrorCode,
                "Cannot close an accounting period while an active year-end close exists.");
        }

        if (request.TargetMode == PeriodCloseMode.SoftClose)
        {
            if (!request.AllowSoftClose)
            {
                throw new PeriodCloseDomainException(
                    SoftCloseDisabledErrorCode,
                    "Soft close is not enabled for this operation.");
            }

            if (target.Status != AccountingPeriodStatus.Open)
            {
                throw new PeriodCloseDomainException(
                    InvalidTransitionErrorCode,
                    $"Period {target.PeriodNumber} must be Open to transition to SoftClosed (current status: {target.Status}).");
            }

            var hasOpenPriorPeriod = request.FiscalYearPeriods.Any(
                period => period.PeriodNumber < target.PeriodNumber &&
                          period.Status == AccountingPeriodStatus.Open);

            if (hasOpenPriorPeriod)
            {
                throw new PeriodCloseDomainException(
                    ChronologicalOrderViolationErrorCode,
                    $"Cannot soft-close period {target.PeriodNumber} while an earlier period remains Open.");
            }

            if (request.ChecklistEvaluation is not null && !request.ChecklistEvaluation.CanSoftClose)
            {
                throw new PeriodCloseDomainException(
                    ChecklistBlockedErrorCode,
                    "Cannot soft-close period while the trial balance is out of balance.");
            }

            return;
        }

        if (target.Status is not (AccountingPeriodStatus.Open or AccountingPeriodStatus.SoftClosed))
        {
            throw new PeriodCloseDomainException(
                InvalidTransitionErrorCode,
                $"Period {target.PeriodNumber} must be Open or SoftClosed to transition to Locked (current status: {target.Status}).");
        }

        var hasUnlockedPriorPeriod = request.FiscalYearPeriods.Any(
            period => period.PeriodNumber < target.PeriodNumber &&
                      period.Status != AccountingPeriodStatus.Locked);

        if (hasUnlockedPriorPeriod)
        {
            throw new PeriodCloseDomainException(
                ChronologicalOrderViolationErrorCode,
                $"Cannot hard-close period {target.PeriodNumber} while an earlier period is not Locked.");
        }

        if (request.ChecklistEvaluation is null || !request.ChecklistEvaluation.CanHardClose)
        {
            throw new PeriodCloseDomainException(
                ChecklistBlockedErrorCode,
                "Cannot hard-close period until all mandatory close checklist items pass.");
        }
    }

    public static void ValidatePeriodReopenTransition(PeriodReopenTransitionRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.FiscalYearPeriods);

        var target = FindTargetPeriod(request.TargetPeriodId, request.FiscalYearPeriods);

        if (target.Status == AccountingPeriodStatus.Open)
        {
            throw new PeriodCloseDomainException(
                InvalidTransitionErrorCode,
                $"Period {target.PeriodNumber} is already Open.");
        }

        if (target.IsYearClosed)
        {
            throw new PeriodCloseDomainException(
                FiscalYearClosedErrorCode,
                "Cannot reopen an accounting period in a closed fiscal year.");
        }

        if (target.HasActiveYearEndClose)
        {
            throw new PeriodCloseDomainException(
                ActiveYearEndCloseErrorCode,
                "Cannot reopen an accounting period while an active year-end close exists.");
        }

        var hasClosedLaterPeriod = request.FiscalYearPeriods.Any(
            period => period.PeriodNumber > target.PeriodNumber &&
                      period.Status != AccountingPeriodStatus.Open);

        if (hasClosedLaterPeriod)
        {
            throw new PeriodCloseDomainException(
                LifoReopenViolationErrorCode,
                $"Cannot reopen period {target.PeriodNumber} while a later period is still SoftClosed or Locked.");
        }

        var normalizedReason = request.ReopenReason?.Trim();
        if (string.IsNullOrEmpty(normalizedReason))
        {
            throw new PeriodCloseDomainException(
                ReopenReasonRequiredErrorCode,
                "A reopen reason is required.");
        }

        if (normalizedReason.Length > MaximumReopenReasonLength)
        {
            throw new PeriodCloseDomainException(
                ReopenReasonRequiredErrorCode,
                $"Reopen reason must not exceed {MaximumReopenReasonLength} characters.");
        }

        if (target.Status == AccountingPeriodStatus.Locked)
        {
            if (normalizedReason.Length < MinimumLockedReopenReasonLength)
            {
                throw new PeriodCloseDomainException(
                    ReopenReasonRequiredErrorCode,
                    $"Reopening a Locked period requires a reason of at least {MinimumLockedReopenReasonLength} characters.");
            }

            if (!request.HasApprovedReopenWorkflow)
            {
                throw new PeriodCloseDomainException(
                    ReopenApprovalRequiredErrorCode,
                    "Reopening a Locked period requires an approved reopen authorization workflow.");
            }
        }
    }

    public static CloseChecklistEvaluationResult EvaluateChecklist(
        IReadOnlyList<CloseReconciliationCheckInput> checks,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(checks);

        var evaluatedItems = new List<CloseChecklistEvaluatedItem>(checks.Count);
        var canSoftClose = true;
        var canHardClose = true;
        var blockingCount = 0;
        var warningCount = 0;

        foreach (var check in checks)
        {
            ArgumentNullException.ThrowIfNull(check);

            if (!Enum.IsDefined(check.Category))
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    $"Checklist category '{check.Category}' is invalid.");
            }

            if (string.IsNullOrWhiteSpace(check.Code))
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    "Checklist check code is required.");
            }

            if (string.IsNullOrWhiteSpace(check.Name))
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    "Checklist check name is required.");
            }

            if (check.OpenExceptionCount < 0)
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    $"Checklist check '{check.Code}' cannot have a negative open exception count.");
            }

            var roundedVariance = CurrencyRules.RoundMonetary(check.VarianceAmount, baseCurrencyScale);
            var hasVarianceOrExceptions = roundedVariance != 0m || check.OpenExceptionCount > 0;
            var hasFailure = hasVarianceOrExceptions || !check.IsCompleted;

            CloseChecklistItemStatus status;
            if (check.Category == CloseChecklistCategory.ManualChecklist)
            {
                if (!check.IsCompleted)
                {
                    if (check.IsMandatoryBlocker)
                    {
                        status = CloseChecklistItemStatus.Blocked;
                        blockingCount++;
                        canHardClose = false;
                    }
                    else
                    {
                        status = CloseChecklistItemStatus.PendingManual;
                        warningCount++;
                    }
                }
                else if (hasVarianceOrExceptions)
                {
                    if (check.IsMandatoryBlocker)
                    {
                        status = CloseChecklistItemStatus.Blocked;
                        blockingCount++;
                        canHardClose = false;
                    }
                    else
                    {
                        status = CloseChecklistItemStatus.Warning;
                        warningCount++;
                    }
                }
                else
                {
                    status = CloseChecklistItemStatus.CompletedManual;
                }
            }
            else if (hasFailure)
            {
                if (check.IsMandatoryBlocker)
                {
                    status = CloseChecklistItemStatus.Blocked;
                    blockingCount++;
                    canHardClose = false;
                }
                else
                {
                    status = CloseChecklistItemStatus.Warning;
                    warningCount++;
                }
            }
            else
            {
                status = CloseChecklistItemStatus.Passed;
            }

            if (check.Category == CloseChecklistCategory.TrialBalance && roundedVariance != 0m)
            {
                canSoftClose = false;
                canHardClose = false;
                if (status != CloseChecklistItemStatus.Blocked)
                {
                    status = CloseChecklistItemStatus.Blocked;
                    blockingCount++;
                    if (warningCount > 0)
                    {
                        warningCount--;
                    }
                }
            }

            evaluatedItems.Add(new CloseChecklistEvaluatedItem(
                check.Category,
                check.Code.Trim(),
                check.Name.Trim(),
                check.IsMandatoryBlocker,
                roundedVariance,
                check.OpenExceptionCount,
                check.IsCompleted,
                status,
                check.Summary?.Trim() ?? string.Empty));
        }

        return new CloseChecklistEvaluationResult(
            canSoftClose,
            canHardClose,
            blockingCount,
            warningCount,
            evaluatedItems);
    }

    public static void ValidateYearEndCloseEligibility(
        IReadOnlyList<PeriodSequenceSnapshot> fiscalYearPeriods)
    {
        ArgumentNullException.ThrowIfNull(fiscalYearPeriods);

        if (fiscalYearPeriods.Count == 0)
        {
            throw new PeriodCloseDomainException(
                YearEndEligibilityErrorCode,
                "Fiscal year must contain accounting periods before year-end close.");
        }

        if (fiscalYearPeriods.Any(period => period.IsYearClosed))
        {
            throw new PeriodCloseDomainException(
                FiscalYearClosedErrorCode,
                "Fiscal year is already closed.");
        }

        if (fiscalYearPeriods.Any(period => period.HasActiveYearEndClose))
        {
            throw new PeriodCloseDomainException(
                ActiveYearEndCloseErrorCode,
                "Fiscal year already has an active year-end close.");
        }

        if (fiscalYearPeriods.Any(period => period.Status != AccountingPeriodStatus.Locked))
        {
            throw new PeriodCloseDomainException(
                YearEndEligibilityErrorCode,
                "All accounting periods in the fiscal year must be Locked before running year-end close.");
        }
    }

    public static YearEndClosingJournalPlan BuildYearEndClosingJournalPlan(
        IReadOnlyList<ProfitAndLossAccountBalance> pnlBalances,
        RetainedEarningsAccountSpec retainedEarningsAccount,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(pnlBalances);
        ArgumentNullException.ThrowIfNull(retainedEarningsAccount);

        ValidateRetainedEarningsAccount(retainedEarningsAccount);

        var orderedBalances = pnlBalances
            .OrderBy(balance => balance.AccountCode, StringComparer.Ordinal)
            .ThenBy(balance => balance.AccountId)
            .ToArray();

        var lines = new List<YearEndClosingLinePlan>();
        var totalDebitBalances = 0m;
        var totalCreditBalances = 0m;
        var lineNo = 1;

        foreach (var balance in orderedBalances)
        {
            ArgumentNullException.ThrowIfNull(balance);

            if (balance.AccountId < 1)
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    "Profit and loss account identifier must be positive.");
            }

            if (balance.AccountClass is not (AccountClass.Revenue or AccountClass.Expense))
            {
                throw new PeriodCloseDomainException(
                    InvalidAccountClassErrorCode,
                    $"Account '{balance.AccountCode}' has class '{balance.AccountClass}' and cannot be included in year-end P&L closing.");
            }

            if (balance.NetDebit < 0m || balance.NetCredit < 0m)
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    $"Account '{balance.AccountCode}' cannot have negative debit or credit totals.");
            }

            var roundedDebit = CurrencyRules.RoundMonetary(balance.NetDebit, baseCurrencyScale);
            var roundedCredit = CurrencyRules.RoundMonetary(balance.NetCredit, baseCurrencyScale);
            var net = CurrencyRules.RoundMonetary(roundedDebit - roundedCredit, baseCurrencyScale);

            if (net == 0m)
            {
                continue;
            }

            if (net > 0m)
            {
                totalDebitBalances += net;
                lines.Add(new YearEndClosingLinePlan(
                    LineNo: lineNo++,
                    AccountId: balance.AccountId,
                    AccountCode: balance.AccountCode.Trim(),
                    AccountName: balance.AccountName.Trim(),
                    Debit: 0m,
                    Credit: net,
                    Description: $"Year-end closing of {balance.AccountCode.Trim()}",
                    IsRetainedEarningsLine: false));
            }
            else
            {
                var creditBalanceMagnitude = Math.Abs(net);
                totalCreditBalances += creditBalanceMagnitude;
                lines.Add(new YearEndClosingLinePlan(
                    LineNo: lineNo++,
                    AccountId: balance.AccountId,
                    AccountCode: balance.AccountCode.Trim(),
                    AccountName: balance.AccountName.Trim(),
                    Debit: creditBalanceMagnitude,
                    Credit: 0m,
                    Description: $"Year-end closing of {balance.AccountCode.Trim()}",
                    IsRetainedEarningsLine: false));
            }
        }

        if (lines.Count == 0)
        {
            return new YearEndClosingJournalPlan(
                HasClosingJournal: false,
                NetIncome: 0m,
                TotalDebit: 0m,
                TotalCredit: 0m,
                RetainedEarningsAccountId: retainedEarningsAccount.AccountId,
                Lines: []);
        }

        var netIncome = CurrencyRules.RoundMonetary(
            totalCreditBalances - totalDebitBalances,
            baseCurrencyScale);

        if (netIncome > 0m)
        {
            lines.Add(new YearEndClosingLinePlan(
                LineNo: lineNo,
                AccountId: retainedEarningsAccount.AccountId,
                AccountCode: retainedEarningsAccount.AccountCode.Trim(),
                AccountName: retainedEarningsAccount.AccountName.Trim(),
                Debit: 0m,
                Credit: netIncome,
                Description: "Transfer net income to retained earnings",
                IsRetainedEarningsLine: true));
        }
        else if (netIncome < 0m)
        {
            lines.Add(new YearEndClosingLinePlan(
                LineNo: lineNo,
                AccountId: retainedEarningsAccount.AccountId,
                AccountCode: retainedEarningsAccount.AccountCode.Trim(),
                AccountName: retainedEarningsAccount.AccountName.Trim(),
                Debit: Math.Abs(netIncome),
                Credit: 0m,
                Description: "Transfer net loss to retained earnings",
                IsRetainedEarningsLine: true));
        }

        var totalDebit = CurrencyRules.RoundMonetary(lines.Sum(line => line.Debit), baseCurrencyScale);
        var totalCredit = CurrencyRules.RoundMonetary(lines.Sum(line => line.Credit), baseCurrencyScale);

        if (totalDebit != totalCredit || totalDebit <= 0m)
        {
            throw new PeriodCloseDomainException(
                UnbalancedClosingErrorCode,
                $"Year-end closing journal is unbalanced (Debit={totalDebit}, Credit={totalCredit}).");
        }

        return new YearEndClosingJournalPlan(
            HasClosingJournal: true,
            NetIncome: netIncome,
            TotalDebit: totalDebit,
            TotalCredit: totalCredit,
            RetainedEarningsAccountId: retainedEarningsAccount.AccountId,
            Lines: lines);
    }

    public static OpeningBalanceSnapshotPlan BuildOpeningBalanceSnapshot(
        long fiscalYearId,
        long nextFiscalYearId,
        IReadOnlyList<BalanceSheetAccountBalance> balanceSheetBalances,
        byte baseCurrencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(balanceSheetBalances);

        if (fiscalYearId < 1 || nextFiscalYearId < 1 || fiscalYearId == nextFiscalYearId)
        {
            throw new PeriodCloseDomainException(
                InvalidInputErrorCode,
                "FiscalYearId and NextFiscalYearId must be distinct positive identifiers.");
        }

        var orderedBalances = balanceSheetBalances
            .OrderBy(balance => balance.AccountCode, StringComparer.Ordinal)
            .ThenBy(balance => balance.AccountId)
            .ToArray();

        var lines = new List<OpeningBalanceSnapshotLine>();
        var totalDebit = 0m;
        var totalCredit = 0m;

        foreach (var balance in orderedBalances)
        {
            ArgumentNullException.ThrowIfNull(balance);

            if (balance.AccountId < 1)
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    "Balance sheet account identifier must be positive.");
            }

            if (balance.AccountClass is not (AccountClass.Asset or AccountClass.Liability or AccountClass.Equity))
            {
                throw new PeriodCloseDomainException(
                    InvalidAccountClassErrorCode,
                    $"Account '{balance.AccountCode}' has class '{balance.AccountClass}' and cannot be included in an opening balance sheet snapshot.");
            }

            if (balance.ClosingDebit < 0m || balance.ClosingCredit < 0m)
            {
                throw new PeriodCloseDomainException(
                    InvalidInputErrorCode,
                    $"Account '{balance.AccountCode}' cannot have negative closing debit or credit totals.");
            }

            var roundedDebit = CurrencyRules.RoundMonetary(balance.ClosingDebit, baseCurrencyScale);
            var roundedCredit = CurrencyRules.RoundMonetary(balance.ClosingCredit, baseCurrencyScale);
            var net = CurrencyRules.RoundMonetary(roundedDebit - roundedCredit, baseCurrencyScale);

            if (net == 0m)
            {
                continue;
            }

            if (net > 0m)
            {
                totalDebit += net;
                lines.Add(new OpeningBalanceSnapshotLine(
                    balance.AccountId,
                    balance.AccountCode.Trim(),
                    balance.AccountName.Trim(),
                    balance.AccountClass,
                    OpeningDebit: net,
                    OpeningCredit: 0m));
            }
            else
            {
                var creditAmount = Math.Abs(net);
                totalCredit += creditAmount;
                lines.Add(new OpeningBalanceSnapshotLine(
                    balance.AccountId,
                    balance.AccountCode.Trim(),
                    balance.AccountName.Trim(),
                    balance.AccountClass,
                    OpeningDebit: 0m,
                    OpeningCredit: creditAmount));
            }
        }

        totalDebit = CurrencyRules.RoundMonetary(totalDebit, baseCurrencyScale);
        totalCredit = CurrencyRules.RoundMonetary(totalCredit, baseCurrencyScale);

        if (totalDebit != totalCredit)
        {
            throw new PeriodCloseDomainException(
                UnbalancedClosingErrorCode,
                $"Opening balance snapshot is unbalanced (Debit={totalDebit}, Credit={totalCredit}).");
        }

        var contentHash = ComputeSnapshotSha256(
            fiscalYearId,
            nextFiscalYearId,
            lines,
            baseCurrencyScale);

        return new OpeningBalanceSnapshotPlan(
            FiscalYearId: fiscalYearId,
            NextFiscalYearId: nextFiscalYearId,
            TotalOpeningDebit: totalDebit,
            TotalOpeningCredit: totalCredit,
            AccountCount: lines.Count,
            ContentSha256: contentHash,
            Lines: lines);
    }

    private static PeriodSequenceSnapshot FindTargetPeriod(
        long targetPeriodId,
        IReadOnlyList<PeriodSequenceSnapshot> fiscalYearPeriods)
    {
        var matches = fiscalYearPeriods.Where(period => period.PeriodId == targetPeriodId).ToArray();
        if (matches.Length != 1)
        {
            throw new PeriodCloseDomainException(
                InvalidInputErrorCode,
                $"Target period '{targetPeriodId}' was not uniquely found in the fiscal year period set.");
        }

        return matches[0];
    }

    private static void ValidateRetainedEarningsAccount(RetainedEarningsAccountSpec account)
    {
        if (account.AccountId < 1 ||
            string.IsNullOrWhiteSpace(account.AccountCode) ||
            string.IsNullOrWhiteSpace(account.AccountName))
        {
            throw new PeriodCloseDomainException(
                InvalidRetainedEarningsAccountErrorCode,
                "Retained earnings account identity is required.");
        }

        if (account.AccountClass != AccountClass.Equity)
        {
            throw new PeriodCloseDomainException(
                InvalidRetainedEarningsAccountErrorCode,
                $"Retained earnings account '{account.AccountCode}' must have AccountClass.Equity.");
        }

        if (!account.IsPostable || !account.IsActive)
        {
            throw new PeriodCloseDomainException(
                InvalidRetainedEarningsAccountErrorCode,
                $"Retained earnings account '{account.AccountCode}' must be active and postable.");
        }
    }

    private static string ComputeSnapshotSha256(
        long fiscalYearId,
        long nextFiscalYearId,
        IReadOnlyList<OpeningBalanceSnapshotLine> lines,
        byte baseCurrencyScale)
    {
        var format = $"F{baseCurrencyScale}";
        var builder = new StringBuilder();
        builder.Append("FY:")
            .Append(fiscalYearId.ToString(CultureInfo.InvariantCulture))
            .Append("->NFY:")
            .Append(nextFiscalYearId.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

        foreach (var line in lines)
        {
            builder.Append(line.AccountId.ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.AccountCode)
                .Append('|')
                .Append(((byte)line.AccountClass).ToString(CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.OpeningDebit.ToString(format, CultureInfo.InvariantCulture))
                .Append('|')
                .Append(line.OpeningCredit.ToString(format, CultureInfo.InvariantCulture))
                .Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexString(hashBytes).ToLowerInvariant();
    }
}
