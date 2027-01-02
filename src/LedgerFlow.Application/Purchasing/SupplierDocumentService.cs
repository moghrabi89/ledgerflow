using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Purchasing;

public static class SupplierDocumentIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string SupplierInvalid = "SUPPLIER_INVALID";
    public const string PurchasingTermsRequired = "PURCHASING_TERMS_REQUIRED";
    public const string OriginalDocumentInvalid = "SUPPLIER_DOCUMENT_ORIGINAL_INVALID";
    public const string PurchaseOrderInvalid = "PURCHASE_ORDER_INVALID";
    public const string MatchFailed = "PURCHASE_MATCH_FAILED";
    public const string AmountMismatch = "SUPPLIER_DOCUMENT_AMOUNT_MISMATCH";
    public const string DuplicateSupplierInvoice = "SUPPLIER_INVOICE_DUPLICATE";
    public const string ExactReplay = "SUPPLIER_INVOICE_EXACT_REPLAY";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string ApprovalRequired = "MAKER_CHECKER_APPROVAL_REQUIRED";
    public const string ReversalReasonRequired = "REVERSAL_REASON_REQUIRED";
    public const string AdjustmentsOutstanding = "SUPPLIER_DOCUMENT_ADJUSTMENTS_OUTSTANDING";
    public const string AllocationsOutstanding = "SUPPLIER_DOCUMENT_ALLOCATIONS_OUTSTANDING";
    public const string ConfigurationInvalid = "PURCHASING_CONFIGURATION_INVALID";
}

public enum SupplierDocumentOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    PeriodLocked = 3,
    CommandConflict = 4,
    LifecycleConflict = 5,
    Duplicate = 6
}

public sealed record SupplierDocumentIssue(
    string Code,
    string Message,
    int? LineNo = null);

public sealed record PurchasingActor(
    long CompanyId,
    long UserId,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record SupplierDocumentLineCommand(
    int LineNo,
    long? PurchaseOrderLineId,
    long AccountId,
    long TaxCodeId,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal Amount,
    string? Description);

public sealed record CreateSupplierDocumentCommand(
    long SupplierPartyId,
    SupplierDocumentKind Kind,
    PurchaseSettlementTerms Settlement,
    string SupplierInvoiceNumber,
    DateOnly InvoiceDate,
    long? OriginalSupplierDocumentId,
    long? PurchaseOrderId,
    long SettlementAccountId,
    TaxPricingBasis PricingBasis,
    IReadOnlyList<SupplierDocumentLineCommand> Lines);

public sealed record SupplierDocumentSnapshot(
    long Id,
    long SupplierPartyId,
    SupplierDocumentKind Kind,
    PurchaseSettlementTerms Settlement,
    string SupplierInvoiceNumber,
    string NormalizedNumber,
    string Fingerprint,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    long? OriginalSupplierDocumentId,
    long? PurchaseOrderId,
    long SettlementAccountId,
    string CurrencyCode,
    decimal GrossAmount,
    SupplierDocumentStatus Status,
    long? JournalEntryId,
    byte[] RowVersion);

public sealed record PostSupplierDocumentCommand(
    Guid CommandId,
    DateOnly PostingDate,
    byte[] ExpectedRowVersion);

public sealed record ReverseSupplierDocumentCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record SupplierDocumentResult<T>(
    SupplierDocumentOperationStatus Status,
    T? Value,
    IReadOnlyList<SupplierDocumentIssue> Issues);

public sealed record SupplierDocumentApprovalResult(
    bool IsAllowed,
    string? Message);

public interface ISupplierDocumentStore
{
    Task<SupplierDocumentResult<SupplierDocumentSnapshot>> CreateDraftAsync(
        PurchasingActor actor,
        CreateSupplierDocumentCommand command,
        CancellationToken cancellationToken);

    Task<SupplierDocumentSnapshot?> GetAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SupplierDocumentSnapshot>> ListAsync(
        long companyId,
        long? supplierPartyId,
        SupplierDocumentStatus? status,
        int take,
        CancellationToken cancellationToken);

    Task<SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        PurchasingActor actor,
        long documentId,
        PostSupplierDocumentCommand command,
        CancellationToken cancellationToken);

    Task<SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        PurchasingActor actor,
        long documentId,
        ReverseSupplierDocumentCommand command,
        CancellationToken cancellationToken);
}

public interface ISupplierDocumentApprovalGate
{
    Task<SupplierDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        SupplierDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);
}

public sealed class SupplierDocumentService(
    ISupplierDocumentStore store,
    ISupplierDocumentApprovalGate approvalGate)
{
    public const int MaximumLines = 200;
    public const int MaximumLineDescriptionLength = 500;
    public const int MaximumReversalReasonLength = 500;

    public async Task<SupplierDocumentResult<SupplierDocumentSnapshot>> CreateDraftAsync(
        PurchasingActor actor,
        CreateSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = ValidateDraft(command);
        if (issues.Count > 0)
        {
            return new SupplierDocumentResult<SupplierDocumentSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.CreateDraftAsync(actor, command, cancellationToken);
    }

    public async Task<SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        PurchasingActor actor,
        long documentId,
        PostSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<SupplierDocumentIssue>();
        ValidateCommandIdentity(command.CommandId, command.PostingDate, command.ExpectedRowVersion, issues);
        if (issues.Count > 0)
        {
            return new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        var document = await store.GetAsync(actor.CompanyId, documentId, cancellationToken);
        if (document is null)
        {
            return new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                SupplierDocumentOperationStatus.NotFound,
                null,
                [new SupplierDocumentIssue(SupplierDocumentIssueCodes.ResourceNotFound, "The supplier document was not found.")]);
        }

        if (SupplierDocumentLifecycle.CanPost(document.Status))
        {
            var approval = await approvalGate.CheckPostingAsync(
                actor.CompanyId,
                document,
                actor.OccurredAtUtc,
                cancellationToken);
            if (!approval.IsAllowed)
            {
                return new SupplierDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    SupplierDocumentOperationStatus.LifecycleConflict,
                    null,
                    [
                        new SupplierDocumentIssue(
                            SupplierDocumentIssueCodes.ApprovalRequired,
                            approval.Message ?? "Supplier document posting requires an approved maker/checker workflow.")
                    ]);
            }
        }

        return await store.PostAsync(actor, documentId, command, cancellationToken);
    }

    public async Task<SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        PurchasingActor actor,
        long documentId,
        ReverseSupplierDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<SupplierDocumentIssue>();
        ValidateCommandIdentity(command.CommandId, command.PostingDate, command.ExpectedRowVersion, issues);

        var reasonLength = command.Reason?.Trim().Length ?? 0;
        if (reasonLength is < 1 || reasonLength > MaximumReversalReasonLength)
        {
            issues.Add(new SupplierDocumentIssue(
                SupplierDocumentIssueCodes.ReversalReasonRequired,
                $"A reversal reason is required and must not exceed {MaximumReversalReasonLength} characters."));
        }

        if (issues.Count > 0)
        {
            return new SupplierDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                SupplierDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.ReverseAsync(
            actor,
            documentId,
            command with { Reason = command.Reason!.Trim() },
            cancellationToken);
    }

    public Task<SupplierDocumentSnapshot?> GetAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken) =>
        store.GetAsync(companyId, documentId, cancellationToken);

    public Task<IReadOnlyList<SupplierDocumentSnapshot>> ListAsync(
        long companyId,
        long? supplierPartyId,
        SupplierDocumentStatus? status,
        int take,
        CancellationToken cancellationToken) =>
        store.ListAsync(companyId, supplierPartyId, status, Math.Clamp(take, 1, 500), cancellationToken);

    public static IReadOnlyList<SupplierDocumentIssue> ValidateDraft(CreateSupplierDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<SupplierDocumentIssue>();

        void Add(string message, int? lineNo = null) =>
            issues.Add(new SupplierDocumentIssue(SupplierDocumentIssueCodes.ValidationFailed, message, lineNo));

        if (command.SupplierPartyId <= 0)
        {
            Add("A supplier Party is required.");
        }

        if (!Enum.IsDefined(command.Kind))
        {
            Add("Supplier document kind is invalid.");
        }

        if (!Enum.IsDefined(command.Settlement))
        {
            Add("Purchase settlement terms are invalid.");
        }

        if (!Enum.IsDefined(command.PricingBasis))
        {
            Add("Pricing basis is invalid.");
        }

        if (command.Kind == SupplierDocumentKind.CreditNote && command.Settlement == PurchaseSettlementTerms.Cash)
        {
            Add("A supplier credit note reduces the payable and cannot use cash settlement terms.");
        }

        if (command.Kind == SupplierDocumentKind.Invoice && command.OriginalSupplierDocumentId is not null)
        {
            Add("An invoice must not reference an original supplier document.");
        }

        if ((command.Kind is SupplierDocumentKind.SupplementaryInvoice or SupplierDocumentKind.CreditNote) &&
            command.OriginalSupplierDocumentId is not > 0)
        {
            Add("A supplementary invoice or credit note must reference the original invoice.");
        }

        var number = command.SupplierInvoiceNumber?.Trim() ?? string.Empty;
        if (number.Length > SupplierInvoiceIdentityRules.MaximumNumberLength ||
            SupplierInvoiceIdentityRules.NormalizeNumber(number).Length == 0)
        {
            Add($"Supplier invoice number is required, contains letters or digits and does not exceed {SupplierInvoiceIdentityRules.MaximumNumberLength} characters.");
        }

        if (command.InvoiceDate == default)
        {
            Add("Invoice date is required.");
        }

        if (command.SettlementAccountId <= 0)
        {
            Add("A payable control account (credit) or cash/bank account (cash) is required.");
        }

        if (command.PurchaseOrderId is <= 0)
        {
            Add("Purchase order must be greater than zero when supplied.");
        }

        if (command.Lines.Count == 0 || command.Lines.Count > MaximumLines)
        {
            Add($"A supplier document must contain between 1 and {MaximumLines} lines.");
        }

        var lineNumbers = new HashSet<int>();
        var orderLines = new HashSet<long>();
        foreach (var line in command.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.LineNo <= 0 || !lineNumbers.Add(line.LineNo))
            {
                Add("Line numbers must be positive and unique.", line.LineNo);
            }

            if (line.AccountId <= 0)
            {
                Add("An expense, inventory or asset account is required.", line.LineNo);
            }

            if (line.TaxCodeId <= 0)
            {
                Add("An input tax code is required.", line.LineNo);
            }

            if (line.Amount <= 0m)
            {
                Add("Line amount must be greater than zero.", line.LineNo);
            }

            if (line.Description?.Trim().Length > MaximumLineDescriptionLength)
            {
                Add($"Line description must not exceed {MaximumLineDescriptionLength} characters.", line.LineNo);
            }

            if (line.PurchaseOrderLineId is { } orderLineId)
            {
                if (command.PurchaseOrderId is null)
                {
                    Add("An order-matched line requires the supplier document to reference the purchase order.", line.LineNo);
                }

                if (!orderLines.Add(orderLineId))
                {
                    Add("An order line may appear only once per supplier document.", line.LineNo);
                }

                if (line.Quantity is not { } quantity || !PurchaseMatching.IsValidQuantity(quantity) ||
                    line.UnitPrice is not { } unitPrice || !PurchaseMatching.IsValidUnitPrice(unitPrice))
                {
                    Add("An order-matched line requires a positive quantity and a non-negative unit price.", line.LineNo);
                }
            }
            else if (line.Quantity is not null || line.UnitPrice is not null)
            {
                Add("Quantity and unit price are recorded only on order-matched lines.", line.LineNo);
            }
        }

        return issues;
    }

    private static void ValidateCommandIdentity(
        Guid commandId,
        DateOnly postingDate,
        byte[]? expectedRowVersion,
        List<SupplierDocumentIssue> issues)
    {
        if (commandId == Guid.Empty)
        {
            issues.Add(new SupplierDocumentIssue(SupplierDocumentIssueCodes.ValidationFailed, "CommandId is required."));
        }

        if (postingDate == default)
        {
            issues.Add(new SupplierDocumentIssue(SupplierDocumentIssueCodes.ValidationFailed, "Posting date is required."));
        }

        if (expectedRowVersion is not { Length: 8 })
        {
            issues.Add(new SupplierDocumentIssue(SupplierDocumentIssueCodes.ConcurrencyConflict, "The expected 8-byte rowversion is required."));
        }
    }
}
