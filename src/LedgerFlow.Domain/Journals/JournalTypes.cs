using LedgerFlow.Domain.Dimensions;

namespace LedgerFlow.Domain.Journals;

public enum JournalType : byte
{
    General = 1,
    Receipt = 2,
    Payment = 3,
    OpeningBalance = 4,
    Reversal = 5,
    FxRevaluation = 6,
    TaxDocument = 7,
    TreasuryTransfer = 8,
    TreasuryAdjustment = 9,
    ChequeClearing = 10,
    InventoryReceipt = 11,
    InventoryIssue = 12,
    InventoryTransfer = 13,
    InventoryAdjustment = 14,
    FixedAssetCapitalization = 15,
    FixedAssetDepreciation = 16,
    FixedAssetDisposal = 17,
    FixedAssetAdjustment = 18,
    YearEndClose = 19,
    PayrollRun = 20
}

public enum JournalStatus : byte
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

public sealed record JournalLineDefinition(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Debit,
    decimal Credit,
    string? Description,
    string? ReferenceNo,
    DimensionAssignment? Dimensions = null);

public sealed record JournalDraftDefinition(
    JournalType JournalType,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<JournalLineDefinition> Lines);

public sealed record JournalTotals(decimal Debit, decimal Credit)
{
    public bool IsBalanced => Debit == Credit;
}

public static class JournalRules
{
    public const int CurrencyScale = 3;

    public static IReadOnlyList<string> ValidateDraft(JournalDraftDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();

        if (!Enum.IsDefined(definition.JournalType))
        {
            errors.Add("JournalType is invalid.");
        }

        if (definition.ReferenceNo?.Trim().Length > 100)
        {
            errors.Add("ReferenceNo must not exceed 100 characters.");
        }

        if (definition.Description.Trim().Length > 1000)
        {
            errors.Add("Description must not exceed 1000 characters.");
        }

        var duplicateLineNumbers = definition.Lines
            .GroupBy(line => line.LineNo)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .OrderBy(lineNo => lineNo)
            .ToArray();

        if (duplicateLineNumbers.Length > 0)
        {
            errors.Add("Journal line numbers must be unique.");
        }

        foreach (var line in definition.Lines)
        {
            ValidateLine(line, errors);
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateForPosting(JournalDraftDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);

        var errors = ValidateDraft(definition).ToList();

        if (definition.Lines.Count < 2)
        {
            errors.Add("A posted Journal Entry must contain at least two lines.");
        }

        var totals = CalculateTotals(definition.Lines);
        if (!totals.IsBalanced)
        {
            errors.Add("Journal Entry is unbalanced.");
        }

        return errors;
    }

    public static JournalTotals CalculateTotals(IReadOnlyList<JournalLineDefinition> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var debit = lines.Sum(line => line.Debit);
        var credit = lines.Sum(line => line.Credit);
        return new JournalTotals(debit, credit);
    }

    private static void ValidateLine(
        JournalLineDefinition line,
        List<string> errors)
    {
        if (line.LineNo < 1)
        {
            errors.Add("Journal line number must be greater than zero.");
        }

        if (line.AccountId < 1)
        {
            errors.Add($"Journal line {line.LineNo} must reference a valid Account.");
        }

        if (line.PartyId is < 1)
        {
            errors.Add($"Journal line {line.LineNo} PartyId must be greater than zero when provided.");
        }

        if (line.Debit < 0 || line.Credit < 0)
        {
            errors.Add($"Journal line {line.LineNo} cannot contain a negative debit or credit.");
        }

        var debitPositive = line.Debit > 0;
        var creditPositive = line.Credit > 0;
        if (debitPositive == creditPositive)
        {
            errors.Add($"Journal line {line.LineNo} must contain exactly one positive debit or credit side.");
        }

        if (!HasCurrencyScale(line.Debit) || !HasCurrencyScale(line.Credit))
        {
            errors.Add($"Journal line {line.LineNo} amounts must not exceed {CurrencyScale} decimal places.");
        }

        if (line.Description?.Trim().Length > 500)
        {
            errors.Add($"Journal line {line.LineNo} Description must not exceed 500 characters.");
        }

        if (line.ReferenceNo?.Trim().Length > 100)
        {
            errors.Add($"Journal line {line.LineNo} ReferenceNo must not exceed 100 characters.");
        }
    }

    private static bool HasCurrencyScale(decimal value) =>
        value == decimal.Round(value, CurrencyScale, MidpointRounding.ToEven);
}
