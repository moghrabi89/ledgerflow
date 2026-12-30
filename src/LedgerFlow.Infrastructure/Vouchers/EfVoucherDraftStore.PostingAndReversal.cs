using System.Data;
using System.Text.Json;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Sales;
using LedgerFlow.Application.Vouchers;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Vouchers;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Vouchers;

public sealed partial class EfVoucherDraftStore
{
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
}
