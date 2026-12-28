using System.Data;
using System.Globalization;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Purchasing;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Purchasing;

public sealed class EfSupplierSettlementStore(string? connectionString) : ISupplierSettlementStore
{
    public const string AllocatedEventType = "SUPPLIER_SETTLEMENT_ALLOCATED";
    public const string ReleasedEventType = "SUPPLIER_SETTLEMENT_RELEASED";
    public const string EntityType = "SupplierSettlementAllocation";
    private const string PaymentVoucherTypeCode = "P";

    private static readonly JsonSerializerOptions CommandJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;

    public async Task<SupplierSettlementResult<SupplierAllocationSnapshot>> AllocateAsync(
        PurchasingActor actor,
        AllocateSupplierSettlementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);

        var requestHash = FinancialCommandRequestHash.ForSupplierSettlementAllocation(
            command.SupplierDocumentId,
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
            return ResolveExistingAllocateCommand(existingCommand, command.SupplierDocumentId, requestHash);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(item => item.Id == actor.CompanyId, cancellationToken);
        var target = await context.SupplierDocuments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[SupplierDocument] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {actor.CompanyId}
                   AND [Id] = {command.SupplierDocumentId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null || target is null)
        {
            return Failure(SupplierSettlementOperationStatus.NotFound, SupplierSettlementIssueCodes.ResourceNotFound, "The supplier document was not found.");
        }

        if (command.ExpectedRowVersion is { Length: 8 } expectedRowVersion &&
            !target.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return Failure(
                SupplierSettlementOperationStatus.ConcurrencyConflict,
                SupplierSettlementIssueCodes.ConcurrencyConflict,
                "Supplier document rowversion is stale.");
        }

        if (target.Status != (byte)SupplierDocumentStatus.Posted ||
            target.Settlement != (byte)PurchaseSettlementTerms.Credit ||
            !SupplierSettlementRules.IsSettlementTarget((SupplierDocumentKind)target.Kind))
        {
            return Failure(
                SupplierSettlementOperationStatus.ValidationFailed,
                SupplierSettlementIssueCodes.TargetInvalid,
                "Only a posted credit-terms supplier invoice or supplementary invoice can be settled.");
        }

        var targetAllocated = await ActiveAllocatedToAsync(context, actor.CompanyId, target.Id, cancellationToken);
        var targetOpen = SupplierSettlementRules.OpenAmount(target.GrossAmount, targetAllocated);

        decimal sourceAvailable;
        DateOnly sourceDate;
        long? paymentVoucherId = null;
        long? creditDocumentId = null;

        if (command.SourceKind == SupplierSettlementSourceKind.Payment)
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
                !string.Equals(voucher.VoucherType, PaymentVoucherTypeCode, StringComparison.Ordinal) ||
                voucher.Status != (byte)VoucherStatus.Posted)
            {
                return Failure(
                    SupplierSettlementOperationStatus.ValidationFailed,
                    SupplierSettlementIssueCodes.SourceInvalid,
                    "The settling source must be a posted payment voucher.");
            }

            var paid = await PaymentToSupplierAsync(context, actor.CompanyId, voucher.Id, target.SupplierPartyId, cancellationToken);
            if (paid <= 0m)
            {
                return Failure(
                    SupplierSettlementOperationStatus.ValidationFailed,
                    SupplierSettlementIssueCodes.SourceInvalid,
                    "The payment voucher has no payable-control line for this supplier.");
            }

            var used = await context.SupplierSettlementAllocations
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.PaymentVoucherId == voucher.Id &&
                    item.SupplierPartyId == target.SupplierPartyId &&
                    item.Status == (byte)SupplierAllocationStatus.Active)
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            sourceAvailable = paid - used;
            sourceDate = voucher.PostingDate;
            paymentVoucherId = voucher.Id;
        }
        else
        {
            var credit = await context.SupplierDocuments
                .FromSql(
                    $"""
                     SELECT *
                     FROM [acct].[SupplierDocument] WITH (UPDLOCK, HOLDLOCK)
                     WHERE [CompanyId] = {actor.CompanyId}
                       AND [Id] = {command.SourceId}
                     """)
                .AsNoTracking()
                .SingleOrDefaultAsync(cancellationToken);
            if (credit is null ||
                credit.Id == target.Id ||
                credit.Kind != (byte)SupplierDocumentKind.CreditNote ||
                credit.Status != (byte)SupplierDocumentStatus.Posted ||
                credit.SupplierPartyId != target.SupplierPartyId)
            {
                return Failure(
                    SupplierSettlementOperationStatus.ValidationFailed,
                    SupplierSettlementIssueCodes.SourceInvalid,
                    "The settling source must be a posted credit note of the same supplier.");
            }

            var used = await context.SupplierSettlementAllocations
                .Where(item => item.CompanyId == actor.CompanyId &&
                    item.CreditSupplierDocumentId == credit.Id &&
                    item.Status == (byte)SupplierAllocationStatus.Active)
                .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;
            sourceAvailable = credit.GrossAmount - used;
            sourceDate = credit.InvoiceDate;
            creditDocumentId = credit.Id;
        }

        var errors = SupplierSettlementRules.ValidateAllocation(new SupplierAllocationRequest(
            command.Amount,
            targetOpen,
            sourceAvailable,
            command.AllocationDate,
            target.InvoiceDate,
            sourceDate,
            company.CurrencyScale));
        if (errors.Count > 0)
        {
            return new SupplierSettlementResult<SupplierAllocationSnapshot>(
                SupplierSettlementOperationStatus.ValidationFailed,
                null,
                errors.Select(error => new SupplierSettlementIssue(SupplierSettlementIssueCodes.AllocationRejected, error)).ToArray());
        }

        var record = new SupplierSettlementAllocationRecord
        {
            CompanyId = actor.CompanyId,
            SupplierPartyId = target.SupplierPartyId,
            SupplierDocumentId = target.Id,
            SourceKind = (byte)command.SourceKind,
            PaymentVoucherId = paymentVoucherId,
            CreditSupplierDocumentId = creditDocumentId,
            Amount = command.Amount,
            AllocationDate = command.AllocationDate,
            Status = (byte)SupplierAllocationStatus.Active,
            CreatedByUserId = actor.UserId
        };
        context.SupplierSettlementAllocations.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        var snapshot = ToSnapshot(record);
        var audit = Audit(actor, AllocatedEventType, record.Id, null, Describe(record));
        audit.PayloadHash = requestHash;
        context.AuditEvents.Add(audit);
        context.CommandExecutions.Add(new CommandExecution
        {
            CompanyId = actor.CompanyId,
            CommandId = command.CommandId,
            CommandType = FinancialCommandTypes.AllocateSupplierSettlement,
            TargetEntityType = FinancialCommandTargetTypes.SupplierDocument,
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

        return new SupplierSettlementResult<SupplierAllocationSnapshot>(
            SupplierSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    public async Task<SupplierSettlementResult<SupplierAllocationSnapshot>> ReleaseAsync(
        PurchasingActor actor,
        long allocationId,
        ReleaseSupplierAllocationCommand command,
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
                    $"RELEASE_SUPPLIER_SETTLEMENT:{allocationId}:{command.ReleasedOn:O}:{Convert.ToHexString(command.ExpectedRowVersion)}"));

            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                actor.CompanyId,
                commandId,
                cancellationToken);
            if (existingCommand is not null)
            {
                if (!string.Equals(existingCommand.CommandType, "RELEASE_SUPPLIER_SETTLEMENT", StringComparison.Ordinal) ||
                    existingCommand.TargetEntityId != allocationId ||
                    !existingCommand.RequestHash.SequenceEqual(requestHash))
                {
                    return Failure(
                        SupplierSettlementOperationStatus.CommandConflict,
                        SupplierSettlementIssueCodes.CommandIdReuseMismatch,
                        "CommandId was already used for a different supplier settlement release request.");
                }

                if (existingCommand.Status == FinancialCommandStates.Succeeded &&
                    !string.IsNullOrWhiteSpace(existingCommand.ResultPayloadJson))
                {
                    var replaySnapshot = JsonSerializer.Deserialize<SupplierAllocationSnapshot>(
                        existingCommand.ResultPayloadJson,
                        CommandJsonOptions);
                    if (replaySnapshot is not null)
                    {
                        return new SupplierSettlementResult<SupplierAllocationSnapshot>(
                            SupplierSettlementOperationStatus.Success,
                            replaySnapshot,
                            []);
                    }
                }

                return Failure(
                    SupplierSettlementOperationStatus.CommandConflict,
                    SupplierSettlementIssueCodes.LifecycleConflict,
                    "CommandId is already in progress or did not complete cleanly.");
            }

            commandExecution = new CommandExecution
            {
                CompanyId = actor.CompanyId,
                CommandId = commandId,
                CommandType = "RELEASE_SUPPLIER_SETTLEMENT",
                TargetEntityType = EntityType,
                TargetEntityId = allocationId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = actor.UserId,
                CreatedAtUtc = actor.OccurredAtUtc
            };
            context.CommandExecutions.Add(commandExecution);
        }

        var record = await context.SupplierSettlementAllocations
            .SingleOrDefaultAsync(item => item.CompanyId == actor.CompanyId && item.Id == allocationId, cancellationToken);
        if (record is null)
        {
            return Failure(SupplierSettlementOperationStatus.NotFound, SupplierSettlementIssueCodes.ResourceNotFound, "The allocation was not found.");
        }

        if (record.Status != (byte)SupplierAllocationStatus.Active)
        {
            return Failure(SupplierSettlementOperationStatus.LifecycleConflict, SupplierSettlementIssueCodes.LifecycleConflict, "Only an active allocation can be released.");
        }

        if (!record.RowVersion.SequenceEqual(command.ExpectedRowVersion))
        {
            return Failure(SupplierSettlementOperationStatus.ConcurrencyConflict, SupplierSettlementIssueCodes.ConcurrencyConflict, "Allocation rowversion is stale.");
        }

        if (command.ReleasedOn < record.AllocationDate)
        {
            return Failure(SupplierSettlementOperationStatus.ValidationFailed, SupplierSettlementIssueCodes.ValidationFailed, "Release date must not precede the allocation date.");
        }

        var before = Describe(record);
        record.Status = (byte)SupplierAllocationStatus.Released;
        record.ReleasedByUserId = actor.UserId;
        record.ReleasedOn = command.ReleasedOn;
        context.AuditEvents.Add(Audit(actor, ReleasedEventType, record.Id, before, Describe(record)));

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure(SupplierSettlementOperationStatus.ConcurrencyConflict, SupplierSettlementIssueCodes.ConcurrencyConflict, "Allocation rowversion is stale.");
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
        return new SupplierSettlementResult<SupplierAllocationSnapshot>(
            SupplierSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    public async Task<PayablesAgingReport> AgingAsync(
        long companyId,
        PayablesAgingQuery query,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);

        var asOf = query.AsOfDate;
        await using var context = CreateContext();

        var payableAccountIds = await context.Accounts
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && item.ControlAccountType == (byte)ControlAccountType.AccountsPayable)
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
                from document in context.SupplierDocuments.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { document.CompanyId, Id = document.JournalEntryId!.Value }
                    equals new { journal.CompanyId, journal.Id }
                where document.CompanyId == companyId &&
                    document.Settlement == (byte)PurchaseSettlementTerms.Credit &&
                    document.JournalEntryId != null &&
                    journal.PostingDate <= asOf &&
                    (query.SupplierPartyId == null || document.SupplierPartyId == query.SupplierPartyId)
                select new
                {
                    document.Id,
                    document.SupplierPartyId,
                    document.Kind,
                    document.SupplierInvoiceNumber,
                    document.InvoiceDate,
                    document.DueDate,
                    document.GrossAmount,
                    JournalEntryId = document.JournalEntryId!.Value
                })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var payments = (await (
                from voucher in context.Vouchers.AsNoTracking()
                join line in context.VoucherLines.AsNoTracking()
                    on new { voucher.CompanyId, VoucherId = voucher.Id }
                    equals new { line.CompanyId, line.VoucherId }
                where voucher.CompanyId == companyId &&
                    voucher.VoucherType == PaymentVoucherTypeCode &&
                    voucher.JournalEntryId != null &&
                    voucher.PostingDate <= asOf &&
                    line.PartyId != null &&
                    payableAccountIds.Contains(line.AccountId) &&
                    (query.SupplierPartyId == null || line.PartyId == query.SupplierPartyId)
                select new
                {
                    VoucherId = voucher.Id,
                    SupplierPartyId = line.PartyId!.Value,
                    line.Amount,
                    JournalEntryId = voucher.JournalEntryId!.Value
                })
            .ToArrayAsync(cancellationToken))
            .Where(item => !reversed.Contains(item.JournalEntryId))
            .ToArray();

        var allocations = await context.SupplierSettlementAllocations
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId &&
                item.AllocationDate <= asOf &&
                (item.Status == (byte)SupplierAllocationStatus.Active || item.ReleasedOn > asOf) &&
                (query.SupplierPartyId == null || item.SupplierPartyId == query.SupplierPartyId))
            .ToArrayAsync(cancellationToken);

        var ledger = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join journal in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { journal.CompanyId, journal.Id }
                where line.CompanyId == companyId &&
                    payableAccountIds.Contains(line.AccountId) &&
                    line.PartyId != null &&
                    journal.PostingDate <= asOf &&
                    (journal.Status == (byte)JournalStatus.Posted || journal.Status == (byte)JournalStatus.Reversed) &&
                    (query.SupplierPartyId == null || line.PartyId == query.SupplierPartyId)
                group line by line.PartyId!.Value into grouped
                select new { SupplierPartyId = grouped.Key, Balance = grouped.Sum(item => item.Credit - item.Debit) })
            .ToDictionaryAsync(item => item.SupplierPartyId, item => item.Balance, cancellationToken);

        var allocatedToDocument = allocations
            .GroupBy(item => item.SupplierDocumentId)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var allocatedFromVoucher = allocations
            .Where(item => item.PaymentVoucherId.HasValue)
            .GroupBy(item => (item.PaymentVoucherId!.Value, item.SupplierPartyId))
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));
        var allocatedFromCredit = allocations
            .Where(item => item.CreditSupplierDocumentId.HasValue)
            .GroupBy(item => item.CreditSupplierDocumentId!.Value)
            .ToDictionary(group => group.Key, group => group.Sum(item => item.Amount));

        var supplierIds = documents.Select(item => item.SupplierPartyId)
            .Concat(payments.Select(item => item.SupplierPartyId))
            .Concat(ledger.Keys)
            .Distinct()
            .ToArray();
        var parties = await context.Parties
            .AsNoTracking()
            .Where(item => item.CompanyId == companyId && supplierIds.Contains(item.Id))
            .ToDictionaryAsync(item => item.Id, cancellationToken);

        var rows = new List<PayablesAgingRow>();
        foreach (var supplierId in supplierIds.OrderBy(id => parties.TryGetValue(id, out var p) ? p.PartyCode : string.Empty, StringComparer.Ordinal).ThenBy(id => id))
        {
            var lines = documents
                .Where(item => item.SupplierPartyId == supplierId &&
                    SupplierSettlementRules.IsSettlementTarget((SupplierDocumentKind)item.Kind))
                .Select(item =>
                {
                    var open = item.GrossAmount - allocatedToDocument.GetValueOrDefault(item.Id);
                    return new PayablesOpenDocumentLine(
                        item.Id,
                        item.SupplierInvoiceNumber,
                        item.InvoiceDate,
                        item.DueDate,
                        item.GrossAmount,
                        open,
                        SupplierSettlementRules.Bucket(item.DueDate, asOf));
                })
                .Where(item => item.OpenAmount != 0m)
                .OrderBy(item => item.DueDate)
                .ThenBy(item => item.SupplierDocumentId)
                .ToArray();

            var totals = SupplierSettlementRules.Age(
                lines.Select(item => new PayablesOpenItem(supplierId, item.SupplierDocumentId, item.DueDate, item.OpenAmount)),
                asOf);
            var unappliedPayments = payments
                .Where(item => item.SupplierPartyId == supplierId)
                .GroupBy(item => item.VoucherId)
                .Sum(group => group.Sum(item => item.Amount) - allocatedFromVoucher.GetValueOrDefault((group.Key, supplierId)));
            var unappliedCredits = documents
                .Where(item => item.SupplierPartyId == supplierId && item.Kind == (byte)SupplierDocumentKind.CreditNote)
                .Sum(item => item.GrossAmount - allocatedFromCredit.GetValueOrDefault(item.Id));
            var net = totals.Total - unappliedPayments - unappliedCredits;
            var balance = ledger.GetValueOrDefault(supplierId);

            if (lines.Length == 0 && unappliedPayments == 0m && unappliedCredits == 0m && balance == 0m)
            {
                continue;
            }

            parties.TryGetValue(supplierId, out var party);
            rows.Add(new PayablesAgingRow(
                supplierId,
                party?.PartyCode ?? string.Empty,
                party?.NameEn ?? string.Empty,
                totals,
                unappliedPayments,
                unappliedCredits,
                net,
                balance,
                balance - net,
                lines));
        }

        var grand = new PayablesAgingTotals(
            rows.Sum(row => row.OpenDocuments.NotDue),
            rows.Sum(row => row.OpenDocuments.Overdue1To30),
            rows.Sum(row => row.OpenDocuments.Overdue31To60),
            rows.Sum(row => row.OpenDocuments.Overdue61To90),
            rows.Sum(row => row.OpenDocuments.OverdueOver90));
        var netTotal = rows.Sum(row => row.NetOpenItems);
        var ledgerTotal = rows.Sum(row => row.LedgerBalance);

        return new PayablesAgingReport(
            asOf,
            grand,
            rows.Sum(row => row.UnappliedPayments),
            rows.Sum(row => row.UnappliedCreditNotes),
            netTotal,
            ledgerTotal,
            ledgerTotal - netTotal,
            rows);
    }

    internal static async Task<bool> HasActiveAllocationsForDocumentAsync(
        LedgerFlowDbContext context,
        long companyId,
        long supplierDocumentId,
        CancellationToken cancellationToken) =>
        await context.SupplierSettlementAllocations.AnyAsync(
            item => item.CompanyId == companyId &&
                item.Status == (byte)SupplierAllocationStatus.Active &&
                (item.SupplierDocumentId == supplierDocumentId || item.CreditSupplierDocumentId == supplierDocumentId),
            cancellationToken);

    private static async Task<decimal> ActiveAllocatedToAsync(
        LedgerFlowDbContext context,
        long companyId,
        long supplierDocumentId,
        CancellationToken cancellationToken) =>
        await context.SupplierSettlementAllocations
            .Where(item => item.CompanyId == companyId &&
                item.SupplierDocumentId == supplierDocumentId &&
                item.Status == (byte)SupplierAllocationStatus.Active)
            .SumAsync(item => (decimal?)item.Amount, cancellationToken) ?? 0m;

    private static async Task<decimal> PaymentToSupplierAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        long supplierPartyId,
        CancellationToken cancellationToken) =>
        await (
                from line in context.VoucherLines
                join account in context.Accounts
                    on new { line.CompanyId, Id = line.AccountId }
                    equals new { account.CompanyId, account.Id }
                where line.CompanyId == companyId &&
                    line.VoucherId == voucherId &&
                    line.PartyId == supplierPartyId &&
                    account.ControlAccountType == (byte)ControlAccountType.AccountsPayable
                select (decimal?)line.Amount)
            .SumAsync(cancellationToken) ?? 0m;

    private static AuditEvent Audit(
        PurchasingActor actor,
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

    private static string Describe(SupplierSettlementAllocationRecord record) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $$"""{"supplierDocumentId":{{record.SupplierDocumentId}},"sourceKind":{{record.SourceKind}},"paymentVoucherId":{{(record.PaymentVoucherId?.ToString(CultureInfo.InvariantCulture) ?? "null")}},"creditSupplierDocumentId":{{(record.CreditSupplierDocumentId?.ToString(CultureInfo.InvariantCulture) ?? "null")}},"amount":"{{record.Amount:0.000000}}","allocationDate":"{{record.AllocationDate:yyyy-MM-dd}}","status":{{record.Status}}}""");

    private static SupplierAllocationSnapshot ToSnapshot(SupplierSettlementAllocationRecord record) =>
        new(
            record.Id,
            record.SupplierPartyId,
            record.SupplierDocumentId,
            (SupplierSettlementSourceKind)record.SourceKind,
            record.PaymentVoucherId,
            record.CreditSupplierDocumentId,
            record.Amount,
            record.AllocationDate,
            (SupplierAllocationStatus)record.Status,
            record.ReleasedOn,
            record.RowVersion);

    private static SupplierSettlementResult<SupplierAllocationSnapshot> ResolveExistingAllocateCommand(
        CommandExecution command,
        long supplierDocumentId,
        byte[] requestHash)
    {
        if (!string.Equals(command.CommandType, FinancialCommandTypes.AllocateSupplierSettlement, StringComparison.Ordinal) ||
            !string.Equals(command.TargetEntityType, FinancialCommandTargetTypes.SupplierDocument, StringComparison.Ordinal) ||
            command.TargetEntityId != supplierDocumentId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return Failure(
                SupplierSettlementOperationStatus.CommandConflict,
                SupplierSettlementIssueCodes.CommandIdReuseMismatch,
                "CommandId was already used for different supplier settlement allocation material.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson))
        {
            return Failure(
                SupplierSettlementOperationStatus.CommandConflict,
                SupplierSettlementIssueCodes.LifecycleConflict,
                "The existing supplier settlement command does not contain a completed outcome.");
        }

        var snapshot = JsonSerializer.Deserialize<SupplierAllocationSnapshot>(
            command.ResultPayloadJson,
            CommandJsonOptions)
            ?? throw new InvalidOperationException("Persisted supplier settlement outcome is invalid.");
        return new SupplierSettlementResult<SupplierAllocationSnapshot>(
            SupplierSettlementOperationStatus.Success,
            snapshot,
            []);
    }

    private static SupplierSettlementResult<SupplierAllocationSnapshot> Failure(
        SupplierSettlementOperationStatus status,
        string code,
        string message) =>
        new(status, null, [new SupplierSettlementIssue(code, message)]);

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
