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
    public async Task<BankReconciliationRecord> StartReconciliationAsync(
        BankReconciliationRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.BankReconciliations.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "TREASURY_RECONCILIATION_STARTED",
            EntityType = "BankReconciliation",
            EntityId = record.Id,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<TreasuryReconciliationBundle?> GetReconciliationBundleAsync(
        long companyId,
        long reconciliationId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken);
    }

    public async Task<IReadOnlyList<TreasuryBookLineData>> GetBookLinesForReconciliationAsync(
        long companyId,
        long glAccountId,
        DateOnly upToDate,
        string accountCurrencyCode,
        string baseCurrencyCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await LoadBookLinesCoreAsync(
            context,
            companyId,
            glAccountId,
            upToDate,
            accountCurrencyCode,
            baseCurrencyCode,
            cancellationToken);
    }

    public async Task<decimal> GetGlBookBalanceAsync(
        long companyId,
        long glAccountId,
        DateOnly upToDate,
        string accountCurrencyCode,
        string baseCurrencyCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var lines = await LoadBookLinesCoreAsync(
            context,
            companyId,
            glAccountId,
            upToDate,
            accountCurrencyCode,
            baseCurrencyCode,
            cancellationToken);
        return lines.Sum(l => l.SignedAmount);
    }

    public async Task<TreasuryReconciliationBundle> ApplyManualMatchAsync(
        long companyId,
        long reconciliationId,
        long statementLineId,
        IReadOnlyList<BankReconciliationMatchRecord> matches,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null,
        byte[]? expectedRowVersion = null)
    {
        ArgumentNullException.ThrowIfNull(matches);

        if (commandId.HasValue && commandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                TreasuryService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var occurredAtUtc = DateTime.UtcNow;
        CommandExecution? commandExecution = null;
        if (commandId.HasValue)
        {
            var matchedLineKey = string.Join(",", matches.Select(m => m.JournalEntryLineId).OrderBy(id => id));
            var requestHash = ComputeRequestHash(
                $"{CommandTypeApplyManualMatch}|{companyId}|{reconciliationId}|{statementLineId}|{matchedLineKey}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId.Value,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId.Value,
                CommandType = CommandTypeApplyManualMatch,
                TargetEntityType = TargetTypeBankReconciliation,
                TargetEntityId = reconciliationId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = occurredAtUtc
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var reconciliation = await context.BankReconciliations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BankReconciliation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {reconciliationId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (reconciliation is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationNotFoundErrorCode,
                $"Bank reconciliation {reconciliationId} was not found.");
        }

        if ((BankReconciliationStatus)reconciliation.Status != BankReconciliationStatus.InProgress)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationStatusConflictErrorCode,
                "Matches can only be applied to an InProgress bank reconciliation.");
        }

        if (expectedRowVersion is not null)
        {
            EnsureRowVersionMatches(reconciliation.RowVersion, expectedRowVersion, TargetTypeBankReconciliation);
            context.Entry(reconciliation).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;
        }

        var statementLine = await context.BankStatementLines
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BankStatementLine] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {statementLineId}
                   AND [BankStatementImportId] = {reconciliation.BankStatementImportId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (statementLine is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.StatementLineNotFoundErrorCode,
                $"Bank statement line {statementLineId} was not found.");
        }

        if ((BankStatementLineStatus)statementLine.Status != BankStatementLineStatus.Unmatched)
        {
            throw new TreasuryDomainException(
                BankReconciliationEngine.DuplicateMatchErrorCode,
                $"Bank statement line {statementLineId} is already matched.");
        }

        var lineIds = matches.Select(m => m.JournalEntryLineId).Distinct().ToArray();
        var alreadyMatched = await (
            from match in context.BankReconciliationMatches.AsNoTracking()
            join rec in context.BankReconciliations.AsNoTracking()
                on new { match.CompanyId, Id = match.BankReconciliationId }
                equals new { rec.CompanyId, rec.Id }
            where match.CompanyId == companyId &&
                  lineIds.Contains(match.JournalEntryLineId) &&
                  rec.Status != (int)BankReconciliationStatus.Reversed
            select match.JournalEntryLineId)
            .AnyAsync(cancellationToken);
        if (alreadyMatched)
        {
            throw new TreasuryDomainException(
                BankReconciliationEngine.DuplicateMatchErrorCode,
                "One or more selected GL lines are already matched in an active or finalized bank reconciliation.");
        }

        context.BankReconciliationMatches.AddRange(matches);
        statementLine.Status = (int)BankStatementLineStatus.Matched;
        reconciliation.UpdatedAtUtc = DateTimeOffset.UtcNow;

        if (commandExecution is not null)
        {
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = occurredAtUtc;
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_RECONCILIATION_MATCHED",
            EntityType = "BankReconciliation",
            EntityId = reconciliation.Id,
            OccurredAtUtc = occurredAtUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBankReconciliation, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
    }

    public async Task<TreasuryReconciliationBundle> FinalizeReconciliationAsync(
        long companyId,
        long reconciliationId,
        decimal bookBalance,
        decimal statementClosingBalance,
        decimal outstandingDepositsTotal,
        decimal unpresentedChequesTotal,
        decimal difference,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset finalizedAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (commandId.HasValue && commandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                TreasuryService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (commandId.HasValue)
        {
            var requestHash = ComputeRequestHash(
                $"{CommandTypeFinalizeReconciliation}|{companyId}|{reconciliationId}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId.Value,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId.Value,
                CommandType = CommandTypeFinalizeReconciliation,
                TargetEntityType = TargetTypeBankReconciliation,
                TargetEntityId = reconciliationId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = finalizedAtUtc.UtcDateTime
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var reconciliation = await context.BankReconciliations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BankReconciliation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {reconciliationId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (reconciliation is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationNotFoundErrorCode,
                $"Bank reconciliation {reconciliationId} was not found.");
        }

        if ((BankReconciliationStatus)reconciliation.Status != BankReconciliationStatus.InProgress)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationStatusConflictErrorCode,
                "Only an InProgress bank reconciliation can be finalized.");
        }

        EnsureRowVersionMatches(reconciliation.RowVersion, expectedRowVersion, TargetTypeBankReconciliation);
        context.Entry(reconciliation).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;

        var account = await context.TreasuryAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == reconciliation.TreasuryAccountId,
                cancellationToken)
            ?? throw new TreasuryDomainException(
                TreasuryService.AccountNotFoundErrorCode,
                $"Treasury account {reconciliation.TreasuryAccountId} was not found.");

        var statementImport = await context.BankStatementImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                s => s.CompanyId == companyId && s.Id == reconciliation.BankStatementImportId,
                cancellationToken)
            ?? throw new TreasuryDomainException(
                TreasuryService.ReconciliationNotFoundErrorCode,
                $"Bank statement import {reconciliation.BankStatementImportId} was not found.");

        var company = await context.Companies
            .AsNoTracking()
            .SingleOrDefaultAsync(c => c.Id == companyId, cancellationToken)
            ?? throw new TreasuryDomainException(
                TreasuryService.AccountNotFoundErrorCode,
                $"Company {companyId} was not found.");

        var currencyScale = company.CurrencyScale;
        if (!string.Equals(account.CurrencyCode, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            var currencyRecord = await context.CurrencyMasters
                .AsNoTracking()
                .SingleOrDefaultAsync(
                    c => c.CompanyId == companyId && c.Code == account.CurrencyCode,
                    cancellationToken);
            if (currencyRecord is not null)
            {
                currencyScale = currencyRecord.Scale;
            }
        }

        var bookLines = await LoadBookLinesCoreAsync(
            context,
            companyId,
            account.GlAccountId,
            reconciliation.StatementDate,
            account.CurrencyCode,
            company.BaseCurrencyCode,
            cancellationToken);

        var computedBookBalance = CurrencyRules.RoundMonetary(
            bookLines.Sum(line => line.SignedAmount),
            currencyScale);

        var outstandingDeposits = new List<ReconciliationCarryForwardItem>();
        var unpresentedCheques = new List<ReconciliationCarryForwardItem>();

        foreach (var line in bookLines.Where(l => !l.IsMatched && l.SignedAmount != 0m))
        {
            var deterministicId = new Guid(
                unchecked((int)(line.JournalEntryLineId & 0xFFFFFFFFL)),
                unchecked((short)((line.JournalEntryLineId >> 32) & 0xFFFFL)),
                unchecked((short)((line.JournalEntryLineId >> 48) & 0xFFFFL)),
                0, 0, 0, 0, 0, 0, 0, 0);

            if (line.SignedAmount > 0m)
            {
                outstandingDeposits.Add(new ReconciliationCarryForwardItem(
                    deterministicId,
                    ReconciliationCarryForwardKind.OutstandingDeposit,
                    line.PostingDate,
                    line.ReferenceNo ?? string.Empty,
                    line.Description,
                    line.SignedAmount));
            }
            else
            {
                unpresentedCheques.Add(new ReconciliationCarryForwardItem(
                    deterministicId,
                    ReconciliationCarryForwardKind.UnpresentedCheque,
                    line.PostingDate,
                    line.ReferenceNo ?? string.Empty,
                    line.Description,
                    Math.Abs(line.SignedAmount)));
            }
        }

        var proof = BankReconciliationEngine.EvaluateProof(
            openingBookBalance: computedBookBalance,
            periodBookMovements: 0m,
            outstandingDeposits,
            unpresentedCheques,
            statementImport.ClosingBalance,
            currencyScale);

        BankReconciliationEngine.EnsureBalancedProof(proof);

        _ = (bookBalance, statementClosingBalance, outstandingDepositsTotal, unpresentedChequesTotal, difference);

        reconciliation.BookBalance = proof.AdjustedBookBalance;
        reconciliation.StatementClosingBalance = proof.StatementClosingBalance;
        reconciliation.OutstandingDepositsTotal = proof.TotalOutstandingDeposits;
        reconciliation.UnpresentedChequesTotal = proof.TotalUnpresentedCheques;
        reconciliation.Difference = proof.Difference;
        reconciliation.Status = (int)BankReconciliationStatus.Finalized;
        reconciliation.FinalizedAtUtc = finalizedAtUtc;
        reconciliation.FinalizedByUserId = userId;
        reconciliation.UpdatedAtUtc = finalizedAtUtc;

        if (commandExecution is not null)
        {
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = finalizedAtUtc.UtcDateTime;
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_RECONCILIATION_FINALIZED",
            EntityType = "BankReconciliation",
            EntityId = reconciliation.Id,
            OccurredAtUtc = finalizedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBankReconciliation, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
    }

    public async Task<TreasuryReconciliationBundle> ReverseReconciliationAsync(
        long companyId,
        long reconciliationId,
        string reason,
        byte[] expectedRowVersion,
        long userId,
        DateTimeOffset reversedAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken,
        Guid? commandId = null)
    {
        ArgumentNullException.ThrowIfNull(expectedRowVersion);

        if (commandId.HasValue && commandId.Value == Guid.Empty)
        {
            throw new TreasuryDomainException(
                TreasuryService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        CommandExecution? commandExecution = null;
        if (commandId.HasValue)
        {
            var requestHash = ComputeRequestHash(
                $"{CommandTypeReverseReconciliation}|{companyId}|{reconciliationId}|{reason}");
            var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
                context,
                companyId,
                commandId.Value,
                cancellationToken);
            if (existingCommand is not null)
            {
                EnsureIdempotentCommandMatch(existingCommand, requestHash);
                return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
            }

            commandExecution = new CommandExecution
            {
                CompanyId = companyId,
                CommandId = commandId.Value,
                CommandType = CommandTypeReverseReconciliation,
                TargetEntityType = TargetTypeBankReconciliation,
                TargetEntityId = reconciliationId,
                RequestHash = requestHash,
                Status = FinancialCommandStates.Pending,
                CreatedByUserId = userId,
                CreatedAtUtc = reversedAtUtc.UtcDateTime
            };
            context.CommandExecutions.Add(commandExecution);
            await context.SaveChangesAsync(cancellationToken);
        }

        var reconciliation = await context.BankReconciliations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[BankReconciliation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {reconciliationId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (reconciliation is null)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationNotFoundErrorCode,
                $"Bank reconciliation {reconciliationId} was not found.");
        }

        if ((BankReconciliationStatus)reconciliation.Status != BankReconciliationStatus.Finalized)
        {
            throw new TreasuryDomainException(
                TreasuryService.ReconciliationStatusConflictErrorCode,
                "Only a Finalized bank reconciliation can be reversed.");
        }

        EnsureRowVersionMatches(reconciliation.RowVersion, expectedRowVersion, TargetTypeBankReconciliation);
        context.Entry(reconciliation).Property(r => r.RowVersion).OriginalValue = expectedRowVersion;

        reconciliation.Status = (int)BankReconciliationStatus.Reversed;
        reconciliation.UpdatedAtUtc = reversedAtUtc;

        var matchedLineIds = await context.BankReconciliationMatches
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.BankReconciliationId == reconciliation.Id)
            .Select(m => m.BankStatementLineId)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        if (matchedLineIds.Length > 0)
        {
            var statementLines = await context.BankStatementLines
                .Where(l => l.CompanyId == companyId && matchedLineIds.Contains(l.Id))
                .ToArrayAsync(cancellationToken);
            foreach (var line in statementLines)
            {
                line.Status = (int)BankStatementLineStatus.Unmatched;
            }
        }

        if (commandExecution is not null)
        {
            commandExecution.Status = FinancialCommandStates.Succeeded;
            commandExecution.CompletedAtUtc = reversedAtUtc.UtcDateTime;
        }

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "TREASURY_RECONCILIATION_REVERSED",
            EntityType = "BankReconciliation",
            EntityId = reconciliation.Id,
            OccurredAtUtc = reversedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeBankReconciliation, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return (await LoadReconciliationBundleAsync(context, companyId, reconciliationId, cancellationToken))!;
    }

    private static async Task<TreasuryReconciliationBundle?> LoadReconciliationBundleAsync(
        LedgerFlowDbContext context,
        long companyId,
        long reconciliationId,
        CancellationToken cancellationToken)
    {
        var rec = await context.BankReconciliations
            .AsNoTracking()
            .SingleOrDefaultAsync(
                r => r.CompanyId == companyId && r.Id == reconciliationId,
                cancellationToken);
        if (rec is null)
        {
            return null;
        }

        var account = await context.TreasuryAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == rec.TreasuryAccountId,
                cancellationToken);
        var stmt = await context.BankStatementImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                s => s.CompanyId == companyId && s.Id == rec.BankStatementImportId,
                cancellationToken);
        if (account is null || stmt is null)
        {
            return null;
        }

        var lines = await context.BankStatementLines
            .AsNoTracking()
            .Where(l => l.CompanyId == companyId && l.BankStatementImportId == rec.BankStatementImportId)
            .OrderBy(l => l.LineNumber)
            .ToArrayAsync(cancellationToken);

        var matches = await context.BankReconciliationMatches
            .AsNoTracking()
            .Where(m => m.CompanyId == companyId && m.BankReconciliationId == rec.Id)
            .OrderBy(m => m.Id)
            .ToArrayAsync(cancellationToken);

        return new TreasuryReconciliationBundle(rec, account, stmt, lines, matches);
    }

    private static async Task<IReadOnlyList<TreasuryBookLineData>> LoadBookLinesCoreAsync(
        LedgerFlowDbContext context,
        long companyId,
        long glAccountId,
        DateOnly upToDate,
        string accountCurrencyCode,
        string baseCurrencyCode,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)JournalStatus.Posted;
        var rawLines = await (
            from line in context.JournalEntryLines.AsNoTracking()
            join entry in context.JournalEntries.AsNoTracking()
                on new { line.CompanyId, Id = line.JournalEntryId }
                equals new { entry.CompanyId, entry.Id }
            where line.CompanyId == companyId &&
                  line.AccountId == glAccountId &&
                  entry.Status == postedStatus &&
                  entry.PostingDate <= upToDate
            orderby entry.PostingDate, line.Id
            select new
            {
                line.Id,
                line.JournalEntryId,
                entry.PostingDate,
                line.Debit,
                line.Credit,
                LineReferenceNo = line.ReferenceNo,
                EntryReferenceNo = entry.ReferenceNo,
                entry.JournalNo,
                LineDescription = line.Description,
                EntryDescription = entry.Description
            })
            .ToArrayAsync(cancellationToken);

        if (rawLines.Length == 0)
        {
            return [];
        }

        var lineIds = rawLines.Select(l => l.Id).ToArray();
        var matchedLineIds = (await (
            from match in context.BankReconciliationMatches.AsNoTracking()
            join rec in context.BankReconciliations.AsNoTracking()
                on new { match.CompanyId, Id = match.BankReconciliationId }
                equals new { rec.CompanyId, rec.Id }
            where match.CompanyId == companyId &&
                  lineIds.Contains(match.JournalEntryLineId) &&
                  rec.Status != (int)BankReconciliationStatus.Reversed
            select match.JournalEntryLineId)
            .Distinct()
            .ToArrayAsync(cancellationToken))
            .ToHashSet();

        Dictionary<long, decimal>? fxTransactionAmounts = null;
        if (!string.Equals(accountCurrencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            fxTransactionAmounts = await context.JournalLineCurrencyFacts
                .AsNoTracking()
                .Where(f => f.CompanyId == companyId &&
                            lineIds.Contains(f.JournalEntryLineId) &&
                            f.TransactionCurrencyCode == accountCurrencyCode)
                .ToDictionaryAsync(
                    f => f.JournalEntryLineId,
                    f => f.TransactionAmount,
                    cancellationToken);
        }

        var results = new List<TreasuryBookLineData>(rawLines.Length);
        foreach (var line in rawLines)
        {
            decimal signedAmount;
            if (fxTransactionAmounts is not null &&
                fxTransactionAmounts.TryGetValue(line.Id, out var txAmount))
            {
                signedAmount = line.Debit >= line.Credit ? txAmount : -txAmount;
            }
            else
            {
                signedAmount = line.Debit - line.Credit;
            }

            results.Add(new TreasuryBookLineData(
                line.Id,
                line.JournalEntryId,
                line.PostingDate,
                signedAmount,
                line.LineReferenceNo ?? line.EntryReferenceNo ?? line.JournalNo,
                line.LineDescription ?? line.EntryDescription,
                matchedLineIds.Contains(line.Id)));
        }

        return results;
    }
}
