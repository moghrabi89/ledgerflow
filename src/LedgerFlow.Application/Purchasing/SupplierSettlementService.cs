using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Application.Purchasing;

public static class SupplierSettlementIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string TargetInvalid = "SUPPLIER_SETTLEMENT_TARGET_INVALID";
    public const string SourceInvalid = "SUPPLIER_SETTLEMENT_SOURCE_INVALID";
    public const string AllocationRejected = "SUPPLIER_SETTLEMENT_ALLOCATION_REJECTED";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatch = "COMMAND_ID_REUSE_MISMATCH";
}

public enum SupplierSettlementOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    LifecycleConflict = 3,
    ConcurrencyConflict = 4,
    CommandConflict = 5
}

public sealed record SupplierSettlementIssue(string Code, string Message);

public sealed record SupplierSettlementResult<T>(
    SupplierSettlementOperationStatus Status,
    T? Value,
    IReadOnlyList<SupplierSettlementIssue> Issues);

public sealed record AllocateSupplierSettlementCommand(
    Guid CommandId,
    long SupplierDocumentId,
    SupplierSettlementSourceKind SourceKind,
    long SourceId,
    decimal Amount,
    DateOnly AllocationDate,
    byte[]? ExpectedRowVersion = null);

public sealed record ReleaseSupplierAllocationCommand(
    DateOnly ReleasedOn,
    byte[] ExpectedRowVersion,
    Guid? CommandId = null);

public sealed record SupplierAllocationSnapshot(
    long Id,
    long SupplierPartyId,
    long SupplierDocumentId,
    SupplierSettlementSourceKind SourceKind,
    long? PaymentVoucherId,
    long? CreditSupplierDocumentId,
    decimal Amount,
    DateOnly AllocationDate,
    SupplierAllocationStatus Status,
    DateOnly? ReleasedOn,
    byte[] RowVersion);

public sealed record PayablesAgingQuery(DateOnly AsOfDate, long? SupplierPartyId);

public sealed record PayablesOpenDocumentLine(
    long SupplierDocumentId,
    string SupplierInvoiceNumber,
    DateOnly InvoiceDate,
    DateOnly DueDate,
    decimal GrossAmount,
    decimal OpenAmount,
    PayablesAgingBucket Bucket);

public sealed record PayablesAgingRow(
    long SupplierPartyId,
    string PartyCode,
    string PartyName,
    PayablesAgingTotals OpenDocuments,
    decimal UnappliedPayments,
    decimal UnappliedCreditNotes,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<PayablesOpenDocumentLine> Documents);

public sealed record PayablesAgingReport(
    DateOnly AsOfDate,
    PayablesAgingTotals OpenDocuments,
    decimal UnappliedPayments,
    decimal UnappliedCreditNotes,
    decimal NetOpenItems,
    decimal LedgerBalance,
    decimal Difference,
    IReadOnlyList<PayablesAgingRow> Rows)
{
    public bool IsReconciled => Difference == 0m && Rows.All(row => row.Difference == 0m);
}

public interface ISupplierSettlementStore
{
    Task<SupplierSettlementResult<SupplierAllocationSnapshot>> AllocateAsync(
        PurchasingActor actor,
        AllocateSupplierSettlementCommand command,
        CancellationToken cancellationToken);

    Task<SupplierSettlementResult<SupplierAllocationSnapshot>> ReleaseAsync(
        PurchasingActor actor,
        long allocationId,
        ReleaseSupplierAllocationCommand command,
        CancellationToken cancellationToken);

    Task<PayablesAgingReport> AgingAsync(
        long companyId,
        PayablesAgingQuery query,
        CancellationToken cancellationToken);
}

public sealed class SupplierSettlementService(ISupplierSettlementStore store)
{
    public async Task<SupplierSettlementResult<SupplierAllocationSnapshot>> AllocateAsync(
        PurchasingActor actor,
        AllocateSupplierSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<SupplierSettlementIssue>();
        if (command.CommandId == Guid.Empty)
        {
            issues.Add(Validation("CommandId is required."));
        }

        if (command.SupplierDocumentId <= 0)
        {
            issues.Add(Validation("A supplier document is required."));
        }

        if (!Enum.IsDefined(command.SourceKind))
        {
            issues.Add(Validation("Settlement source kind is invalid."));
        }

        if (command.SourceId <= 0)
        {
            issues.Add(Validation("A payment voucher or credit note is required."));
        }
        else if (command.SourceKind == SupplierSettlementSourceKind.CreditNote && command.SourceId == command.SupplierDocumentId)
        {
            issues.Add(Validation("A supplier document cannot settle itself."));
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
            issues.Add(new SupplierSettlementIssue(
                SupplierSettlementIssueCodes.ConcurrencyConflict,
                "The expected 8-byte rowversion is required when supplied."));
        }

        return issues.Count > 0
            ? new SupplierSettlementResult<SupplierAllocationSnapshot>(SupplierSettlementOperationStatus.ValidationFailed, null, issues)
            : await store.AllocateAsync(actor, command, cancellationToken);
    }

    public async Task<SupplierSettlementResult<SupplierAllocationSnapshot>> ReleaseAsync(
        PurchasingActor actor,
        long allocationId,
        ReleaseSupplierAllocationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<SupplierSettlementIssue>();
        if (allocationId <= 0)
        {
            issues.Add(Validation("An allocation is required."));
        }

        if (command.ReleasedOn == default)
        {
            issues.Add(Validation("Release date is required."));
        }

        if (command.ExpectedRowVersion is not { Length: 8 })
        {
            issues.Add(new SupplierSettlementIssue(
                SupplierSettlementIssueCodes.ConcurrencyConflict,
                "The expected 8-byte rowversion is required."));
        }

        return issues.Count > 0
            ? new SupplierSettlementResult<SupplierAllocationSnapshot>(SupplierSettlementOperationStatus.ValidationFailed, null, issues)
            : await store.ReleaseAsync(actor, allocationId, command, cancellationToken);
    }

    public Task<PayablesAgingReport> AgingAsync(
        long companyId,
        PayablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        if (query.AsOfDate == default)
        {
            throw new ArgumentException("As-of date is required.", nameof(query));
        }

        return store.AgingAsync(companyId, query, cancellationToken);
    }

    private static SupplierSettlementIssue Validation(string message) =>
        new(SupplierSettlementIssueCodes.ValidationFailed, message);
}
