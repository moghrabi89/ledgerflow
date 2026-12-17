using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Taxes;

public static class TaxDocumentIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string PeriodLocked = "PERIOD_LOCKED";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string TaxConfigurationInvalid = "TAX_CONFIGURATION_INVALID";
    public const string AccountInvalid = "TAX_DOCUMENT_ACCOUNT_INVALID";
    public const string DimensionRequired = "TAX_DOCUMENT_DIMENSION_REQUIRED";
    public const string TaxActivationRequired = "TAX_ACTIVATION_REQUIRED";
    public const string TaxPeriodNotOpen = "TAX_PERIOD_NOT_OPEN";
    public const string ReversalReasonRequired = "REVERSAL_REASON_REQUIRED";
    public const string ReversalSourceInvalid = "TAX_DOCUMENT_REVERSAL_SOURCE_INVALID";
    public const string OwnedBySupplierDocument = "TAX_DOCUMENT_OWNED_BY_SUPPLIER_DOCUMENT";
    public const string OwnedByCustomerDocument = "TAX_DOCUMENT_OWNED_BY_CUSTOMER_DOCUMENT";
}

public enum TaxDocumentOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    PeriodLocked = 3,
    CommandConflict = 4,
    LifecycleConflict = 5
}

public sealed record TaxDocumentIssue(
    string Code,
    string Message,
    int? LineNo = null);

public sealed record TaxDocumentActor(
    long CompanyId,
    long UserId,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record TaxDocumentLineCommand(
    int LineNo,
    long AccountId,
    long TaxCodeId,
    decimal Amount,
    string? Description);

public sealed record PostTaxDocumentCommand(
    Guid CommandId,
    TaxFlowDirection Direction,
    TaxAdjustmentKind AdjustmentKind,
    TaxPricingBasis PricingBasis,
    DateOnly DocumentDate,
    DateOnly PostingDate,
    DateOnly TaxPointDate,
    DateOnly? OriginalTaxPointDate,
    long CounterpartyAccountId,
    long? CounterpartyPartyId,
    string? ReferenceNo,
    string Description,
    IReadOnlyList<TaxDocumentLineCommand> Lines);

public sealed record TaxDocumentPostOutcomeSnapshot(
    long JournalEntryId,
    string JournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    decimal NetAmount,
    decimal TaxAmount,
    decimal GrossAmount,
    int TaxFactCount,
    long PostedByUserId,
    DateTime PostedAtUtc);

public sealed record ReverseTaxDocumentCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason);

public sealed record TaxDocumentReversalOutcomeSnapshot(
    long OriginalJournalEntryId,
    string OriginalJournalNo,
    long ReversalJournalEntryId,
    string ReversalJournalNo,
    DateOnly PostingDate,
    decimal TotalDebit,
    decimal TotalCredit,
    int TaxFactCount,
    string Reason,
    long ReversedByUserId,
    DateTime ReversedAtUtc);

public sealed record TaxDocumentResult<T>(
    TaxDocumentOperationStatus Status,
    T? Value,
    IReadOnlyList<TaxDocumentIssue> Issues);

public interface ITaxDocumentStore
{
    Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        TaxDocumentActor actor,
        PostTaxDocumentCommand command,
        CancellationToken cancellationToken);

    Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        TaxDocumentActor actor,
        long journalEntryId,
        ReverseTaxDocumentCommand command,
        CancellationToken cancellationToken);
}

public sealed class TaxDocumentService(ITaxDocumentStore store)
{
    public const int MaximumReferenceLength = 100;
    public const int MaximumDescriptionLength = 1000;
    public const int MaximumReversalReasonLength = 500;

    public async Task<TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        TaxDocumentActor actor,
        PostTaxDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = Validate(command);
        if (issues.Count > 0)
        {
            return new TaxDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.PostAsync(actor, command, cancellationToken);
    }

    public async Task<TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        TaxDocumentActor actor,
        long journalEntryId,
        ReverseTaxDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = ValidateReversal(journalEntryId, command);
        if (issues.Count > 0)
        {
            return new TaxDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                TaxDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.ReverseAsync(actor, journalEntryId, command, cancellationToken);
    }

    public static IReadOnlyList<TaxDocumentIssue> ValidateReversal(
        long journalEntryId,
        ReverseTaxDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<TaxDocumentIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Issue("Tax document reversal CommandId is required."));
        }

        if (journalEntryId <= 0)
        {
            issues.Add(Issue("The tax document Journal identity must be greater than zero."));
        }

        if (command.PostingDate == default)
        {
            issues.Add(Issue("Tax document reversal posting date is required."));
        }

        var reason = command.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            issues.Add(new TaxDocumentIssue(
                TaxDocumentIssueCodes.ReversalReasonRequired,
                "Tax document reversal reason is required."));
        }
        else if (reason.Length > MaximumReversalReasonLength)
        {
            issues.Add(Issue($"Tax document reversal reason must not exceed {MaximumReversalReasonLength} characters."));
        }

        return issues;
    }

    public static IReadOnlyList<TaxDocumentIssue> Validate(PostTaxDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<TaxDocumentIssue>();

        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Issue("Tax document CommandId is required."));
        }

        if (!Enum.IsDefined(command.Direction) ||
            !Enum.IsDefined(command.AdjustmentKind) ||
            !Enum.IsDefined(command.PricingBasis))
        {
            issues.Add(Issue("Tax document direction, adjustment kind and pricing basis must be supported values."));
        }

        if (command.DocumentDate == default || command.PostingDate == default || command.TaxPointDate == default)
        {
            issues.Add(Issue("Tax document, posting and tax point dates are required."));
        }
        else if (command.TaxPointDate > command.PostingDate)
        {
            issues.Add(Issue("The tax point date must not follow the posting date."));
        }

        if (command.CounterpartyAccountId <= 0)
        {
            issues.Add(Issue("Tax document counterparty account is required."));
        }

        if (command.CounterpartyPartyId is <= 0)
        {
            issues.Add(Issue("Tax document counterparty Party must be greater than zero when supplied."));
        }

        if (command.ReferenceNo?.Trim().Length > MaximumReferenceLength)
        {
            issues.Add(Issue($"Tax document reference must not exceed {MaximumReferenceLength} characters."));
        }

        var description = command.Description?.Trim();
        if (string.IsNullOrEmpty(description) || description.Length > MaximumDescriptionLength)
        {
            issues.Add(Issue($"Tax document description is required and must not exceed {MaximumDescriptionLength} characters."));
        }

        if (command.Lines.Count == 0 || command.Lines.Count > TaxDocumentComposer.MaximumDocumentLines)
        {
            issues.Add(Issue($"A tax document must contain between 1 and {TaxDocumentComposer.MaximumDocumentLines} lines."));
        }

        if (command.Lines.Select(line => line.LineNo).Distinct().Count() != command.Lines.Count)
        {
            issues.Add(Issue("Tax document line numbers must be unique."));
        }

        foreach (var line in command.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.LineNo <= 0 || line.AccountId <= 0 || line.TaxCodeId <= 0)
            {
                issues.Add(Issue("Tax document lines require positive line number, account and tax code identities.", line.LineNo));
            }

            if (line.Amount <= 0m)
            {
                issues.Add(Issue("Tax document line amount must be greater than zero.", line.LineNo));
            }
        }

        return issues;
    }

    private static TaxDocumentIssue Issue(string message, int? lineNo = null) =>
        new(TaxDocumentIssueCodes.ValidationFailed, message, lineNo);
}

public static class TaxDocumentCommandHash
{
    public static byte[] ForPost(PostTaxDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var material = new StringBuilder()
            .Append("LedgerFlow|FinancialCommand|v1|PostTaxDocument|JournalEntry|")
            .Append(((byte)command.Direction).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((byte)command.AdjustmentKind).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(((byte)command.PricingBasis).ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(Date(command.DocumentDate)).Append('|')
            .Append(Date(command.PostingDate)).Append('|')
            .Append(Date(command.TaxPointDate)).Append('|')
            .Append(command.OriginalTaxPointDate is { } original ? Date(original) : string.Empty).Append('|')
            .Append(command.CounterpartyAccountId.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(command.CounterpartyPartyId?.ToString(CultureInfo.InvariantCulture) ?? string.Empty).Append('|')
            .Append(Encode(command.ReferenceNo?.Trim())).Append('|')
            .Append(Encode(command.Description?.Trim()));

        foreach (var line in command.Lines.OrderBy(item => item.LineNo))
        {
            material
                .Append('|')
                .Append(line.LineNo.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(line.AccountId.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(line.TaxCodeId.ToString(CultureInfo.InvariantCulture)).Append(':')
                .Append(line.Amount.ToString("0.############################", CultureInfo.InvariantCulture)).Append(':')
                .Append(Encode(line.Description?.Trim()));
        }

        return SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString()));
    }

    public static byte[] ForReversal(long journalEntryId, ReverseTaxDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        var material = new StringBuilder()
            .Append("LedgerFlow|FinancialCommand|v1|ReverseTaxDocument|JournalEntry|")
            .Append(journalEntryId.ToString(CultureInfo.InvariantCulture)).Append('|')
            .Append(Date(command.PostingDate)).Append('|')
            .Append(Encode(command.Reason?.Trim()));

        return SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString()));
    }

    private static string Date(DateOnly value) =>
        value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Encode(string? value) =>
        Convert.ToBase64String(Encoding.UTF8.GetBytes(value ?? string.Empty));
}
