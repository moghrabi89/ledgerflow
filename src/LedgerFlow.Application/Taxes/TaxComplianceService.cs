using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Taxes;

public static class TaxComplianceIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string TaxPeriodOverlap = "TAX_PERIOD_OVERLAP";
    public const string TaxPeriodTransitionInvalid = "TAX_PERIOD_TRANSITION_INVALID";
    public const string TaxReconciliationUnbalanced = "TAX_RECONCILIATION_UNBALANCED";
}

public enum TaxComplianceOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    LifecycleConflict = 3,
    ConcurrencyConflict = 4
}

public sealed record TaxComplianceIssue(
    string Code,
    string Message);

public sealed record TaxComplianceResult<T>(
    TaxComplianceOperationStatus Status,
    T? Value,
    IReadOnlyList<TaxComplianceIssue> Issues);

public sealed record CreateTaxPeriodCommand(
    DateOnly StartDate,
    DateOnly EndDate);

public sealed record ChangeTaxPeriodStatusCommand(
    TaxPeriodStatus TargetStatus,
    byte[] ExpectedRowVersion,
    string Reason);

public sealed record SetTaxActivationCommand(
    bool IsActive,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    DateOnly ReviewValidUntil,
    byte[]? ExpectedRowVersion,
    string Reason);

public sealed record TaxPeriodSnapshot(
    long Id,
    DateOnly StartDate,
    DateOnly EndDate,
    TaxPeriodStatus Status,
    long? StatusChangedByUserId,
    DateTime? StatusChangedAtUtc,
    string? StatusReason,
    byte[] RowVersion);

public sealed record TaxActivationSnapshot(
    bool IsActive,
    string AuthorityReference,
    DateOnly AuthorityVerifiedOn,
    string ProfessionalReviewReference,
    DateOnly ReviewValidUntil,
    long UpdatedByUserId,
    DateTime UpdatedAtUtc,
    byte[] RowVersion);

public sealed record TaxReconciliationAccount(
    long AccountId,
    string AccountCode,
    decimal ExpectedNetDebit,
    decimal LedgerNetDebit,
    decimal Difference,
    bool IsBalanced);

public sealed record TaxReconciliationReport(
    DateOnly FromDate,
    DateOnly ToDate,
    bool IsBalanced,
    IReadOnlyList<TaxReconciliationAccount> Accounts);

public interface ITaxComplianceStore
{
    Task<TaxComplianceResult<TaxPeriodSnapshot>> CreatePeriodAsync(
        TaxDocumentActor actor,
        CreateTaxPeriodCommand command,
        CancellationToken cancellationToken);

    Task<TaxComplianceResult<TaxPeriodSnapshot>> ChangePeriodStatusAsync(
        TaxDocumentActor actor,
        long taxPeriodId,
        ChangeTaxPeriodStatusCommand command,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<TaxPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<TaxComplianceResult<TaxActivationSnapshot>> SetActivationAsync(
        TaxDocumentActor actor,
        SetTaxActivationCommand command,
        CancellationToken cancellationToken);

    Task<TaxActivationSnapshot?> GetActivationAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<TaxSubledgerSummary> GetSubledgerAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);

    Task<TaxReconciliationReport> GetReconciliationAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken);
}

public sealed class TaxComplianceService(ITaxComplianceStore store)
{
    public const int MaximumReasonLength = 500;

    public async Task<TaxComplianceResult<TaxPeriodSnapshot>> CreatePeriodAsync(
        TaxDocumentActor actor,
        CreateTaxPeriodCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var errors = TaxPeriodRules.ValidateNew(command.StartDate, command.EndDate, []);
        if (errors.Count > 0)
        {
            return Invalid<TaxPeriodSnapshot>(errors);
        }

        return await store.CreatePeriodAsync(actor, command, cancellationToken);
    }

    public async Task<TaxComplianceResult<TaxPeriodSnapshot>> ChangePeriodStatusAsync(
        TaxDocumentActor actor,
        long taxPeriodId,
        ChangeTaxPeriodStatusCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var errors = new List<string>();
        if (taxPeriodId <= 0)
        {
            errors.Add("The tax period identity must be greater than zero.");
        }

        if (!Enum.IsDefined(command.TargetStatus))
        {
            errors.Add("The target tax period status must be a supported value.");
        }

        if (command.ExpectedRowVersion is null || command.ExpectedRowVersion.Length != 8)
        {
            errors.Add("The expected tax period rowversion is required.");
        }

        AddReasonErrors(command.Reason, errors);
        if (errors.Count > 0)
        {
            return Invalid<TaxPeriodSnapshot>(errors);
        }

        return await store.ChangePeriodStatusAsync(actor, taxPeriodId, command, cancellationToken);
    }

    public Task<IReadOnlyList<TaxPeriodSnapshot>> ListPeriodsAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        store.ListPeriodsAsync(companyId, cancellationToken);

    public async Task<TaxComplianceResult<TaxActivationSnapshot>> SetActivationAsync(
        TaxDocumentActor actor,
        SetTaxActivationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var errors = TaxActivationRules
            .Validate(ToDefinition(command))
            .ToList();
        if (command.ExpectedRowVersion is { Length: not 8 })
        {
            errors.Add("The expected tax activation rowversion must be an 8-byte value when supplied.");
        }

        AddReasonErrors(command.Reason, errors);
        if (errors.Count > 0)
        {
            return Invalid<TaxActivationSnapshot>(errors);
        }

        return await store.SetActivationAsync(actor, command, cancellationToken);
    }

    public Task<TaxActivationSnapshot?> GetActivationAsync(
        long companyId,
        CancellationToken cancellationToken) =>
        store.GetActivationAsync(companyId, cancellationToken);

    public async Task<TaxComplianceResult<TaxSubledgerSummary>> GetSubledgerAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var errors = ValidateSubledgerRange(fromDate, toDate);
        if (errors.Count > 0)
        {
            return Invalid<TaxSubledgerSummary>(errors);
        }

        var summary = await store.GetSubledgerAsync(companyId, fromDate, toDate, cancellationToken);
        return new TaxComplianceResult<TaxSubledgerSummary>(
            TaxComplianceOperationStatus.Success,
            summary,
            []);
    }

    public async Task<TaxComplianceResult<TaxReconciliationReport>> GetReconciliationAsync(
        long companyId,
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken)
    {
        var errors = ValidateSubledgerRange(fromDate, toDate);
        if (errors.Count > 0)
        {
            return Invalid<TaxReconciliationReport>(errors);
        }

        var report = await store.GetReconciliationAsync(companyId, fromDate, toDate, cancellationToken);
        return new TaxComplianceResult<TaxReconciliationReport>(
            TaxComplianceOperationStatus.Success,
            report,
            []);
    }

    public static IReadOnlyList<string> ValidateSubledgerRange(DateOnly fromDate, DateOnly toDate)
    {
        var errors = new List<string>();
        if (fromDate == default || toDate == default)
        {
            errors.Add("The tax subledger range start and end dates are required.");
        }
        else if (toDate < fromDate)
        {
            errors.Add("The tax subledger range end must not precede its start.");
        }
        else if (toDate.DayNumber - fromDate.DayNumber + 1 > TaxSubledger.MaximumRangeDays)
        {
            errors.Add($"The tax subledger range must not exceed {TaxSubledger.MaximumRangeDays} days.");
        }

        return errors;
    }

    public static TaxActivationDefinition ToDefinition(SetTaxActivationCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return new TaxActivationDefinition(
            command.IsActive,
            command.AuthorityReference?.Trim() ?? string.Empty,
            command.AuthorityVerifiedOn,
            command.ProfessionalReviewReference?.Trim() ?? string.Empty,
            command.ReviewValidUntil);
    }

    private static void AddReasonErrors(string? reason, List<string> errors)
    {
        var normalized = reason?.Trim();
        if (string.IsNullOrEmpty(normalized) || normalized.Length > MaximumReasonLength)
        {
            errors.Add($"A change reason is required and must not exceed {MaximumReasonLength} characters.");
        }
    }

    private static TaxComplianceResult<T> Invalid<T>(IEnumerable<string> errors) =>
        new(
            TaxComplianceOperationStatus.ValidationFailed,
            default,
            errors
                .Select(error => new TaxComplianceIssue(TaxComplianceIssueCodes.ValidationFailed, error))
                .ToArray());
}
