using System.Data;
using System.Globalization;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Purchasing;

public sealed class EfPurchasingOperationsStore(string? connectionString) : IPurchasingOperationsStore
{
    public const string ProfileSavedEventType = "SUPPLIER_PURCHASING_PROFILE_SAVED";
    public const string RequisitionCreatedEventType = "PURCHASE_REQUISITION_CREATED";
    public const string RequisitionChangedEventType = "PURCHASE_REQUISITION_STATUS_CHANGED";
    public const string OrderCreatedEventType = "PURCHASE_ORDER_CREATED";
    public const string OrderChangedEventType = "PURCHASE_ORDER_STATUS_CHANGED";
    public const string ReceiptRecordedEventType = "GOODS_RECEIPT_RECORDED";

    private readonly string? _connectionString = connectionString;

    public async Task<PurchasingResult<SupplierPurchasingProfileSnapshot>> SaveProfileAsync(
        PurchasingActor actor,
        SaveSupplierPurchasingProfileCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.PartyId, cancellationToken);
        if (party is null || !party.IsActive || party.IsPendingApproval || !SupplierPurchasingRules.IsSupplierRole((PartyType)party.PartyType))
        {
            return Failure<SupplierPurchasingProfileSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.SupplierInvalid,
                "The supplier must be an active, approved Supplier or Both Party of the authenticated company.");
        }

        var currencyCode = (command.DefaultCurrencyCode ?? string.Empty).Trim().ToUpperInvariant();
        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Code == currencyCode, cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return Failure<SupplierPurchasingProfileSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.ValidationFailed,
                "The default currency must be an active currency of the authenticated company.");
        }

        var tolerance = new PurchaseMatchTolerance(command.OverReceiptPercent, command.UnderReceiptPercent, command.PriceVariancePercent);
        var errors = SupplierPurchasingRules.Validate(
            new SupplierPurchasingProfile(
                (PartyType)party.PartyType,
                command.Origin,
                currencyCode,
                command.PaymentTermsNetDays,
                command.CreditLimit,
                command.DefaultMatchingMode,
                tolerance),
            currency.Scale);
        if (errors.Count > 0)
        {
            return Invalid<SupplierPurchasingProfileSnapshot>(errors.Select(error => new PurchasingIssue(PurchasingIssueCodes.ValidationFailed, error)));
        }

        var record = await context.SupplierPurchasingProfiles
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id, cancellationToken);
        string? before = null;
        if (record is null)
        {
            if (command.ExpectedRowVersion is not null)
            {
                return Stale<SupplierPurchasingProfileSnapshot>("The purchasing profile no longer exists.");
            }

            record = new SupplierPurchasingProfileRecord { CompanyId = actor.CompanyId, PartyId = party.Id };
            context.SupplierPurchasingProfiles.Add(record);
        }
        else
        {
            if (command.ExpectedRowVersion is null || !record.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Stale<SupplierPurchasingProfileSnapshot>("Purchasing profile rowversion is stale.");
            }

            before = Describe(record);
        }

        record.Origin = (byte)command.Origin;
        record.DefaultCurrencyCode = currencyCode;
        record.PaymentTermsNetDays = command.PaymentTermsNetDays;
        record.CreditLimit = command.CreditLimit;
        record.DefaultMatchingMode = (byte)command.DefaultMatchingMode;
        record.OverReceiptPercent = command.OverReceiptPercent;
        record.UnderReceiptPercent = command.UnderReceiptPercent;
        record.PriceVariancePercent = command.PriceVariancePercent;
        record.IsActive = command.IsActive;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            context.AuditEvents.Add(Audit(actor, ProfileSavedEventType, "SupplierPurchasingProfile", record.Id, before, Describe(record)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<SupplierPurchasingProfileSnapshot>("Purchasing profile rowversion is stale.");
        }

        return Success(ToSnapshot(record));
    }

    public async Task<SupplierPurchasingProfileSnapshot?> GetProfileAsync(long companyId, long partyId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var record = await context.SupplierPurchasingProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.PartyId == partyId, cancellationToken);
        return record is null ? null : ToSnapshot(record);
    }

    public async Task<PurchasingResult<PurchaseRequisitionSnapshot>> CreateRequisitionAsync(
        PurchasingActor actor,
        CreatePurchaseRequisitionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        if (!await AccountsArePostableAsync(context, actor.CompanyId, command.Lines.Select(line => line.AccountId), cancellationToken))
        {
            return Failure<PurchaseRequisitionSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.ValidationFailed,
                "Every requisition line must use an active posting account of the authenticated company.");
        }

        var number = command.RequisitionNo.Trim();
        if (await context.PurchaseRequisitions.AnyAsync(item => item.CompanyId == actor.CompanyId && item.RequisitionNo == number, cancellationToken))
        {
            return Duplicate<PurchaseRequisitionSnapshot>("Requisition number is already used.");
        }

        var record = new PurchaseRequisitionRecord
        {
            CompanyId = actor.CompanyId,
            RequisitionNo = number,
            RequestDate = command.RequestDate,
            Status = (byte)PurchaseRequisitionStatus.Draft,
            Description = command.Description.Trim(),
            RequestedByUserId = actor.UserId
        };

        try
        {
            context.PurchaseRequisitions.Add(record);
            await context.SaveChangesAsync(cancellationToken);
            context.PurchaseRequisitionLines.AddRange(command.Lines.Select(line => new PurchaseRequisitionLineRecord
            {
                CompanyId = actor.CompanyId,
                PurchaseRequisitionId = record.Id,
                LineNo = line.LineNo,
                Description = line.Description.Trim(),
                AccountId = line.AccountId,
                Quantity = line.Quantity,
                EstimatedUnitPrice = line.EstimatedUnitPrice
            }));
            context.AuditEvents.Add(Audit(actor, RequisitionCreatedEventType, "PurchaseRequisition", record.Id, null, DescribeStatus(record.RequisitionNo, record.Status)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            return Duplicate<PurchaseRequisitionSnapshot>("Requisition number is already used.");
        }

        return Success(await LoadRequisitionAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Requisition was not persisted."));
    }

    public async Task<PurchaseRequisitionSnapshot?> GetRequisitionAsync(long companyId, long requisitionId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadRequisitionAsync(context, companyId, requisitionId, cancellationToken);
    }

    public async Task<IReadOnlyList<PurchaseRequisitionSnapshot>> ListRequisitionsAsync(
        long companyId,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var ids = await context.PurchaseRequisitions
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId)
            .OrderByDescending(item => item.RequestDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var results = new List<PurchaseRequisitionSnapshot>(ids.Length);
        foreach (var id in ids)
        {
            var snapshot = await LoadRequisitionAsync(context, companyId, id, cancellationToken);
            if (snapshot is not null)
            {
                results.Add(snapshot);
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<PurchaseOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? supplierPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var query = context.PurchaseOrders
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (supplierPartyId.HasValue)
        {
            query = query.Where(item => item.SupplierPartyId == supplierPartyId.Value);
        }

        var ids = await query
            .OrderByDescending(item => item.OrderDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var results = new List<PurchaseOrderSnapshot>(ids.Length);
        foreach (var id in ids)
        {
            var snapshot = await LoadOrderAsync(context, companyId, id, cancellationToken);
            if (snapshot is not null)
            {
                results.Add(snapshot);
            }
        }

        return results;
    }

    public async Task<PurchasingResult<PurchaseRequisitionSnapshot>> ChangeRequisitionAsync(
        PurchasingActor actor,
        long requisitionId,
        PurchaseRequisitionAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var record = await context.PurchaseRequisitions
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == requisitionId, cancellationToken);
        if (record is null)
        {
            return NotFound<PurchaseRequisitionSnapshot>("The requisition was not found.");
        }

        if (!record.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Stale<PurchaseRequisitionSnapshot>("Requisition rowversion is stale.");
        }

        var current = (PurchaseRequisitionStatus)record.Status;
        var target = PurchaseDocumentActions.Target(action);
        if (!PurchaseDocumentLifecycle.CanTransition(current, target))
        {
            return Lifecycle<PurchaseRequisitionSnapshot>($"A requisition cannot move from {current} to {target}.");
        }

        if (PurchaseDocumentActions.RequiresSegregationOfDuties(action) && record.RequestedByUserId == actor.UserId)
        {
            return SegregationConflict<PurchaseRequisitionSnapshot>("The requester cannot approve or reject the requisition.");
        }

        var before = DescribeStatus(record.RequisitionNo, record.Status);
        record.Status = (byte)target;
        context.AuditEvents.Add(Audit(actor, RequisitionChangedEventType, "PurchaseRequisition", record.Id, before, DescribeStatus(record.RequisitionNo, record.Status)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<PurchaseRequisitionSnapshot>("Requisition rowversion is stale.");
        }

        return Success(await LoadRequisitionAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Requisition was not found after update."));
    }

    public async Task<PurchasingResult<PurchaseOrderSnapshot>> CreateOrderAsync(
        PurchasingActor actor,
        CreatePurchaseOrderCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var company = await context.Companies.AsNoTracking().SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<PurchaseOrderSnapshot>("The authenticated company was not found.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.SupplierPartyId, cancellationToken);
        if (party is null || !party.IsActive || party.IsPendingApproval || !SupplierPurchasingRules.IsSupplierRole((PartyType)party.PartyType))
        {
            return Failure<PurchaseOrderSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.SupplierInvalid,
                "The supplier must be an active, approved Supplier or Both Party of the authenticated company.");
        }

        var profile = await context.SupplierPurchasingProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id && item.IsActive, cancellationToken);
        if (profile is null)
        {
            return Failure<PurchaseOrderSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.SupplierInvalid,
                "A purchase order requires an active purchasing profile for the supplier.");
        }

        PurchaseRequisitionRecord? requisition = null;
        if (command.PurchaseRequisitionId is { } requisitionId)
        {
            requisition = await context.PurchaseRequisitions
                .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == requisitionId, cancellationToken);
            if (requisition is null ||
                !PurchaseDocumentLifecycle.CanTransition((PurchaseRequisitionStatus)requisition.Status, PurchaseRequisitionStatus.ConvertedToOrder))
            {
                return Lifecycle<PurchaseOrderSnapshot>("Only an approved requisition can be converted to a purchase order.");
            }
        }

        if (!await AccountsArePostableAsync(context, actor.CompanyId, command.Lines.Select(line => line.AccountId), cancellationToken))
        {
            return Failure<PurchaseOrderSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.ValidationFailed,
                "Every order line must use an active posting account of the authenticated company.");
        }

        var taxCodeIds = command.Lines.Where(line => line.TaxCodeId.HasValue).Select(line => line.TaxCodeId!.Value).Distinct().ToArray();
        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(item => item.CompanyId == actor.CompanyId && taxCodeIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        if (taxCodeIds.Any(id => !taxCodes.TryGetValue(id, out var code) || !code.IsActive || code.Direction != (byte)TaxFlowDirection.Input))
        {
            return Failure<PurchaseOrderSnapshot>(
                PurchasingOperationStatus.ValidationFailed,
                PurchasingIssueCodes.ValidationFailed,
                "Order line tax codes must be active input tax codes of the authenticated company.");
        }

        var definition = new PurchaseOrderDefinition(
            party.Id,
            command.OrderDate,
            command.ExpectedDate,
            new CurrencyDefinition(company.BaseCurrencyCode, company.CurrencyScale),
            command.Lines
                .Select(line => new PurchaseOrderLineDefinition(
                    line.LineNo,
                    line.Description,
                    line.AccountId,
                    line.Quantity,
                    line.UnitPrice,
                    line.TaxCodeId is { } id ? taxCodes[id].Code : null))
                .ToArray());
        var errors = PurchaseOrderRules.Validate(definition);
        if (errors.Count > 0)
        {
            return Invalid<PurchaseOrderSnapshot>(errors.Select(error => new PurchasingIssue(PurchasingIssueCodes.ValidationFailed, error)));
        }

        var number = command.OrderNo.Trim();
        if (await context.PurchaseOrders.AnyAsync(item => item.CompanyId == actor.CompanyId && item.OrderNo == number, cancellationToken))
        {
            return Duplicate<PurchaseOrderSnapshot>("Order number is already used.");
        }

        var record = new PurchaseOrderRecord
        {
            CompanyId = actor.CompanyId,
            OrderNo = number,
            SupplierPartyId = party.Id,
            PurchaseRequisitionId = requisition?.Id,
            OrderDate = command.OrderDate,
            ExpectedDate = command.ExpectedDate,
            CurrencyCode = company.BaseCurrencyCode,
            Status = (byte)PurchaseOrderStatus.Draft,
            MatchingMode = profile.DefaultMatchingMode == (byte)PurchaseMatchingMode.ThreeWay
                ? (byte)PurchaseMatchingMode.ThreeWay
                : (byte)PurchaseMatchingMode.TwoWay,
            OverReceiptPercent = profile.OverReceiptPercent,
            UnderReceiptPercent = profile.UnderReceiptPercent,
            PriceVariancePercent = profile.PriceVariancePercent,
            CreatedByUserId = actor.UserId
        };

        try
        {
            context.PurchaseOrders.Add(record);
            await context.SaveChangesAsync(cancellationToken);
            context.PurchaseOrderLines.AddRange(command.Lines.Select(line => new PurchaseOrderLineRecord
            {
                CompanyId = actor.CompanyId,
                PurchaseOrderId = record.Id,
                LineNo = line.LineNo,
                Description = line.Description.Trim(),
                AccountId = line.AccountId,
                TaxCodeId = line.TaxCodeId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice
            }));

            if (requisition is not null)
            {
                var before = DescribeStatus(requisition.RequisitionNo, requisition.Status);
                requisition.Status = (byte)PurchaseRequisitionStatus.ConvertedToOrder;
                context.AuditEvents.Add(Audit(actor, RequisitionChangedEventType, "PurchaseRequisition", requisition.Id, before, DescribeStatus(requisition.RequisitionNo, requisition.Status)));
            }

            context.AuditEvents.Add(Audit(actor, OrderCreatedEventType, "PurchaseOrder", record.Id, null, DescribeStatus(record.OrderNo, record.Status)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<PurchaseOrderSnapshot>("The requisition changed concurrently.");
        }
        catch (DbUpdateException)
        {
            return Duplicate<PurchaseOrderSnapshot>("Order number is already used.");
        }

        return Success(await LoadOrderAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Order was not persisted."));
    }

    public async Task<PurchaseOrderSnapshot?> GetOrderAsync(long companyId, long orderId, CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadOrderAsync(context, companyId, orderId, cancellationToken);
    }

    public async Task<PurchasingResult<PurchaseOrderSnapshot>> ChangeOrderAsync(
        PurchasingActor actor,
        long orderId,
        PurchaseOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var record = await context.PurchaseOrders
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == orderId, cancellationToken);
        if (record is null)
        {
            return NotFound<PurchaseOrderSnapshot>("The purchase order was not found.");
        }

        if (!record.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Stale<PurchaseOrderSnapshot>("Purchase order rowversion is stale.");
        }

        var current = (PurchaseOrderStatus)record.Status;
        var target = PurchaseDocumentActions.Target(action);
        if (!PurchaseDocumentLifecycle.CanTransition(current, target) || current == target)
        {
            return Lifecycle<PurchaseOrderSnapshot>($"A purchase order cannot move from {current} to {target}.");
        }

        if (PurchaseDocumentActions.RequiresSegregationOfDuties(action) && record.CreatedByUserId == actor.UserId)
        {
            return SegregationConflict<PurchaseOrderSnapshot>("The user who created the purchase order cannot approve it.");
        }

        if (action == PurchaseOrderAction.Cancel)
        {
            var progress = await context.PurchaseOrderLines
                .Where(item => item.CompanyId == actor.CompanyId && item.PurchaseOrderId == record.Id)
                .GroupBy(item => item.PurchaseOrderId)
                .Select(group => new { Received = group.Sum(item => item.ReceivedQuantity), Invoiced = group.Sum(item => item.InvoicedQuantity) })
                .SingleOrDefaultAsync(cancellationToken);
            if (progress is not null && !PurchaseDocumentActions.CanCancelOrder(progress.Received, progress.Invoiced))
            {
                return Lifecycle<PurchaseOrderSnapshot>("A purchase order with receipts or invoices cannot be cancelled; close it instead.");
            }
        }

        var before = DescribeStatus(record.OrderNo, record.Status);
        record.Status = (byte)target;
        context.AuditEvents.Add(Audit(actor, OrderChangedEventType, "PurchaseOrder", record.Id, before, DescribeStatus(record.OrderNo, record.Status)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<PurchaseOrderSnapshot>("Purchase order rowversion is stale.");
        }

        return Success(await LoadOrderAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Order was not found after update."));
    }

    public async Task<PurchasingResult<GoodsReceiptSnapshot>> RecordReceiptAsync(
        PurchasingActor actor,
        RecordGoodsReceiptCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var order = await context.PurchaseOrders
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.PurchaseOrderId, cancellationToken);
        if (order is null)
        {
            return NotFound<GoodsReceiptSnapshot>("The purchase order was not found.");
        }

        if (!order.RowVersion.SequenceEqual(command.ExpectedOrderRowVersion))
        {
            return Stale<GoodsReceiptSnapshot>("Purchase order rowversion is stale.");
        }

        if (!PurchaseDocumentLifecycle.AcceptsReceipts((PurchaseOrderStatus)order.Status))
        {
            return Lifecycle<GoodsReceiptSnapshot>("Goods can be received only against an issued purchase order.");
        }

        if (command.ReceiptDate < order.OrderDate)
        {
            return Invalid<GoodsReceiptSnapshot>([new PurchasingIssue(PurchasingIssueCodes.ValidationFailed, "Receipt date must not precede the order date.")]);
        }

        var lines = await context.PurchaseOrderLines
            .Where(item => item.CompanyId == actor.CompanyId && item.PurchaseOrderId == order.Id)
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        var tolerance = new PurchaseMatchTolerance(order.OverReceiptPercent, order.UnderReceiptPercent, order.PriceVariancePercent);
        var issues = new List<PurchasingIssue>();
        foreach (var receiptLine in command.Lines)
        {
            if (!lines.TryGetValue(receiptLine.PurchaseOrderLineId, out var orderLine))
            {
                issues.Add(new PurchasingIssue(PurchasingIssueCodes.ReceiptRejected, "The order line does not belong to the purchase order."));
                continue;
            }

            var evaluation = PurchaseMatching.EvaluateReceipt(orderLine.Quantity, orderLine.ReceivedQuantity, receiptLine.Quantity, tolerance);
            if (!evaluation.IsAccepted)
            {
                issues.AddRange(evaluation.Errors.Select(error => new PurchasingIssue(PurchasingIssueCodes.ReceiptRejected, error, orderLine.LineNo)));
                continue;
            }

            orderLine.ReceivedQuantity = evaluation.ReceivedAfterQuantity;
        }

        if (issues.Count > 0)
        {
            return Invalid<GoodsReceiptSnapshot>(issues);
        }

        var number = command.ReceiptNo.Trim();
        if (await context.GoodsReceipts.AnyAsync(item => item.CompanyId == actor.CompanyId && item.ReceiptNo == number, cancellationToken))
        {
            return Duplicate<GoodsReceiptSnapshot>("Receipt number is already used.");
        }

        var statusAfter = PurchaseDocumentLifecycle.StatusAfterReceipt(
            lines.Values.Select(line => PurchaseMatching.ClassifyFulfilment(line.Quantity, line.ReceivedQuantity, tolerance)).ToArray());
        var before = DescribeStatus(order.OrderNo, order.Status);
        order.Status = (byte)statusAfter;

        var receipt = new GoodsReceiptRecord
        {
            CompanyId = actor.CompanyId,
            ReceiptNo = number,
            PurchaseOrderId = order.Id,
            ReceiptDate = command.ReceiptDate,
            Notes = string.IsNullOrWhiteSpace(command.Notes) ? null : command.Notes.Trim(),
            ReceivedByUserId = actor.UserId
        };

        try
        {
            context.GoodsReceipts.Add(receipt);
            await context.SaveChangesAsync(cancellationToken);
            context.GoodsReceiptLines.AddRange(command.Lines.Select(line => new GoodsReceiptLineRecord
            {
                CompanyId = actor.CompanyId,
                GoodsReceiptId = receipt.Id,
                PurchaseOrderId = order.Id,
                PurchaseOrderLineId = line.PurchaseOrderLineId,
                Quantity = line.Quantity
            }));
            context.AuditEvents.Add(Audit(actor, ReceiptRecordedEventType, "GoodsReceipt", receipt.Id, before, DescribeStatus(order.OrderNo, order.Status)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<GoodsReceiptSnapshot>("The purchase order changed concurrently; retry the receipt.");
        }
        catch (DbUpdateException)
        {
            return Duplicate<GoodsReceiptSnapshot>("Receipt number is already used.");
        }

        return Success(new GoodsReceiptSnapshot(receipt.Id, receipt.ReceiptNo, order.Id, receipt.ReceiptDate, statusAfter, command.Lines));
    }

    private static async Task<bool> AccountsArePostableAsync(
        LedgerFlowDbContext context,
        long companyId,
        IEnumerable<long> accountIds,
        CancellationToken cancellationToken)
    {
        var ids = accountIds.Distinct().ToArray();
        var count = await context.Accounts.CountAsync(
            item => item.CompanyId == companyId && ids.Contains(item.Id) && item.IsActive && item.IsPostingAccount,
            cancellationToken);
        return count == ids.Length;
    }

    private static async Task<PurchaseRequisitionSnapshot?> LoadRequisitionAsync(
        LedgerFlowDbContext context,
        long companyId,
        long requisitionId,
        CancellationToken cancellationToken)
    {
        var record = await context.PurchaseRequisitions
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == requisitionId, cancellationToken);
        if (record is null)
        {
            return null;
        }

        var lines = await context.PurchaseRequisitionLines
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.PurchaseRequisitionId == requisitionId)
            .OrderBy(item => item.LineNo)
            .Select(item => new PurchaseRequisitionLineCommand(item.LineNo, item.Description, item.AccountId, item.Quantity, item.EstimatedUnitPrice))
            .ToArrayAsync(cancellationToken);

        return new PurchaseRequisitionSnapshot(
            record.Id,
            record.RequisitionNo,
            record.RequestDate,
            (PurchaseRequisitionStatus)record.Status,
            record.Description,
            record.RequestedByUserId,
            lines,
            record.RowVersion);
    }

    private static async Task<PurchaseOrderSnapshot?> LoadOrderAsync(
        LedgerFlowDbContext context,
        long companyId,
        long orderId,
        CancellationToken cancellationToken)
    {
        var record = await context.PurchaseOrders
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == orderId, cancellationToken);
        if (record is null)
        {
            return null;
        }

        var scale = await context.Companies
            .AsNoTracking()
            .Where(item => item.Id == companyId)
            .Select(item => item.CurrencyScale)
            .SingleAsync(cancellationToken);
        var lines = (await context.PurchaseOrderLines
                .AsNoTracking()
                .Where(item => item.CompanyId == companyId && item.PurchaseOrderId == orderId)
                .OrderBy(item => item.LineNo)
                .ToArrayAsync(cancellationToken))
            .Select(item => new PurchaseOrderLineSnapshot(
                item.Id,
                item.LineNo,
                item.Description,
                item.AccountId,
                item.TaxCodeId,
                item.Quantity,
                item.UnitPrice,
                PurchaseOrderRules.LineAmount(item.Quantity, item.UnitPrice, scale),
                item.ReceivedQuantity,
                item.InvoicedQuantity))
            .ToArray();

        return new PurchaseOrderSnapshot(
            record.Id,
            record.OrderNo,
            record.SupplierPartyId,
            record.PurchaseRequisitionId,
            record.OrderDate,
            record.ExpectedDate,
            record.CurrencyCode,
            (PurchaseOrderStatus)record.Status,
            (PurchaseMatchingMode)record.MatchingMode,
            new PurchaseMatchTolerance(record.OverReceiptPercent, record.UnderReceiptPercent, record.PriceVariancePercent),
            record.CreatedByUserId,
            lines.Sum(line => line.Amount),
            lines,
            record.RowVersion);
    }

    private static SupplierPurchasingProfileSnapshot ToSnapshot(SupplierPurchasingProfileRecord record) =>
        new(
            record.Id,
            record.PartyId,
            (SupplierOrigin)record.Origin,
            record.DefaultCurrencyCode,
            record.PaymentTermsNetDays,
            record.CreditLimit,
            (PurchaseMatchingMode)record.DefaultMatchingMode,
            record.OverReceiptPercent,
            record.UnderReceiptPercent,
            record.PriceVariancePercent,
            record.IsActive,
            record.RowVersion);

    private static AuditEvent Audit(PurchasingActor actor, string eventType, string entityType, long entityId, string? before, string after) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = entityType,
            EntityId = entityId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = before,
            AfterJson = after
        };

    private static string Describe(SupplierPurchasingProfileRecord record) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"partyId":{{record.PartyId}},"origin":{{record.Origin}},"currency":"{{record.DefaultCurrencyCode}}","netDays":{{record.PaymentTermsNetDays}},"matchingMode":{{record.DefaultMatchingMode}},"overReceipt":"{{record.OverReceiptPercent:0.0000}}","underReceipt":"{{record.UnderReceiptPercent:0.0000}}","priceVariance":"{{record.PriceVariancePercent:0.0000}}","isActive":{{(record.IsActive ? "true" : "false")}}}""");

    private static string DescribeStatus(string number, byte status) =>
        string.Create(CultureInfo.InvariantCulture, $$"""{"number":"{{number}}","status":{{status}}}""");

    private static PurchasingResult<T> Success<T>(T value) => new(PurchasingOperationStatus.Success, value, []);

    private static PurchasingResult<T> Invalid<T>(IEnumerable<PurchasingIssue> issues) =>
        new(PurchasingOperationStatus.ValidationFailed, default, issues.ToArray());

    private static PurchasingResult<T> Failure<T>(PurchasingOperationStatus status, string code, string message) =>
        new(status, default, [new PurchasingIssue(code, message)]);

    private static PurchasingResult<T> NotFound<T>(string message) =>
        Failure<T>(PurchasingOperationStatus.NotFound, PurchasingIssueCodes.ResourceNotFound, message);

    private static PurchasingResult<T> Stale<T>(string message) =>
        Failure<T>(PurchasingOperationStatus.ConcurrencyConflict, PurchasingIssueCodes.ConcurrencyConflict, message);

    private static PurchasingResult<T> Lifecycle<T>(string message) =>
        Failure<T>(PurchasingOperationStatus.LifecycleConflict, PurchasingIssueCodes.LifecycleConflict, message);

    private static PurchasingResult<T> SegregationConflict<T>(string message) =>
        Failure<T>(PurchasingOperationStatus.LifecycleConflict, PurchasingIssueCodes.SegregationOfDuties, message);

    private static PurchasingResult<T> Duplicate<T>(string message) =>
        Failure<T>(PurchasingOperationStatus.Duplicate, PurchasingIssueCodes.DuplicateNumber, message);

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow SQL Server connection string is required.");
        }

        return new LedgerFlowDbContext(
            new DbContextOptionsBuilder<LedgerFlowDbContext>()
                .UseSqlServer(_connectionString)
                .Options);
    }
}
