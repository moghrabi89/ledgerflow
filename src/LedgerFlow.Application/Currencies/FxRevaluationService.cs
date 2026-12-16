using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Application.Currencies;

public static class FxRevaluationIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string PeriodLocked = "PERIOD_LOCKED";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
    public const string RunKeyReuseMismatch = "FX_REVALUATION_RUN_KEY_REUSE_MISMATCH";
    public const string ActiveRevaluationExists = "FX_ACTIVE_REVALUATION_EXISTS";
    public const string SourceExposureInvalid = "FX_SOURCE_EXPOSURE_INVALID";
}

public enum FxRevaluationOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    PeriodLocked = 3,
    LifecycleConflict = 4,
    ConcurrencyConflict = 5,
    CommandConflict = 6,
    RunConflict = 7
}

public sealed record FxRevaluationIssue(
    string Code,
    string Message,
    long? SourceJournalLineCurrencyFactId = null);

public sealed record FxRevaluationActor(
    long CompanyId,
    long UserId,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record FxRevaluationExposureCommand(
    long JournalLineCurrencyFactId,
    FxExposureKind Kind,
    CurrencyAmount OpenTransactionAmount,
    CurrencyAmount BaseCarryingAmount);

public sealed record PostFxRevaluationCommand(
    Guid CommandId,
    string RunKey,
    DateOnly RevaluationDate,
    DateOnly PostingDate,
    ExchangeRateQuote Quote,
    long? ExchangeRateRecordId,
    long UnrealizedGainAccountId,
    long UnrealizedLossAccountId,
    IReadOnlyList<FxRevaluationExposureCommand> Exposures);

public sealed record ReverseFxRevaluationCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record FxRevaluationPostOutcomeSnapshot(
    long RunId,
    string RunKey,
    FxRevaluationRunStatus Status,
    long? JournalEntryId,
    string? JournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    long CompletedByUserId,
    DateTime CompletedAtUtc,
    byte[] RowVersion);

public sealed record FxRevaluationReversalOutcomeSnapshot(
    long RunId,
    string RunKey,
    FxRevaluationRunStatus Status,
    long OriginalJournalEntryId,
    long ReversalJournalEntryId,
    string ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    string Reason,
    long ReversedByUserId,
    DateTime ReversedAtUtc,
    byte[] RowVersion);

public sealed record FxRevaluationResult<T>(
    FxRevaluationOperationStatus Status,
    T? Value,
    IReadOnlyList<FxRevaluationIssue> Issues);

public interface IFxRevaluationStore
{
    Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
        FxRevaluationActor actor,
        PostFxRevaluationCommand command,
        CancellationToken cancellationToken);

    Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
        FxRevaluationActor actor,
        long runId,
        ReverseFxRevaluationCommand command,
        CancellationToken cancellationToken);
}

public sealed class FxRevaluationService(IFxRevaluationStore store)
{
    public async Task<FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>> PostAsync(
        FxRevaluationActor actor,
        PostFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Quote);
        ArgumentNullException.ThrowIfNull(command.Exposures);

        var issues = ValidatePost(command);
        if (issues.Count > 0)
        {
            return new FxRevaluationResult<FxRevaluationPostOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.PostAsync(actor, command, cancellationToken);
    }

    public async Task<FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseAsync(
        FxRevaluationActor actor,
        long runId,
        ReverseFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.ExpectedRowVersion);

        var issues = new List<FxRevaluationIssue>();
        if (runId <= 0)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation run identity must be greater than zero."));
        }

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation reversal CommandId is required."));
        }

        if (command.PostingDate == default)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation reversal posting date is required."));
        }

        if (command.ExpectedRowVersion.Length != 8)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation reversal requires an 8-byte SQL Server rowversion token."));
        }

        var reason = command.Reason?.Trim();
        if (string.IsNullOrEmpty(reason) || reason.Length > 500)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation reversal reason is required and must not exceed 500 characters."));
        }

        if (issues.Count > 0)
        {
            return new FxRevaluationResult<FxRevaluationReversalOutcomeSnapshot>(
                FxRevaluationOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.ReverseAsync(actor, runId, command, cancellationToken);
    }

    private static List<FxRevaluationIssue> ValidatePost(PostFxRevaluationCommand command)
    {
        var issues = new List<FxRevaluationIssue>();

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation CommandId is required."));
        }

        var runKey = command.RunKey?.Trim();
        if (string.IsNullOrEmpty(runKey) || runKey.Length > 100)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation RunKey is required and must not exceed 100 characters."));
        }

        if (command.RevaluationDate == default || command.PostingDate == default)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation and posting dates are required."));
        }
        else if (command.RevaluationDate != command.PostingDate)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "Period-end FX revaluation must post on its revaluation date."));
        }

        if (command.UnrealizedGainAccountId <= 0 ||
            command.UnrealizedLossAccountId <= 0 ||
            command.UnrealizedGainAccountId == command.UnrealizedLossAccountId)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "Distinct unrealized FX gain and loss posting accounts are required."));
        }

        if (command.ExchangeRateRecordId is <= 0)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "ExchangeRateRecordId must be greater than zero when supplied."));
        }

        if (command.Exposures.Count == 0)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "At least one open FX exposure is required."));
        }

        foreach (var error in CurrencyRules.Validate(command.Quote))
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                error));
        }

        if (command.Quote.EffectiveDate > command.RevaluationDate)
        {
            issues.Add(new FxRevaluationIssue(
                FxRevaluationIssueCodes.ValidationFailed,
                "FX revaluation cannot use an exchange rate effective after the revaluation date."));
        }

        return issues;
    }
}

public static class FxRevaluationCommandHash
{
    public static byte[] ForPost(PostFxRevaluationCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Exposures);

        var material = new StringBuilder()
            .Append("LedgerFlow|FinancialCommand|v1|PostFxRevaluation|FxRevaluationRun|")
            .Append(command.RunKey.Trim()).Append('|')
            .Append(command.RevaluationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(command.PostingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(command.Quote.TransactionCurrencyCode).Append('|')
            .Append(command.Quote.BaseCurrencyCode).Append('|')
            .Append(Decimal(command.Quote.Rate)).Append('|')
            .Append(command.Quote.EffectiveDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).Append('|')
            .Append(Encode(command.Quote.Source.Trim())).Append('|')
            .Append(Encode(command.Quote.SourceReference?.Trim())).Append('|')
            .Append(command.ExchangeRateRecordId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
            .Append(command.UnrealizedGainAccountId.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(command.UnrealizedLossAccountId.ToString(CultureInfo.InvariantCulture));

        foreach (var exposure in command.Exposures.OrderBy(item => item.JournalLineCurrencyFactId))
        {
            material
                .Append('|')
                .Append(exposure.JournalLineCurrencyFactId.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(((byte)exposure.Kind).ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(exposure.OpenTransactionAmount.CurrencyCode).Append(':')
                .Append(Decimal(exposure.OpenTransactionAmount.Amount)).Append(':')
                .Append(exposure.BaseCarryingAmount.CurrencyCode).Append(':')
                .Append(Decimal(exposure.BaseCarryingAmount.Amount));
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString()));
    }

    public static byte[] ForReversal(
        long runId,
        byte[] rowVersion,
        DateOnly postingDate,
        string reason)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(runId, 1);
        ArgumentNullException.ThrowIfNull(rowVersion);
        if (rowVersion.Length != 8)
        {
            throw new ArgumentException(
                "FX revaluation reversal requires an 8-byte SQL Server rowversion token.",
                nameof(rowVersion));
        }

        var normalizedReason = reason.Trim();
        var material = string.Concat(
            "LedgerFlow|FinancialCommand|v1|ReverseFxRevaluation|FxRevaluationRun|",
            runId.ToString(CultureInfo.InvariantCulture),
            "|",
            Convert.ToHexString(rowVersion),
            "|",
            postingDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            "|",
            Encode(normalizedReason));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material));
    }

    private static string Decimal(decimal value) =>
        value.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string Encode(string? value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
}
