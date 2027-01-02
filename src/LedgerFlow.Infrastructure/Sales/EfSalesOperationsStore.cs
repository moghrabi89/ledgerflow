using System.Data;
using System.Globalization;
using LedgerFlow.Application.Sales;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Sales;

public sealed class EfSalesOperationsStore(string? connectionString) : ISalesOperationsStore
{
    public const string CustomerProfileSavedEventType = "CUSTOMER_SALES_PROFILE_SAVED";
    public const string QuotationCreatedEventType = "SALES_QUOTATION_CREATED";
    public const string QuotationTransitionedEventType = "SALES_QUOTATION_TRANSITIONED";
    public const string OrderCreatedEventType = "SALES_ORDER_CREATED";
    public const string OrderTransitionedEventType = "SALES_ORDER_TRANSITIONED";

    private readonly string? _connectionString = connectionString;

    public async Task<SalesResult<CustomerSalesProfileSnapshot>> SaveCustomerProfileAsync(
        SalesActor actor,
        SaveCustomerSalesProfileCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<CustomerSalesProfileSnapshot>("The authenticated company was not found.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.PartyId, cancellationToken);
        if (party is null || !party.IsActive || party.IsPendingApproval || !CustomerSalesProfileRules.IsCustomerRole((PartyType)party.PartyType))
        {
            return Failure<CustomerSalesProfileSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.CustomerInvalid,
                "The customer must be an active, approved Customer or Both Party of the authenticated company.");
        }

        var currencyCode = (command.DefaultCurrencyCode ?? string.Empty).Trim().ToUpperInvariant();
        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Code == currencyCode, cancellationToken);
        if (currency is null || !currency.IsActive || !string.Equals(currency.Code, company.BaseCurrencyCode, StringComparison.Ordinal))
        {
            return Failure<CustomerSalesProfileSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "The default currency must be the active base currency of the authenticated company.");
        }

        var errors = CustomerSalesProfileRules.Validate(
            new CustomerSalesProfile(
                (PartyType)party.PartyType,
                command.Origin,
                currencyCode,
                command.NetPaymentTermsDays,
                command.CreditLimit,
                command.CreditPolicy),
            currency.Scale);
        if (errors.Count > 0)
        {
            return Invalid<CustomerSalesProfileSnapshot>(errors.Select(error => new SalesIssue(SalesIssueCodes.ValidationFailed, error)));
        }

        var record = await context.CustomerSalesProfiles
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id, cancellationToken);
        string? before = null;
        if (record is null)
        {
            if (command.ExpectedRowVersion is not null)
            {
                return Stale<CustomerSalesProfileSnapshot>("The customer sales profile no longer exists.");
            }

            record = new CustomerSalesProfileRecord
            {
                CompanyId = actor.CompanyId,
                PartyId = party.Id,
                CreatedAtUtc = actor.OccurredAtUtc
            };
            context.CustomerSalesProfiles.Add(record);
        }
        else
        {
            if (command.ExpectedRowVersion is null || !record.RowVersion.SequenceEqual(command.ExpectedRowVersion))
            {
                return Stale<CustomerSalesProfileSnapshot>("Customer sales profile rowversion is stale.");
            }

            before = DescribeProfile(record);
            record.UpdatedAtUtc = actor.OccurredAtUtc;
        }

        record.Origin = (byte)command.Origin;
        record.DefaultCurrencyCode = currencyCode;
        record.PaymentTermsNetDays = command.NetPaymentTermsDays;
        record.CreditLimit = command.CreditLimit;
        record.CreditPolicy = (byte)command.CreditPolicy;
        record.IsActive = command.IsActive;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            context.AuditEvents.Add(Audit(actor, CustomerProfileSavedEventType, "CustomerSalesProfile", record.Id, before, DescribeProfile(record)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<CustomerSalesProfileSnapshot>("Customer sales profile rowversion is stale.");
        }

        return Success(ToProfileSnapshot(record));
    }

    public async Task<CustomerSalesProfileSnapshot?> GetCustomerProfileAsync(
        long companyId,
        long partyId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        var record = await context.CustomerSalesProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.PartyId == partyId, cancellationToken);
        return record is null ? null : ToProfileSnapshot(record);
    }

    public async Task<SalesResult<SalesQuotationSnapshot>> CreateQuotationAsync(
        SalesActor actor,
        CreateSalesQuotationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<SalesQuotationSnapshot>("The authenticated company was not found.");
        }

        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Code == company.BaseCurrencyCode, cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return Failure<SalesQuotationSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "The company base currency must be active.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.CustomerPartyId, cancellationToken);
        if (party is null || !party.IsActive || party.IsPendingApproval || !CustomerSalesProfileRules.IsCustomerRole((PartyType)party.PartyType))
        {
            return Failure<SalesQuotationSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.CustomerInvalid,
                "The customer must be an active, approved Customer or Both Party of the authenticated company.");
        }

        if (!await RevenueAccountsArePostableAsync(context, actor.CompanyId, command.Lines.Select(line => line.RevenueAccountId), cancellationToken))
        {
            return Failure<SalesQuotationSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "Every quotation line must use an active posting revenue account of the authenticated company.");
        }

        var taxCodes = await LoadOutputTaxCodesAsync(
            context,
            actor.CompanyId,
            command.Lines.Where(line => line.TaxCodeId.HasValue).Select(line => line.TaxCodeId!.Value),
            cancellationToken);
        if (taxCodes is null)
        {
            return Failure<SalesQuotationSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "Quotation line tax codes must be active output tax codes of the authenticated company.");
        }

        var number = command.QuotationNo.Trim();
        if (await context.SalesQuotations.AnyAsync(item => item.CompanyId == actor.CompanyId && item.QuotationNo == number, cancellationToken))
        {
            return Duplicate<SalesQuotationSnapshot>("Quotation number is already used.");
        }

        var record = new SalesQuotation
        {
            CompanyId = actor.CompanyId,
            QuotationNo = number,
            CustomerPartyId = party.Id,
            QuotationDate = command.QuotationDate,
            ValidUntilDate = command.ValidUntilDate,
            CurrencyCode = currency.Code,
            Status = (byte)SalesQuotationStatus.Draft,
            Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        try
        {
            context.SalesQuotations.Add(record);
            await context.SaveChangesAsync(cancellationToken);
            context.SalesQuotationLines.AddRange(command.Lines.Select(line => new SalesQuotationLine
            {
                CompanyId = actor.CompanyId,
                SalesQuotationId = record.Id,
                LineNo = line.LineNo,
                Description = line.Description.Trim(),
                RevenueAccountId = line.RevenueAccountId,
                TaxCodeId = line.TaxCodeId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice
            }));
            context.AuditEvents.Add(Audit(actor, QuotationCreatedEventType, "SalesQuotation", record.Id, null, DescribeStatus(record.QuotationNo, record.Status)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is not DbUpdateConcurrencyException)
        {
            return Duplicate<SalesQuotationSnapshot>("Quotation number is already used.");
        }

        return Success(await LoadQuotationAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Quotation was not persisted."));
    }

    public async Task<SalesQuotationSnapshot?> GetQuotationAsync(
        long companyId,
        long quotationId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadQuotationAsync(context, companyId, quotationId, cancellationToken);
    }

    public async Task<IReadOnlyList<SalesQuotationSnapshot>> ListQuotationsAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var query = context.SalesQuotations
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (customerPartyId.HasValue)
        {
            query = query.Where(item => item.CustomerPartyId == customerPartyId.Value);
        }

        var ids = await query
            .OrderByDescending(item => item.QuotationDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var results = new List<SalesQuotationSnapshot>(ids.Length);
        foreach (var id in ids)
        {
            var snapshot = await LoadQuotationAsync(context, companyId, id, cancellationToken);
            if (snapshot is not null)
            {
                results.Add(snapshot);
            }
        }

        return results;
    }

    public async Task<IReadOnlyList<SalesOrderSnapshot>> ListOrdersAsync(
        long companyId,
        long? customerPartyId,
        int take,
        CancellationToken cancellationToken)
    {
        var clampedTake = Math.Clamp(take, 1, 500);
        await using var context = CreateContext();
        var query = context.SalesOrders
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId);

        if (customerPartyId.HasValue)
        {
            query = query.Where(item => item.CustomerPartyId == customerPartyId.Value);
        }

        var ids = await query
            .OrderByDescending(item => item.OrderDate)
            .ThenByDescending(item => item.Id)
            .Take(clampedTake)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var results = new List<SalesOrderSnapshot>(ids.Length);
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

    public async Task<SalesResult<SalesQuotationSnapshot>> TransitionQuotationAsync(
        SalesActor actor,
        long quotationId,
        SalesQuotationAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var record = await context.SalesQuotations
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == quotationId, cancellationToken);
        if (record is null)
        {
            return NotFound<SalesQuotationSnapshot>("The sales quotation was not found.");
        }

        if (!record.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Stale<SalesQuotationSnapshot>("Sales quotation rowversion is stale.");
        }

        if (action == SalesQuotationAction.ConvertToOrder)
        {
            return Lifecycle<SalesQuotationSnapshot>("A sales quotation is converted by creating a sales order referencing it.");
        }

        var current = (SalesQuotationStatus)record.Status;
        var target = SalesDocumentLifecycle.Target(action);
        if (!SalesDocumentLifecycle.CanTransition(current, target) || current == target)
        {
            return Lifecycle<SalesQuotationSnapshot>($"A sales quotation cannot move from {current} to {target}.");
        }

        if (!SalesDocumentLifecycle.CanPerformAction(action, record.CreatedByUserId, actor.UserId))
        {
            return SegregationConflict<SalesQuotationSnapshot>("The user who created the sales quotation cannot approve or reject it.");
        }

        var before = DescribeStatus(record.QuotationNo, record.Status);
        record.Status = (byte)target;
        record.UpdatedByUserId = actor.UserId;
        record.UpdatedAtUtc = actor.OccurredAtUtc;
        context.AuditEvents.Add(Audit(actor, QuotationTransitionedEventType, "SalesQuotation", record.Id, before, DescribeStatus(record.QuotationNo, record.Status)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<SalesQuotationSnapshot>("Sales quotation rowversion is stale.");
        }

        return Success(await LoadQuotationAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Quotation was not found after update."));
    }

    public async Task<SalesResult<SalesOrderSnapshot>> CreateOrderAsync(
        SalesActor actor,
        CreateSalesOrderCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        if (company is null)
        {
            return NotFound<SalesOrderSnapshot>("The authenticated company was not found.");
        }

        var currency = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Code == company.BaseCurrencyCode, cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            return Failure<SalesOrderSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "The company base currency must be active.");
        }

        var party = await context.Parties
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == command.CustomerPartyId, cancellationToken);
        if (party is null || !party.IsActive || party.IsPendingApproval || !CustomerSalesProfileRules.IsCustomerRole((PartyType)party.PartyType))
        {
            return Failure<SalesOrderSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.CustomerInvalid,
                "The customer must be an active, approved Customer or Both Party of the authenticated company.");
        }

        var profile = await context.CustomerSalesProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.PartyId == party.Id && item.IsActive, cancellationToken);
        if (profile is null)
        {
            return Failure<SalesOrderSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.CustomerInvalid,
                "A sales order requires an active sales profile for the customer.");
        }

        SalesQuotation? quotation = null;
        if (command.SalesQuotationId is { } quotationId)
        {
            quotation = await context.SalesQuotations
                .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == quotationId, cancellationToken);
            if (quotation is null ||
                quotation.CustomerPartyId != party.Id ||
                !SalesDocumentLifecycle.CanTransition((SalesQuotationStatus)quotation.Status, SalesQuotationStatus.Converted))
            {
                return Lifecycle<SalesOrderSnapshot>("Only an approved or sent sales quotation for the same customer can be converted to a sales order.");
            }
        }

        if (!await RevenueAccountsArePostableAsync(context, actor.CompanyId, command.Lines.Select(line => line.RevenueAccountId), cancellationToken))
        {
            return Failure<SalesOrderSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "Every order line must use an active posting revenue account of the authenticated company.");
        }

        var taxCodes = await LoadOutputTaxCodesAsync(
            context,
            actor.CompanyId,
            command.Lines.Where(line => line.TaxCodeId.HasValue).Select(line => line.TaxCodeId!.Value),
            cancellationToken);
        if (taxCodes is null)
        {
            return Failure<SalesOrderSnapshot>(
                SalesOperationStatus.ValidationFailed,
                SalesIssueCodes.ValidationFailed,
                "Order line tax codes must be active output tax codes of the authenticated company.");
        }

        var definition = new SalesOrderDefinition(
            party.Id,
            command.OrderDate,
            command.RequestedDeliveryDate,
            new CurrencyDefinition(currency.Code, currency.Scale),
            command.Lines
                .Select(line => new SalesOrderLineDefinition(
                    line.LineNo,
                    line.Description,
                    line.RevenueAccountId,
                    line.Quantity,
                    line.UnitPrice,
                    line.TaxCodeId is { } id ? taxCodes[id].Code : null))
                .ToArray());
        var errors = SalesOrderRules.Validate(definition);
        if (errors.Count > 0)
        {
            return Invalid<SalesOrderSnapshot>(errors.Select(error => new SalesIssue(SalesIssueCodes.ValidationFailed, error)));
        }

        var number = command.OrderNo.Trim();
        if (await context.SalesOrders.AnyAsync(item => item.CompanyId == actor.CompanyId && item.OrderNo == number, cancellationToken))
        {
            return Duplicate<SalesOrderSnapshot>("Order number is already used.");
        }

        var record = new SalesOrder
        {
            CompanyId = actor.CompanyId,
            OrderNo = number,
            CustomerPartyId = party.Id,
            SalesQuotationId = quotation?.Id,
            OrderDate = command.OrderDate,
            RequestedDeliveryDate = command.RequestedDeliveryDate,
            CurrencyCode = currency.Code,
            Status = (byte)SalesOrderStatus.Draft,
            Description = string.IsNullOrWhiteSpace(command.Description) ? null : command.Description.Trim(),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };

        try
        {
            context.SalesOrders.Add(record);
            await context.SaveChangesAsync(cancellationToken);
            context.SalesOrderLines.AddRange(command.Lines.Select(line => new SalesOrderLine
            {
                CompanyId = actor.CompanyId,
                SalesOrderId = record.Id,
                LineNo = line.LineNo,
                Description = line.Description.Trim(),
                RevenueAccountId = line.RevenueAccountId,
                TaxCodeId = line.TaxCodeId,
                Quantity = line.Quantity,
                UnitPrice = line.UnitPrice,
                InvoicedQuantity = 0m
            }));

            if (quotation is not null)
            {
                var quotationBefore = DescribeStatus(quotation.QuotationNo, quotation.Status);
                quotation.Status = (byte)SalesQuotationStatus.Converted;
                quotation.UpdatedByUserId = actor.UserId;
                quotation.UpdatedAtUtc = actor.OccurredAtUtc;
                context.AuditEvents.Add(Audit(
                    actor,
                    QuotationTransitionedEventType,
                    "SalesQuotation",
                    quotation.Id,
                    quotationBefore,
                    DescribeQuotationConverted(quotation.QuotationNo, quotation.Status, record.Id)));
            }

            context.AuditEvents.Add(Audit(
                actor,
                OrderCreatedEventType,
                "SalesOrder",
                record.Id,
                null,
                DescribeOrderCreated(record, profile)));
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<SalesOrderSnapshot>("The quotation changed concurrently.");
        }
        catch (DbUpdateException)
        {
            return Duplicate<SalesOrderSnapshot>("Order number is already used.");
        }

        return Success(await LoadOrderAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Order was not persisted."));
    }

    public async Task<SalesOrderSnapshot?> GetOrderAsync(
        long companyId,
        long orderId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadOrderAsync(context, companyId, orderId, cancellationToken);
    }

    public async Task<SalesResult<SalesOrderSnapshot>> TransitionOrderAsync(
        SalesActor actor,
        long orderId,
        SalesOrderAction action,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);

        var record = await context.SalesOrders
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == orderId, cancellationToken);
        if (record is null)
        {
            return NotFound<SalesOrderSnapshot>("The sales order was not found.");
        }

        if (!record.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Stale<SalesOrderSnapshot>("Sales order rowversion is stale.");
        }

        var current = (SalesOrderStatus)record.Status;
        var target = SalesDocumentLifecycle.Target(action);
        if (!SalesDocumentLifecycle.CanTransition(current, target) || current == target)
        {
            return Lifecycle<SalesOrderSnapshot>($"A sales order cannot move from {current} to {target}.");
        }

        if (!SalesDocumentLifecycle.CanPerformAction(action, record.CreatedByUserId, actor.UserId))
        {
            return SegregationConflict<SalesOrderSnapshot>("The user who created the sales order cannot approve or reject it.");
        }

        if (action == SalesOrderAction.Cancel)
        {
            var invoicedTotal = await context.SalesOrderLines
                .Where(item => item.CompanyId == actor.CompanyId && item.SalesOrderId == record.Id)
                .SumAsync(item => (decimal?)item.InvoicedQuantity, cancellationToken) ?? 0m;
            if (!SalesDocumentLifecycle.CanCancelOrder(invoicedTotal))
            {
                return Lifecycle<SalesOrderSnapshot>("A sales order with invoiced progress cannot be cancelled; close it instead.");
            }
        }

        var before = DescribeStatus(record.OrderNo, record.Status);
        record.Status = (byte)target;
        record.UpdatedByUserId = actor.UserId;
        record.UpdatedAtUtc = actor.OccurredAtUtc;
        context.AuditEvents.Add(Audit(actor, OrderTransitionedEventType, "SalesOrder", record.Id, before, DescribeStatus(record.OrderNo, record.Status)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale<SalesOrderSnapshot>("Sales order rowversion is stale.");
        }

        return Success(await LoadOrderAsync(context, actor.CompanyId, record.Id, cancellationToken) ?? throw new InvalidOperationException("Order was not found after update."));
    }

    private static async Task<bool> RevenueAccountsArePostableAsync(
        LedgerFlowDbContext context,
        long companyId,
        IEnumerable<long> accountIds,
        CancellationToken cancellationToken)
    {
        var ids = accountIds.Distinct().ToArray();
        var count = await context.Accounts.CountAsync(
            item => item.CompanyId == companyId &&
                ids.Contains(item.Id) &&
                item.IsActive &&
                item.IsPostingAccount &&
                item.AccountClass == (byte)AccountClass.Revenue,
            cancellationToken);
        return count == ids.Length;
    }

    private static async Task<Dictionary<long, TaxCodeRecord>?> LoadOutputTaxCodesAsync(
        LedgerFlowDbContext context,
        long companyId,
        IEnumerable<long> taxCodeIds,
        CancellationToken cancellationToken)
    {
        var ids = taxCodeIds.Distinct().ToArray();
        if (ids.Length == 0)
        {
            return [];
        }

        var taxCodes = await context.TaxCodes
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && ids.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);
        return ids.All(id => taxCodes.TryGetValue(id, out var code) && code.IsActive && code.Direction == (byte)TaxFlowDirection.Output)
            ? taxCodes
            : null;
    }

    private static async Task<SalesQuotationSnapshot?> LoadQuotationAsync(
        LedgerFlowDbContext context,
        long companyId,
        long quotationId,
        CancellationToken cancellationToken)
    {
        var record = await context.SalesQuotations
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.Id == quotationId, cancellationToken);
        if (record is null)
        {
            return null;
        }

        var scale = await context.Companies
            .AsNoTracking()
            .Where(item => item.Id == companyId)
            .Select(item => item.CurrencyScale)
            .SingleAsync(cancellationToken);

        var lines = (await context.SalesQuotationLines
                .AsNoTracking()
                .Where(item => item.CompanyId == companyId && item.SalesQuotationId == quotationId)
                .OrderBy(item => item.LineNo)
                .ToArrayAsync(cancellationToken))
            .Select(item => new SalesQuotationLineSnapshot(
                item.Id,
                item.LineNo,
                item.Description,
                item.RevenueAccountId,
                item.TaxCodeId,
                item.Quantity,
                item.UnitPrice,
                SalesOrderRules.LineAmount(item.Quantity, item.UnitPrice, scale)))
            .ToArray();

        var convertedOrderId = await context.SalesOrders
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.SalesQuotationId == quotationId)
            .Select(item => (long?)item.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return new SalesQuotationSnapshot(
            record.Id,
            record.QuotationNo,
            record.CustomerPartyId,
            record.QuotationDate,
            record.ValidUntilDate,
            record.CurrencyCode,
            (SalesQuotationStatus)record.Status,
            record.Description,
            record.CreatedByUserId,
            convertedOrderId,
            lines.Sum(line => line.Amount),
            lines,
            record.RowVersion);
    }

    private static async Task<SalesOrderSnapshot?> LoadOrderAsync(
        LedgerFlowDbContext context,
        long companyId,
        long orderId,
        CancellationToken cancellationToken)
    {
        var record = await context.SalesOrders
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

        var profile = await context.CustomerSalesProfiles
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.CompanyId == companyId && item.PartyId == record.CustomerPartyId, cancellationToken);

        var lines = (await context.SalesOrderLines
                .AsNoTracking()
                .Where(item => item.CompanyId == companyId && item.SalesOrderId == orderId)
                .OrderBy(item => item.LineNo)
                .ToArrayAsync(cancellationToken))
            .Select(item => new SalesOrderLineSnapshot(
                item.Id,
                item.LineNo,
                item.Description,
                item.RevenueAccountId,
                item.TaxCodeId,
                item.Quantity,
                item.UnitPrice,
                SalesOrderRules.LineAmount(item.Quantity, item.UnitPrice, scale),
                item.InvoicedQuantity))
            .ToArray();

        return new SalesOrderSnapshot(
            record.Id,
            record.OrderNo,
            record.CustomerPartyId,
            record.SalesQuotationId,
            record.OrderDate,
            record.RequestedDeliveryDate,
            record.CurrencyCode,
            (SalesOrderStatus)record.Status,
            record.Description,
            profile?.PaymentTermsNetDays ?? 0,
            profile?.CreditLimit,
            profile is not null ? (CustomerCreditPolicy)profile.CreditPolicy : CustomerCreditPolicy.Advisory,
            record.CreatedByUserId,
            lines.Sum(line => line.Amount),
            lines,
            record.RowVersion);
    }

    private static CustomerSalesProfileSnapshot ToProfileSnapshot(CustomerSalesProfileRecord record) =>
        new(
            record.Id,
            record.PartyId,
            (CustomerOrigin)record.Origin,
            record.DefaultCurrencyCode,
            record.PaymentTermsNetDays,
            record.CreditLimit,
            (CustomerCreditPolicy)record.CreditPolicy,
            record.IsActive,
            record.RowVersion);

    private static AuditEvent Audit(SalesActor actor, string eventType, string entityType, long entityId, string? before, string after) =>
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

    private static string DescribeProfile(CustomerSalesProfileRecord record) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"partyId":{{record.PartyId}},"origin":{{record.Origin}},"currency":"{{record.DefaultCurrencyCode}}","netDays":{{record.PaymentTermsNetDays}},"creditLimit":{{(record.CreditLimit.HasValue ? record.CreditLimit.Value.ToString("0.000000", CultureInfo.InvariantCulture) : "null")}},"creditPolicy":{{record.CreditPolicy}},"isActive":{{(record.IsActive ? "true" : "false")}}}""");

    private static string DescribeStatus(string number, byte status) =>
        string.Create(CultureInfo.InvariantCulture, $$"""{"number":"{{number}}","status":{{status}}}""");

    private static string DescribeQuotationConverted(string number, byte status, long salesOrderId) =>
        string.Create(CultureInfo.InvariantCulture, $$"""{"number":"{{number}}","status":{{status}},"convertedSalesOrderId":{{salesOrderId}}}""");

    private static string DescribeOrderCreated(SalesOrder record, CustomerSalesProfileRecord profile) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"number":"{{record.OrderNo}}","status":{{record.Status}},"netDays":{{profile.PaymentTermsNetDays}},"creditLimit":{{(profile.CreditLimit.HasValue ? profile.CreditLimit.Value.ToString("0.000000", CultureInfo.InvariantCulture) : "null")}},"creditPolicy":{{profile.CreditPolicy}}}""");

    private static SalesResult<T> Success<T>(T value) => new(SalesOperationStatus.Success, value, []);

    private static SalesResult<T> Invalid<T>(IEnumerable<SalesIssue> issues) =>
        new(SalesOperationStatus.ValidationFailed, default, issues.ToArray());

    private static SalesResult<T> Failure<T>(SalesOperationStatus status, string code, string message) =>
        new(status, default, [new SalesIssue(code, message)]);

    private static SalesResult<T> NotFound<T>(string message) =>
        Failure<T>(SalesOperationStatus.NotFound, SalesIssueCodes.ResourceNotFound, message);

    private static SalesResult<T> Stale<T>(string message) =>
        Failure<T>(SalesOperationStatus.ConcurrencyConflict, SalesIssueCodes.ConcurrencyConflict, message);

    private static SalesResult<T> Lifecycle<T>(string message) =>
        Failure<T>(SalesOperationStatus.LifecycleConflict, SalesIssueCodes.LifecycleConflict, message);

    private static SalesResult<T> SegregationConflict<T>(string message) =>
        Failure<T>(SalesOperationStatus.LifecycleConflict, SalesIssueCodes.SegregationOfDuties, message);

    private static SalesResult<T> Duplicate<T>(string message) =>
        Failure<T>(SalesOperationStatus.Duplicate, SalesIssueCodes.DuplicateNumber, message);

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
