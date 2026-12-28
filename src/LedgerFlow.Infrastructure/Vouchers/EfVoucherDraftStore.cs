using System.Data;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Journals;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Contracts;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Parties;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Vouchers;

public sealed class EfVoucherDraftStore(
    string? connectionString,
    IFinancialTransactionFaultInjector? faultInjector = null) : IVoucherDraftStore, IVoucherReversalStore
{
    private static readonly JsonSerializerOptions CommandResultJsonOptions = new(JsonSerializerDefaults.Web);
    private readonly string? _connectionString = connectionString;
    private readonly IFinancialTransactionFaultInjector _faultInjector =
        faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;

    public async Task<VoucherSnapshot?> GetAsync(
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        await using var context = CreateContext();
        return await LoadSnapshotAsync(context, companyId, voucherId, cancellationToken);
    }

    public async Task<VoucherStoreWriteResult> CreateDraftAsync(
        long companyId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);

        if (!Enum.IsDefined(mutation.VoucherType))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        var voucherTypeCode = VoucherTypeCode(mutation.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(mutation.VoucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = new Voucher
        {
            CompanyId = companyId,
            VoucherType = voucherTypeCode,
            VoucherNo = null,
            VoucherDate = mutation.VoucherDate,
            PostingDate = mutation.PostingDate,
            CashBankAccountId = mutation.CashBankAccountId,
            PrimaryPartyId = mutation.PrimaryPartyId,
            CounterpartyName = mutation.CounterpartyName,
            ReferenceNo = mutation.ReferenceNo,
            PaymentMethod = (byte)mutation.PaymentMethod,
            Description = mutation.Description,
            Amount = mutation.Amount,
            Status = (byte)VoucherStatus.Draft,
            JournalEntryId = null,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };

        context.Vouchers.Add(voucher);
        await context.SaveChangesAsync(cancellationToken);

        context.VoucherLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                voucher.Id,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_CREATED",
            EntityType = "Voucher",
            EntityId = voucher.Id,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = AuditState(voucher, mutation.Lines)
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new VoucherStoreWriteResult(
            VoucherStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, voucher.Id, cancellationToken));
    }

    public async Task<VoucherStoreWriteResult> ReplaceDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        VoucherDraftMutation mutation,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(mutation);
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (!Enum.IsDefined(mutation.VoucherType))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        var voucherTypeCode = VoucherTypeCode(mutation.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(mutation.VoucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.NotFound, null);
        }

        if (!string.Equals(voucher.VoucherType, voucherTypeCode, StringComparison.Ordinal))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.TypeMismatch, null);
        }

        if ((VoucherStatus)voucher.Status != VoucherStatus.Draft)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.LifecycleConflict, null);
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        var beforeLines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        var beforeJson = AuditState(voucher, beforeLines);

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        voucher.VoucherDate = mutation.VoucherDate;
        voucher.PostingDate = mutation.PostingDate;
        voucher.CashBankAccountId = mutation.CashBankAccountId;
        voucher.PrimaryPartyId = mutation.PrimaryPartyId;
        voucher.CounterpartyName = mutation.CounterpartyName;
        voucher.ReferenceNo = mutation.ReferenceNo;
        voucher.PaymentMethod = (byte)mutation.PaymentMethod;
        voucher.Description = mutation.Description;
        voucher.Amount = mutation.Amount;
        voucher.UpdatedByUserId = userId;
        voucher.UpdatedAtUtc = occurredAtUtc;

        await context.VoucherLines
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .ExecuteDeleteAsync(cancellationToken);

        context.VoucherLines.AddRange(
            mutation.Lines.Select(line => NewLine(
                companyId,
                voucherId,
                line,
                occurredAtUtc)));

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_EDITED",
            EntityType = "Voucher",
            EntityId = voucherId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson,
            AfterJson = AuditState(voucher, mutation.Lines)
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);

        return new VoucherStoreWriteResult(
            VoucherStoreWriteStatus.Success,
            await LoadSnapshotAsync(context, companyId, voucherId, cancellationToken));
    }

    public async Task<VoucherStoreWriteResult> DiscardDraftAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.NotFound, null);
        }

        var voucherType = VoucherTypeFromCode(voucher.VoucherType);
        var voucherAuditPrefix = VoucherAuditPrefix(voucherType);

        if ((VoucherStatus)voucher.Status != VoucherStatus.Draft)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.LifecycleConflict, null);
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        var lines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        var beforeJson = AuditState(voucher, lines);

        await context.VoucherLines
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .ExecuteDeleteAsync(cancellationToken);

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        context.Vouchers.Remove(voucher);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"{voucherAuditPrefix}_DRAFT_DISCARDED",
            EntityType = "Voucher",
            EntityId = voucherId,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            BeforeJson = beforeJson
        });

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return new VoucherStoreWriteResult(VoucherStoreWriteStatus.ConcurrencyConflict, null);
        }

        await transaction.CommitAsync(cancellationToken);
        return new VoucherStoreWriteResult(VoucherStoreWriteStatus.Success, null);
    }

    public Task<VoucherPostStoreResult?> ResolvePostCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        ResolvePostCommandAsync(
            VoucherType.Receipt,
            companyId,
            voucherId,
            commandId,
            expectedRowVersion,
            cancellationToken);

    public Task<VoucherPostStoreResult?> ResolvePaymentPostCommandAsync(
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        ResolvePostCommandAsync(
            VoucherType.Payment,
            companyId,
            voucherId,
            commandId,
            expectedRowVersion,
            cancellationToken);

    private async Task<VoucherPostStoreResult?> ResolvePostCommandAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var behavior = PostingBehavior(voucherType);

        await using var context = CreateContext();
        var command = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.CommandId == commandId,
                cancellationToken);

        if (command is null)
        {
            return null;
        }

        var requestHash = VoucherPostRequestHash(
            voucherType,
            voucherId,
            expectedRowVersion);
        return ResolveExistingPostCommand(
            command,
            voucherId,
            requestHash,
            behavior);
    }

    public Task<VoucherPostStoreResult> PostReceiptAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        PostVoucherAsync(
            VoucherType.Receipt,
            companyId,
            voucherId,
            userId,
            commandId,
            correlationId,
            occurredAtUtc,
            expectedRowVersion,
            cancellationToken);

    public Task<VoucherPostStoreResult> PostPaymentAsync(
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken) =>
        PostVoucherAsync(
            VoucherType.Payment,
            companyId,
            voucherId,
            userId,
            commandId,
            correlationId,
            occurredAtUtc,
            expectedRowVersion,
            cancellationToken);

    private async Task<VoucherPostStoreResult> PostVoucherAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var behavior = PostingBehavior(voucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = VoucherPostRequestHash(
            voucherType,
            voucherId,
            expectedRowVersion);
        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingPostCommand(
                existingCommand,
                voucherId,
                requestHash,
                behavior);
        }

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherPostStoreResult(
                VoucherPostStoreStatus.NotFound,
                null,
                []);
        }

        if (!string.Equals(
                voucher.VoucherType,
                behavior.DatabaseCode,
                StringComparison.Ordinal))
        {
            return new VoucherPostStoreResult(
                VoucherPostStoreStatus.TypeMismatch,
                null,
                [new VoucherIssue(
                    VoucherIssueCodes.VoucherTypeMismatch,
                    $"The Voucher is not a {behavior.DisplayName}.")]);
        }

        if ((VoucherStatus)voucher.Status != VoucherStatus.Draft)
        {
            return PostFailure(
                VoucherPostStoreStatus.LifecycleConflict,
                VoucherIssueCodes.VoucherAlreadyPosted,
                $"Only a Draft {behavior.DisplayName} may be posted.");
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return PostFailure(
                VoucherPostStoreStatus.ConcurrencyConflict,
                VoucherIssueCodes.ConcurrencyConflict,
                "Voucher rowversion is stale.");
        }

        var voucherLines = await LoadLinesAsync(
            context,
            companyId,
            voucherId,
            cancellationToken);
        var preparation = await ValidatePostingStateAsync(
            context,
            voucher,
            voucherLines,
            behavior,
            cancellationToken);
        if (preparation.Issues.Count > 0)
        {
            return new VoucherPostStoreResult(
                preparation.Issues.Any(issue => issue.Code == VoucherIssueCodes.PeriodLocked)
                    ? VoucherPostStoreStatus.PeriodLocked
                    : VoucherPostStoreStatus.ValidationFailed,
                null,
                preparation.Issues);
        }

        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = behavior.CommandType,
            TargetEntityType = FinancialCommandTargetTypes.Voucher,
            TargetEntityId = voucherId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var voucherNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            preparation.FiscalYearId,
            behavior.DocumentType,
            behavior.PrefixCode,
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = voucherNo,
            JournalType = (byte)behavior.JournalType,
            DocumentDate = voucher.VoucherDate,
            PostingDate = voucher.PostingDate,
            FiscalYearId = preparation.FiscalYearId,
            AccountingPeriodId = preparation.AccountingPeriodId,
            ReferenceNo = voucher.ReferenceNo,
            ExternalReference = voucherNo,
            Description = voucher.Description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var journalLines = BuildJournalLines(
            companyId,
            journal.Id,
            voucher,
            voucherLines,
            behavior.VoucherType,
            occurredAtUtc);
        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = voucher.Amount;
        journal.TotalCredit = voucher.Amount;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredAtUtc;

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        voucher.VoucherNo = voucherNo;
        voucher.Status = (byte)VoucherStatus.Posted;
        voucher.JournalEntryId = journal.Id;
        voucher.UpdatedByUserId = userId;
        voucher.UpdatedAtUtc = occurredAtUtc;
        voucher.PostedByUserId = userId;
        voucher.PostedAtUtc = occurredAtUtc;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return PostFailure(
                VoucherPostStoreStatus.ConcurrencyConflict,
                VoucherIssueCodes.ConcurrencyConflict,
                "Voucher rowversion changed during posting.");
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var afterJson = JsonSerializer.Serialize(new
        {
            voucherId = voucher.Id,
            voucherNo,
            voucherType = behavior.DisplayName,
            status = VoucherStatus.Posted.ToString(),
            amount = voucher.Amount,
            journalEntryId = journal.Id,
            journalNo = voucherNo,
            postingDate = voucher.PostingDate,
            postedAtUtc = occurredAtUtc
        });

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = behavior.PostedAuditEventType,
            EntityType = "Voucher",
            EntityId = voucher.Id,
            DocumentNo = voucherNo,
            OccurredAtUtc = occurredAtUtc,
            CorrelationId = correlationId,
            AfterJson = afterJson,
            PayloadHash = requestHash
        });
        await context.SaveChangesAsync(cancellationToken);

        var outcome = new VoucherPostOutcomeSnapshot(
            voucher.Id,
            voucherNo,
            VoucherStatus.Posted,
            voucher.Amount,
            journal.Id,
            voucherNo,
            voucher.PostingDate,
            userId,
            occurredAtUtc,
            voucher.RowVersion.ToArray());

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(
            PersistedVoucherPostOutcome.From(outcome),
            CommandResultJsonOptions);
        commandExecution.CompletedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new VoucherPostStoreResult(
            VoucherPostStoreStatus.Success,
            outcome,
            []);
    }

    public async Task<VoucherReverseStoreResult?> ResolveReverseCommandAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        Guid commandId,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        string reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var behavior = ReversalBehavior(voucherType);

        await using var context = CreateContext();
        var command = await context.CommandExecutions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.CommandId == commandId,
                cancellationToken);

        if (command is null)
        {
            return null;
        }

        var requestHash = VoucherReversalRequestHash(
            voucherType,
            voucherId,
            expectedRowVersion,
            postingDate,
            reason);
        return ResolveExistingReverseCommand(
            command,
            voucherId,
            requestHash,
            behavior);
    }

    public async Task<VoucherReverseStoreResult> ReverseAsync(
        VoucherType voucherType,
        long companyId,
        long voucherId,
        long userId,
        Guid commandId,
        Guid correlationId,
        DateTime occurredAtUtc,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        long fiscalYearId,
        long accountingPeriodId,
        string reason,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        var behavior = ReversalBehavior(voucherType);

        await using var context = CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = VoucherReversalRequestHash(
            voucherType,
            voucherId,
            expectedRowVersion,
            postingDate,
            reason);
        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            return ResolveExistingReverseCommand(
                existingCommand,
                voucherId,
                requestHash,
                behavior);
        }

        var voucher = await LockVoucherAsync(context, companyId, voucherId, cancellationToken);
        if (voucher is null)
        {
            return new VoucherReverseStoreResult(
                VoucherReverseStoreStatus.NotFound,
                null,
                []);
        }

        if (!string.Equals(voucher.VoucherType, behavior.DatabaseCode, StringComparison.Ordinal))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.TypeMismatch,
                VoucherIssueCodes.VoucherTypeMismatch,
                $"The Voucher is not a {behavior.DisplayName}.");
        }

        if ((VoucherStatus)voucher.Status == VoucherStatus.Reversed)
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.LifecycleConflict,
                VoucherIssueCodes.VoucherAlreadyReversed,
                $"The {behavior.DisplayName} Voucher is already Reversed.");
        }

        if ((VoucherStatus)voucher.Status != VoucherStatus.Posted)
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.LifecycleConflict,
                VoucherIssueCodes.VoucherNotPosted,
                $"Only a Posted {behavior.DisplayName} Voucher may be reversed.");
        }

        if (!voucher.RowVersion.SequenceEqual(expectedRowVersion))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.ConcurrencyConflict,
                VoucherIssueCodes.ConcurrencyConflict,
                "Voucher rowversion is stale.");
        }

        if (await context.SupplierSettlementAllocations.AnyAsync(
                item => item.CompanyId == companyId &&
                    item.PaymentVoucherId == voucher.Id &&
                    item.Status == (byte)SupplierAllocationStatus.Active,
                cancellationToken))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.LifecycleConflict,
                VoucherIssueCodes.SupplierAllocationsOutstanding,
                $"Release the supplier settlement allocations of this {behavior.DisplayName} Voucher before reversing it.");
        }

        if (string.Equals(voucher.VoucherType, "R", StringComparison.Ordinal) &&
            await context.CustomerSettlementAllocations.AnyAsync(
                item => item.CompanyId == companyId &&
                    item.ReceiptVoucherId == voucher.Id &&
                    item.Status == (byte)CustomerAllocationStatus.Active,
                cancellationToken))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.LifecycleConflict,
                CustomerSettlementIssueCodes.VoucherCustomerAllocationsOutstanding,
                $"Release the customer settlement allocations of this {behavior.DisplayName} Voucher before reversing it.");
        }

        if (voucher.JournalEntryId is not { } originalJournalEntryId ||
            string.IsNullOrWhiteSpace(voucher.VoucherNo))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.ValidationFailed,
                VoucherIssueCodes.VoucherReversalSourceInvalid,
                $"The Posted {behavior.DisplayName} does not have a valid canonical Journal link.");
        }

        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = behavior.CommandType,
            TargetEntityType = FinancialCommandTargetTypes.Voucher,
            TargetEntityId = voucherId,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredAtUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            originalJournalEntryId,
            userId,
            occurredAtUtc,
            postingDate,
            fiscalYearId,
            accountingPeriodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: false,
            rejectFxRevaluationLinkedSource: false,
            requiredSourceType: behavior.SourceJournalType,
            requiredSourceJournalNo: voucher.VoucherNo,
            requiredSourceAmount: voucher.Amount,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? throw new InvalidOperationException(
                    "Financial reversal failure did not include an issue.");

            return ReverseFailure(
                reversalResult.Status switch
                {
                    FinancialReversalPersistenceStatus.NotFound =>
                        VoucherReverseStoreStatus.ValidationFailed,
                    FinancialReversalPersistenceStatus.LifecycleConflict =>
                        VoucherReverseStoreStatus.LifecycleConflict,
                    FinancialReversalPersistenceStatus.PeriodLocked =>
                        VoucherReverseStoreStatus.PeriodLocked,
                    FinancialReversalPersistenceStatus.ValidationFailed =>
                        VoucherReverseStoreStatus.ValidationFailed,
                    _ => throw new InvalidOperationException(
                        "Unknown shared reversal status.")
                },
                reversalResult.Status == FinancialReversalPersistenceStatus.NotFound
                    ? VoucherIssueCodes.VoucherReversalSourceInvalid
                    : issue.Code,
                issue.Message);
        }

        var write = reversalResult.Write
            ?? throw new InvalidOperationException(
                $"Successful {behavior.DisplayName} reversal did not return a write model.");
        var reversal = write.ReversalJournal;

        context.Entry(voucher).Property(entry => entry.RowVersion).OriginalValue = expectedRowVersion;
        voucher.Status = (byte)VoucherStatus.Reversed;
        voucher.UpdatedByUserId = userId;
        voucher.UpdatedAtUtc = occurredAtUtc;

        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.ConcurrencyConflict,
                VoucherIssueCodes.ConcurrencyConflict,
                "Voucher rowversion changed during reversal.");
        }

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterFinancialWriteBeforeAuditEvent,
            cancellationToken);

        var journalAfterJson = JsonSerializer.Serialize(new
        {
            reversalJournalEntryId = reversal.Id,
            originalJournalEntryId,
            journalNo = reversal.JournalNo,
            journalType = JournalType.Reversal.ToString(),
            status = JournalStatus.Posted.ToString(),
            postingDate,
            totalDebit = write.TotalDebit,
            totalCredit = write.TotalCredit,
            reason,
            lines = write.ReversalLines.Select(line => new
            {
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Debit,
                line.Credit,
                line.Description,
                line.ReferenceNo
            }).ToArray()
        });
        var voucherAfterJson = JsonSerializer.Serialize(new
        {
            voucherId = voucher.Id,
            voucherNo = voucher.VoucherNo,
            voucherType = behavior.DisplayName,
            status = VoucherStatus.Reversed.ToString(),
            amount = voucher.Amount,
            originalJournalEntryId,
            reversalJournalEntryId = reversal.Id,
            reversalJournalNo = reversal.JournalNo,
            postingDate,
            reason,
            reversedAtUtc = occurredAtUtc
        });

        context.AuditEvents.AddRange(
            new AuditEvent
            {
                CompanyId = companyId,
                UserId = userId,
                EventType = "JOURNAL_REVERSED",
                EntityType = "JournalEntry",
                EntityId = reversal.Id,
                DocumentNo = reversal.JournalNo,
                OccurredAtUtc = occurredAtUtc,
                CorrelationId = correlationId,
                Reason = reason,
                AfterJson = journalAfterJson,
                PayloadHash = requestHash
            },
            new AuditEvent
            {
                CompanyId = companyId,
                UserId = userId,
                EventType = behavior.ReversedAuditEventType,
                EntityType = "Voucher",
                EntityId = voucher.Id,
                DocumentNo = voucher.VoucherNo,
                OccurredAtUtc = occurredAtUtc,
                CorrelationId = correlationId,
                Reason = reason,
                AfterJson = voucherAfterJson,
                PayloadHash = requestHash
            });
        await context.SaveChangesAsync(cancellationToken);

        var outcome = new VoucherReversalOutcomeSnapshot(
            voucher.Id,
            voucher.VoucherNo,
            VoucherStatus.Reversed,
            voucher.Amount,
            originalJournalEntryId,
            reversal.Id,
            reversal.JournalNo
                ?? throw new InvalidOperationException(
                    $"{behavior.DisplayName} reversal Journal number was not allocated."),
            postingDate,
            write.TotalDebit,
            write.TotalCredit,
            reason,
            userId,
            occurredAtUtc,
            voucher.RowVersion.ToArray());

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.ResultPayloadJson = JsonSerializer.Serialize(
            PersistedVoucherReversalOutcome.From(outcome),
            CommandResultJsonOptions);
        commandExecution.CompletedAtUtc = occurredAtUtc;
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeCommit,
            cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterCommitBeforeResponse,
            cancellationToken);

        return new VoucherReverseStoreResult(
            VoucherReverseStoreStatus.Success,
            outcome,
            []);
    }

    private static async Task<Voucher?> LockVoucherAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken) =>
        await context.Vouchers
            .FromSql(
                $"SELECT * FROM [acct].[Voucher] WITH (UPDLOCK, HOLDLOCK) WHERE [CompanyId] = {companyId} AND [Id] = {voucherId}")
            .SingleOrDefaultAsync(cancellationToken);

    private static async Task<VoucherSnapshot?> LoadSnapshotAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken)
    {
        var voucher = await context.Vouchers
            .AsNoTracking()
            .SingleOrDefaultAsync(
                candidate => candidate.CompanyId == companyId && candidate.Id == voucherId,
                cancellationToken);

        if (voucher is null)
        {
            return null;
        }

        var lines = await LoadLinesAsync(context, companyId, voucherId, cancellationToken);
        return ToSnapshot(voucher, lines);
    }

    private static async Task<VoucherLine[]> LoadLinesAsync(
        LedgerFlowDbContext context,
        long companyId,
        long voucherId,
        CancellationToken cancellationToken) =>
        await context.VoucherLines
            .AsNoTracking()
            .Where(line => line.CompanyId == companyId && line.VoucherId == voucherId)
            .OrderBy(line => line.LineNo)
            .ThenBy(line => line.Id)
            .ToArrayAsync(cancellationToken);

    private static VoucherLine NewLine(
        long companyId,
        long voucherId,
        VoucherLineMutation mutation,
        DateTime occurredAtUtc) =>
        new()
        {
            CompanyId = companyId,
            VoucherId = voucherId,
            LineNo = mutation.LineNo,
            AccountId = mutation.AccountId,
            PartyId = mutation.PartyId,
            Amount = mutation.Amount,
            Description = mutation.Description,
            ReferenceNo = mutation.ReferenceNo,
            CreatedAtUtc = occurredAtUtc
        };

    private static VoucherSnapshot ToSnapshot(
        Voucher voucher,
        IReadOnlyList<VoucherLine> lines) =>
        new(
            voucher.Id,
            voucher.CompanyId,
            string.Equals(voucher.VoucherType, "R", StringComparison.Ordinal)
                ? VoucherType.Receipt
                : VoucherType.Payment,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            (VoucherStatus)voucher.Status,
            voucher.JournalEntryId,
            voucher.CreatedByUserId,
            voucher.CreatedAtUtc,
            voucher.PostedByUserId,
            voucher.PostedAtUtc,
            voucher.RowVersion.ToArray(),
            lines.Select(line => new VoucherLineSnapshot(
                    line.Id,
                    line.LineNo,
                    line.AccountId,
                    line.PartyId,
                    line.Amount,
                    line.Description,
                    line.ReferenceNo))
                .ToArray());

    private static async Task<VoucherPostingPreparation> ValidatePostingStateAsync(
        LedgerFlowDbContext context,
        Voucher voucher,
        VoucherLine[] voucherLines,
        VoucherPostingBehavior behavior,
        CancellationToken cancellationToken)
    {
        var issues = new List<VoucherIssue>();
        var voucherName = behavior.DisplayName;

        if (voucherLines.Length == 0)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ValidationFailed,
                $"A {voucherName} must contain at least one allocation line."));
        }

        var calculatedAmount = voucherLines.Sum(line => line.Amount);
        if (calculatedAmount != voucher.Amount)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.VoucherAmountMismatch,
                $"{voucherName} allocation line total does not equal the Voucher amount."));
        }

        var periodCandidates = await (
            from period in context.AccountingPeriods
            join fiscalYear in context.FiscalYears
                on new { period.CompanyId, period.FiscalYearId }
                equals new { fiscalYear.CompanyId, FiscalYearId = fiscalYear.Id }
            where
                period.CompanyId == voucher.CompanyId &&
                period.StartDate <= voucher.PostingDate &&
                period.EndDate >= voucher.PostingDate
            select new
            {
                FiscalYear = fiscalYear,
                Period = period
            })
            .ToArrayAsync(cancellationToken);

        long fiscalYearId = 0;
        long accountingPeriodId = 0;
        if (periodCandidates.Length != 1)
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.PeriodNotFound,
                periodCandidates.Length == 0
                    ? $"{voucherName} posting date does not belong to an accounting period."
                    : $"{voucherName} posting date resolves to more than one accounting period."));
        }
        else
        {
            var candidate = periodCandidates[0];
            fiscalYearId = candidate.FiscalYear.Id;
            accountingPeriodId = candidate.Period.Id;

            if (candidate.FiscalYear.Status != 0 ||
                candidate.FiscalYear.ClosedAtUtc.HasValue ||
                voucher.PostingDate < candidate.FiscalYear.StartDate ||
                voucher.PostingDate > candidate.FiscalYear.EndDate)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PostingDateOutsidePeriod,
                    $"{voucherName} posting date does not resolve to an open fiscal year."));
            }

            if (candidate.Period.Status != (byte)AccountingPeriodStatus.Open)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PeriodLocked,
                    candidate.Period.Status == (byte)AccountingPeriodStatus.SoftClosed
                        ? $"{voucherName} posting period is soft-closed."
                        : $"{voucherName} posting period is locked."));
            }
        }

        var accountIds = voucherLines
            .Select(line => line.AccountId)
            .Append(voucher.CashBankAccountId)
            .Distinct()
            .ToArray();
        var accounts = await context.Accounts
            .Where(account =>
                account.CompanyId == voucher.CompanyId &&
                accountIds.Contains(account.Id))
            .ToDictionaryAsync(account => account.Id, cancellationToken);

        if (!accounts.TryGetValue(voucher.CashBankAccountId, out var cashBankAccount))
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ResourceNotFound,
                "Cash/Bank Account was not found in the authenticated company."));
        }
        else
        {
            if (!cashBankAccount.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInactive,
                    "Cash/Bank Account is inactive."));
            }

            if (!cashBankAccount.IsPostingAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountNotPosting,
                    "Cash/Bank Account is not a posting account."));
            }

            if (!cashBankAccount.IsCashAccount && !cashBankAccount.IsBankAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.CashBankAccountInvalid,
                    $"{voucherName} CashBankAccountId must reference a Cash or Bank account."));
            }
            else
            {
                var treasuryAccount = await context.TreasuryAccounts
                    .AsNoTracking()
                    .SingleOrDefaultAsync(
                        account =>
                            account.CompanyId == voucher.CompanyId &&
                            account.GlAccountId == voucher.CashBankAccountId,
                        cancellationToken);
                if (treasuryAccount is not null)
                {
                    var baseCurrencyCode = await context.Companies
                        .AsNoTracking()
                        .Where(company => company.Id == voucher.CompanyId)
                        .Select(company => company.BaseCurrencyCode)
                        .SingleOrDefaultAsync(cancellationToken);
                    if (!string.IsNullOrWhiteSpace(baseCurrencyCode) &&
                        !string.Equals(
                            treasuryAccount.CurrencyCode,
                            baseCurrencyCode,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        issues.Add(new VoucherIssue(
                            VoucherIssueCodes.FxBankAccountNotSupported,
                            $"{voucherName} cannot post directly to foreign-currency treasury account '{treasuryAccount.Code}' ({treasuryAccount.CurrencyCode}); base currency is {baseCurrencyCode}."));
                    }
                }
            }
        }

        var partyIds = voucherLines
            .Where(line => line.PartyId.HasValue)
            .Select(line => line.PartyId.GetValueOrDefault())
            .Append(voucher.PrimaryPartyId.GetValueOrDefault())
            .Where(id => id > 0)
            .Distinct()
            .ToArray();
        var parties = await context.Parties
            .Where(party =>
                party.CompanyId == voucher.CompanyId &&
                partyIds.Contains(party.Id))
            .ToDictionaryAsync(party => party.Id, cancellationToken);

        if (voucher.PrimaryPartyId is { } primaryPartyId)
        {
            if (!parties.TryGetValue(primaryPartyId, out var primaryParty))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    "Primary Party was not found in the authenticated company."));
            }
            else
            {
                if (!primaryParty.IsActive)
                {
                    issues.Add(new VoucherIssue(
                        VoucherIssueCodes.PartyInactive,
                        "Primary Party is inactive."));
                }

                var primaryPartyType = (PartyType)primaryParty.PartyType;
                var validPrimaryRole = behavior.VoucherType switch
                {
                    VoucherType.Receipt =>
                        primaryPartyType is PartyType.Customer or PartyType.Both,
                    VoucherType.Payment =>
                        primaryPartyType is PartyType.Supplier or PartyType.Both,
                    _ => false
                };
                if (!validPrimaryRole)
                {
                    var expectedRole = behavior.VoucherType == VoucherType.Receipt
                        ? "Customer or Both"
                        : "Supplier or Both";
                    issues.Add(new VoucherIssue(
                        VoucherIssueCodes.PartyInvalidRole,
                        $"{voucherName} Primary Party must be {expectedRole}."));
                }
            }
        }

        foreach (var line in voucherLines)
        {
            if (!accounts.TryGetValue(line.AccountId, out var account))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Account was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!account.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInactive,
                    $"{voucherName} allocation Account is inactive.",
                    line.LineNo));
            }

            if (!account.IsPostingAccount)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountNotPosting,
                    $"{voucherName} allocation Account is not a posting account.",
                    line.LineNo));
            }

            var requiredRole = RequiredPartyRole(account);
            var partyRequired = account.RequiresParty ||
                                (account.IsControlAccount &&
                                 (ControlAccountType)account.ControlAccountType is
                                     ControlAccountType.AccountsReceivable or
                                     ControlAccountType.AccountsPayable);

            if (HasInvalidPartyConfiguration(account))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountInvalidControlType,
                    $"{voucherName} allocation Account has inconsistent Party/control-account configuration.",
                    line.LineNo));
            }

            if (partyRequired && line.PartyId is null)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.AccountPartyRequired,
                    $"{voucherName} allocation Account requires a Party.",
                    line.LineNo));
                continue;
            }

            if (line.PartyId is not { } partyId)
            {
                continue;
            }

            if (!parties.TryGetValue(partyId, out var party))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.ResourceNotFound,
                    $"{voucherName} allocation Party was not found in the authenticated company.",
                    line.LineNo));
                continue;
            }

            if (!party.IsActive)
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PartyInactive,
                    $"{voucherName} allocation Party is inactive.",
                    line.LineNo));
            }

            if (!IsPartyRoleAllowed(requiredRole, (PartyType)party.PartyType))
            {
                issues.Add(new VoucherIssue(
                    VoucherIssueCodes.PartyInvalidRole,
                    $"{voucherName} allocation Party role is incompatible with the Account requirement.",
                    line.LineNo));
            }
        }

        var generatedDefinition = new JournalDraftDefinition(
            behavior.JournalType,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.ReferenceNo,
            voucher.Description,
            BuildJournalDefinitions(
                voucher,
                voucherLines,
                behavior.VoucherType));

        foreach (var error in JournalRules.ValidateForPosting(generatedDefinition))
        {
            issues.Add(new VoucherIssue(
                VoucherIssueCodes.ValidationFailed,
                error));
        }

        return new VoucherPostingPreparation(
            fiscalYearId,
            accountingPeriodId,
            issues);
    }

    private static List<JournalLineDefinition> BuildJournalDefinitions(
        Voucher voucher,
        IReadOnlyList<VoucherLine> voucherLines,
        VoucherType voucherType)
    {
        if (voucherType == VoucherType.Receipt)
        {
            var receiptLines = new List<JournalLineDefinition>
            {
                new(
                    1,
                    voucher.CashBankAccountId,
                    null,
                    voucher.Amount,
                    0m,
                    voucher.Description,
                    voucher.ReferenceNo)
            };

            receiptLines.AddRange(
                voucherLines
                    .OrderBy(line => line.LineNo)
                    .Select((line, index) => new JournalLineDefinition(
                        index + 2,
                        line.AccountId,
                        line.PartyId,
                        0m,
                        line.Amount,
                        line.Description,
                        line.ReferenceNo)));

            return receiptLines;
        }

        if (voucherType != VoucherType.Payment)
        {
            throw new InvalidOperationException("Unknown Voucher type.");
        }

        var paymentLines = voucherLines
            .OrderBy(line => line.LineNo)
            .Select((line, index) => new JournalLineDefinition(
                index + 1,
                line.AccountId,
                line.PartyId,
                line.Amount,
                0m,
                line.Description,
                line.ReferenceNo))
            .ToList();

        paymentLines.Add(new JournalLineDefinition(
            paymentLines.Count + 1,
            voucher.CashBankAccountId,
            null,
            0m,
            voucher.Amount,
            voucher.Description,
            voucher.ReferenceNo));

        return paymentLines;
    }

    private static JournalEntryLine[] BuildJournalLines(
        long companyId,
        long journalId,
        Voucher voucher,
        IReadOnlyList<VoucherLine> voucherLines,
        VoucherType voucherType,
        DateTime occurredAtUtc)
    {
        if (voucherType == VoucherType.Receipt)
        {
            var receiptLines = new List<JournalEntryLine>
            {
                new()
                {
                    CompanyId = companyId,
                    JournalEntryId = journalId,
                    LineNo = 1,
                    AccountId = voucher.CashBankAccountId,
                    PartyId = null,
                    SourceVoucherLineId = null,
                    Debit = voucher.Amount,
                    Credit = 0m,
                    Description = voucher.Description,
                    ReferenceNo = voucher.ReferenceNo,
                    CreatedAtUtc = occurredAtUtc
                }
            };

            receiptLines.AddRange(
                voucherLines
                    .OrderBy(line => line.LineNo)
                    .Select((line, index) => new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journalId,
                        LineNo = index + 2,
                        AccountId = line.AccountId,
                        PartyId = line.PartyId,
                        SourceVoucherLineId = line.Id,
                        Debit = 0m,
                        Credit = line.Amount,
                        Description = line.Description,
                        ReferenceNo = line.ReferenceNo,
                        CreatedAtUtc = occurredAtUtc
                    }));

            return receiptLines.ToArray();
        }

        if (voucherType != VoucherType.Payment)
        {
            throw new InvalidOperationException("Unknown Voucher type.");
        }

        var paymentLines = voucherLines
            .OrderBy(line => line.LineNo)
            .Select((line, index) => new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journalId,
                LineNo = index + 1,
                AccountId = line.AccountId,
                PartyId = line.PartyId,
                SourceVoucherLineId = line.Id,
                Debit = line.Amount,
                Credit = 0m,
                Description = line.Description,
                ReferenceNo = line.ReferenceNo,
                CreatedAtUtc = occurredAtUtc
            })
            .ToList();

        paymentLines.Add(new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journalId,
            LineNo = paymentLines.Count + 1,
            AccountId = voucher.CashBankAccountId,
            PartyId = null,
            SourceVoucherLineId = null,
            Debit = 0m,
            Credit = voucher.Amount,
            Description = voucher.Description,
            ReferenceNo = voucher.ReferenceNo,
            CreatedAtUtc = occurredAtUtc
        });

        return paymentLines.ToArray();
    }

    private static PartyRoleRequirement RequiredPartyRole(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement
                : PartyRoleRequirement.None;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable => PartyRoleRequirement.CustomerOrBoth,
            ControlAccountType.AccountsPayable => PartyRoleRequirement.SupplierOrBoth,
            _ => PartyRoleRequirement.None
        };
    }

    private static bool HasInvalidPartyConfiguration(Account account)
    {
        if (!account.IsControlAccount)
        {
            return account.RequiresParty
                ? (PartyRoleRequirement)account.PartyRoleRequirement == PartyRoleRequirement.None
                : (PartyRoleRequirement)account.PartyRoleRequirement != PartyRoleRequirement.None;
        }

        if (!account.RequiresParty)
        {
            return true;
        }

        return (ControlAccountType)account.ControlAccountType switch
        {
            ControlAccountType.AccountsReceivable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.CustomerOrBoth or PartyRoleRequirement.AnyParty),
            ControlAccountType.AccountsPayable =>
                (PartyRoleRequirement)account.PartyRoleRequirement is not
                    (PartyRoleRequirement.SupplierOrBoth or PartyRoleRequirement.AnyParty),
            _ => true
        };
    }

    private static bool IsPartyRoleAllowed(
        PartyRoleRequirement requirement,
        PartyType partyType) =>
        requirement switch
        {
            PartyRoleRequirement.None => true,
            PartyRoleRequirement.AnyParty => true,
            PartyRoleRequirement.CustomerOrBoth =>
                partyType is PartyType.Customer or PartyType.Both,
            PartyRoleRequirement.SupplierOrBoth =>
                partyType is PartyType.Supplier or PartyType.Both,
            _ => false
        };

    private static VoucherPostStoreResult ResolveExistingPostCommand(
        CommandExecution command,
        long voucherId,
        byte[] requestHash,
        VoucherPostingBehavior behavior)
    {
        if (!string.Equals(
                command.CommandType,
                behavior.CommandType,
                StringComparison.Ordinal) ||
            !string.Equals(
                command.TargetEntityType,
                FinancialCommandTargetTypes.Voucher,
                StringComparison.Ordinal) ||
            command.TargetEntityId != voucherId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return PostFailure(
                VoucherPostStoreStatus.CommandConflict,
                VoucherIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with different material request data.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson) ||
            command.CompletedAtUtc is null)
        {
            return PostFailure(
                VoucherPostStoreStatus.CommandConflict,
                VoucherIssueCodes.CommandInProgress,
                "The financial command exists but its durable outcome is not yet available.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedVoucherPostOutcome>(
            command.ResultPayloadJson,
            CommandResultJsonOptions)
            ?? throw new InvalidOperationException(
                $"Persisted {behavior.DisplayName} posting outcome is invalid.");

        if (!string.Equals(
                persisted.Status,
                VoucherStatus.Posted.ToString(),
                StringComparison.Ordinal) ||
            persisted.RowVersion.Length != 8 ||
            !string.Equals(persisted.VoucherNo, persisted.JournalNo, StringComparison.Ordinal) ||
            !persisted.VoucherNo.StartsWith(
                $"{behavior.PrefixCode}-",
                StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Persisted {behavior.DisplayName} posting outcome is inconsistent.");
        }

        return new VoucherPostStoreResult(
            VoucherPostStoreStatus.Success,
            persisted.ToSnapshot(),
            []);
    }

    private static VoucherPostingBehavior PostingBehavior(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => new VoucherPostingBehavior(
                VoucherType.Receipt,
                "R",
                "Receipt",
                FinancialCommandTypes.PostReceiptVoucher,
                FinancialDocumentType.ReceiptVoucher,
                "RV",
                JournalType.Receipt,
                "RECEIPT_POSTED"),
            VoucherType.Payment => new VoucherPostingBehavior(
                VoucherType.Payment,
                "P",
                "Payment",
                FinancialCommandTypes.PostPaymentVoucher,
                FinancialDocumentType.PaymentVoucher,
                "PV",
                JournalType.Payment,
                "PAYMENT_POSTED"),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static byte[] VoucherPostRequestHash(
        VoucherType voucherType,
        long voucherId,
        byte[] expectedRowVersion) =>
        voucherType switch
        {
            VoucherType.Receipt =>
                FinancialCommandRequestHash.ForReceiptVoucherPost(
                    voucherId,
                    expectedRowVersion),
            VoucherType.Payment =>
                FinancialCommandRequestHash.ForPaymentVoucherPost(
                    voucherId,
                    expectedRowVersion),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static string VoucherTypeCode(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => "R",
            VoucherType.Payment => "P",
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static VoucherType VoucherTypeFromCode(string voucherType) =>
        voucherType switch
        {
            "R" => VoucherType.Receipt,
            "P" => VoucherType.Payment,
            _ => throw new InvalidOperationException("Unknown persisted Voucher type.")
        };

    private static string VoucherAuditPrefix(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => "RECEIPT",
            VoucherType.Payment => "PAYMENT",
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static VoucherReverseStoreResult ResolveExistingReverseCommand(
        CommandExecution command,
        long voucherId,
        byte[] requestHash,
        VoucherReversalBehavior behavior)
    {
        if (!string.Equals(
                command.CommandType,
                behavior.CommandType,
                StringComparison.Ordinal) ||
            !string.Equals(
                command.TargetEntityType,
                FinancialCommandTargetTypes.Voucher,
                StringComparison.Ordinal) ||
            command.TargetEntityId != voucherId ||
            !command.RequestHash.SequenceEqual(requestHash))
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.CommandConflict,
                VoucherIssueCodes.CommandIdReuseMismatch,
                "CommandId was previously used with different material request data.");
        }

        if (command.Status != FinancialCommandStates.Succeeded ||
            string.IsNullOrWhiteSpace(command.ResultPayloadJson) ||
            command.CompletedAtUtc is null)
        {
            return ReverseFailure(
                VoucherReverseStoreStatus.CommandConflict,
                VoucherIssueCodes.CommandInProgress,
                "The financial command exists but its durable outcome is not yet available.");
        }

        var persisted = JsonSerializer.Deserialize<PersistedVoucherReversalOutcome>(
            command.ResultPayloadJson,
            CommandResultJsonOptions)
            ?? throw new InvalidOperationException(
                $"Persisted {behavior.DisplayName} reversal outcome is invalid.");

        if (persisted.VoucherId != voucherId ||
            !string.Equals(
                persisted.Status,
                VoucherStatus.Reversed.ToString(),
                StringComparison.Ordinal) ||
            persisted.RowVersion.Length != 8 ||
            !persisted.ReversalJournalNo.StartsWith("RX-", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Persisted {behavior.DisplayName} reversal outcome is inconsistent.");
        }

        return new VoucherReverseStoreResult(
            VoucherReverseStoreStatus.Success,
            persisted.ToSnapshot(),
            []);
    }

    private static VoucherReversalBehavior ReversalBehavior(VoucherType voucherType) =>
        voucherType switch
        {
            VoucherType.Receipt => new(
                VoucherType.Receipt,
                "R",
                "Receipt",
                FinancialCommandTypes.ReverseReceiptVoucher,
                JournalType.Receipt,
                "RECEIPT_REVERSED"),
            VoucherType.Payment => new(
                VoucherType.Payment,
                "P",
                "Payment",
                FinancialCommandTypes.ReversePaymentVoucher,
                JournalType.Payment,
                "PAYMENT_REVERSED"),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static byte[] VoucherReversalRequestHash(
        VoucherType voucherType,
        long voucherId,
        byte[] expectedRowVersion,
        DateOnly postingDate,
        string reason) =>
        voucherType switch
        {
            VoucherType.Receipt =>
                FinancialCommandRequestHash.ForReceiptVoucherReversal(
                    voucherId,
                    expectedRowVersion,
                    postingDate,
                    reason),
            VoucherType.Payment =>
                FinancialCommandRequestHash.ForPaymentVoucherReversal(
                    voucherId,
                    expectedRowVersion,
                    postingDate,
                    reason),
            _ => throw new InvalidOperationException("Unknown Voucher type.")
        };

    private static VoucherReverseStoreResult ReverseFailure(
        VoucherReverseStoreStatus status,
        string code,
        string message) =>
        new(status, null, [new VoucherIssue(code, message)]);

    private static VoucherPostStoreResult PostFailure(
        VoucherPostStoreStatus status,
        string code,
        string message) =>
        new(status, null, [new VoucherIssue(code, message)]);

    private sealed record VoucherReversalBehavior(
        VoucherType VoucherType,
        string DatabaseCode,
        string DisplayName,
        string CommandType,
        JournalType SourceJournalType,
        string ReversedAuditEventType);

    private sealed record VoucherPostingBehavior(
        VoucherType VoucherType,
        string DatabaseCode,
        string DisplayName,
        string CommandType,
        FinancialDocumentType DocumentType,
        string PrefixCode,
        JournalType JournalType,
        string PostedAuditEventType);

    private sealed record VoucherPostingPreparation(
        long FiscalYearId,
        long AccountingPeriodId,
        IReadOnlyList<VoucherIssue> Issues);

    private sealed record PersistedVoucherReversalOutcome(
        long VoucherId,
        string VoucherNo,
        string Status,
        decimal Amount,
        long OriginalJournalEntryId,
        long ReversalJournalEntryId,
        string ReversalJournalNo,
        DateOnly PostingDate,
        decimal TotalDebit,
        decimal TotalCredit,
        string Reason,
        long ReversedByUserId,
        DateTime ReversedAtUtc,
        byte[] RowVersion)
    {
        public static PersistedVoucherReversalOutcome From(
            VoucherReversalOutcomeSnapshot outcome) =>
            new(
                outcome.VoucherId,
                outcome.VoucherNo,
                outcome.Status.ToString(),
                outcome.Amount,
                outcome.OriginalJournalEntryId,
                outcome.ReversalJournalEntryId,
                outcome.ReversalJournalNo,
                outcome.PostingDate,
                outcome.TotalDebit,
                outcome.TotalCredit,
                outcome.Reason,
                outcome.ReversedByUserId,
                outcome.ReversedAtUtc,
                outcome.RowVersion.ToArray());

        public VoucherReversalOutcomeSnapshot ToSnapshot() =>
            new(
                VoucherId,
                VoucherNo,
                VoucherStatus.Reversed,
                Amount,
                OriginalJournalEntryId,
                ReversalJournalEntryId,
                ReversalJournalNo,
                PostingDate,
                TotalDebit,
                TotalCredit,
                Reason,
                ReversedByUserId,
                ReversedAtUtc,
                RowVersion.ToArray());
    }

    private sealed record PersistedVoucherPostOutcome(
        long VoucherId,
        string VoucherNo,
        string Status,
        decimal Amount,
        long JournalEntryId,
        string JournalNo,
        DateOnly PostingDate,
        long PostedByUserId,
        DateTime PostedAtUtc,
        byte[] RowVersion)
    {
        public static PersistedVoucherPostOutcome From(VoucherPostOutcomeSnapshot outcome) =>
            new(
                outcome.VoucherId,
                outcome.VoucherNo,
                outcome.Status.ToString(),
                outcome.Amount,
                outcome.JournalEntryId,
                outcome.JournalNo,
                outcome.PostingDate,
                outcome.PostedByUserId,
                outcome.PostedAtUtc,
                outcome.RowVersion.ToArray());

        public VoucherPostOutcomeSnapshot ToSnapshot() =>
            new(
                VoucherId,
                VoucherNo,
                VoucherStatus.Posted,
                Amount,
                JournalEntryId,
                JournalNo,
                PostingDate,
                PostedByUserId,
                PostedAtUtc,
                RowVersion.ToArray());
    }

    private static string AuditState(
        Voucher voucher,
        IReadOnlyList<VoucherLineMutation> lines) =>
        JsonSerializer.Serialize(new
        {
            voucher.Id,
            voucher.VoucherType,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            PaymentMethod = (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            Status = (VoucherStatus)voucher.Status,
            Lines = lines
        });

    private static string AuditState(
        Voucher voucher,
        IReadOnlyList<VoucherLine> lines) =>
        JsonSerializer.Serialize(new
        {
            voucher.Id,
            voucher.VoucherType,
            voucher.VoucherNo,
            voucher.VoucherDate,
            voucher.PostingDate,
            voucher.CashBankAccountId,
            voucher.PrimaryPartyId,
            voucher.CounterpartyName,
            voucher.ReferenceNo,
            PaymentMethod = (PaymentMethod)voucher.PaymentMethod,
            voucher.Description,
            voucher.Amount,
            Status = (VoucherStatus)voucher.Status,
            Lines = lines.Select(line => new
            {
                line.LineNo,
                line.AccountId,
                line.PartyId,
                line.Amount,
                line.Description,
                line.ReferenceNo
            }).ToArray()
        });

    private LedgerFlowDbContext CreateContext()
    {
        if (string.IsNullOrWhiteSpace(_connectionString))
        {
            throw new InvalidOperationException("LedgerFlow database connection string is not configured.");
        }

        var options = new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(_connectionString)
            .Options;
        return new LedgerFlowDbContext(options);
    }
}
