namespace LedgerFlow.Domain.Vouchers;

public enum VoucherType : byte
{
    Receipt = 1,
    Payment = 2
}

public enum VoucherStatus : byte
{
    Draft = 0,
    Posted = 1,
    Reversed = 2
}

public enum PaymentMethod : byte
{
    Cash = 1,
    BankTransfer = 2,
    Cheque = 3,
    Other = 4
}

public sealed record VoucherLineDefinition(
    int LineNo,
    long AccountId,
    long? PartyId,
    decimal Amount,
    string? Description,
    string? ReferenceNo);

public sealed record ReceiptVoucherDraftDefinition(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineDefinition> Lines);

public static class ReceiptVoucherRules
{
    public static IReadOnlyList<string> Validate(ReceiptVoucherDraftDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();

        if (definition.VoucherDate == default)
        {
            errors.Add("VoucherDate is required.");
        }

        if (definition.PostingDate == default)
        {
            errors.Add("PostingDate is required.");
        }

        if (definition.CashBankAccountId <= 0)
        {
            errors.Add("CashBankAccountId is required.");
        }

        if (!Enum.IsDefined(definition.PaymentMethod))
        {
            errors.Add("PaymentMethod is invalid.");
        }

        ValidateRequired(definition.Description, 1000, "Description", errors);
        ValidateOptional(definition.CounterpartyName, 200, "CounterpartyName", errors);
        ValidateOptional(definition.ReferenceNo, 100, "ReferenceNo", errors);

        if (definition.Lines.Count == 0)
        {
            errors.Add("At least one receipt allocation line is required.");
            return errors;
        }

        var seenLineNumbers = new HashSet<int>();
        foreach (var line in definition.Lines)
        {
            if (line.LineNo <= 0)
            {
                errors.Add("Voucher line numbers must be positive.");
            }
            else if (!seenLineNumbers.Add(line.LineNo))
            {
                errors.Add($"Voucher line number {line.LineNo} is duplicated.");
            }

            if (line.AccountId <= 0)
            {
                errors.Add($"Voucher line {line.LineNo} must reference an Account.");
            }

            if (line.Amount <= 0)
            {
                errors.Add($"Voucher line {line.LineNo} amount must be greater than zero.");
            }
            else if (!HasJodBusinessPrecision(line.Amount))
            {
                errors.Add($"Voucher line {line.LineNo} amount must not exceed three decimal places.");
            }

            ValidateOptional(line.Description, 500, $"Voucher line {line.LineNo} Description", errors);
            ValidateOptional(line.ReferenceNo, 100, $"Voucher line {line.LineNo} ReferenceNo", errors);
        }

        var total = CalculateAmount(definition.Lines);
        if (total <= 0)
        {
            errors.Add("Receipt amount must be greater than zero.");
        }
        else if (!HasJodBusinessPrecision(total))
        {
            errors.Add("Receipt amount must not exceed three decimal places.");
        }

        return errors;
    }

    public static decimal CalculateAmount(IReadOnlyList<VoucherLineDefinition> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Sum(line => line.Amount);
    }

    public static bool HasJodBusinessPrecision(decimal value) =>
        decimal.Round(value, 3, MidpointRounding.ToEven) == value;

    private static void ValidateRequired(
        string? value,
        int maxLength,
        string field,
        List<string> errors)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > maxLength)
        {
            errors.Add($"{field} is required and must not exceed {maxLength} characters.");
        }
    }

    private static void ValidateOptional(
        string? value,
        int maxLength,
        string field,
        List<string> errors)
    {
        if (value is { } text && text.Trim().Length > maxLength)
        {
            errors.Add($"{field} must not exceed {maxLength} characters.");
        }
    }
}


public sealed record PaymentVoucherDraftDefinition(
    DateOnly VoucherDate,
    DateOnly PostingDate,
    long CashBankAccountId,
    long? PrimaryPartyId,
    string? CounterpartyName,
    string? ReferenceNo,
    PaymentMethod PaymentMethod,
    string Description,
    IReadOnlyList<VoucherLineDefinition> Lines);

public static class PaymentVoucherRules
{
    public static IReadOnlyList<string> Validate(PaymentVoucherDraftDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentNullException.ThrowIfNull(definition.Lines);

        var errors = new List<string>();

        if (definition.VoucherDate == default)
        {
            errors.Add("VoucherDate is required.");
        }

        if (definition.PostingDate == default)
        {
            errors.Add("PostingDate is required.");
        }

        if (definition.CashBankAccountId <= 0)
        {
            errors.Add("CashBankAccountId is required.");
        }

        if (!Enum.IsDefined(definition.PaymentMethod))
        {
            errors.Add("PaymentMethod is invalid.");
        }

        ValidateRequired(definition.Description, 1000, "Description", errors);
        ValidateOptional(definition.CounterpartyName, 200, "CounterpartyName", errors);
        ValidateOptional(definition.ReferenceNo, 100, "ReferenceNo", errors);

        if (definition.Lines.Count == 0)
        {
            errors.Add("At least one payment allocation line is required.");
            return errors;
        }

        var seenLineNumbers = new HashSet<int>();
        foreach (var line in definition.Lines)
        {
            if (line.LineNo <= 0)
            {
                errors.Add("Voucher line numbers must be positive.");
            }
            else if (!seenLineNumbers.Add(line.LineNo))
            {
                errors.Add($"Voucher line number {line.LineNo} is duplicated.");
            }

            if (line.AccountId <= 0)
            {
                errors.Add($"Voucher line {line.LineNo} must reference an Account.");
            }

            if (line.Amount <= 0)
            {
                errors.Add($"Voucher line {line.LineNo} amount must be greater than zero.");
            }
            else if (!HasJodBusinessPrecision(line.Amount))
            {
                errors.Add($"Voucher line {line.LineNo} amount must not exceed three decimal places.");
            }

            ValidateOptional(line.Description, 500, $"Voucher line {line.LineNo} Description", errors);
            ValidateOptional(line.ReferenceNo, 100, $"Voucher line {line.LineNo} ReferenceNo", errors);
        }

        var total = CalculateAmount(definition.Lines);
        if (total <= 0)
        {
            errors.Add("Payment amount must be greater than zero.");
        }
        else if (!HasJodBusinessPrecision(total))
        {
            errors.Add("Payment amount must not exceed three decimal places.");
        }

        return errors;
    }

    public static decimal CalculateAmount(IReadOnlyList<VoucherLineDefinition> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);
        return lines.Sum(line => line.Amount);
    }

    public static bool HasJodBusinessPrecision(decimal value) =>
        decimal.Round(value, 3, MidpointRounding.ToEven) == value;

    private static void ValidateRequired(
        string? value,
        int maxLength,
        string field,
        List<string> errors)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > maxLength)
        {
            errors.Add($"{field} is required and must not exceed {maxLength} characters.");
        }
    }

    private static void ValidateOptional(
        string? value,
        int maxLength,
        string field,
        List<string> errors)
    {
        if (value is { } text && text.Trim().Length > maxLength)
        {
            errors.Add($"{field} must not exceed {maxLength} characters.");
        }
    }
}
