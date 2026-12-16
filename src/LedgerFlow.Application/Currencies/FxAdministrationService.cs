using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Application.Currencies;

public sealed record FxAdministrationActor(
    long CompanyId,
    long UserId,
    IReadOnlySet<string> Permissions,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public enum FxAdministrationStatus
{
    Success = 0,
    Forbidden = 1,
    NotFound = 2,
    ValidationFailed = 3,
    Conflict = 4,
    ConcurrencyConflict = 5,
    PeriodLocked = 6,
    CommandConflict = 7,
    LifecycleConflict = 8
}

public sealed record FxAdministrationIssue(string Code, string Message);

public sealed record FxAdministrationResult<T>(
    FxAdministrationStatus Status,
    T? Value,
    IReadOnlyList<FxAdministrationIssue> Issues);

public sealed record CurrencyAdministrationSnapshot(
    string Code,
    byte Scale,
    bool IsActive,
    byte[] RowVersion);

public sealed record ExchangeRateAdministrationSnapshot(
    long Id,
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly EffectiveDate,
    string Source,
    string? SourceReference,
    DateTime CreatedAtUtc,
    byte[] RowVersion);

public sealed record FxRevaluationLineSnapshot(
    long SourceJournalLineCurrencyFactId,
    FxExposureKind ExposureKind,
    decimal OpenTransactionAmount,
    decimal PriorBaseCarryingAmount,
    decimal RevaluedBaseAmount,
    decimal SignedGainLossAmount,
    bool IsActiveEffect);

public sealed record FxRevaluationRunAdministrationSnapshot(
    long Id,
    string RunKey,
    DateOnly RevaluationDate,
    DateOnly PostingDate,
    string TransactionCurrencyCode,
    string BaseCurrencyCode,
    decimal Rate,
    DateOnly RateEffectiveDate,
    string RateSource,
    string? RateSourceReference,
    long? ExchangeRateRecordId,
    long UnrealizedGainAccountId,
    long UnrealizedLossAccountId,
    FxRevaluationRunStatus Status,
    long? JournalEntryId,
    string? JournalNo,
    long? ReversalJournalEntryId,
    string? ReversalJournalNo,
    long CreatedByUserId,
    DateTime CreatedAtUtc,
    long? ReversedByUserId,
    DateTime? ReversedAtUtc,
    byte[] RowVersion,
    IReadOnlyList<FxRevaluationLineSnapshot> Lines);

public sealed record FxRevaluationPage(
    IReadOnlyList<FxRevaluationRunAdministrationSnapshot> Items,
    long? NextBeforeId);

public sealed record CreateCurrencyAdministrationCommand(string Code, byte Scale);

public sealed record SetCurrencyStateAdministrationCommand(
    string Code,
    bool IsActive,
    byte[] ExpectedRowVersion);

public sealed record RecordExchangeRateAdministrationCommand(
    ExchangeRateQuote Quote);

public interface IFxAdministrationStore
{
    Task<IReadOnlyList<CurrencyAdministrationSnapshot>> ListCurrenciesAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> CreateCurrencyAsync(
        FxAdministrationActor actor,
        CurrencyDefinition currency,
        CancellationToken cancellationToken);

    Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> SetCurrencyStateAsync(
        FxAdministrationActor actor,
        SetCurrencyStateAdministrationCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<ExchangeRateAdministrationSnapshot>> ListExchangeRatesAsync(
        long companyId,
        string? transactionCurrencyCode,
        DateOnly? effectiveFrom,
        DateOnly? effectiveTo,
        int limit,
        CancellationToken cancellationToken);

    Task<FxAdministrationResult<ExchangeRateAdministrationSnapshot>> RecordExchangeRateAsync(
        FxAdministrationActor actor,
        ExchangeRateQuote quote,
        CancellationToken cancellationToken);

    Task<FxRevaluationPage> ListRevaluationRunsAsync(
        long companyId,
        long? beforeId,
        int pageSize,
        CancellationToken cancellationToken);

    Task<FxRevaluationRunAdministrationSnapshot?> GetRevaluationRunAsync(
        long companyId,
        long runId,
        CancellationToken cancellationToken);
}

public sealed class FxAdministrationService(
    IFxAdministrationStore store,
    FxRevaluationService revaluationService)
{
    public async Task<FxAdministrationResult<IReadOnlyList<CurrencyAdministrationSnapshot>>> ListCurrenciesAsync(
        FxAdministrationActor actor,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.CurrenciesView))
        {
            return Forbidden<IReadOnlyList<CurrencyAdministrationSnapshot>>();
        }

        return Success<IReadOnlyList<CurrencyAdministrationSnapshot>>(
            await store.ListCurrenciesAsync(actor.CompanyId, cancellationToken));
    }

    public async Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> CreateCurrencyAsync(
        FxAdministrationActor actor,
        CreateCurrencyAdministrationCommand command,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.CurrenciesManage))
        {
            return Forbidden<CurrencyAdministrationSnapshot>();
        }

        var currency = new CurrencyDefinition(
            (command.Code ?? string.Empty).Trim().ToUpperInvariant(),
            command.Scale);
        var errors = CurrencyRules.Validate(currency);
        if (errors.Count > 0)
        {
            return Validation<CurrencyAdministrationSnapshot>(errors);
        }

        return await store.CreateCurrencyAsync(actor, currency, cancellationToken);
    }

    public async Task<FxAdministrationResult<CurrencyAdministrationSnapshot>> SetCurrencyStateAsync(
        FxAdministrationActor actor,
        SetCurrencyStateAdministrationCommand command,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.CurrenciesManage))
        {
            return Forbidden<CurrencyAdministrationSnapshot>();
        }

        var code = (command.Code ?? string.Empty).Trim().ToUpperInvariant();
        var errors = new List<string>();
        if (!CurrencyRules.IsCanonicalCurrencyCode(code))
        {
            errors.Add("Currency code must contain exactly three uppercase ASCII letters.");
        }

        if (command.ExpectedRowVersion is not { Length: 8 })
        {
            errors.Add("Currency state change requires an 8-byte SQL Server rowversion token.");
        }

        if (code == CurrencyRules.JordanBaseCurrencyCode && !command.IsActive)
        {
            errors.Add("The JOD base currency cannot be deactivated.");
        }

        if (errors.Count > 0)
        {
            return Validation<CurrencyAdministrationSnapshot>(errors);
        }

        return await store.SetCurrencyStateAsync(
            actor,
            command with { Code = code },
            cancellationToken);
    }

    public async Task<FxAdministrationResult<IReadOnlyList<ExchangeRateAdministrationSnapshot>>> ListExchangeRatesAsync(
        FxAdministrationActor actor,
        string? transactionCurrencyCode,
        DateOnly? effectiveFrom,
        DateOnly? effectiveTo,
        int limit,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.CurrenciesView))
        {
            return Forbidden<IReadOnlyList<ExchangeRateAdministrationSnapshot>>();
        }

        var errors = new List<string>();
        var code = string.IsNullOrWhiteSpace(transactionCurrencyCode)
            ? null
            : transactionCurrencyCode.Trim().ToUpperInvariant();
        if (code is not null && !CurrencyRules.IsCanonicalCurrencyCode(code))
        {
            errors.Add("Transaction currency filter must be a canonical three-letter code.");
        }

        if (effectiveFrom is not null && effectiveTo is not null && effectiveTo < effectiveFrom)
        {
            errors.Add("EffectiveTo cannot precede EffectiveFrom.");
        }

        if (limit is < 1 or > 500)
        {
            errors.Add("Limit must be between 1 and 500.");
        }

        if (errors.Count > 0)
        {
            return Validation<IReadOnlyList<ExchangeRateAdministrationSnapshot>>(errors);
        }

        return Success<IReadOnlyList<ExchangeRateAdministrationSnapshot>>(
            await store.ListExchangeRatesAsync(
                actor.CompanyId,
                code,
                effectiveFrom,
                effectiveTo,
                limit,
                cancellationToken));
    }

    public async Task<FxAdministrationResult<ExchangeRateAdministrationSnapshot>> RecordExchangeRateAsync(
        FxAdministrationActor actor,
        RecordExchangeRateAdministrationCommand command,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.CurrenciesManage))
        {
            return Forbidden<ExchangeRateAdministrationSnapshot>();
        }

        var quote = command.Quote with
        {
            TransactionCurrencyCode = (command.Quote.TransactionCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
            BaseCurrencyCode = (command.Quote.BaseCurrencyCode ?? string.Empty).Trim().ToUpperInvariant(),
            Source = (command.Quote.Source ?? string.Empty).Trim(),
            SourceReference = NormalizeOptional(command.Quote.SourceReference)
        };
        var errors = CurrencyRules.Validate(quote);
        if (errors.Count > 0)
        {
            return Validation<ExchangeRateAdministrationSnapshot>(errors);
        }

        return await store.RecordExchangeRateAsync(actor, quote, cancellationToken);
    }

    public async Task<FxAdministrationResult<FxRevaluationPage>> ListRevaluationRunsAsync(
        FxAdministrationActor actor,
        long? beforeId,
        int pageSize,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.FxRevaluationView))
        {
            return Forbidden<FxRevaluationPage>();
        }

        if (beforeId is <= 0 || pageSize is < 1 or > 200)
        {
            return Validation<FxRevaluationPage>(
                ["BeforeId must be positive when supplied and PageSize must be between 1 and 200."]);
        }

        return Success(
            await store.ListRevaluationRunsAsync(
                actor.CompanyId,
                beforeId,
                pageSize,
                cancellationToken));
    }

    public async Task<FxAdministrationResult<FxRevaluationRunAdministrationSnapshot>> GetRevaluationRunAsync(
        FxAdministrationActor actor,
        long runId,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.FxRevaluationView))
        {
            return Forbidden<FxRevaluationRunAdministrationSnapshot>();
        }

        if (runId <= 0)
        {
            return Validation<FxRevaluationRunAdministrationSnapshot>(
                ["FX revaluation run identity must be greater than zero."]);
        }

        var run = await store.GetRevaluationRunAsync(
            actor.CompanyId,
            runId,
            cancellationToken);
        return run is null
            ? new FxAdministrationResult<FxRevaluationRunAdministrationSnapshot>(
                FxAdministrationStatus.NotFound,
                null,
                [new FxAdministrationIssue("RESOURCE_NOT_FOUND", "FX revaluation run was not found.")])
            : Success(run);
    }

    public async Task<FxAdministrationResult<FxRevaluationPostOutcomeSnapshot>> PostRevaluationAsync(
        FxAdministrationActor actor,
        PostFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.FxRevaluationPost))
        {
            return Forbidden<FxRevaluationPostOutcomeSnapshot>();
        }

        var result = await revaluationService.PostAsync(
            new FxRevaluationActor(
                actor.CompanyId,
                actor.UserId,
                actor.CorrelationId,
                actor.OccurredAtUtc),
            command,
            cancellationToken);
        return FromRevaluation(result);
    }

    public async Task<FxAdministrationResult<FxRevaluationReversalOutcomeSnapshot>> ReverseRevaluationAsync(
        FxAdministrationActor actor,
        long runId,
        ReverseFxRevaluationCommand command,
        CancellationToken cancellationToken)
    {
        if (!actor.Permissions.Contains(PermissionKeys.FxRevaluationReverse))
        {
            return Forbidden<FxRevaluationReversalOutcomeSnapshot>();
        }

        var result = await revaluationService.ReverseAsync(
            new FxRevaluationActor(
                actor.CompanyId,
                actor.UserId,
                actor.CorrelationId,
                actor.OccurredAtUtc),
            runId,
            command,
            cancellationToken);
        return FromRevaluation(result);
    }

    private static FxAdministrationResult<T> FromRevaluation<T>(FxRevaluationResult<T> result) =>
        new(
            result.Status switch
            {
                FxRevaluationOperationStatus.Success => FxAdministrationStatus.Success,
                FxRevaluationOperationStatus.NotFound => FxAdministrationStatus.NotFound,
                FxRevaluationOperationStatus.ValidationFailed => FxAdministrationStatus.ValidationFailed,
                FxRevaluationOperationStatus.PeriodLocked => FxAdministrationStatus.PeriodLocked,
                FxRevaluationOperationStatus.LifecycleConflict => FxAdministrationStatus.LifecycleConflict,
                FxRevaluationOperationStatus.ConcurrencyConflict => FxAdministrationStatus.ConcurrencyConflict,
                FxRevaluationOperationStatus.CommandConflict => FxAdministrationStatus.CommandConflict,
                FxRevaluationOperationStatus.RunConflict => FxAdministrationStatus.Conflict,
                _ => throw new InvalidOperationException("Unknown FX revaluation operation status.")
            },
            result.Value,
            result.Issues.Select(issue => new FxAdministrationIssue(issue.Code, issue.Message)).ToArray());

    private static FxAdministrationResult<T> Forbidden<T>() =>
        new(
            FxAdministrationStatus.Forbidden,
            default,
            [new FxAdministrationIssue("PERMISSION_DENIED", "The actor is not permitted to perform this FX operation.")]);

    private static FxAdministrationResult<T> Validation<T>(IReadOnlyList<string> errors) =>
        new(
            FxAdministrationStatus.ValidationFailed,
            default,
            errors.Select(error => new FxAdministrationIssue("VALIDATION_FAILED", error)).ToArray());

    private static FxAdministrationResult<T> Success<T>(T value) =>
        new(FxAdministrationStatus.Success, value, []);

    private static string? NormalizeOptional(string? value)
    {
        var normalized = value?.Trim();
        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}
