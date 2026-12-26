using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public enum ReconciliationMatchKind : byte
{
    OneToOne = 1,
    ManyToOne = 2
}

public enum ReconciliationCarryForwardKind : byte
{
    OutstandingDeposit = 1,
    UnpresentedCheque = 2
}

public sealed record ReconciliationStatementLine(
    Guid StatementLineId,
    DateOnly ValueDate,
    decimal SignedAmount,
    string? Reference,
    string Description,
    BankStatementLineStatus Status);

public sealed record ReconciliationBookLine(
    Guid BookLineId,
    DateOnly TransactionDate,
    decimal SignedAmount,
    string? Reference,
    string Description,
    bool IsMatched);

public sealed record BankReconciliationMatchOptions(
    int DateWindowDays = 3,
    int MaxBatchCombinationSize = 6,
    int MaxCandidatesPerStatementLine = 20);

public sealed record ReconciliationMatchSuggestion(
    Guid StatementLineId,
    IReadOnlyList<Guid> BookLineIds,
    ReconciliationMatchKind MatchKind,
    decimal MatchedAmount,
    int Score,
    string EvidenceReason);

public sealed record ReconciliationCarryForwardItem(
    Guid ItemId,
    ReconciliationCarryForwardKind Kind,
    DateOnly ItemDate,
    string Reference,
    string Description,
    decimal Amount);

public sealed record BankReconciliationProof(
    decimal OpeningBookBalance,
    decimal PeriodBookMovements,
    decimal AdjustedBookBalance,
    decimal StatementClosingBalance,
    decimal TotalOutstandingDeposits,
    decimal TotalUnpresentedCheques,
    decimal AdjustedBankBalance,
    decimal Difference,
    bool IsBalanced,
    IReadOnlyList<ReconciliationCarryForwardItem> CarryForwardItems);

public static class BankReconciliationEngine
{
    public const string DuplicateMatchErrorCode = "TREASURY_DUPLICATE_MATCH";
    public const string MatchAmountMismatchErrorCode = "TREASURY_MATCH_AMOUNT_MISMATCH";
    public const string InvalidMatchInputErrorCode = "TREASURY_INVALID_MATCH_INPUT";
    public const string UnbalancedProofErrorCode = "TREASURY_RECONCILIATION_UNBALANCED";
    public const string InvalidProofInputErrorCode = "TREASURY_INVALID_RECONCILIATION_PROOF";

    public static IReadOnlyList<ReconciliationMatchSuggestion> SuggestMatches(
        IReadOnlyList<ReconciliationStatementLine> statementLines,
        IReadOnlyList<ReconciliationBookLine> bookLines,
        BankReconciliationMatchOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(statementLines);
        ArgumentNullException.ThrowIfNull(bookLines);

        var effectiveOptions = options ?? new BankReconciliationMatchOptions();
        if (effectiveOptions.DateWindowDays < 0)
        {
            throw new TreasuryDomainException(
                InvalidMatchInputErrorCode,
                "Date window days must be non-negative.");
        }

        if (effectiveOptions.MaxBatchCombinationSize < 2)
        {
            throw new TreasuryDomainException(
                InvalidMatchInputErrorCode,
                "Maximum batch combination size must be at least 2.");
        }

        if (effectiveOptions.MaxCandidatesPerStatementLine < 1)
        {
            throw new TreasuryDomainException(
                InvalidMatchInputErrorCode,
                "Maximum candidates per statement line must be at least 1.");
        }

        var unmatchedStatements = statementLines
            .Where(line => line.Status == BankStatementLineStatus.Unmatched && line.SignedAmount != 0m)
            .OrderBy(line => line.ValueDate)
            .ThenBy(line => line.StatementLineId)
            .ToArray();

        var unmatchedBooks = bookLines
            .Where(line => !line.IsMatched && line.SignedAmount != 0m)
            .OrderBy(line => line.TransactionDate)
            .ThenBy(line => line.BookLineId)
            .ToArray();

        var suggestions = new List<ReconciliationMatchSuggestion>();

        foreach (var statementLine in unmatchedStatements)
        {
            var statementRef = NormalizeReference(statementLine.Reference);

            // 1:1 exact matches
            foreach (var bookLine in unmatchedBooks)
            {
                if (bookLine.SignedAmount != statementLine.SignedAmount)
                {
                    continue;
                }

                var dateDistance = Math.Abs(bookLine.TransactionDate.DayNumber - statementLine.ValueDate.DayNumber);
                if (dateDistance > effectiveOptions.DateWindowDays)
                {
                    continue;
                }

                var bookRef = NormalizeReference(bookLine.Reference);
                var refMatchLevel = EvaluateReferenceMatch(statementRef, bookRef);
                var score = 70 + ScoreReference(refMatchLevel, isManyToOne: false) + ScoreDateDistance(dateDistance);
                var reason = BuildOneToOneReason(refMatchLevel, dateDistance);

                suggestions.Add(new ReconciliationMatchSuggestion(
                    statementLine.StatementLineId,
                    [bookLine.BookLineId],
                    ReconciliationMatchKind.OneToOne,
                    statementLine.SignedAmount,
                    score,
                    reason));
            }

            // N:1 deterministic batch matches
            var targetSign = Math.Sign(statementLine.SignedAmount);
            var targetAbs = Math.Abs(statementLine.SignedAmount);

            var batchCandidates = unmatchedBooks
                .Where(book =>
                    Math.Sign(book.SignedAmount) == targetSign &&
                    Math.Abs(book.SignedAmount) < targetAbs &&
                    Math.Abs(book.TransactionDate.DayNumber - statementLine.ValueDate.DayNumber) <= effectiveOptions.DateWindowDays)
                .OrderByDescending(book => EvaluateReferenceMatch(statementRef, NormalizeReference(book.Reference)))
                .ThenBy(book => Math.Abs(book.TransactionDate.DayNumber - statementLine.ValueDate.DayNumber))
                .ThenBy(book => book.BookLineId)
                .Take(effectiveOptions.MaxCandidatesPerStatementLine)
                .ToArray();

            if (batchCandidates.Length >= 2)
            {
                var foundCombinations = new List<List<ReconciliationBookLine>>();
                var currentSelection = new List<ReconciliationBookLine>();

                FindBatchCombinations(
                    batchCandidates,
                    startIndex: 0,
                    remainingAmount: statementLine.SignedAmount,
                    maxSize: effectiveOptions.MaxBatchCombinationSize,
                    currentSelection,
                    foundCombinations);

                foreach (var combination in foundCombinations)
                {
                    var orderedIds = combination
                        .Select(item => item.BookLineId)
                        .OrderBy(id => id)
                        .ToArray();

                    var maxDateDistance = combination.Max(item =>
                        Math.Abs(item.TransactionDate.DayNumber - statementLine.ValueDate.DayNumber));

                    var exactRefCount = combination.Count(item =>
                        EvaluateReferenceMatch(statementRef, NormalizeReference(item.Reference)) == 2);
                    var partialRefCount = combination.Count(item =>
                        EvaluateReferenceMatch(statementRef, NormalizeReference(item.Reference)) == 1);

                    var batchRefScore = exactRefCount == combination.Count
                        ? 25
                        : (exactRefCount + partialRefCount) > 0 ? 10 : 0;

                    var score = 60 + batchRefScore + ScoreDateDistance(maxDateDistance);
                    var reason = BuildManyToOneReason(
                        combination.Count,
                        exactRefCount == combination.Count,
                        exactRefCount + partialRefCount > 0,
                        maxDateDistance);

                    suggestions.Add(new ReconciliationMatchSuggestion(
                        statementLine.StatementLineId,
                        orderedIds,
                        ReconciliationMatchKind.ManyToOne,
                        statementLine.SignedAmount,
                        score,
                        reason));
                }
            }
        }

        return suggestions
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.MatchKind)
            .ThenBy(s => s.BookLineIds.Count)
            .ThenBy(s => s.StatementLineId)
            .ThenBy(s => string.Join(',', s.BookLineIds), StringComparer.Ordinal)
            .ToArray();
    }

    public static IReadOnlyList<string> ValidateManualMatch(
        ReconciliationStatementLine statementLine,
        IReadOnlyList<ReconciliationBookLine> bookLines,
        IReadOnlySet<Guid>? alreadyMatchedStatementLineIds = null,
        IReadOnlySet<Guid>? alreadyMatchedBookLineIds = null)
    {
        ArgumentNullException.ThrowIfNull(statementLine);
        ArgumentNullException.ThrowIfNull(bookLines);

        var errors = new List<string>();

        if (statementLine.Status != BankStatementLineStatus.Unmatched ||
            (alreadyMatchedStatementLineIds?.Contains(statementLine.StatementLineId) ?? false))
        {
            errors.Add($"Statement line '{statementLine.StatementLineId}' is already matched or adjusted.");
        }

        if (bookLines.Count == 0)
        {
            errors.Add("At least one book line is required to create a reconciliation match.");
            return errors;
        }

        var seenBookIds = new HashSet<Guid>();
        var totalBookAmount = 0m;

        foreach (var bookLine in bookLines)
        {
            if (!seenBookIds.Add(bookLine.BookLineId))
            {
                errors.Add($"Book line '{bookLine.BookLineId}' is listed more than once in the match.");
            }

            if (bookLine.IsMatched || (alreadyMatchedBookLineIds?.Contains(bookLine.BookLineId) ?? false))
            {
                errors.Add($"Book line '{bookLine.BookLineId}' is already matched.");
            }

            totalBookAmount += bookLine.SignedAmount;
        }

        if (totalBookAmount != statementLine.SignedAmount)
        {
            errors.Add(
                $"Book line sum ({totalBookAmount}) does not equal statement line signed amount ({statementLine.SignedAmount}).");
        }

        return errors;
    }

    public static void EnsureValidManualMatch(
        ReconciliationStatementLine statementLine,
        IReadOnlyList<ReconciliationBookLine> bookLines,
        IReadOnlySet<Guid>? alreadyMatchedStatementLineIds = null,
        IReadOnlySet<Guid>? alreadyMatchedBookLineIds = null)
    {
        var errors = ValidateManualMatch(
            statementLine,
            bookLines,
            alreadyMatchedStatementLineIds,
            alreadyMatchedBookLineIds);

        if (errors.Count == 0)
        {
            return;
        }

        var isDuplicate = errors.Any(error =>
            error.Contains("already matched", StringComparison.OrdinalIgnoreCase) ||
            error.Contains("more than once", StringComparison.OrdinalIgnoreCase));

        var isMismatch = !isDuplicate && errors.Any(error =>
            error.Contains("does not equal", StringComparison.OrdinalIgnoreCase));

        var errorCode = isDuplicate
            ? DuplicateMatchErrorCode
            : isMismatch
                ? MatchAmountMismatchErrorCode
                : InvalidMatchInputErrorCode;

        throw new TreasuryDomainException(errorCode, string.Join(" ", errors));
    }

    public static BankReconciliationProof EvaluateProof(
        decimal openingBookBalance,
        decimal periodBookMovements,
        IReadOnlyList<ReconciliationCarryForwardItem> outstandingDeposits,
        IReadOnlyList<ReconciliationCarryForwardItem> unpresentedCheques,
        decimal statementClosingBalance,
        byte currencyScale = CurrencyRules.JordanBaseCurrencyScale)
    {
        ArgumentNullException.ThrowIfNull(outstandingDeposits);
        ArgumentNullException.ThrowIfNull(unpresentedCheques);

        if (currencyScale > CurrencyRules.MaximumCurrencyScale)
        {
            throw new TreasuryDomainException(
                InvalidProofInputErrorCode,
                $"Currency scale must be between 0 and {CurrencyRules.MaximumCurrencyScale}.");
        }

        var carryForward = new List<ReconciliationCarryForwardItem>(
            outstandingDeposits.Count + unpresentedCheques.Count);

        var totalOutstandingDeposits = 0m;
        foreach (var deposit in outstandingDeposits)
        {
            if (deposit.Kind != ReconciliationCarryForwardKind.OutstandingDeposit)
            {
                throw new TreasuryDomainException(
                    InvalidProofInputErrorCode,
                    $"Outstanding deposit item '{deposit.ItemId}' must have kind '{ReconciliationCarryForwardKind.OutstandingDeposit}'.");
            }

            if (deposit.Amount <= 0m || !CurrencyRules.HasScale(deposit.Amount, currencyScale))
            {
                throw new TreasuryDomainException(
                    InvalidProofInputErrorCode,
                    $"Outstanding deposit item '{deposit.ItemId}' must have a positive amount within {currencyScale} decimal places.");
            }

            totalOutstandingDeposits += deposit.Amount;
            carryForward.Add(deposit);
        }

        var totalUnpresentedCheques = 0m;
        foreach (var cheque in unpresentedCheques)
        {
            if (cheque.Kind != ReconciliationCarryForwardKind.UnpresentedCheque)
            {
                throw new TreasuryDomainException(
                    InvalidProofInputErrorCode,
                    $"Unpresented cheque item '{cheque.ItemId}' must have kind '{ReconciliationCarryForwardKind.UnpresentedCheque}'.");
            }

            if (cheque.Amount <= 0m || !CurrencyRules.HasScale(cheque.Amount, currencyScale))
            {
                throw new TreasuryDomainException(
                    InvalidProofInputErrorCode,
                    $"Unpresented cheque item '{cheque.ItemId}' must have a positive amount within {currencyScale} decimal places.");
            }

            totalUnpresentedCheques += cheque.Amount;
            carryForward.Add(cheque);
        }

        var adjustedBookBalance = CurrencyRules.RoundMonetary(
            openingBookBalance + periodBookMovements,
            currencyScale);

        var adjustedBankBalance = CurrencyRules.RoundMonetary(
            statementClosingBalance + totalOutstandingDeposits - totalUnpresentedCheques,
            currencyScale);

        var difference = CurrencyRules.RoundMonetary(
            adjustedBookBalance - adjustedBankBalance,
            currencyScale);

        var orderedCarryForward = carryForward
            .OrderBy(item => item.ItemDate)
            .ThenBy(item => item.Kind)
            .ThenBy(item => item.ItemId)
            .ToArray();

        return new BankReconciliationProof(
            openingBookBalance,
            periodBookMovements,
            adjustedBookBalance,
            statementClosingBalance,
            totalOutstandingDeposits,
            totalUnpresentedCheques,
            adjustedBankBalance,
            difference,
            difference == 0m,
            orderedCarryForward);
    }

    public static void EnsureBalancedProof(BankReconciliationProof proof)
    {
        ArgumentNullException.ThrowIfNull(proof);

        if (!proof.IsBalanced)
        {
            throw new TreasuryDomainException(
                UnbalancedProofErrorCode,
                $"Bank reconciliation is not balanced. Adjusted book balance ({proof.AdjustedBookBalance}) differs from adjusted bank balance ({proof.AdjustedBankBalance}) by {proof.Difference}.");
        }
    }

    private static void FindBatchCombinations(
        ReconciliationBookLine[] candidates,
        int startIndex,
        decimal remainingAmount,
        int maxSize,
        List<ReconciliationBookLine> currentSelection,
        List<List<ReconciliationBookLine>> results)
    {
        if (remainingAmount == 0m && currentSelection.Count >= 2)
        {
            results.Add([.. currentSelection]);
            return;
        }

        if (currentSelection.Count >= maxSize || startIndex >= candidates.Length)
        {
            return;
        }

        var remainingSign = Math.Sign(remainingAmount);

        for (var i = startIndex; i < candidates.Length; i++)
        {
            var candidate = candidates[i];
            var nextRemaining = remainingAmount - candidate.SignedAmount;

            // Prune overshoot when all candidates share the same sign as the target
            if (nextRemaining != 0m && Math.Sign(nextRemaining) != remainingSign)
            {
                continue;
            }

            currentSelection.Add(candidate);
            FindBatchCombinations(
                candidates,
                i + 1,
                nextRemaining,
                maxSize,
                currentSelection,
                results);
            currentSelection.RemoveAt(currentSelection.Count - 1);
        }
    }

    private static string NormalizeReference(string? reference)
    {
        if (string.IsNullOrWhiteSpace(reference))
        {
            return string.Empty;
        }

        return reference.Trim().ToUpperInvariant();
    }

    private static int EvaluateReferenceMatch(string statementRef, string bookRef)
    {
        if (string.IsNullOrEmpty(statementRef) || string.IsNullOrEmpty(bookRef))
        {
            return 0;
        }

        if (string.Equals(statementRef, bookRef, StringComparison.Ordinal))
        {
            return 2;
        }

        if (statementRef.Contains(bookRef, StringComparison.Ordinal) ||
            bookRef.Contains(statementRef, StringComparison.Ordinal))
        {
            return 1;
        }

        return 0;
    }

    private static int ScoreReference(int refMatchLevel, bool isManyToOne) =>
        refMatchLevel switch
        {
            2 => isManyToOne ? 25 : 20,
            1 => 10,
            _ => 0
        };

    private static int ScoreDateDistance(int dateDistance) =>
        dateDistance switch
        {
            0 => 10,
            1 => 7,
            2 => 4,
            _ => 1
        };

    private static string BuildOneToOneReason(int refMatchLevel, int dateDistance)
    {
        var refText = refMatchLevel switch
        {
            2 => "with exact reference match",
            1 => "with partial reference match",
            _ => "by amount and date window"
        };

        var dateText = dateDistance == 0
            ? "on the same date"
            : $"within {dateDistance}-day date window";

        return $"Exact 1:1 amount match {refText} {dateText}.";
    }

    private static string BuildManyToOneReason(
        int lineCount,
        bool allExactRef,
        bool anyRefMatch,
        int maxDateDistance)
    {
        var refText = allExactRef
            ? "with matching batch reference"
            : anyRefMatch
                ? "with partial reference match"
                : "by exact sum and date window";

        var dateText = maxDateDistance == 0
            ? "on the same date"
            : $"within {maxDateDistance}-day date window";

        return $"Deterministic N:1 batch match ({lineCount} book lines) {refText} {dateText}.";
    }
}
