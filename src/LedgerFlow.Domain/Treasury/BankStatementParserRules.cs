using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Treasury;

public sealed record BankStatementColumnProfile(
    string DateColumn,
    string DescriptionColumn,
    string? ReferenceColumn,
    string DebitColumn,
    string CreditColumn,
    string? BalanceColumn,
    string? DateFormat = null);

public sealed record BankStatementImportRequest(
    Guid TreasuryAccountId,
    string CurrencyCode,
    byte CurrencyScale,
    DateOnly StatementStartDate,
    DateOnly StatementEndDate,
    decimal OpeningBalance,
    decimal ClosingBalance,
    BankStatementColumnProfile Profile,
    IReadOnlyList<IReadOnlyList<string>> RawRows,
    DateOnly? LastFinalizedStatementEndDate = null,
    IReadOnlyCollection<string>? ExistingFingerprints = null);

public sealed record ParsedBankStatementLine(
    int LineNumber,
    DateOnly ValueDate,
    string Description,
    string? Reference,
    decimal DebitAmount,
    decimal CreditAmount,
    decimal? RunningBalance)
{
    public decimal SignedAmount => CreditAmount - DebitAmount;
}

public sealed record ParsedBankStatement(
    Guid TreasuryAccountId,
    string CurrencyCode,
    DateOnly StatementStartDate,
    DateOnly StatementEndDate,
    decimal OpeningBalance,
    decimal TotalDebits,
    decimal TotalCredits,
    decimal ClosingBalance,
    string FingerprintSha256,
    IReadOnlyList<ParsedBankStatementLine> Lines);

public sealed record BankStatementParseEvaluation(
    ParsedBankStatement? Statement,
    string? ErrorCode,
    IReadOnlyList<string> Errors)
{
    public bool IsValid => Statement is not null && Errors.Count == 0;
}

public static class BankStatementParserRules
{
    public const string InvalidProfileErrorCode = "TREASURY_STATEMENT_INVALID_PROFILE";
    public const string InvalidStatementDataErrorCode = "TREASURY_STATEMENT_INVALID_DATA";
    public const string StaleStatementPeriodErrorCode = "TREASURY_STALE_STATEMENT_PERIOD";
    public const string ArithmeticMismatchErrorCode = "TREASURY_STATEMENT_ARITHMETIC_MISMATCH";
    public const string DuplicateStatementErrorCode = "TREASURY_DUPLICATE_STATEMENT";

    private static readonly string[] DefaultDateFormats =
    [
        "yyyy-MM-dd",
        "yyyy/MM/dd",
        "dd/MM/yyyy",
        "dd-MM-yyyy",
        "MM/dd/yyyy"
    ];

    public static BankStatementParseEvaluation ParseAndValidate(BankStatementImportRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Profile);
        ArgumentNullException.ThrowIfNull(request.RawRows);

        var errors = new List<string>();
        string? primaryErrorCode = null;

        if (request.TreasuryAccountId == Guid.Empty)
        {
            errors.Add("Treasury account ID is required.");
            primaryErrorCode ??= InvalidStatementDataErrorCode;
        }

        var currencyErrors = CurrencyRules.Validate(
            new CurrencyDefinition(request.CurrencyCode, request.CurrencyScale));
        if (currencyErrors.Count > 0)
        {
            errors.AddRange(currencyErrors);
            primaryErrorCode ??= InvalidStatementDataErrorCode;
        }

        if (request.StatementStartDate == default || request.StatementEndDate == default)
        {
            errors.Add("Statement start and end dates are required.");
            primaryErrorCode ??= InvalidStatementDataErrorCode;
        }
        else if (request.StatementStartDate > request.StatementEndDate)
        {
            errors.Add("Statement start date must be on or before statement end date.");
            primaryErrorCode ??= InvalidStatementDataErrorCode;
        }
        else if (request.LastFinalizedStatementEndDate.HasValue &&
                 request.StatementStartDate <= request.LastFinalizedStatementEndDate.Value)
        {
            errors.Add(
                $"Statement start date {request.StatementStartDate:yyyy-MM-dd} overlaps or precedes the last finalized statement end date {request.LastFinalizedStatementEndDate.Value:yyyy-MM-dd}.");
            primaryErrorCode ??= StaleStatementPeriodErrorCode;
        }

        if (currencyErrors.Count == 0)
        {
            if (!CurrencyRules.HasScale(request.OpeningBalance, request.CurrencyScale))
            {
                errors.Add($"Opening balance must not exceed {request.CurrencyScale} decimal places.");
                primaryErrorCode ??= InvalidStatementDataErrorCode;
            }

            if (!CurrencyRules.HasScale(request.ClosingBalance, request.CurrencyScale))
            {
                errors.Add($"Closing balance must not exceed {request.CurrencyScale} decimal places.");
                primaryErrorCode ??= InvalidStatementDataErrorCode;
            }
        }

        var profileErrors = ValidateProfile(request.Profile);
        if (profileErrors.Count > 0)
        {
            errors.AddRange(profileErrors);
            primaryErrorCode ??= InvalidProfileErrorCode;
        }

        if (request.RawRows.Count == 0)
        {
            errors.Add("Bank statement must include a header row.");
            primaryErrorCode ??= InvalidStatementDataErrorCode;
        }

        if (errors.Count > 0)
        {
            return new BankStatementParseEvaluation(null, primaryErrorCode, errors);
        }

        var headerRow = request.RawRows[0];
        var columnMap = BuildHeaderIndexMap(headerRow);

        if (!TryResolveRequiredColumn(columnMap, request.Profile.DateColumn, "Date", out var dateIndex, errors) |
            !TryResolveRequiredColumn(columnMap, request.Profile.DescriptionColumn, "Description", out var descriptionIndex, errors) |
            !TryResolveRequiredColumn(columnMap, request.Profile.DebitColumn, "Debit", out var debitIndex, errors) |
            !TryResolveRequiredColumn(columnMap, request.Profile.CreditColumn, "Credit", out var creditIndex, errors))
        {
            return new BankStatementParseEvaluation(null, InvalidProfileErrorCode, errors);
        }

        if (!TryResolveOptionalColumn(columnMap, request.Profile.ReferenceColumn, "Reference", out var referenceIndex, errors) |
            !TryResolveOptionalColumn(columnMap, request.Profile.BalanceColumn, "Balance", out var balanceIndex, errors))
        {
            return new BankStatementParseEvaluation(null, InvalidProfileErrorCode, errors);
        }

        var parsedLines = new List<ParsedBankStatementLine>(Math.Max(0, request.RawRows.Count - 1));
        var totalDebits = 0m;
        var totalCredits = 0m;

        for (var rowIndex = 1; rowIndex < request.RawRows.Count; rowIndex++)
        {
            var row = request.RawRows[rowIndex];
            if (row is null || row.All(string.IsNullOrWhiteSpace))
            {
                continue;
            }

            var lineNumber = parsedLines.Count + 1;
            var rawDate = GetCell(row, dateIndex);
            var rawDescription = GetCell(row, descriptionIndex);
            var rawReference = referenceIndex >= 0 ? GetCell(row, referenceIndex) : null;
            var rawDebit = GetCell(row, debitIndex);
            var rawCredit = GetCell(row, creditIndex);
            var rawBalance = balanceIndex >= 0 ? GetCell(row, balanceIndex) : null;

            if (!TryParseDate(rawDate, request.Profile.DateFormat, out var valueDate))
            {
                errors.Add($"Row {rowIndex + 1}: invalid statement line date '{rawDate}'.");
                continue;
            }

            if (valueDate < request.StatementStartDate || valueDate > request.StatementEndDate)
            {
                errors.Add(
                    $"Row {rowIndex + 1}: value date {valueDate:yyyy-MM-dd} falls outside statement period {request.StatementStartDate:yyyy-MM-dd} to {request.StatementEndDate:yyyy-MM-dd}.");
                continue;
            }

            var description = NormalizeText(rawDescription);
            if (string.IsNullOrEmpty(description))
            {
                errors.Add($"Row {rowIndex + 1}: description is required.");
                continue;
            }

            if (!TryParseOptionalAmount(rawDebit, out var debitAmount))
            {
                errors.Add($"Row {rowIndex + 1}: invalid debit amount '{rawDebit}'.");
                continue;
            }

            if (!TryParseOptionalAmount(rawCredit, out var creditAmount))
            {
                errors.Add($"Row {rowIndex + 1}: invalid credit amount '{rawCredit}'.");
                continue;
            }

            if (debitAmount < 0m || creditAmount < 0m)
            {
                errors.Add($"Row {rowIndex + 1}: debit and credit amounts must be non-negative.");
                continue;
            }

            if (debitAmount > 0m && creditAmount > 0m)
            {
                errors.Add($"Row {rowIndex + 1}: a statement line cannot have both debit and credit amounts.");
                continue;
            }

            if (debitAmount == 0m && creditAmount == 0m)
            {
                errors.Add($"Row {rowIndex + 1}: a statement line must have either a positive debit or credit amount.");
                continue;
            }

            if (!CurrencyRules.HasScale(debitAmount, request.CurrencyScale) ||
                !CurrencyRules.HasScale(creditAmount, request.CurrencyScale))
            {
                errors.Add($"Row {rowIndex + 1}: amount exceeds {request.CurrencyScale} decimal places.");
                continue;
            }

            decimal? runningBalance = null;
            if (!string.IsNullOrWhiteSpace(rawBalance))
            {
                if (!TryParseDecimal(rawBalance, out var parsedBalance))
                {
                    errors.Add($"Row {rowIndex + 1}: invalid running balance '{rawBalance}'.");
                    continue;
                }

                if (!CurrencyRules.HasScale(parsedBalance, request.CurrencyScale))
                {
                    errors.Add($"Row {rowIndex + 1}: running balance exceeds {request.CurrencyScale} decimal places.");
                    continue;
                }

                runningBalance = parsedBalance;
            }

            var normalizedReference = NormalizeText(rawReference);
            totalDebits += debitAmount;
            totalCredits += creditAmount;

            parsedLines.Add(new ParsedBankStatementLine(
                lineNumber,
                valueDate,
                description,
                string.IsNullOrEmpty(normalizedReference) ? null : normalizedReference,
                debitAmount,
                creditAmount,
                runningBalance));
        }

        if (errors.Count > 0)
        {
            return new BankStatementParseEvaluation(null, InvalidStatementDataErrorCode, errors);
        }

        var expectedClosingBalance = CurrencyRules.RoundMonetary(
            request.OpeningBalance + totalCredits - totalDebits,
            request.CurrencyScale);

        if (expectedClosingBalance != request.ClosingBalance)
        {
            errors.Add(
                $"Statement arithmetic mismatch: OpeningBalance ({request.OpeningBalance}) + TotalCredits ({totalCredits}) - TotalDebits ({totalDebits}) = {expectedClosingBalance}, expected ClosingBalance ({request.ClosingBalance}).");
            return new BankStatementParseEvaluation(null, ArithmeticMismatchErrorCode, errors);
        }

        var fingerprint = ComputeCanonicalFingerprint(
            request.TreasuryAccountId,
            request.CurrencyCode,
            request.CurrencyScale,
            request.StatementStartDate,
            request.StatementEndDate,
            request.OpeningBalance,
            request.ClosingBalance,
            parsedLines);

        if (request.ExistingFingerprints is not null &&
            IsDuplicateFingerprint(fingerprint, request.ExistingFingerprints))
        {
            errors.Add($"Duplicate bank statement detected with fingerprint '{fingerprint}'.");
            return new BankStatementParseEvaluation(null, DuplicateStatementErrorCode, errors);
        }

        var statement = new ParsedBankStatement(
            request.TreasuryAccountId,
            request.CurrencyCode,
            request.StatementStartDate,
            request.StatementEndDate,
            request.OpeningBalance,
            totalDebits,
            totalCredits,
            request.ClosingBalance,
            fingerprint,
            parsedLines);

        return new BankStatementParseEvaluation(statement, null, []);
    }

    public static ParsedBankStatement EnsureValidStatement(BankStatementImportRequest request)
    {
        var evaluation = ParseAndValidate(request);
        if (!evaluation.IsValid || evaluation.Statement is null)
        {
            throw new TreasuryDomainException(
                evaluation.ErrorCode ?? InvalidStatementDataErrorCode,
                string.Join(" ", evaluation.Errors));
        }

        return evaluation.Statement;
    }

    public static string ComputeCanonicalFingerprint(
        Guid treasuryAccountId,
        string currencyCode,
        byte currencyScale,
        DateOnly statementStartDate,
        DateOnly statementEndDate,
        decimal openingBalance,
        decimal closingBalance,
        IReadOnlyList<ParsedBankStatementLine> lines)
    {
        ArgumentNullException.ThrowIfNull(lines);

        var format = $"F{currencyScale}";
        var builder = new StringBuilder();
        builder.Append(treasuryAccountId.ToString("D")).Append('|')
            .Append(currencyCode.Trim().ToUpperInvariant()).Append('|')
            .Append(statementStartDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(statementEndDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(openingBalance.ToString(format, CultureInfo.InvariantCulture)).Append('|')
            .Append(closingBalance.ToString(format, CultureInfo.InvariantCulture)).Append('\n');

        foreach (var line in lines)
        {
            builder.Append(line.LineNumber.ToString(CultureInfo.InvariantCulture)).Append('|')
                .Append(line.ValueDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
                .Append(line.Description).Append('|')
                .Append(line.Reference ?? string.Empty).Append('|')
                .Append(line.DebitAmount.ToString(format, CultureInfo.InvariantCulture)).Append('|')
                .Append(line.CreditAmount.ToString(format, CultureInfo.InvariantCulture)).Append('|')
                .Append(line.RunningBalance.HasValue
                    ? line.RunningBalance.Value.ToString(format, CultureInfo.InvariantCulture)
                    : string.Empty)
                .Append('\n');
        }

        var hashBytes = SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString()));
        return Convert.ToHexStringLower(hashBytes);
    }

    public static bool IsDuplicateFingerprint(
        string fingerprint,
        IEnumerable<string> existingFingerprints)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fingerprint);
        ArgumentNullException.ThrowIfNull(existingFingerprints);

        var normalized = fingerprint.Trim();
        return existingFingerprints.Any(existing =>
            string.Equals(existing?.Trim(), normalized, StringComparison.OrdinalIgnoreCase));
    }

    private static List<string> ValidateProfile(BankStatementColumnProfile profile)
    {
        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(profile.DateColumn))
        {
            errors.Add("Statement column profile requires DateColumn.");
        }

        if (string.IsNullOrWhiteSpace(profile.DescriptionColumn))
        {
            errors.Add("Statement column profile requires DescriptionColumn.");
        }

        if (string.IsNullOrWhiteSpace(profile.DebitColumn))
        {
            errors.Add("Statement column profile requires DebitColumn.");
        }

        if (string.IsNullOrWhiteSpace(profile.CreditColumn))
        {
            errors.Add("Statement column profile requires CreditColumn.");
        }

        return errors;
    }

    private static Dictionary<string, int> BuildHeaderIndexMap(IReadOnlyList<string> headerRow)
    {
        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < headerRow.Count; i++)
        {
            var header = headerRow[i]?.Trim();
            if (!string.IsNullOrEmpty(header) && !map.ContainsKey(header))
            {
                map[header] = i;
            }
        }

        return map;
    }

    private static bool TryResolveRequiredColumn(
        Dictionary<string, int> columnMap,
        string columnName,
        string label,
        out int index,
        List<string> errors)
    {
        if (columnMap.TryGetValue(columnName.Trim(), out index))
        {
            return true;
        }

        errors.Add($"Required {label} column '{columnName}' was not found in statement header.");
        index = -1;
        return false;
    }

    private static bool TryResolveOptionalColumn(
        Dictionary<string, int> columnMap,
        string? columnName,
        string label,
        out int index,
        List<string> errors)
    {
        if (string.IsNullOrWhiteSpace(columnName))
        {
            index = -1;
            return true;
        }

        if (columnMap.TryGetValue(columnName.Trim(), out index))
        {
            return true;
        }

        errors.Add($"Configured {label} column '{columnName}' was not found in statement header.");
        index = -1;
        return false;
    }

    private static string GetCell(IReadOnlyList<string> row, int index) =>
        index >= 0 && index < row.Count ? row[index] ?? string.Empty : string.Empty;

    private static bool TryParseDate(string rawValue, string? configuredFormat, out DateOnly date)
    {
        var trimmed = rawValue.Trim();
        if (string.IsNullOrEmpty(trimmed))
        {
            date = default;
            return false;
        }

        if (!string.IsNullOrWhiteSpace(configuredFormat))
        {
            return DateOnly.TryParseExact(
                trimmed,
                configuredFormat.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out date);
        }

        return DateOnly.TryParseExact(
            trimmed,
            DefaultDateFormats,
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out date);
    }

    private static bool TryParseOptionalAmount(string rawValue, out decimal amount)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            amount = 0m;
            return true;
        }

        return TryParseDecimal(rawValue, out amount);
    }

    private static bool TryParseDecimal(string rawValue, out decimal value) =>
        decimal.TryParse(
            rawValue.Trim(),
            NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowThousands,
            CultureInfo.InvariantCulture,
            out value);

    private static string NormalizeText(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return string.Empty;
        }

        var parts = value.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', parts);
    }
}
