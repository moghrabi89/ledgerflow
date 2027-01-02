using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Sales;

namespace LedgerFlow.Application.Sales;

public static class SalesIssueCodes
{
    public const string ValidationFailed = "VALIDATION_FAILED";
    public const string ResourceNotFound = "RESOURCE_NOT_FOUND";
    public const string DuplicateNumber = "SALES_DUPLICATE_NUMBER";
    public const string LifecycleConflict = "LIFECYCLE_CONFLICT";
    public const string ConcurrencyConflict = "CONCURRENCY_CONFLICT";
    public const string SegregationOfDuties = "SALES_SEGREGATION_OF_DUTIES";
    public const string ApprovalRequired = "SALES_ORDER_APPROVAL_REQUIRED";
    public const string CustomerInvalid = "SALES_CUSTOMER_INVALID";
}

public enum SalesOperationStatus
{
    Success = 0,
    NotFound = 1,
    ValidationFailed = 2,
    Duplicate = 3,
    LifecycleConflict = 4,
    ConcurrencyConflict = 5
}

public sealed record SalesIssue(string Code, string Message, int? LineNo = null);

public sealed record SalesResult<T>(
    SalesOperationStatus Status,
    T? Value,
    IReadOnlyList<SalesIssue> Issues);

public sealed record SaveCustomerSalesProfileCommand(
    long PartyId,
    CustomerOrigin Origin,
    string DefaultCurrencyCode,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    CustomerCreditPolicy CreditPolicy,
    bool IsActive,
    byte[]? ExpectedRowVersion);

public sealed record CustomerSalesProfileSnapshot(
    long Id,
    long PartyId,
    CustomerOrigin Origin,
    string DefaultCurrencyCode,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    CustomerCreditPolicy CreditPolicy,
    bool IsActive,
    byte[] RowVersion);

public sealed record SalesQuotationLineCommand(
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreateSalesQuotationCommand(
    string QuotationNo,
    long CustomerPartyId,
    DateOnly QuotationDate,
    DateOnly ValidUntilDate,
    string? Description,
    IReadOnlyList<SalesQuotationLineCommand> Lines);

public sealed record SalesQuotationLineSnapshot(
    long Id,
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount);

public sealed record SalesQuotationSnapshot(
    long Id,
    string QuotationNo,
    long CustomerPartyId,
    DateOnly QuotationDate,
    DateOnly ValidUntilDate,
    string CurrencyCode,
    SalesQuotationStatus Status,
    string? Description,
    long CreatedByUserId,
    long? ConvertedSalesOrderId,
    decimal GrossTotal,
    IReadOnlyList<SalesQuotationLineSnapshot> Lines,
    byte[] RowVersion);

public sealed record SalesOrderLineCommand(
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreateSalesOrderCommand(
    string OrderNo,
    long CustomerPartyId,
    long? SalesQuotationId,
    DateOnly OrderDate,
    DateOnly? RequestedDeliveryDate,
    string? Description,
    IReadOnlyList<SalesOrderLineCommand> Lines);

public sealed record SalesOrderLineSnapshot(
    long Id,
    int LineNo,
    string Description,
    long RevenueAccountId,
    long? TaxCodeId,
    decimal Quantity,
    decimal UnitPrice,
    decimal Amount,
    decimal InvoicedQuantity);

public sealed record SalesOrderSnapshot(
    long Id,
    string OrderNo,
    long CustomerPartyId,
    long? SalesQuotationId,
    DateOnly OrderDate,
    DateOnly? RequestedDeliveryDate,
    string CurrencyCode,
    SalesOrderStatus Status,
    string? Description,
    int NetPaymentTermsDays,
    decimal? CreditLimit,
    CustomerCreditPolicy CreditPolicy,
    long CreatedByUserId,
    decimal GrossTotal,
    IReadOnlyList<SalesOrderLineSnapshot> Lines,
    byte[] RowVersion);

public sealed record SalesOrderApprovalResult(bool IsAllowed, string? Message);

public interface ISalesOrderApprovalGate
{
    Task<SalesOrderApprovalResult> CheckApprovalAsync(
        long companyId,
        SalesOrderSnapshot order,
        DateTime occurredAtUtc,
        CancellationToken cancellationToken);
}

public interface ISalesOperationsStore
{
    Task<SalesResult<CustomerSalesProfileSnapshot>> SaveCustomerProfileAsync(
        SalesActor actor,
        SaveCustomerSalesProfileCommand command,
        CancellationToken cancellationToken);

    Task<CustomerSalesProfileSnapshot?> GetCustomerProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken);

    Task<SalesResult<SalesQuotationSnapshot>> CreateQuotationAsync(
        SalesActor actor,
        CreateSalesQuotationCommand command,
        CancellationToken cancellationToken);

    Task<SalesQuotationSnapshot?> GetQuotationAsync(
        long companyId,
        long quotationId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SalesQuotationSnapshot>> ListQuotationsAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken);

    Task<SalesResult<SalesQuotationSnapshot>> TransitionQuotationAsync(
        SalesActor actor,
        long quotationId,
        SalesQuotationAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);

    Task<SalesResult<SalesOrderSnapshot>> CreateOrderAsync(
        SalesActor actor,
        CreateSalesOrderCommand command,
        CancellationToken cancellationToken);

    Task<SalesOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<SalesOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken);

    Task<SalesResult<SalesOrderSnapshot>> TransitionOrderAsync(
        SalesActor actor,
        long orderId,
        SalesOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken);
}

public sealed class SalesOperationsService(ISalesOperationsStore store, ISalesOrderApprovalGate approvalGate)
{
    public const int MaximumNumberLength = 30;
    public const int MaximumDescriptionLength = 1000;
    public const int MaximumLineDescriptionLength = 500;

    public Task<SalesResult<CustomerSalesProfileSnapshot>> SaveCustomerProfileAsync(
        SalesActor actor,
        SaveCustomerSalesProfileCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var issues = new List<SalesIssue>();
        if (command.PartyId <= 0)
        {
            issues.Add(Validation("A customer Party is required."));
        }

        if (!Enum.IsDefined(command.Origin) || !Enum.IsDefined(command.CreditPolicy))
        {
            issues.Add(Validation("Customer origin and credit policy must be supported values."));
        }

        var currencyCode = (command.DefaultCurrencyCode ?? string.Empty).Trim().ToUpperInvariant();
        if (!CurrencyRules.IsCanonicalCurrencyCode(currencyCode))
        {
            issues.Add(Validation("Default currency code must contain exactly three uppercase ASCII letters."));
        }

        if (!CustomerSalesProfileRules.IsValidPaymentTerms(command.NetPaymentTermsDays))
        {
            issues.Add(Validation($"Payment terms must be between 0 and {CustomerSalesProfileRules.MaximumPaymentTermsDays} days."));
        }

        if (command.CreditLimit is < 0m)
        {
            issues.Add(Validation("Credit limit must not be negative."));
        }

        if (command.ExpectedRowVersion is { Length: not 8 })
        {
            issues.Add(new SalesIssue(SalesIssueCodes.ConcurrencyConflict, "The expected rowversion must be 8 bytes."));
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<CustomerSalesProfileSnapshot>(issues))
            : store.SaveCustomerProfileAsync(actor, command, cancellationToken);
    }

    public Task<CustomerSalesProfileSnapshot?> GetCustomerProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken) =>
        store.GetCustomerProfileAsync(companyId, partyId, cancellationToken);

    public Task<SalesResult<SalesQuotationSnapshot>> CreateQuotationAsync(
        SalesActor actor,
        CreateSalesQuotationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<SalesIssue>();
        ValidateNumber(command.QuotationNo, "Quotation number", issues);

        if (command.CustomerPartyId <= 0)
        {
            issues.Add(Validation("A customer Party is required."));
        }

        if (command.QuotationDate == default)
        {
            issues.Add(Validation("Quotation date is required."));
        }

        if (command.ValidUntilDate == default)
        {
            issues.Add(Validation("Valid until date is required."));
        }
        else if (command.QuotationDate != default && command.ValidUntilDate < command.QuotationDate)
        {
            issues.Add(Validation("Valid until date must not precede the quotation date."));
        }

        if (command.Description is not null && command.Description.Trim().Length > MaximumDescriptionLength)
        {
            issues.Add(Validation($"Description must not exceed {MaximumDescriptionLength} characters."));
        }

        if (command.Lines.Count is 0 or > SalesOrderRules.MaximumLines)
        {
            issues.Add(Validation($"A sales quotation must contain between 1 and {SalesOrderRules.MaximumLines} lines."));
        }

        var seen = new HashSet<int>();
        foreach (var line in command.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.LineNo <= 0 || !seen.Add(line.LineNo))
            {
                issues.Add(Validation("Line numbers must be positive and unique.", line.LineNo));
            }

            var descriptionLength = line.Description?.Trim().Length ?? 0;
            if (descriptionLength is < 1 or > MaximumLineDescriptionLength)
            {
                issues.Add(Validation($"Line description is required and must not exceed {MaximumLineDescriptionLength} characters.", line.LineNo));
            }

            if (line.RevenueAccountId <= 0)
            {
                issues.Add(Validation("A revenue account is required.", line.LineNo));
            }

            if (line.TaxCodeId is <= 0)
            {
                issues.Add(Validation("The tax code reference is invalid.", line.LineNo));
            }

            if (!SalesOrderRules.IsValidQuantity(line.Quantity))
            {
                issues.Add(Validation("Quantity must be positive with at most four decimals.", line.LineNo));
            }

            if (!SalesOrderRules.IsValidUnitPrice(line.UnitPrice))
            {
                issues.Add(Validation("Unit price must not be negative and has at most six decimals.", line.LineNo));
            }
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<SalesQuotationSnapshot>(issues))
            : store.CreateQuotationAsync(actor, command, cancellationToken);
    }

    public Task<SalesQuotationSnapshot?> GetQuotationAsync(
        long companyId,
        long quotationId,
        CancellationToken cancellationToken) =>
        store.GetQuotationAsync(companyId, quotationId, cancellationToken);

    public Task<IReadOnlyList<SalesQuotationSnapshot>> ListQuotationsAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken) =>
        store.ListQuotationsAsync(companyId, customerPartyId, Math.Clamp(take, 1, 500), cancellationToken);

    public Task<IReadOnlyList<SalesOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken) =>
        store.ListOrdersAsync(companyId, customerPartyId, Math.Clamp(take, 1, 500), cancellationToken);

    public async Task<SalesResult<SalesQuotationSnapshot>> TransitionQuotationAsync(
        SalesActor actor,
        long quotationId,
        SalesQuotationAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var issues = ValidateTransition(quotationId, Enum.IsDefined(action), expectedRowVersion);
        if (issues.Count > 0)
        {
            return Invalid<SalesQuotationSnapshot>(issues);
        }

        if (action == SalesQuotationAction.ConvertToOrder)
        {
            return new SalesResult<SalesQuotationSnapshot>(
                SalesOperationStatus.LifecycleConflict,
                null,
                [new SalesIssue(SalesIssueCodes.LifecycleConflict, "A sales quotation is converted by creating a sales order referencing it.")]);
        }

        if (SalesDocumentLifecycle.RequiresSegregationOfDuties(action))
        {
            var quotation = await store.GetQuotationAsync(actor.CompanyId, quotationId, cancellationToken);
            if (quotation is null)
            {
                return new SalesResult<SalesQuotationSnapshot>(
                    SalesOperationStatus.NotFound,
                    null,
                    [new SalesIssue(SalesIssueCodes.ResourceNotFound, "The sales quotation was not found.")]);
            }

            if (!SalesDocumentLifecycle.CanPerformAction(action, quotation.CreatedByUserId, actor.UserId))
            {
                return new SalesResult<SalesQuotationSnapshot>(
                    SalesOperationStatus.LifecycleConflict,
                    null,
                    [new SalesIssue(SalesIssueCodes.SegregationOfDuties, "The user who created the sales quotation cannot approve or reject it.")]);
            }
        }

        return await store.TransitionQuotationAsync(actor, quotationId, action, expectedRowVersion, cancellationToken);
    }

    public Task<SalesResult<SalesOrderSnapshot>> CreateOrderAsync(
        SalesActor actor,
        CreateSalesOrderCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(command.Lines);

        var issues = new List<SalesIssue>();
        ValidateNumber(command.OrderNo, "Order number", issues);

        if (command.CustomerPartyId <= 0)
        {
            issues.Add(Validation("A customer Party is required."));
        }

        if (command.SalesQuotationId is <= 0)
        {
            issues.Add(Validation("The quotation reference is invalid."));
        }

        if (command.OrderDate == default)
        {
            issues.Add(Validation("Order date is required."));
        }

        if (command.RequestedDeliveryDate is { } deliveryDate && command.OrderDate != default && deliveryDate < command.OrderDate)
        {
            issues.Add(Validation("Requested delivery date must not precede the order date."));
        }

        if (command.Description is not null && command.Description.Trim().Length > MaximumDescriptionLength)
        {
            issues.Add(Validation($"Description must not exceed {MaximumDescriptionLength} characters."));
        }

        if (command.Lines.Count is 0 or > SalesOrderRules.MaximumLines)
        {
            issues.Add(Validation($"A sales order must contain between 1 and {SalesOrderRules.MaximumLines} lines."));
        }

        var seen = new HashSet<int>();
        foreach (var line in command.Lines)
        {
            ArgumentNullException.ThrowIfNull(line);

            if (line.LineNo <= 0 || !seen.Add(line.LineNo))
            {
                issues.Add(Validation("Line numbers must be positive and unique.", line.LineNo));
            }

            var descriptionLength = line.Description?.Trim().Length ?? 0;
            if (descriptionLength is < 1 or > MaximumLineDescriptionLength)
            {
                issues.Add(Validation($"Line description is required and must not exceed {MaximumLineDescriptionLength} characters.", line.LineNo));
            }

            if (line.RevenueAccountId <= 0)
            {
                issues.Add(Validation("A revenue account is required.", line.LineNo));
            }

            if (line.TaxCodeId is <= 0)
            {
                issues.Add(Validation("The tax code reference is invalid.", line.LineNo));
            }

            if (!SalesOrderRules.IsValidQuantity(line.Quantity))
            {
                issues.Add(Validation("Quantity must be positive with at most four decimals.", line.LineNo));
            }

            if (!SalesOrderRules.IsValidUnitPrice(line.UnitPrice))
            {
                issues.Add(Validation("Unit price must not be negative and has at most six decimals.", line.LineNo));
            }
        }

        return issues.Count > 0
            ? Task.FromResult(Invalid<SalesOrderSnapshot>(issues))
            : store.CreateOrderAsync(actor, command, cancellationToken);
    }

    public Task<SalesOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken) =>
        store.GetOrderAsync(companyId, orderId, cancellationToken);

    public async Task<SalesResult<SalesOrderSnapshot>> TransitionOrderAsync(
        SalesActor actor,
        long orderId,
        SalesOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);

        var issues = ValidateTransition(orderId, Enum.IsDefined(action), expectedRowVersion);
        if (issues.Count > 0)
        {
            return Invalid<SalesOrderSnapshot>(issues);
        }

        if (SalesDocumentLifecycle.RequiresSegregationOfDuties(action))
        {
            var order = await store.GetOrderAsync(actor.CompanyId, orderId, cancellationToken);
            if (order is null)
            {
                return new SalesResult<SalesOrderSnapshot>(
                    SalesOperationStatus.NotFound,
                    null,
                    [new SalesIssue(SalesIssueCodes.ResourceNotFound, "The sales order was not found.")]);
            }

            if (!SalesDocumentLifecycle.CanPerformAction(action, order.CreatedByUserId, actor.UserId))
            {
                return new SalesResult<SalesOrderSnapshot>(
                    SalesOperationStatus.LifecycleConflict,
                    null,
                    [new SalesIssue(SalesIssueCodes.SegregationOfDuties, "The user who created the sales order cannot approve or reject it.")]);
            }

            if (action == SalesOrderAction.Approve)
            {
                var approval = await approvalGate.CheckApprovalAsync(actor.CompanyId, order, actor.OccurredAtUtc, cancellationToken);
                if (!approval.IsAllowed)
                {
                    return new SalesResult<SalesOrderSnapshot>(
                        SalesOperationStatus.LifecycleConflict,
                        null,
                        [new SalesIssue(SalesIssueCodes.ApprovalRequired, approval.Message ?? "Sales order approval requires an approved workflow.")]);
                }
            }
        }

        return await store.TransitionOrderAsync(actor, orderId, action, expectedRowVersion, cancellationToken);
    }

    private static List<SalesIssue> ValidateTransition(long id, bool actionDefined, byte[] expectedRowVersion)
    {
        var issues = new List<SalesIssue>();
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
            issues.Add(new SalesIssue(SalesIssueCodes.ConcurrencyConflict, "The expected 8-byte rowversion is required."));
        }

        return issues;
    }

    private static void ValidateNumber(string? number, string label, List<SalesIssue> issues)
    {
        var trimmed = number?.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaximumNumberLength)
        {
            issues.Add(Validation($"{label} is required and must not exceed {MaximumNumberLength} characters."));
        }
    }

    private static SalesIssue Validation(string message, int? lineNo = null) =>
        new(SalesIssueCodes.ValidationFailed, message, lineNo);

    private static SalesResult<T> Invalid<T>(List<SalesIssue> issues) =>
        new(SalesOperationStatus.ValidationFailed, default, issues);
}
