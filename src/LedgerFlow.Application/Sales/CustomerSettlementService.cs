using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Application.Sales;

public static class CustomerSettlementIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string TargetInvalid = "CUSTOMER_SETTLEMENT_TARGET_INVALID";
    public const string SourceInvalid = "CUSTOMER_SETTLEMENT_SOURCE_INVALID";
    public const string AllocationRejected = "CUSTOMER_SETTLEMENT_ALLOCATION_REJECTED";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
    public const string VoucherCustomerAllocationsOutstanding = "VOUCHER_CUSTOMER_ALLOCATIONS_OUTSTANDING";
}

public enum CustomerSettlementOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    LifecycleConflict = 3,
    ConcurrencyConflict = 4,
    CommandConflict = 5
}

public sealed record CustomerSettlementIssue(string Code, string Message);

public sealed record CustomerSettlementResult<T>(
    CustomerSettlementOperationStatus Status,
    T? Value,
    IReadOnlyList<CustomerSettlementIssue> Issues);

public sealed record AllocateCustomerSettlementCommand(
    Guid CommandId,
    long TargetCustomerDocumentId,
    CustomerSettlementSourceKind SourceKind,
    long SourceId,
    decimal Amount,
    DateOnly AllocationDate,
    byte[]? ExpectedRowVersion = null);

public sealed record ReleaseCustomerSettlementCommand(
    string Reason,
    byte[] ExpectedRowVersion,
    Guid? CommandId = null);

public sealed record CustomerAllocationSnapshot(
    long Id,
    long CustomerPartyId,
    long TargetCustomerDocumentId,
    CustomerSettlementSourceKind SourceKind,
    long? ReceiptVoucherId,
    long? SourceCustomerDocumentId,
    decimal Amount,
    DateOnly AllocationDate,
    CustomerAllocationStatus Status,
    DateTime? ReleasedAtUtc,
    byte[] RowVersion);

public sealed record ReceivablesAgingQuery(DateOnly AsOfDate, long? CustomerPartyId = null);

public sealed record ReceivablesOpenDocumentLine(
    long CustomerDocumentId,
    string DocumentNumber,
    CustomerDocumentKind Kind,
    DateOnly DocumentDate,
    DateOnly DueDate,
    decimal GrossAmount,
    decimal OpenAmount,
    ReceivablesAgingBucket Bucket);

public sealed record ReceivablesAgingRow(
    long CustomerPartyId,
    string PartyCode,
    string PartyName,
    ReceivablesAgingTotals OpenDocuments,
    decimal UnappliedReceipts,
    decimal UnappliedCredits,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<ReceivablesOpenDocumentLine> Documents);

public sealed record ReceivablesAgingReport(
    DateOnly AsOfDate,
    ReceivablesAgingTotals OpenDocuments,
    decimal UnappliedReceipts,
    decimal UnappliedCredits,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<ReceivablesAgingRow> Rows)
{
    public bool IsReconciled => Difference == 0m && Rows.All(row => row.Difference == 0m);
}

public interface ICustomerSettlementStore
{
    Task<CustomerSettlementResult<CustomerAllocationSnapshot>> AllocateAsync(
        SalesActor actor,
        AllocateCustomerSettlementCommand command,
        CancellationToken cancellationToken);

    Task<CustomerSettlementResult<CustomerAllocationSnapshot>> ReleaseAsync(
        SalesActor actor,
        long allocationId,
        ReleaseCustomerSettlementCommand command,
        CancellationToken cancellationToken);

    Task<ReceivablesAgingReport> GetAgingAsync(
        long companyId,
        ReceivablesAgingQuery query,
        CancellationToken cancellationToken);
}

public sealed class CustomerSettlementService(ICustomerSettlementStore store)
{
    public async Task<CustomerSettlementResult<CustomerAllocationSnapshot>> AllocateAsync(
        SalesActor actor,
        AllocateCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<CustomerSettlementIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Validation("CommandId is required."));
        }

        if (command.TargetCustomerDocumentId <= 0)
        {
            issues.Add(Validation("A customer document is required."));
        }

        if (!Enum.IsDefined(command.SourceKind))
        {
            issues.Add(Validation("Settlement source kind is invalid."));
        }

        if (command.SourceId <= 0)
        {
            issues.Add(Validation("A receipt voucher, credit note, sales return, or customer advance is required."));
        }
        else if ((command.SourceKind is CustomerSettlementSourceKind.CreditNote or CustomerSettlementSourceKind.SalesReturn) &&
                 command.SourceId == command.TargetCustomerDocumentId)
        {
            issues.Add(Validation("A customer document cannot settle itself."));
        }

        if (command.Amount <= 0m)
        {
            issues.Add(Validation("Allocation amount must be greater than zero."));
        }

        if (command.AllocationDate == default)
        {
            issues.Add(Validation("Allocation date is required."));
        }

        if (command.ExpectedRowVersion is not null && command.ExpectedRowVersion.Length != 8)
        {
            issues.Add(new CustomerSettlementIssue(
                CustomerSettlementIssueCodes.ConcurrencyConflict,
                "The expected 8-byte rowversion is required when supplied."));
        }

        return issues.Count > 0
            ? new CustomerSettlementResult<CustomerAllocationSnapshot>(CustomerSettlementOperationStatus.ValidationFailed, null, issues)
            : await store.AllocateAsync(actor, command, cancellationToken);
    }

    public async Task<CustomerSettlementResult<CustomerAllocationSnapshot>> ReleaseAsync(
        SalesActor actor,
        long allocationId,
        ReleaseCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<CustomerSettlementIssue>();
        if (allocationId <= 0)
        {
            issues.Add(Validation("An allocation is required."));
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            issues.Add(Validation("A release reason is required."));
        }

        if (command.ExpectedRowVersion is not { Length: 8 })
        {
            issues.Add(new CustomerSettlementIssue(
                CustomerSettlementIssueCodes.ConcurrencyConflict,
                "The expected 8-byte rowversion is required."));
        }

        return issues.Count > 0
            ? new CustomerSettlementResult<CustomerAllocationSnapshot>(CustomerSettlementOperationStatus.ValidationFailed, null, issues)
            : await store.ReleaseAsync(actor, allocationId, command, cancellationToken);
    }

    public Task<ReceivablesAgingReport> GetAgingAsync(
        long companyId,
        ReceivablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AsOfDate == default)
        {
            throw new ArgumentException("As-of date is required.", nameof(query));
        }

        return store.GetAgingAsync(companyId, query, cancellationToken);
    }

    private static CustomerSettlementIssue Validation(string message) =>
        new(CustomerSettlementIssueCodes.ValidationFailed, message);
}
