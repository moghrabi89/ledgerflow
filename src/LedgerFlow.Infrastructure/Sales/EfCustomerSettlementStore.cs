using System.Data;
using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Sales;

public sealed class EfCustomerSettlementStore(string? connectionString) : ICustomerSettlementStore
{
    public const string AllocatedEventType = "CUSTOMER_SETTLEMENT_ALLOCATED";
    public const string ReleasedEventType = "CUSTOMER_SETTLEMENT_RELEASED";
    public const string EntityType = "CustomerSettlementAllocation";
    private const string ReceiptVoucherTypeCode = "R";

    private static readonly JsonSerializerOptions CommandJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;

    public async Task<CustomerSettlementResult<CustomerAllocationSnapshot>> AllocateAsync(
        SalesActor actor,
        AllocateCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var requestHash = FinancialCommandRequestHash.ForCustomerSettlementAllocation(
            command.TargetCustomerDocumentId,
            (byte)command.SourceKind,
            command.SourceId,
            command.Amount,
            command.AllocationDate,
            command.ExpectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            actor.CompanyId,
            command.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingAllocateCommand(existingCommand, command.TargetCustomerDocumentId, requestHash);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        var target = await context.CustomerDocuments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CustomerDocument] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {command.TargetCustomerDocumentId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null || target is null)
        {
            return Failure(
                CustomerSettlementOperationStatus.NotFound,
                CustomerSettlementIssueCodes.ResourceNotFound,
                "The customer document was not found.");
        }

        if (command.ExpectedRowVersion is { Length: 8 } expectedRowVersion &&
            !target.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Failure(
                CustomerSettlementOperationStatus.ConcurrencyConflict,
                CustomerSettlementIssueCodes.ConcurrencyConflict,
                "Customer document rowversion is stale.");
        }

        if (target.Status != (byte)CustomerDocumentStatus.Posted ||
            target.Settlement != (byte)CustomerDocumentSettlement.Credit ||
            !CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)target.Kind))
        {
            return Failure(
                CustomerSettlementOperationStatus.ValidationFailed,
                CustomerSettlementIssueCodes.TargetInvalid,
                "Only a posted credit-terms customer invoice, supplementary invoice, or debit note can be settled.");
        }

        var targetAllocated = await ActiveAllocatedToAsync(context, actor.CompanyId, target.Id, cancellationToken);
        var targetOpen = CustomerSettlementRules.OpenAmount(target.GrossAmount, targetAllocated);

        decimal sourceAvailable;
        DateOnly sourceDate;
        long sourceCustomerPartyId;
        long? receiptVoucherId = null;
        long? sourceCustomerDocumentId = null;

        if (command.SourceKind is CustomerSettlementSourceKind.ReceiptVoucher or CustomerSettlementSourceKind.CustomerAdvance)
        {
            var voucher = await context.Vouchers
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[Voucher] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {actor.CompanyId}
                       AND [Id] = {command.SourceId}
                     """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (voucher is null ||
                !string.Equals(voucher.VoucherType, ReceiptVoucherTypeCode, StringComparison.Ordinal) ||
                voucher.Status != (byte)VoucherStatus.Posted)
            {
                return Failure(
                    CustomerSettlementOperationStatus.ValidationFailed,
                    CustomerSettlementIssueCodes.SourceInvalid,
                    "The settling source must be a posted receipt voucher.");
            }

            var received = await ReceiptFromCustomerAsync(context, actor.CompanyId, voucher.Id, target.CustomerPartyId, cancellationToken);
            if (received <= 0m)
            {
                return Failure(
                    CustomerSettlementOperationStatus.ValidationFailed,
                    CustomerSettlementIssueCodes.SourceInvalid,
                    "The receipt voucher has no receivable-control line for this customer.");
            }

            var used = await context.CustomerSettlementAllocations
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.ReceiptVoucherId == voucher.Id &&
                    item.CustomerPartyId == target.CustomerPartyId &&
                    item.Status == (byte)CustomerAllocationStatus.Active)
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            sourceAvailable = received - used;
            sourceDate = voucher.PostingDate;
            sourceCustomerPartyId = target.CustomerPartyId;
            receiptVoucherId = voucher.Id;
        }
        else
        {
            var expectedKind = command.SourceKind == CustomerSettlementSourceKind.CreditNote
                ? (byte)CustomerDocumentKind.CreditNote
                : (byte)CustomerDocumentKind.SalesReturn;
            var credit = await context.CustomerDocuments
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[CustomerDocument] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {actor.CompanyId}
                       AND [Id] = {command.SourceId}
                     """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (credit is null ||
                credit.Id == target.Id ||
                credit.Kind != expectedKind ||
                credit.Settlement != (byte)CustomerDocumentSettlement.Credit ||
                credit.Status != (byte)CustomerDocumentStatus.Posted ||
                credit.CustomerPartyId != target.CustomerPartyId)
            {
                return Failure(
                    CustomerSettlementOperationStatus.ValidationFailed,
                    CustomerSettlementIssueCodes.SourceInvalid,
                    "The settling source must be a posted credit-terms credit note or sales return of the same customer.");
            }

            var used = await context.CustomerSettlementAllocations
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.SourceCustomerDocumentId == credit.Id &&
                    item.Status == (byte)CustomerAllocationStatus.Active)
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            sourceAvailable = credit.GrossAmount - used;
            sourceDate = credit.DocumentDate;
            sourceCustomerPartyId = credit.CustomerPartyId;
            sourceCustomerDocumentId = credit.Id;
        }

        var errors = CustomerSettlementRules.ValidateAllocation(new CustomerAllocationRequest(
            target.CustomerPartyId,
            sourceCustomerPartyId,
            command.SourceKind,
            command.Amount,
            targetOpen,
            sourceAvailable,
            command.AllocationDate,
            target.DocumentDate,
            sourceDate,
            company.CurrencyScale));
        if (errors.Count > 0)
        {
            return new CustomerSettlementResult<CustomerAllocationSnapshot>(
                CustomerSettlementOperationStatus.ValidationFailed,
                null,
                errors.Select(error => new CustomerSettlementIssue(CustomerSettlementIssueCodes.AllocationRejected, error)).ToArray());
        }

        var record = new CustomerSettlementAllocation
        {
            CompanyId = actor.CompanyId,
            CustomerPartyId = target.CustomerPartyId,
            TargetCustomerDocumentId = target.Id,
            SourceKind = (byte)command.SourceKind,
            ReceiptVoucherId = receiptVoucherId,
            SourceCustomerDocumentId = sourceCustomerDocumentId,
            Amount = command.Amount,
            AllocationDate = command.AllocationDate,
            Status = (byte)CustomerAllocationStatus.Active,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc
        };
        context.CustomerSettlementAllocations.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        var snapshot = ToSnapshot(record);
        var audit = Audit(actor, AllocatedEventType, record.Id, null, Describe(record));
        audit.PayloadHash = requestHash;
        context.AuditEvents.Add(audit);
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = actor.CompanyId,
            CommandId = command.CommandId,
            CommandType = FinancialCommandTypes.AllocateCustomerSettlement,
            TargetEntityType = FinancialCommandTargetTypes.CustomerDocument,
            TargetEntityId = target.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Succeeded,
            ResultPayloadJson = JsonSerializer.Serialize(snapshot, CommandJsonOptions),
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = actor.OccurredAtUtc,
            CompletedAtUtc = actor.OccurredAtUtc
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new CustomerSettlementResult<CustomerAllocationSnapshot>(
            CustomerSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    public async Task<CustomerSettlementResult<CustomerAllocationSnapshot>> ReleaseAsync(
        SalesActor actor,
        long allocationId,
        ReleaseCustomerSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (command.CommandId is { } commandId && commandId != Guid.Empty)
        {
            var requestHash = System.Security.Cryptography.SHA256.HashData(
                System.Text.Encoding.UTF8.GetBytes(
                    $"RELEASE_CUSTOMER_SETTLEMENT:{allocationId}:{command.Reason.Trim()}:{Convert.ToHexString(command.ExpectedRowVersion)}"));

            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                actor.CompanyId,
                commandId,
                cancellationToken);
            if (existingCommand is not null)
            {
                if (!string.Equals(existingCommand.CommandType, "RELEASE_CUSTOMER_SETTLEMENT", StringComparison.Ordinal) ||
                    existingCommand.TargetEntityId != allocationId ||
                    !existingCommand.RequestHash.SequenceEqual(requestHash))
                {
                    return Failure(
                        CustomerSettlementOperationStatus.CommandConflict,
                        CustomerSettlementIssueCodes.CommandIdReuseMismatch,
                        "CommandId was already used for a different customer settlement release request.");
                }

                if (existingCommand.Status == FinancialCommandStates.Succeeded &&
                    !string.IsNullOrWhiteSpace(existingCommand.ResultPayloadJson))
                {
                    var replaySnapshot = JsonSerializer.Deserialize<CustomerAllocationSnapshot>(
                        existingCommand.ResultPayloadJson,
                        CommandJsonOptions);
                    if (replaySnapshot is not null)
                    {
                        return new CustomerSettlementResult<CustomerAllocationSnapshot>(
                            CustomerSettlementOperationStatus.Success,
                            replaySnapshot,
                            []);
                    }
                }

                return Failure(
                    CustomerSettlementOperationStatus.CommandConflict,
                    CustomerSettlementIssueCodes.LifecycleConflict,
                    "CommandId is already in progress or did not complete cleanly.");
            }

            commandExecution = new CommandExecution
            {
                CompanyId = actor.CompanyId,
                CommandId = commandId,
                CommandType = "RELEASE_CUSTOMER_SETTLEMENT",
                TargetEntityType = EntityType,
                TargetEntityId = allocationId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc
            };
            context.CommandExecutions.Add(commandExecution);
        }

        var record = await context.CustomerSettlementAllocations
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == allocationId, cancellationToken);
        if (record is null)
        {
            return Failure(
                CustomerSettlementOperationStatus.NotFound,
                CustomerSettlementIssueCodes.ResourceNotFound,
                "The allocation was not found.");
        }

        if (record.Status != (byte)CustomerAllocationStatus.Active)
        {
            return Failure(
                CustomerSettlementOperationStatus.LifecycleConflict,
                CustomerSettlementIssueCodes.LifecycleConflict,
                "Only an active allocation can be released.");
        }

        if (!record.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure(
                CustomerSettlementOperationStatus.ConcurrencyConflict,
                CustomerSettlementIssueCodes.ConcurrencyConflict,
                "Allocation rowversion is stale.");
        }

        var before = Describe(record);
        record.Status = (byte)CustomerAllocationStatus.Released;
        record.ReleasedByUserId = actor.UserId;
        record.ReleasedAtUtc = actor.OccurredAtUtc;
        context.AuditEvents.Add(Audit(actor, ReleasedEventType, record.Id, before, Describe(record, command.Reason.Trim())));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure(
                CustomerSettlementOperationStatus.ConcurrencyConflict,
                CustomerSettlementIssueCodes.ConcurrencyConflict,
                "Allocation rowversion is stale.");
        }

        var snapshot = ToSnapshot(record);
        if (commandExecution is not null)
        {
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.ResultPayloadJson = JsonSerializer.Serialize(snapshot, CommandJsonOptions);
            commandExecution.CompletedAtUtc = actor.OccurredAtUtc;
            await context.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new CustomerSettlementResult<CustomerAllocationSnapshot>(
            CustomerSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    public async Task<ReceivablesAgingReport> GetAgingAsync(
        long companyId,
        ReceivablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var asOf = query.AsOfDate;
        var nextDayUtc = asOf.AddDays(1).ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc);
        await using var context = CreateContext();

        var receivableAccountIds = await context.Accounts
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.ControlAccountType == (byte)ControlAccountType.AccountsReceivable)
            .Select(item => item.Id)
            .ToArrayAsync(cancellationToken);

        var reversedJournalIds = await context.JournalEntries
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId &&
                item.ReversalOfJournalEntryId != null &&
                item.PostingDate <= asOf &&
                (item.Status == (byte)JournalStatus.Posted || item.Status == (byte)JournalStatus.Reversed))
            .Select(item => item.ReversalOfJournalEntryId!.Value)
            .ToArrayAsync(cancellationToken);
        var reversed = reversedJournalIds.ToHashSet();

        var documents = (await (
                from document in context.CustomerDocuments.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { document.CompanyId, Id = document.JournalEntryId!.Value }
                    equals new { journal.CompanyId, journal.Id }
                where document.CompanyId == companyId &&
                    document.Settlement == (byte)CustomerDocumentSettlement.Credit &&
                    document.JournalEntryId != null &&
                    journal.PostingDate <= asOf &&
                    (query.CustomerPartyId == null || document.CustomerPartyId == query.CustomerPartyId)
                select new
                {
                    document.Id,
                    document.CustomerPartyId,
                    document.Kind,
                    document.DocumentNumber,
                    document.DocumentDate,
                    document.DueDate,
                    document.GrossAmount,
                    JournalEntryId = document.JournalEntryId!.Value
                })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var receipts = (await (
                from voucher in context.Vouchers.AsNoTracking()
                join line in context.VoucherLines.AsNoTracking()
                    on new { voucher.CompanyId, VoucherId = voucher.Id }
                    equals new { line.CompanyId, line.VoucherId }
                where voucher.CompanyId == companyId &&
                    voucher.VoucherType == ReceiptVoucherTypeCode &&
                    voucher.JournalEntryId != null &&
                    voucher.PostingDate <= asOf &&
                    line.PartyId != null &&
                    receivableAccountIds.Contains(line.AccountId) &&
                    (query.CustomerPartyId == null || line.PartyId == query.CustomerPartyId)
                select new
                {
                    VoucherId = voucher.Id,
                    CustomerPartyId = line.PartyId!.Value,
                    line.Amount,
                    JournalEntryId = voucher.JournalEntryId!.Value
                })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var allocations = await context.CustomerSettlementAllocations
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId &&
                item.AllocationDate <= asOf &&
                (item.Status == (byte)CustomerAllocationStatus.Active ||
                 (item.ReleasedAtUtc != null && item.ReleasedAtUtc >= nextDayUtc)) &&
                (query.CustomerPartyId == null || item.CustomerPartyId == query.CustomerPartyId))
            .ToArrayAsync(cancellationToken);

        var ledger = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { journal.CompanyId, journal.Id }
                where line.CompanyId == companyId &&
                    receivableAccountIds.Contains(line.AccountId) &&
                    line.PartyId != null &&
                    journal.PostingDate <= asOf &&
                    (journal.Status == (byte)JournalStatus.Posted || journal.Status == (byte)JournalStatus.Reversed) &&
                    (query.CustomerPartyId == null || line.PartyId == query.CustomerPartyId)
                group line by line.PartyId!.Value into grouped
                select new { CustomerPartyId = grouped.Key, Balance = grouped.Sum(item => item.Debit - item.Credit) })
            .ToDictionaryAsync(item => item.CustomerPartyId, item => item.Balance, cancellationToken);

        var allocatedToDocument = allocations
            .GroupBy(item => item.TargetCustomerDocumentId)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var allocatedFromVoucher = allocations
            .Where(item => item.ReceiptVoucherId.HasValue)
            .GroupBy(item => (item.ReceiptVoucherId!.Value, item.CustomerPartyId))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var allocatedFromCredit = allocations
            .Where(item => item.SourceCustomerDocumentId.HasValue)
            .GroupBy(item => item.SourceCustomerDocumentId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));

        var customerIds = documents.Select(item => item.CustomerPartyId)
            .Concat(receipts.Select(item => item.CustomerPartyId))
            .Concat(ledger.Keys)
            .Distinct()
            .ToArray();
        var parties = await context.Parties
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && customerIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var rows = new List<ReceivablesAgingRow>();
        foreach (var customerId in customerIds
            .OrderBy(id => parties.TryGetValue(id, out var party) ? party.PartyCode : string.Empty, StringComparer.Ordinal)
            .ThenBy(id => id))
        {
            var lines = documents
                .Where(item => item.CustomerPartyId == customerId &&
                    CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)item.Kind))
                .Select(item =>
                {
                    var open = item.GrossAmount - allocatedToDocument.GetValueOrDefault(item.Id);
                    return new ReceivablesOpenDocumentLine(
                        item.Id,
                        item.DocumentNumber,
                        (CustomerDocumentKind)item.Kind,
                        item.DocumentDate,
                        item.DueDate,
                        item.GrossAmount,
                        open,
                        CustomerSettlementRules.Bucket(item.DueDate, asOf));
                })
                .Where(item => item.OpenAmount != 0m)
                .OrderBy(item => item.DueDate)
                .ThenBy(item => item.CustomerDocumentId)
                .ToArray();

            var totals = CustomerSettlementRules.Age(
                lines.Select(item => new ReceivablesOpenItem(customerId, item.CustomerDocumentId, item.DueDate, item.OpenAmount)),
                asOf);
            var unappliedReceipts = receipts
                .Where(item => item.CustomerPartyId == customerId)
                .GroupBy(item => item.VoucherId)
                .Sum(group => group.Sum(item => item.Amount) - allocatedFromVoucher.GetValueOrDefault((group.Key, customerId)));
            var unappliedCredits = documents
                .Where(item => item.CustomerPartyId == customerId &&
                    !CustomerSettlementRules.IsSettlementTarget((CustomerDocumentKind)item.Kind))
                .Sum(item => item.GrossAmount - allocatedFromCredit.GetValueOrDefault(item.Id));
            var net = totals.Total - unappliedReceipts - unappliedCredits;
            var balance = ledger.GetValueOrDefault(customerId);
            var reconciliation = CustomerSettlementRules.Reconcile(net, balance);

            if (lines.Length == 0 && unappliedReceipts == 0m && unappliedCredits == 0m && balance == 0m)
            {
                continue;
            }

            parties.TryGetValue(customerId, out var party);
            rows.Add(new ReceivablesAgingRow(
                customerId,
                party?.PartyCode ?? string.Empty,
                party?.NameEn ?? string.Empty,
                totals,
                unappliedReceipts,
                unappliedCredits,
                net,
                balance,
                reconciliation.Difference,
                lines));
        }

        var grand = new ReceivablesAgingTotals(
            rows.Sum(row => row.OpenDocuments.NotDue),
            rows.Sum(row => row.OpenDocuments.Days1To30),
            rows.Sum(row => row.OpenDocuments.Days31To60),
            rows.Sum(row => row.OpenDocuments.Days61To90),
            rows.Sum(row => row.OpenDocuments.Over90));
        var netTotal = rows.Sum(row => row.NetOpenItems);
        var ledgerTotal = rows.Sum(row => row.LedgerBalance);
        var grandReconciliation = CustomerSettlementRules.Reconcile(netTotal, ledgerTotal);

        return new ReceivablesAgingReport(
            asOf,
            grand,
            rows.Sum(row => row.UnappliedReceipts),
            rows.Sum(row => row.UnappliedCredits),
            netTotal,
            ledgerTotal,
            grandReconciliation.Difference,
            rows);
    }

    private static async Task<decimal> ActiveAllocatedToAsync(
        LedgerFlowDbContext context,
        long companyId,
        long targetCustomerDocumentId,
        CancellationToken cancellationToken) =>
        await context.CustomerSettlementAllocations
            .Where(item => item.CompanyId == companyId &&
                item.TargetCustomerDocumentId == targetCustomerDocumentId &&
                item.Status == (byte)CustomerAllocationStatus.Active)
            .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;

    private static async Task<decimal> ReceiptFromCustomerAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        long customerPartyId,
        CancellationToken cancellationToken) =>
        await (
                from line in context.VoucherLines
                join account in context.Accounts
                    on new { line.CompanyId, Id = line.AccountId }
                    equals new { account.CompanyId, account.Id }
                where line.CompanyId == companyId &&
                    line.VoucherId == voucherId &&
                    line.PartyId == customerPartyId &&
                    account.ControlAccountType == (byte)ControlAccountType.AccountsReceivable
                select (decimal?)line.Amount)
            .SumAsync(cancellationToken) ?? 0m;

    private static AuditEvent Audit(
        SalesActor actor,
        string eventType,
        long allocationId,
        string? before,
        string after) =>
        new()
        {
            CompanyId = actor.CompanyId,
            UserId = actor.UserId,
            EventType = eventType,
            EntityType = EntityType,
            EntityId = allocationId,
            OccurredAtUtc = actor.OccurredAtUtc,
            CorrelationId = actor.CorrelationId,
            BeforeJson = before,
            AfterJson = after
        };

    private static string Describe(CustomerSettlementAllocation record, string? reason = null)
    {
        var payload = new
        {
            targetCustomerDocumentId = record.TargetCustomerDocumentId,
            sourceKind = record.SourceKind,
            receiptVoucherId = record.ReceiptVoucherId,
            sourceCustomerDocumentId = record.SourceCustomerDocumentId,
            amount = record.Amount.ToString("0.000000", CultureInfo.InvariantCulture),
            allocationDate = record.AllocationDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            status = record.Status,
            releasedAtUtc = record.ReleasedAtUtc,
            reason
        };

        return JsonSerializer.Serialize(payload, CommandJsonOptions);
    }

    private static CustomerAllocationSnapshot ToSnapshot(CustomerSettlementAllocation record) =>
        new(
            record.Id,
            record.CustomerPartyId,
            record.TargetCustomerDocumentId,
            (CustomerSettlementSourceKind)record.SourceKind,
            record.ReceiptVoucherId,
            record.SourceCustomerDocumentId,
            record.Amount,
            record.AllocationDate,
            (CustomerAllocationStatus)record.Status,
            record.ReleasedAtUtc,
            record.RowVersion);

    private static CustomerSettlementResult<CustomerAllocationSnapshot> ResolveExistingAllocateCommand(
        CommandExecution command,
        long targetCustomerDocumentId,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.AllocateCustomerSettlement, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.CustomerDocument, StringComparison.Ordinal) ||
            command.TargetEntityId != targetCustomerDocumentId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure(
                CustomerSettlementOperationStatus.CommandConflict,
                CustomerSettlementIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different customer settlement allocation material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure(
                CustomerSettlementOperationStatus.CommandConflict,
                CustomerSettlementIssueCodes.LifecycleConflict,
                "The existing customer settlement command does not contain a completed outcome.");
        }

        var snapshot = JsonSerializer.Deserialize<CustomerAllocationSnapshot>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted customer settlement outcome is invalid.");
        return new CustomerSettlementResult<CustomerAllocationSnapshot>(
            CustomerSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    private static CustomerSettlementResult<CustomerAllocationSnapshot> Failure(
        CustomerSettlementOperationStatus status,
        string code,
        string message) =>
        new(status, null, [new CustomerSettlementIssue(code, message)]);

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
