using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Treasury;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Purchasing;
using LedgerFlow.Domain.Sales;
using LedgerFlow.Domain.Treasury;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Treasury;

public sealed partial class EfTreasuryStore
{
    public async Task<ChequeRegisterRecord> RegisterChequeAsync(
        ChequeRegisterRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.ChequeRegisters.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "TREASURY_CHEQUE_REGISTERED",
            EntityType = TargetTypeChequeRegister,
            EntityId = record.Id,
            DocumentNo = record.ChequeNumber,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<ChequeRegisterRecord?> GetChequeByIdAsync(
        long companyId,
        long chequeId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.ChequeRegisters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == companyId && c.Id == chequeId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<ChequeRegisterRecord>> ListChequesAsync(
        long companyId,
        long? treasuryAccountId,
        ChequeStatus? status,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.ChequeRegisters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId);

        if (treasuryAccountId.HasValue)
        {
            var accountId = treasuryAccountId.Value;
            query = query.Where(c => c.TreasuryAccountId == accountId);
        }

        if (status.HasValue)
        {
            var statusInt = (int)status.Value;
            query = query.Where(c => c.Status == statusInt);
        }

        return await query
            .OrderBy(c => c.MaturityDate)
            .ThenBy(c => c.Id)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<ChequeRegisterRecord> TransitionChequeAsync(
        long companyId,
        long chequeId,
        Guid commandId,
        ChequeStatus targetStatus,
        DateOnly actionDate,
        long? offsetAccountId,
        string? reason,
        string? replacementChequeNumber,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (targetStatus == ChequeStatus.Cleared)
        {
            var requestHash = ComputeRequestHash(
                $"{CommandTypeClearCheque}|{companyId}|{chequeId}|{actionDate:yyyy-MM-dd}|{offsetAccountId}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                var existingCheque = await context.ChequeRegisters
                    .AsNoTracking()
                    .SingleAsync(c => c.CompanyId == companyId && c.Id == chequeId, cancellationToken);
                return existingCheque;
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId,
                CommandType = CommandTypeClearCheque,
                TargetEntityType = TargetTypeChequeRegister,
                TargetEntityId = chequeId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc.UtcDateTime
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var cheque = await context.ChequeRegisters
            .SingleOrDefaultAsync(c => c.CompanyId == companyId && c.Id == chequeId, cancellationToken);
        if (cheque is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.ChequeNotFoundErrorCode,
                $"Cheque {chequeId} was not found.");
        }

        EnsureRowVersionMatches(cheque.RowVersion, expectedRowVersion, TargetTypeChequeRegister);
        context.Entry(cheque).Property(c => c.RowVersion).OriginalValue = expectedRowVersion;

        var direction = (ChequeDirection)cheque.Direction;
        var currentStatus = (ChequeStatus)cheque.Status;
        ChequeLifecycleRules.EnsureValidTransition(
            direction,
            currentStatus,
            targetStatus,
            cheque.MaturityDate,
            actionDate);

        if (targetStatus == ChequeStatus.Cleared)
        {
            var account = await context.TreasuryAccounts
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    a => a.CompanyId == companyId && a.Id == cheque.TreasuryAccountId,
                    cancellationToken)
                ?? throw new TreasuryDomainException(
                    TreasuryService.AccountNotFoundErrorCode,
                    $"Treasury account {cheque.TreasuryAccountId} was not found.");

            var company = await context.Companies
                .AsNoTracking()
                .SingleAsync(c => c.Id == companyId, cancellationToken);

            var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
                context,
                companyId,
                actionDate,
                cancellationToken);

            var (baseAmount, effectiveRate) = await ConvertToBaseForPostingAsync(
                context,
                companyId,
                cheque.CurrencyCode,
                company.BaseCurrencyCode,
                company.CurrencyScale,
                cheque.Amount,
                actionDate,
                cancellationToken);

            var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                context,
                companyId,
                fiscalYearId,
                FinancialDocumentType.ChequeClearing,
                "CHQ",
                cancellationToken);

            var occurredUtc = occurredAtUtc.UtcDateTime;
            var journal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = docNo,
                JournalType = (byte)JournalType.ChequeClearing,
                DocumentDate = actionDate,
                PostingDate = actionDate,
                FiscalYearId = fiscalYearId,
                AccountingPeriodId = periodId,
                ReferenceNo = cheque.ChequeNumber,
                Description = $"Cheque {cheque.ChequeNumber} clearing ({direction})",
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredUtc,
                PostedByUserId = null,
                PostedAtUtc = null
            };
            context.JournalEntries.Add(journal);
            await context.SaveChangesAsync(cancellationToken);

            var debitAccountId = direction == ChequeDirection.Received
                ? account.GlAccountId
                : offsetAccountId!.Value;
            var creditAccountId = direction == ChequeDirection.Received
                ? offsetAccountId!.Value
                : account.GlAccountId;

            var line1 = new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = debitAccountId,
                PartyId = debitAccountId == offsetAccountId ? cheque.PartyId : null,
                Debit = baseAmount,
                Credit = 0m,
                Description = journal.Description,
                ReferenceNo = cheque.ChequeNumber,
                CreatedAtUtc = occurredUtc
            };
            var line2 = new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = creditAccountId,
                PartyId = creditAccountId == offsetAccountId ? cheque.PartyId : null,
                Debit = 0m,
                Credit = baseAmount,
                Description = journal.Description,
                ReferenceNo = cheque.ChequeNumber,
                CreatedAtUtc = occurredUtc
            };

            context.JournalEntryLines.AddRange(line1, line2);
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = baseAmount;
            journal.TotalCredit = baseAmount;
            journal.PostedByUserId = userId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);

            if (!string.Equals(cheque.CurrencyCode, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
            {
                context.JournalLineCurrencyFacts.AddRange(
                    BuildCurrencyFact(companyId, line1.Id, cheque.CurrencyCode, cheque.Amount, company.BaseCurrencyCode, effectiveRate, actionDate, "ChequeClearing", occurredUtc),
                    BuildCurrencyFact(companyId, line2.Id, cheque.CurrencyCode, cheque.Amount, company.BaseCurrencyCode, effectiveRate, actionDate, "ChequeClearing", occurredUtc));
            }

            cheque.ClearingJournalEntryId = journal.Id;
            commandExecution!.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = occurredUtc;
        }
        else if (targetStatus == ChequeStatus.Bounced)
        {
            cheque.BounceReason = reason;
        }
        else if (targetStatus == ChequeStatus.Replaced && !string.IsNullOrWhiteSpace(replacementChequeNumber))
        {
            var replacement = new ChequeRegisterRecord
            {
                CompanyId = companyId,
                TreasuryAccountId = cheque.TreasuryAccountId,
                Direction = cheque.Direction,
                ChequeNumber = replacementChequeNumber.Trim(),
                PartyId = cheque.PartyId,
                VoucherId = cheque.VoucherId,
                IssueDate = actionDate,
                MaturityDate = cheque.MaturityDate >= actionDate ? cheque.MaturityDate : actionDate,
                Amount = cheque.Amount,
                CurrencyCode = cheque.CurrencyCode,
                Status = (int)ChequeStatus.Registered,
                CreatedAtUtc = occurredAtUtc,
                UpdatedAtUtc = occurredAtUtc
            };
            context.ChequeRegisters.Add(replacement);
            await context.SaveChangesAsync(cancellationToken);
            cheque.ReplacementChequeId = replacement.Id;
        }

        cheque.Status = (int)targetStatus;
        cheque.UpdatedAtUtc = occurredAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = $"TREASURY_CHEQUE_{targetStatus.ToString().ToUpperInvariant()}",
            EntityType = TargetTypeChequeRegister,
            EntityId = cheque.Id,
            DocumentNo = cheque.ChequeNumber,
            OccurredAtUtc = occurredAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeChequeRegister, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return cheque;
    }

    public async Task<TreasuryTransferRecord> PostTransferAsync(
        long companyId,
        Guid commandId,
        TreasuryAccountRecord sourceAccount,
        TreasuryAccountRecord destinationAccount,
        DateOnly transferDate,
        decimal sourceAmount,
        decimal destinationAmount,
        decimal exchangeRate,
        decimal baseAmount,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        decimal? destinationExchangeRate = null,
        long? fxGainLossAccountId = null)
    {
        ArgumentNullException.ThrowIfNull(sourceAccount);
        ArgumentNullException.ThrowIfNull(destinationAccount);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostTransfer}|{companyId}|{sourceAccount.Id}|{destinationAccount.Id}|{transferDate:yyyy-MM-dd}|{sourceAmount.ToString(CultureInfo.InvariantCulture)}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{destinationExchangeRate?.ToString(CultureInfo.InvariantCulture)}|{fxGainLossAccountId}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.TreasuryTransfers
                .AsNoTracking()
                .SingleAsync(
                    t => t.CompanyId == companyId && t.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var company = await context.Companies
            .AsNoTracking()
            .SingleAsync(c => c.Id == companyId, cancellationToken);

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            transferDate,
            cancellationToken);

        var carryingBaseAmount = baseAmount;
        var sourceCarryingRate = exchangeRate;
        var realizedFxDiff = 0m;

        if (!string.Equals(sourceAccount.CurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            var postedStatus = (byte)JournalStatus.Posted;
            var sourceLines = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      line.AccountId == sourceAccount.GlAccountId &&
                      entry.Status == postedStatus
                select new
                {
                    line.Id,
                    line.Debit,
                    line.Credit
                })
                .ToArrayAsync(cancellationToken);

            if (sourceLines.Length > 0)
            {
                var sourceLineIds = sourceLines.Select(l => l.Id).ToArray();
                var fxFacts = await context.JournalLineCurrencyFacts
                    .AsNoTracking()
                    .Where(f => f.CompanyId == companyId &&
                                sourceLineIds.Contains(f.JournalEntryLineId) &&
                                f.TransactionCurrencyCode == sourceAccount.CurrencyCode)
                    .ToDictionaryAsync(
                        f => f.JournalEntryLineId,
                        f => f.TransactionAmount,
                        cancellationToken);

                var totalBaseNet = 0m;
                var totalForeignNet = 0m;
                foreach (var line in sourceLines)
                {
                    totalBaseNet += line.Debit - line.Credit;
                    if (fxFacts.TryGetValue(line.Id, out var txAmt))
                    {
                        totalForeignNet += line.Debit >= line.Credit ? txAmt : -txAmt;
                    }
                }

                if (totalForeignNet > 0m && totalBaseNet > 0m)
                {
                    var avgBookRate = totalBaseNet / totalForeignNet;
                    carryingBaseAmount = sourceAmount == totalForeignNet
                        ? CurrencyRules.RoundMonetary(totalBaseNet, company.CurrencyScale)
                        : CurrencyRules.RoundMonetary(sourceAmount * avgBookRate, company.CurrencyScale);
                    sourceCarryingRate = Math.Round(avgBookRate, CurrencyRules.ExchangeRateScale, CurrencyRules.MonetaryRounding);
                    realizedFxDiff = CurrencyRules.RoundMonetary(baseAmount - carryingBaseAmount, company.CurrencyScale);
                }
            }
        }

        if (realizedFxDiff != 0m && !fxGainLossAccountId.HasValue)
        {
            throw new TreasuryDomainException(
                TreasuryService.FxGainLossAccountRequiredErrorCode,
                $"Realized FX difference of {realizedFxDiff} {baseCurrencyCode} occurred when transferring from foreign-currency account '{sourceAccount.Code}'. An FxGainLossAccountId is required.");
        }

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostTransfer,
            TargetEntityType = TargetTypeTreasuryTransfer,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var transferNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.TreasuryTransfer,
            "TRF",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var journalTotal = Math.Max(baseAmount, carryingBaseAmount);
        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = transferNo,
            JournalType = (byte)JournalType.TreasuryTransfer,
            DocumentDate = transferDate,
            PostingDate = transferDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = transferNo,
            Description = description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var debitLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 1,
            AccountId = destinationAccount.GlAccountId,
            Debit = baseAmount,
            Credit = 0m,
            Description = description,
            ReferenceNo = transferNo,
            CreatedAtUtc = occurredUtc
        };
        var creditLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 2,
            AccountId = sourceAccount.GlAccountId,
            Debit = 0m,
            Credit = carryingBaseAmount,
            Description = description,
            ReferenceNo = transferNo,
            CreatedAtUtc = occurredUtc
        };

        var journalLines = new List<JournalEntryLine>(3) { debitLine, creditLine };
        if (realizedFxDiff != 0m)
        {
            journalLines.Add(new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 3,
                AccountId = fxGainLossAccountId!.Value,
                Debit = realizedFxDiff < 0m ? Math.Abs(realizedFxDiff) : 0m,
                Credit = realizedFxDiff > 0m ? realizedFxDiff : 0m,
                Description = realizedFxDiff > 0m
                    ? $"Realized FX gain on {transferNo}"
                    : $"Realized FX loss on {transferNo}",
                ReferenceNo = transferNo,
                CreatedAtUtc = occurredUtc
            });
        }

        context.JournalEntryLines.AddRange(journalLines);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = journalTotal;
        journal.TotalCredit = journalTotal;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        if (!string.Equals(destinationAccount.CurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            var destRate = destinationExchangeRate
                ?? (destinationAmount > 0m ? Math.Round(baseAmount / destinationAmount, CurrencyRules.ExchangeRateScale, MidpointRounding.ToEven) : exchangeRate);
            context.JournalLineCurrencyFacts.Add(BuildCurrencyFact(
                companyId,
                debitLine.Id,
                destinationAccount.CurrencyCode,
                destinationAmount,
                baseCurrencyCode,
                destRate,
                transferDate,
                "TreasuryTransfer",
                occurredUtc));
        }

        if (!string.Equals(sourceAccount.CurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            context.JournalLineCurrencyFacts.Add(BuildCurrencyFact(
                companyId,
                creditLine.Id,
                sourceAccount.CurrencyCode,
                sourceAmount,
                baseCurrencyCode,
                sourceCarryingRate,
                transferDate,
                "TreasuryTransfer",
                occurredUtc));
        }

        var transfer = new TreasuryTransferRecord
        {
            CompanyId = companyId,
            TransferNumber = transferNo,
            SourceTreasuryAccountId = sourceAccount.Id,
            DestinationTreasuryAccountId = destinationAccount.Id,
            TransferDate = transferDate,
            SourceAmount = sourceAmount,
            SourceCurrencyCode = sourceAccount.CurrencyCode,
            ExchangeRate = exchangeRate,
            BaseAmount = baseAmount,
            JournalEntryId = journal.Id,
            Status = (int)TreasuryTransferStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc
        };
        context.TreasuryTransfers.Add(transfer);
        await context.SaveChangesAsync(cancellationToken);

        commandExecution.TargetEntityId = transfer.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_TRANSFER_POSTED",
            EntityType = TargetTypeTreasuryTransfer,
            EntityId = transfer.Id,
            DocumentNo = transfer.TransferNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return transfer;
    }

    public async Task<TreasuryTransferRecord> ReverseTransferAsync(
        long companyId,
        long transferId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseTransfer}|{companyId}|{transferId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.TreasuryTransfers
                .AsNoTracking()
                .SingleAsync(t => t.CompanyId == companyId && t.Id == transferId, cancellationToken);
        }

        var transfer = await context.TreasuryTransfers
            .SingleOrDefaultAsync(t => t.CompanyId == companyId && t.Id == transferId, cancellationToken);
        if (transfer is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.TransferNotFoundErrorCode,
                $"Treasury transfer {transferId} was not found.");
        }

        EnsureRowVersionMatches(transfer.RowVersion, expectedRowVersion, TargetTypeTreasuryTransfer);
        context.Entry(transfer).Property(t => t.RowVersion).OriginalValue = expectedRowVersion;

        TreasuryTransferRules.EnsureValidTransition(
            (TreasuryTransferStatus)transfer.Status,
            TreasuryTransferStatus.Reversed);

        if (!transfer.JournalEntryId.HasValue)
        {
            throw new TreasuryDomainException(
                TreasuryTransferRules.InvalidTransferTransitionErrorCode,
                $"Treasury transfer {transferId} does not have a posted journal entry.");
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseTransfer,
            TargetEntityType = TargetTypeTreasuryTransfer,
            TargetEntityId = transfer.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            transfer.JournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.TreasuryTransfer,
            requiredSourceJournalNo: transfer.TransferNumber,
            requiredSourceAmount: null,
            rejectTreasuryLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue("TREASURY_REVERSAL_FAILED", "Failed to reverse treasury transfer journal.");
            throw new TreasuryDomainException(issue.Code, issue.Message);
        }

        transfer.Status = (int)TreasuryTransferStatus.Reversed;
        transfer.UpdatedAtUtc = occurredAtUtc;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_TRANSFER_REVERSED",
            EntityType = TargetTypeTreasuryTransfer,
            EntityId = transfer.Id,
            DocumentNo = transfer.TransferNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeTreasuryTransfer, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return transfer;
    }

    public async Task<TreasuryAdjustmentRecord> PostAdjustmentAsync(
        long companyId,
        Guid commandId,
        TreasuryAccountRecord account,
        long offsetAccountId,
        TreasuryAdjustmentKind kind,
        DateOnly adjustmentDate,
        decimal amount,
        decimal exchangeRate,
        decimal baseAmount,
        string baseCurrencyCode,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(account);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostAdjustment}|{companyId}|{account.Id}|{offsetAccountId}|{(int)kind}|{adjustmentDate:yyyy-MM-dd}|{amount.ToString(CultureInfo.InvariantCulture)}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.TreasuryAdjustments
                .AsNoTracking()
                .SingleAsync(
                    a => a.CompanyId == companyId && a.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            adjustmentDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostAdjustment,
            TargetEntityType = TargetTypeTreasuryAdjustment,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var prefix = kind == TreasuryAdjustmentKind.PettyCashReplenishment ? "PCR" : "BCH";
        var adjustmentNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.TreasuryAdjustment,
            prefix,
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = adjustmentNo,
            JournalType = (byte)JournalType.TreasuryAdjustment,
            DocumentDate = adjustmentDate,
            PostingDate = adjustmentDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = adjustmentNo,
            Description = description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var (debitAccountId, creditAccountId) = kind switch
        {
            TreasuryAdjustmentKind.BankCharge => (offsetAccountId, account.GlAccountId),
            TreasuryAdjustmentKind.BankInterest => (account.GlAccountId, offsetAccountId),
            TreasuryAdjustmentKind.PettyCashReplenishment => (account.GlAccountId, offsetAccountId),
            _ => throw new TreasuryDomainException(
                TreasuryService.InvalidAdjustmentErrorCode,
                $"Treasury adjustment kind '{kind}' is not supported.")
        };

        var debitLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 1,
            AccountId = debitAccountId,
            Debit = baseAmount,
            Credit = 0m,
            Description = description,
            ReferenceNo = adjustmentNo,
            CreatedAtUtc = occurredUtc
        };
        var creditLine = new JournalEntryLine
        {
            CompanyId = companyId,
            JournalEntryId = journal.Id,
            LineNo = 2,
            AccountId = creditAccountId,
            Debit = 0m,
            Credit = baseAmount,
            Description = description,
            ReferenceNo = adjustmentNo,
            CreatedAtUtc = occurredUtc
        };
        context.JournalEntryLines.AddRange(debitLine, creditLine);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = baseAmount;
        journal.TotalCredit = baseAmount;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        if (!string.Equals(account.CurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            context.JournalLineCurrencyFacts.AddRange(
                BuildCurrencyFact(companyId, debitLine.Id, account.CurrencyCode, amount, baseCurrencyCode, exchangeRate, adjustmentDate, "TreasuryAdjustment", occurredUtc),
                BuildCurrencyFact(companyId, creditLine.Id, account.CurrencyCode, amount, baseCurrencyCode, exchangeRate, adjustmentDate, "TreasuryAdjustment", occurredUtc));
        }

        var adjustment = new TreasuryAdjustmentRecord
        {
            CompanyId = companyId,
            AdjustmentNumber = adjustmentNo,
            TreasuryAccountId = account.Id,
            OffsetAccountId = offsetAccountId,
            Kind = (int)kind,
            AdjustmentDate = adjustmentDate,
            Amount = amount,
            CurrencyCode = account.CurrencyCode,
            ExchangeRate = exchangeRate,
            BaseAmount = baseAmount,
            JournalEntryId = journal.Id,
            Status = (int)TreasuryTransferStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            UpdatedAtUtc = occurredAtUtc
        };
        context.TreasuryAdjustments.Add(adjustment);
        await context.SaveChangesAsync(cancellationToken);

        commandExecution.TargetEntityId = adjustment.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_ADJUSTMENT_POSTED",
            EntityType = TargetTypeTreasuryAdjustment,
            EntityId = adjustment.Id,
            DocumentNo = adjustment.AdjustmentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return adjustment;
    }

    public async Task<TreasuryAdjustmentRecord> ReverseAdjustmentAsync(
        long companyId,
        long adjustmentId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseAdjustment}|{companyId}|{adjustmentId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.TreasuryAdjustments
                .AsNoTracking()
                .SingleAsync(a => a.CompanyId == companyId && a.Id == adjustmentId, cancellationToken);
        }

        var adjustment = await context.TreasuryAdjustments
            .SingleOrDefaultAsync(a => a.CompanyId == companyId && a.Id == adjustmentId, cancellationToken);
        if (adjustment is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.AdjustmentNotFoundErrorCode,
                $"Treasury adjustment {adjustmentId} was not found.");
        }

        EnsureRowVersionMatches(adjustment.RowVersion, expectedRowVersion, TargetTypeTreasuryAdjustment);
        context.Entry(adjustment).Property(a => a.RowVersion).OriginalValue = expectedRowVersion;

        TreasuryTransferRules.EnsureValidTransition(
            (TreasuryTransferStatus)adjustment.Status,
            TreasuryTransferStatus.Reversed);

        if (!adjustment.JournalEntryId.HasValue)
        {
            throw new TreasuryDomainException(
                TreasuryTransferRules.InvalidTransferTransitionErrorCode,
                $"Treasury adjustment {adjustmentId} does not have a posted journal entry.");
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            reversalDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeReverseAdjustment,
            TargetEntityType = TargetTypeTreasuryAdjustment,
            TargetEntityId = adjustment.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            companyId,
            adjustment.JournalEntryId.Value,
            userId,
            occurredUtc,
            reversalDate,
            fiscalYearId,
            periodId,
            reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.TreasuryAdjustment,
            requiredSourceJournalNo: adjustment.AdjustmentNumber,
            requiredSourceAmount: adjustment.BaseAmount,
            rejectTreasuryLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue("TREASURY_REVERSAL_FAILED", "Failed to reverse treasury adjustment journal.");
            throw new TreasuryDomainException(issue.Code, issue.Message);
        }

        adjustment.Status = (int)TreasuryTransferStatus.Reversed;
        adjustment.UpdatedAtUtc = occurredAtUtc;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_ADJUSTMENT_REVERSED",
            EntityType = TargetTypeTreasuryAdjustment,
            EntityId = adjustment.Id,
            DocumentNo = adjustment.AdjustmentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeTreasuryAdjustment, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return adjustment;
    }

    public async Task<TreasuryCashPositionData?> LoadCashPositionDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new TreasuryCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            return null;
        }

        var accounts = await context.TreasuryAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.IsActive)
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Code)
            .ToArrayAsync(cancellationToken);

        var accountBalances = new List<TreasuryAccountBalanceData>(accounts.Length);
        foreach (var account in accounts)
        {
            var lines = await LoadBookLinesCoreAsync(
                context,
                companyId,
                account.GlAccountId,
                asOfDate,
                account.CurrencyCode,
                company.BaseCurrencyCode,
                cancellationToken);
            accountBalances.Add(new TreasuryAccountBalanceData(account, lines.Sum(l => l.SignedAmount)));
        }

        var registered = (int)ChequeStatus.Registered;
        var deposited = (int)ChequeStatus.Deposited;
        var activeCheques = await context.ChequeRegisters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && (c.Status == registered || c.Status == deposited))
            .OrderBy(c => c.MaturityDate)
            .ThenBy(c => c.Id)
            .ToArrayAsync(cancellationToken);

        var openDocuments = new List<TreasuryOpenDocumentData>();

        var arDocs = await context.CustomerDocuments
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId &&
                        d.Status == (byte)CustomerDocumentStatus.Posted &&
                        d.Settlement == (byte)CustomerDocumentSettlement.Credit &&
                        (d.Kind == (byte)CustomerDocumentKind.Invoice ||
                         d.Kind == (byte)CustomerDocumentKind.SupplementaryInvoice ||
                         d.Kind == (byte)CustomerDocumentKind.DebitNote))
            .ToArrayAsync(cancellationToken);

        if (arDocs.Length > 0)
        {
            var arIds = arDocs.Select(d => d.Id).ToArray();
            var arAllocated = await context.CustomerSettlementAllocations
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId &&
                            a.Status == (byte)CustomerAllocationStatus.Active &&
                            arIds.Contains(a.TargetCustomerDocumentId))
                .GroupBy(a => a.TargetCustomerDocumentId)
                .Select(g => new { DocumentId = g.Key, Total = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.DocumentId, x => x.Total, cancellationToken);

            foreach (var doc in arDocs)
            {
                var settled = arAllocated.GetValueOrDefault(doc.Id, 0m);
                var openAmount = doc.GrossAmount - settled;
                if (openAmount > 0m)
                {
                    openDocuments.Add(new TreasuryOpenDocumentData(
                        doc.Id,
                        doc.DocumentNumber,
                        IsReceivable: true,
                        doc.DueDate,
                        doc.CurrencyCode,
                        openAmount));
                }
            }
        }

        var apDocs = await context.SupplierDocuments
            .AsNoTracking()
            .Where(d => d.CompanyId == companyId &&
                        d.Status == (byte)SupplierDocumentStatus.Posted &&
                        d.Settlement == (byte)PurchaseSettlementTerms.Credit &&
                        (d.Kind == (byte)SupplierDocumentKind.Invoice ||
                         d.Kind == (byte)SupplierDocumentKind.SupplementaryInvoice))
            .ToArrayAsync(cancellationToken);

        if (apDocs.Length > 0)
        {
            var apIds = apDocs.Select(d => d.Id).ToArray();
            var apAllocated = await context.SupplierSettlementAllocations
                .AsNoTracking()
                .Where(a => a.CompanyId == companyId &&
                            a.Status == (byte)SupplierAllocationStatus.Active &&
                            apIds.Contains(a.SupplierDocumentId))
                .GroupBy(a => a.SupplierDocumentId)
                .Select(g => new { DocumentId = g.Key, Total = g.Sum(x => x.Amount) })
                .ToDictionaryAsync(x => x.DocumentId, x => x.Total, cancellationToken);

            foreach (var doc in apDocs)
            {
                var settled = apAllocated.GetValueOrDefault(doc.Id, 0m);
                var openAmount = doc.GrossAmount - settled;
                if (openAmount > 0m)
                {
                    openDocuments.Add(new TreasuryOpenDocumentData(
                        doc.Id,
                        doc.SupplierInvoiceNumber,
                        IsReceivable: false,
                        doc.DueDate,
                        doc.CurrencyCode,
                        openAmount));
                }
            }
        }

        var currencyScales = await context.CurrencyMasters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId)
            .ToDictionaryAsync(
                c => c.Code.ToUpperInvariant(),
                c => c.Scale,
                StringComparer.OrdinalIgnoreCase,
                cancellationToken);
        currencyScales[company.BaseCurrencyCode.ToUpperInvariant()] = company.BaseCurrencyScale;

        var rateRecords = await context.ExchangeRateRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.BaseCurrencyCode == company.BaseCurrencyCode &&
                        r.EffectiveDate <= asOfDate)
            .OrderByDescending(r => r.EffectiveDate)
            .ThenByDescending(r => r.Id)
            .ToArrayAsync(cancellationToken);

        var latestRates = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        foreach (var rate in rateRecords)
        {
            if (!latestRates.ContainsKey(rate.TransactionCurrencyCode))
            {
                latestRates[rate.TransactionCurrencyCode] = rate.Rate;
            }
        }

        return new TreasuryCashPositionData(
            company,
            accountBalances,
            activeCheques,
            openDocuments,
            latestRates,
            currencyScales);
    }
}
