using System.Globalization;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Purchasing;

namespace LedgerFlow.Application.Purchasing;

public static class PurchasingIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string DuplicateNumber = "PURCHASING_DUPLICATE_NUMBER";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string SegregationOfDuties = "PURCHASING_SEGREGATION_OF_DUTIES";
    public const string ApprovalRequired = "PURCHASE_ORDER_APPROVAL_REQUIRED";
    public const string SupplierInvalid = "PURCHASING_SUPPLIER_INVALID";
    public const string ReceiptRejected = "PURCHASE_RECEIPT_REJECTED";
}

public enum PurchasingOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    Duplicate = 3,
    LifecycleConflict = 4,
    ConcurrencyConflict = 5
}

public sealed record PurchasingIssue(string Code, string Message, int? LineNo = null);

public sealed record PurchasingResult<T>(
    PurchasingOperationStatus Status,
    T? Value,
    IReadOnlyList<PurchasingIssue> Issues);

public sealed record SaveSupplierPurchasingProfileCommand(
    long PartyId,
    SupplierOrigin Origin,
    string DefaultCurrencyCode,
    int PaymentTermsNetDays,
    decimal? CreditLimit,
    PurchaseMatchingMode DefaultMatchingMode,
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent,
    bool IsActive,
    byte[]? ExpectedRowVersion);

public sealed record SupplierPurchasingProfileSnapshot(
    long Id,
    long PartyId,
    SupplierOrigin Origin,
    string DefaultCurrencyCode,
    int PaymentTermsNetDays,
    decimal? CreditLimit,
    PurchaseMatchingMode DefaultMatchingMode,
    decimal OverReceiptPercent,
    decimal UnderReceiptPercent,
    decimal PriceVariancePercent,
    bool IsActive,
    byte[] RowVersion);

public sealed record PurchaseRequisitionLineCommand(
    int LineNo,
    string Description,
    long AccountId,
    decimal Quantity,
    decimal? EstimatedUnitPrice);

public sealed record CreatePurchaseRequisitionCommand(
    string RequisitionNo,
    DateOnly RequestDate,
    string Description,
    IReadOnlyList<PurchaseRequisitionLineCommand> Lines);

public sealed record PurchaseRequisitionSnapshot(
    long Id,
    string RequisitionNo,
    DateOnly RequestDate,
    PurchaseRequisitionStatus Status,
    string Description,
    long RequestedByUserId,
    IReadOnlyList<PurchaseRequisitionLineCommand> Lines,
    byte[] RowVersion);

public sealed record PurchaseOrderLineCommand(
    int LineNo,
    string Description,
    long AccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreatePurchaseOrderCommand(
    string OrderNo,
    long SupplierPartyId,
    long? PurchaseRequisitionId,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    IReadOnlyList<PurchaseOrderLineCommand> Lines);

public sealed record PurchaseOrderLineSnapshot(
    long Id,
    int LineNo,
    string Description,
    long AccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount,
    decimal ReceivedQuantity,
    decimal InvoicedQuantity);

public sealed record PurchaseOrderSnapshot(
    long Id,
    string OrderNo,
    long SupplierPartyId,
    long? PurchaseRequisitionId,
    DateOnly OrderDate,
    DateOnly? ExpectedDate,
    string CurrencyCode,
    PurchaseOrderStatus Status,
    PurchaseMatchingMode MatchingMode,
    PurchaseMatchTolerance Tolerance,
    long CreatedByUserId,
    decimal TotalAmount,
    IReadOnlyList<PurchaseOrderLineSnapshot> Lines,
    byte[] RowVersion);

public sealed record GoodsReceiptLineCommand(long PurchaseOrderLineId, decimal Quantity);

public sealed record RecordGoodsReceiptCommand(
    string ReceiptNo,
    long PurchaseOrderId,
    DateOnly ReceiptDate,
    string? Notes,
    IReadOnlyList<GoodsReceiptLineCommand> Lines,
    byte[] ExpectedOrderRowVersion);

public sealed record GoodsReceiptSnapshot(
    long Id,
    string ReceiptNo,
    long PurchaseOrderId,
    DateOnly ReceiptDate,
    PurchaseOrderStatus OrderStatusAfterReceipt,
    IReadOnlyList<GoodsReceiptLineCommand> Lines);

public sealed record PurchaseOrderApprovalResult(bool IsAllowed, string? Message);

public interface IPurchaseOrderApprovalGate
{
    Task<PurchaseOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        PurchaseOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);
}

public interface IPurchasingOperationsStore
{
    Task<PurchasingResult<SupplierPurchasingProfileSnapshot>> SaveProfileAsync(
        PurchasingActor actor,
        SaveSupplierPurchasingProfileCommand command,
        CancellationToken cancellationToken);

    Task<SupplierPurchasingProfileSnapshot?> GetProfileAsync(long companyId, long partyId, CancellationToken cancellationToken);

    Task<PurchasingResult<PurchaseRequisitionSnapshot>> CreateRequisitionAsync(
        PurchasingActor actor,
        CreatePurchaseRequisitionCommand command,
        CancellationToken cancellationToken);

    Task<PurchaseRequisitionSnapshot?> GetRequisitionAsync(long companyId, long requisitionId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurchaseRequisitionSnapshot>> ListRequisitionsAsync(
        long companyId,
        int take,
        CancellationToken cancellationToken);

    Task<PurchasingResult<PurchaseRequisitionSnapshot>> ChangeRequisitionAsync(
        PurchasingActor actor,
        long requisitionId,
        PurchaseRequisitionAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PurchasingResult<PurchaseOrderSnapshot>> CreateOrderAsync(
        PurchasingActor actor,
        CreatePurchaseOrderCommand command,
        CancellationToken cancellationToken);

    Task<PurchaseOrderSnapshot?> GetOrderAsync(long companyId, long orderId, CancellationToken cancellationToken);

    Task<IReadOnlyList<PurchaseOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? supplierPartyId,
        int take,
        CancellationToken cancellationToken);

    Task<PurchasingResult<PurchaseOrderSnapshot>> ChangeOrderAsync(
        PurchasingActor actor,
        long orderId,
        PurchaseOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<PurchasingResult<GoodsReceiptSnapshot>> RecordReceiptAsync(
        PurchasingActor actor,
        RecordGoodsReceiptCommand command,
        CancellationToken cancellationToken);
}

public sealed class WorkflowPurchaseOrderApprovalGate(WorkflowApprovalGate gate) : IPurchaseOrderApprovalGate
{
    public const string ApprovalPolicyKey = "purchase-order-approve";
    public const string SubjectType = "PurchaseOrder";

    public static WorkflowPayloadBinding Binding(PurchaseOrderSnapshot order)
    {
        ArgumentNullException.ThrowIfNull(order);

        return WorkflowPayloadBindingFactory.Create(
            order.RowVersion,
            [
                order.OrderNo,
                order.SupplierPartyId.ToString(CultureInfo.InvariantCulture),
                order.CurrencyCode,
                order.TotalAmount.ToString("0.000000", CultureInfo.InvariantCulture),
                order.Lines.Count.ToString(CultureInfo.InvariantCulture)
            ]);
    }

    public async Task<PurchaseOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        PurchaseOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(order);

        if (!await gate.IsPolicyRequiredAsync(companyId, ApprovalPolicyKey, occurredAtUtc, cancellationToken))
        {
            return new PurchaseOrderApprovalResult(true, null);
        }

        var result = await gate.CheckAsync(
            companyId,
            ApprovalPolicyKey,
            SubjectType,
            order.Id,
            Binding(order),
            cancellationToken,
            requiredAmount: order.TotalAmount);
        return result.Status == WorkflowApprovalGateStatus.Approved
            ? new PurchaseOrderApprovalResult(true, null)
            : new PurchaseOrderApprovalResult(false, result.Message ?? "Purchase order approval requires an approved workflow.");
    }
}

public sealed class PurchasingOperationsService(IPurchasingOperationsStore store, IPurchaseOrderApprovalGate approvalGate)
{
    public const int MaximumNumberLength = 30;

    public Task<PurchasingResult<SupplierPurchasingProfileSnapshot>> SaveProfileAsync(
        PurchasingActor actor,
        SaveSupplierPurchasingProfileCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<PurchasingIssue>();
        if (command.PartyId <= 0)
        {
            issues.Add(Validation("A supplier Party is required."));
        }

        if (!Enum.IsDefined(command.Origin) || !Enum.IsDefined(command.DefaultMatchingMode))
        {
            issues.Add(Validation("Origin and default matching mode must be supported values."));
        }

        if (command.ExpectedRowVersion is { Length: not 8 })
        {
            issues.Add(new PurchasingIssue(PurchasingIssueCodes.ConcurrencyConflict, "The expected rowversion must be 8 bytes."));
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<SupplierPurchasingProfileSnapshot>(issues))
            : store.SaveProfileAsync(actor, command, cancellationToken);
    }

    public Task<PurchasingResult<PurchaseRequisitionSnapshot>> CreateRequisitionAsync(
        PurchasingActor actor,
        CreatePurchaseRequisitionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<PurchasingIssue>();
        ValidateNumber(command.RequisitionNo, "Requisition number", issues);
        if (command.RequestDate == default)
        {
            issues.Add(Validation("Request date is required."));
        }

        if (string.IsNullOrWhiteSpace(command.Description) || command.Description.Trim().Length > 1000)
        {
            issues.Add(Validation("Description is required and must not exceed 1000 characters."));
        }

        if (command.Lines.Count is 0 or > PurchaseOrderRules.MaximumLines)
        {
            issues.Add(Validation($"A requisition must contain between 1 and {PurchaseOrderRules.MaximumLines} lines."));
        }

        var seen = new HashSet<int>();
        foreach (var line in command.Lines)
        {
            if (line.LineNo <= 0 || !seen.Add(line.LineNo))
            {
                issues.Add(Validation("Line numbers must be positive and unique.", line.LineNo));
            }

            if (string.IsNullOrWhiteSpace(line.Description) || line.Description.Trim().Length > 500)
            {
                issues.Add(Validation("Line description is required and must not exceed 500 characters.", line.LineNo));
            }

            if (line.AccountId <= 0)
            {
                issues.Add(Validation("An account is required.", line.LineNo));
            }

            if (!PurchaseMatching.IsValidQuantity(line.Quantity))
            {
                issues.Add(Validation("Quantity must be positive with at most four decimals.", line.LineNo));
            }

            if (line.EstimatedUnitPrice is { } price && (price < 0m || !CurrencyRules.HasScale(price, PurchaseMatching.UnitPriceScale)))
            {
                issues.Add(Validation("Estimated unit price must not be negative and has at most six decimals.", line.LineNo));
            }
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<PurchaseRequisitionSnapshot>(issues))
            : store.CreateRequisitionAsync(actor, command, cancellationToken);
    }

    public Task<PurchasingResult<PurchaseRequisitionSnapshot>> ChangeRequisitionAsync(
        PurchasingActor actor,
        long requisitionId,
        PurchaseRequisitionAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var issues = ValidateChange(requisitionId, Enum.IsDefined(action), expectedRowVersion);
        return issues.Count > 0
            ? Task.FromResult(Invalid<PurchaseRequisitionSnapshot>(issues))
            : store.ChangeRequisitionAsync(actor, requisitionId, action, expectedRowVersion, cancellationToken);
    }

    public Task<PurchasingResult<PurchaseOrderSnapshot>> CreateOrderAsync(
        PurchasingActor actor,
        CreatePurchaseOrderCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<PurchasingIssue>();
        ValidateNumber(command.OrderNo, "Order number", issues);
        if (command.PurchaseRequisitionId is <= 0)
        {
            issues.Add(Validation("The requisition reference is invalid."));
        }

        foreach (var line in command.Lines)
        {
            if (!PurchaseMatching.IsValidQuantity(line.Quantity))
            {
                issues.Add(Validation("Quantity must be positive with at most four decimals.", line.LineNo));
            }

            if (line.UnitPrice < 0m || !CurrencyRules.HasScale(line.UnitPrice, PurchaseMatching.UnitPriceScale))
            {
                issues.Add(Validation("Unit price must not be negative and has at most six decimals.", line.LineNo));
            }

            if (line.TaxCodeId is <= 0)
            {
                issues.Add(Validation("The tax code reference is invalid.", line.LineNo));
            }
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<PurchaseOrderSnapshot>(issues))
            : store.CreateOrderAsync(actor, command, cancellationToken);
    }

    public async Task<PurchasingResult<PurchaseOrderSnapshot>> ChangeOrderAsync(
        PurchasingActor actor,
        long orderId,
        PurchaseOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var issues = ValidateChange(orderId, Enum.IsDefined(action), expectedRowVersion);
        if (issues.Count > 0)
        {
            return Invalid<PurchaseOrderSnapshot>(issues);
        }

        if (action == PurchaseOrderAction.Approve)
        {
            var order = await store.GetOrderAsync(actor.CompanyId, orderId, cancellationToken);
            if (order is null)
            {
                return new PurchasingResult<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.NotFound,
                    null,
                    [new PurchasingIssue(PurchasingIssueCodes.ResourceNotFound, "The purchase order was not found.")]);
            }

            if (order.CreatedByUserId == actor.UserId)
            {
                return new PurchasingResult<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.LifecycleConflict,
                    null,
                    [new PurchasingIssue(PurchasingIssueCodes.SegregationOfDuties, "The user who created the purchase order cannot approve it.")]);
            }

            var approval = await approvalGate.CheckApprovalAsync(actor.CompanyId, order, actor.OccurredAtUtc, cancellationToken);
            if (!approval.IsAllowed)
            {
                return new PurchasingResult<PurchaseOrderSnapshot>(
                    PurchasingOperationStatus.LifecycleConflict,
                    null,
                    [new PurchasingIssue(PurchasingIssueCodes.ApprovalRequired, approval.Message ?? "Purchase order approval requires an approved workflow.")]);
            }
        }

        return await store.ChangeOrderAsync(actor, orderId, action, expectedRowVersion, cancellationToken);
    }

    public Task<PurchasingResult<GoodsReceiptSnapshot>> RecordReceiptAsync(
        PurchasingActor actor,
        RecordGoodsReceiptCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<PurchasingIssue>();
        ValidateNumber(command.ReceiptNo, "Receipt number", issues);
        if (command.PurchaseOrderId <= 0)
        {
            issues.Add(Validation("A purchase order is required."));
        }

        if (command.ReceiptDate == default)
        {
            issues.Add(Validation("Receipt date is required."));
        }

        if (command.Notes is { Length: > 1000 })
        {
            issues.Add(Validation("Notes must not exceed 1000 characters."));
        }

        if (command.Lines.Count == 0)
        {
            issues.Add(Validation("A goods receipt must contain at least one line."));
        }

        if (command.Lines.Select(line => line.PurchaseOrderLineId).Distinct().Count() != command.Lines.Count)
        {
            issues.Add(Validation("Each order line may appear only once in a goods receipt."));
        }

        if (command.Lines.Any(line => line.PurchaseOrderLineId <= 0 || !PurchaseMatching.IsValidQuantity(line.Quantity)))
        {
            issues.Add(Validation("Every receipt line needs an order line and a positive quantity with at most four decimals."));
        }

        if (command.ExpectedOrderRowVersion is not { Length: 8 })
        {
            issues.Add(new PurchasingIssue(PurchasingIssueCodes.ConcurrencyConflict, "The expected 8-byte order rowversion is required."));
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<GoodsReceiptSnapshot>(issues))
            : store.RecordReceiptAsync(actor, command, cancellationToken);
    }

    public Task<SupplierPurchasingProfileSnapshot?> GetProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken) =>
        store.GetProfileAsync(companyId, partyId, cancellationToken);

    public Task<PurchaseRequisitionSnapshot?> GetRequisitionAsync(
        long companyId,
        long requisitionId,
        CancellationToken cancellationToken) =>
        store.GetRequisitionAsync(companyId, requisitionId, cancellationToken);

    public Task<IReadOnlyList<PurchaseRequisitionSnapshot>> ListRequisitionsAsync(
        long companyId,
        int take,
        CancellationToken cancellationToken) =>
        store.ListRequisitionsAsync(companyId, Math.Clamp(take, 1, 500), cancellationToken);

    public Task<PurchaseOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken) =>
        store.GetOrderAsync(companyId, orderId, cancellationToken);

    public Task<IReadOnlyList<PurchaseOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? supplierPartyId,
        int take,
        CancellationToken cancellationToken) =>
        store.ListOrdersAsync(companyId, supplierPartyId, Math.Clamp(take, 1, 500), cancellationToken);

    private static List<PurchasingIssue> ValidateChange(long id, bool actionDefined, byte[] expectedRowVersion)
    {
        var issues = new List<PurchasingIssue>();
        if (id <= 0)
        {
            issues.Add(Validation("A document identifier is required."));
        }

        if (!actionDefined)
        {
            issues.Add(Validation("The requested action is not supported."));
        }

        if (expectedRowVersion is not { Length: 8 })
        {
            issues.Add(new PurchasingIssue(PurchasingIssueCodes.ConcurrencyConflict, "The expected 8-byte rowversion is required."));
        }

        return issues;
    }

    private static void ValidateNumber(string? number, string label, List<PurchasingIssue> issues)
    {
        var trimmed = number?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaximumNumberLength)
        {
            issues.Add(Validation($"{label} is required and must not exceed {MaximumNumberLength} characters."));
        }
    }

    private static PurchasingIssue Validation(string message, int? lineNo = null) =>
        new(PurchasingIssueCodes.ValidationFailed, message, lineNo);

    private static PurchasingResult<T> Invalid<T>(List<PurchasingIssue> issues) =>
        new(PurchasingOperationStatus.ValidationFailed, default, issues);
}
