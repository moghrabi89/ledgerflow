using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Sales;

public static class CustomerDocumentIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string CustomerInvalid = "CUSTOMER_INVALID";
    public const string SalesTermsRequired = "SALES_TERMS_REQUIRED";
    public const string OriginalDocumentInvalid = "CUSTOMER_DOCUMENT_ORIGINAL_INVALID";
    public const string SalesOrderInvalid = "SALES_ORDER_INVALID";
    public const string QuantityExceeded = "SALES_ORDER_QUANTITY_EXCEEDED";
    public const string AmountMismatch = "CUSTOMER_DOCUMENT_AMOUNT_MISMATCH";
    public const string DuplicateCustomerDocument = "CUSTOMER_DOCUMENT_DUPLICATE";
    public const string ExactReplay = "CUSTOMER_DOCUMENT_EXACT_REPLAY";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string ApprovalRequired = "MAKER_CHECKER_APPROVAL_REQUIRED";
    public const string CreditLimitExceeded = "CUSTOMER_CREDIT_LIMIT_EXCEEDED";
    public const string ReversalReasonRequired = "REVERSAL_REASON_REQUIRED";
    public const string AdjustmentsOutstanding = "CUSTOMER_DOCUMENT_ADJUSTMENTS_OUTSTANDING";
    public const string AllocationsOutstanding = "CUSTOMER_DOCUMENT_ALLOCATIONS_OUTSTANDING";
    public const string ConfigurationInvalid = "SALES_CONFIGURATION_INVALID";
}

public enum CustomerDocumentOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    PeriodLocked = 3,
    CommandConflict = 4,
    LifecycleConflict = 5,
    Duplicate = 6
}

public sealed record CustomerDocumentIssue(
    string Code,
    string Message,
    int? LineNo = null);

public sealed record SalesActor(
    long CompanyId,
    long UserId,
    Guid CorrelationId,
    DateTime OccurredAtUtc);

public sealed record CustomerDocumentLineCommand(
    int LineNo,
    long? SalesOrderLineId,
    long RevenueAccountId,
    long TaxCodeId,
    decimal? Quantity,
    decimal? UnitPrice,
    decimal Amount,
    string? Description);

public sealed record CreateCustomerDocumentCommand(
    long CustomerPartyId,
    CustomerDocumentKind Kind,
    CustomerDocumentSettlement Settlement,
    string DocumentNumber,
    DateOnly DocumentDate,
    long? OriginalCustomerDocumentId,
    long? SalesOrderId,
    long SettlementAccountId,
    TaxPricingBasis PricingBasis,
    IReadOnlyList<CustomerDocumentLineCommand> Lines);

public sealed record CustomerDocumentSnapshot(
    long Id,
    long CustomerPartyId,
    CustomerDocumentKind Kind,
    CustomerDocumentSettlement Settlement,
    string DocumentNumber,
    string NormalizedNumber,
    string Fingerprint,
    DateOnly DocumentDate,
    DateOnly DueDate,
    long? OriginalCustomerDocumentId,
    long? SalesOrderId,
    long SettlementAccountId,
    string CurrencyCode,
    decimal GrossAmount,
    CustomerDocumentStatus Status,
    long? JournalEntryId,
    long? ReversalJournalEntryId,
    byte[] RowVersion);

public sealed record PostCustomerDocumentCommand(
    Guid CommandId,
    DateOnly PostingDate,
    byte[] ExpectedRowVersion);

public sealed record ReverseCustomerDocumentCommand(
    Guid CommandId,
    DateOnly PostingDate,
    string Reason,
    byte[] ExpectedRowVersion);

public sealed record CustomerDocumentResult<T>(
    CustomerDocumentOperationStatus Status,
    T? Value,
    IReadOnlyList<CustomerDocumentIssue> Issues);

public sealed record CustomerDocumentApprovalResult(
    bool IsAllowed,
    string? Message);

public interface ICustomerDocumentStore
{
    Task<CustomerDocumentResult<CustomerDocumentSnapshot>> CreateDraftAsync(
        SalesActor actor,
        CreateCustomerDocumentCommand command,
        CancellationToken cancellationToken);

    Task<CustomerDocumentSnapshot?> GetByIdAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<CustomerDocumentSnapshot>> ListAsync(
        long companyId,
        long? customerPartyId,
        CustomerDocumentStatus? status,
        int take,
        CancellationToken cancellationToken);

    Task<CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        SalesActor actor,
        long documentId,
        PostCustomerDocumentCommand command,
        CancellationToken cancellationToken);

    Task<CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        SalesActor actor,
        long documentId,
        ReverseCustomerDocumentCommand command,
        CancellationToken cancellationToken);
}

public interface ICustomerDocumentApprovalGate
{
    Task<CustomerDocumentApprovalResult> CheckPostingAsync(
        long companyId,
        CustomerDocumentSnapshot document,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);
}

public sealed class CustomerDocumentService(
    ICustomerDocumentStore store,
    ICustomerDocumentApprovalGate approvalGate)
{
    public const int MaximumLines = 200;
    public const int MaximumLineDescriptionLength = 500;
    public const int MaximumReversalReasonLength = 500;

    public async Task<CustomerDocumentResult<CustomerDocumentSnapshot>> CreateDraftAsync(
        SalesActor actor,
        CreateCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = ValidateDraft(command);
        if (issues.Count > 0)
        {
            return new CustomerDocumentResult<CustomerDocumentSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.CreateDraftAsync(actor, command, cancellationToken);
    }

    public async Task<CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>> PostAsync(
        SalesActor actor,
        long documentId,
        PostCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<CustomerDocumentIssue>();
        ValidateCommandIdentity(command.CommandId, command.PostingDate, command.ExpectedRowVersion, issues);
        if (issues.Count > 0)
        {
            return new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        var document = await store.GetByIdAsync(actor.CompanyId, documentId, cancellationToken);
        if (document is null)
        {
            return new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                CustomerDocumentOperationStatus.NotFound,
                null,
                [new CustomerDocumentIssue(CustomerDocumentIssueCodes.ResourceNotFound, "The customer document was not found.")]);
        }

        if (CustomerDocumentLifecycle.CanPost(document.Status))
        {
            var approval = await approvalGate.CheckPostingAsync(
                actor.CompanyId,
                document,
                actor.OccurredAtUtc,
                cancellationToken);
            if (!approval.IsAllowed)
            {
                return new CustomerDocumentResult<TaxDocumentPostOutcomeSnapshot>(
                    CustomerDocumentOperationStatus.LifecycleConflict,
                    null,
                    [
                        new CustomerDocumentIssue(
                            CustomerDocumentIssueCodes.ApprovalRequired,
                            approval.Message ?? "Customer document posting requires an approved maker/checker workflow.")
                    ]);
            }
        }

        return await store.PostAsync(actor, documentId, command, cancellationToken);
    }

    public async Task<CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>> ReverseAsync(
        SalesActor actor,
        long documentId,
        ReverseCustomerDocumentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<CustomerDocumentIssue>();
        ValidateCommandIdentity(command.CommandId, command.PostingDate, command.ExpectedRowVersion, issues);

        var reasonLength = command.Reason?.Trim().Length ?? 0;
        if (reasonLength is < 1 || reasonLength > MaximumReversalReasonLength)
        {
            issues.Add(new CustomerDocumentIssue(
                CustomerDocumentIssueCodes.ReversalReasonRequired,
                $"A reversal reason is required and must not exceed {MaximumReversalReasonLength} characters."));
        }

        if (issues.Count > 0)
        {
            return new CustomerDocumentResult<TaxDocumentReversalOutcomeSnapshot>(
                CustomerDocumentOperationStatus.ValidationFailed,
                null,
                issues);
        }

        return await store.ReverseAsync(
            actor,
            documentId,
            command with { Reason = command.Reason!.Trim() },
            cancellationToken);
    }

    public Task<CustomerDocumentSnapshot?> GetByIdAsync(
        long companyId,
        long documentId,
        CancellationToken cancellationToken) =>
        store.GetByIdAsync(companyId, documentId, cancellationToken);

    public Task<IReadOnlyList<CustomerDocumentSnapshot>> ListAsync(
        long companyId,
        long? customerPartyId,
        CustomerDocumentStatus? status,
        int take,
        CancellationToken cancellationToken) =>
        store.ListAsync(companyId, customerPartyId, status, Math.Clamp(take, 1, 500), cancellationToken);

    public static IReadOnlyList<CustomerDocumentIssue> ValidateDraft(CreateCustomerDocumentCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<CustomerDocumentIssue>();

        void Add(string message, int? lineNo = null) =>
            issues.Add(new CustomerDocumentIssue(CustomerDocumentIssueCodes.ValidationFailed, message, lineNo));

        if (command.CustomerPartyId <= 0)
        {
            Add("A customer Party is required.");
        }

        if (!Enum.IsDefined(command.Kind))
        {
            Add("Customer document kind is invalid.");
        }

        if (!Enum.IsDefined(command.Settlement))
        {
            Add("Customer document settlement terms are invalid.");
        }

        if (!Enum.IsDefined(command.PricingBasis))
        {
            Add("Pricing basis is invalid.");
        }

        if (command.Kind is CustomerDocumentKind.CreditNote or CustomerDocumentKind.SalesReturn &&
            command.Settlement == CustomerDocumentSettlement.Cash)
        {
            Add("A customer credit note or sales return reduces the receivable and cannot use cash settlement terms.");
        }

        if (command.Kind == CustomerDocumentKind.Invoice && command.OriginalCustomerDocumentId is not null)
        {
            Add("An invoice must not reference an original customer document.");
        }

        if (Enum.IsDefined(command.Kind) &&
            CustomerDocumentLifecycle.RequiresOriginalInvoice(command.Kind) &&
            command.OriginalCustomerDocumentId is not > 0)
        {
            Add("A supplementary invoice, debit note, credit note or sales return must reference the original invoice.");
        }

        var number = command.DocumentNumber?.Trim() ?? string.Empty;
        if (number.Length > CustomerDocumentIdentityRules.MaximumNumberLength ||
            CustomerDocumentIdentityRules.NormalizeNumber(number).Length == 0)
        {
            Add($"Customer document number is required, contains non-whitespace characters and does not exceed {CustomerDocumentIdentityRules.MaximumNumberLength} characters.");
        }

        if (command.DocumentDate == default)
        {
            Add("Document date is required.");
        }

        if (command.SettlementAccountId <= 0)
        {
            Add("A receivable control account (credit) or cash/bank account (cash) is required.");
        }

        if (command.SalesOrderId is <= 0)
        {
            Add("Sales order must be greater than zero when supplied.");
        }

        if (command.Lines.Count == 0 || command.Lines.Count > MaximumLines)
        {
            Add($"A customer document must contain between 1 and {MaximumLines} lines.");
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

            if (line.RevenueAccountId <= 0)
            {
                Add("A revenue account is required.", line.LineNo);
            }

            if (line.TaxCodeId <= 0)
            {
                Add("An output tax code is required.", line.LineNo);
            }

            if (line.Amount <= 0m)
            {
                Add("Line amount must be greater than zero.", line.LineNo);
            }

            if (line.Description?.Trim().Length > MaximumLineDescriptionLength)
            {
                Add($"Line description must not exceed {MaximumLineDescriptionLength} characters.", line.LineNo);
            }

            if (line.SalesOrderLineId is { } orderLineId)
            {
                if (command.SalesOrderId is null)
                {
                    Add("An order-linked line requires the customer document to reference the sales order.", line.LineNo);
                }

                if (orderLineId <= 0)
                {
                    Add("Sales order line must be greater than zero when supplied.", line.LineNo);
                }
                else if (!orderLines.Add(orderLineId))
                {
                    Add("A sales order line may appear only once per customer document.", line.LineNo);
                }

                if (line.Quantity is not { } quantity || !SalesOrderRules.IsValidQuantity(quantity) ||
                    line.UnitPrice is not { } unitPrice || !SalesOrderRules.IsValidUnitPrice(unitPrice))
                {
                    Add("An order-linked line requires a positive quantity and a non-negative unit price.", line.LineNo);
                }
            }
            else if (line.Quantity is not null || line.UnitPrice is not null)
            {
                Add("Quantity and unit price are recorded only on order-linked lines.", line.LineNo);
            }
        }

        return issues;
    }

    private static void ValidateCommandIdentity(
        Guid commandId,
        DateOnly postingDate,
        byte[]? expectedRowVersion,
        List<CustomerDocumentIssue> issues)
    {
        if (commandId == Guid.Empty)
        {
            issues.Add(new CustomerDocumentIssue(CustomerDocumentIssueCodes.ValidationFailed, "CommandId is required."));
        }

        if (postingDate == default)
        {
            issues.Add(new CustomerDocumentIssue(CustomerDocumentIssueCodes.ValidationFailed, "Posting date is required."));
        }

        if (expectedRowVersion is not { Length: 8 })
        {
            issues.Add(new CustomerDocumentIssue(CustomerDocumentIssueCodes.ConcurrencyConflict, "The expected 8-byte rowversion is required."));
        }
    }
}
