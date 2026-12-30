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

public sealed class EfTreasuryStore : ITreasuryStore
{
    public const string ConcurrencyConflictErrorCode = "TREASURY_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatchErrorCode = "TREASURY_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "TREASURY_COMMAND_IN_PROGRESS";
    public const string PeriodNotFoundErrorCode = "TREASURY_PERIOD_NOT_FOUND";
    public const string PeriodLockedErrorCode = "TREASURY_PERIOD_LOCKED";
    public const string ExchangeRateNotFoundErrorCode = "TREASURY_EXCHANGE_RATE_NOT_FOUND";

    private const string CommandTypePostTransfer = "PostTreasuryTransfer";
    private const string CommandTypeReverseTransfer = "ReverseTreasuryTransfer";
    private const string CommandTypePostAdjustment = "PostTreasuryAdjustment";
    private const string CommandTypeReverseAdjustment = "ReverseTreasuryAdjustment";
    private const string CommandTypeClearCheque = "ClearCheque";
    private const string CommandTypeApplyManualMatch = "ApplyManualReconciliationMatch";
    private const string CommandTypeFinalizeReconciliation = "FinalizeBankReconciliation";
    private const string CommandTypeReverseReconciliation = "ReverseBankReconciliation";

    private const string TargetTypeTreasuryTransfer = "TreasuryTransfer";
    private const string TargetTypeTreasuryAdjustment = "TreasuryAdjustment";
    private const string TargetTypeChequeRegister = "ChequeRegister";
    private const string TargetTypeBankReconciliation = "BankReconciliation";

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfTreasuryStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfTreasuryStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    private EfTreasuryStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    public async Task<TreasuryCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new TreasuryCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<TreasuryCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.CurrencyMasters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && c.Code == currencyCode)
            .Select(c => new TreasuryCurrencyInfo(c.Code, c.Scale, c.IsActive))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<decimal?> GetActiveExchangeRateAsync(
        long companyId,
        string transactionCurrencyCode,
        string baseCurrencyCode,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.ExchangeRateRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.TransactionCurrencyCode == transactionCurrencyCode &&
                        r.BaseCurrencyCode == baseCurrencyCode &&
                        r.EffectiveDate <= effectiveDate)
            .OrderByDescending(r => r.EffectiveDate)
            .ThenByDescending(r => r.Id)
            .Select(r => (decimal?)r.Rate)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<TreasuryGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == glAccountId)
            .Select(a => new TreasuryGlAccountInfo(
                a.Id,
                a.Code,
                a.NameEn,
                a.IsActive,
                a.IsPostingAccount,
                a.IsControlAccount,
                a.RequiresParty,
                a.IsBankAccount,
                a.IsCashAccount))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<TreasuryAccountRecord?> GetTreasuryAccountByIdAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.TreasuryAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.Id == treasuryAccountId,
                cancellationToken);
    }

    public async Task<TreasuryAccountRecord?> GetTreasuryAccountByGlAccountIdAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.TreasuryAccounts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.CompanyId == companyId && a.GlAccountId == glAccountId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<TreasuryAccountRecord>> ListTreasuryAccountsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.TreasuryAccounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId)
            .OrderBy(a => a.Kind)
            .ThenBy(a => a.Code)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<TreasuryAccountRecord> CreateTreasuryAccountAsync(
        TreasuryAccountRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.TreasuryAccounts.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "TREASURY_ACCOUNT_CREATED",
            EntityType = "TreasuryAccount",
            EntityId = record.Id,
            DocumentNo = record.Code,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<DateOnly?> GetLastFinalizedStatementEndDateAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var finalized = (int)BankReconciliationStatus.Finalized;

        return await (
            from rec in context.BankReconciliations.AsNoTracking()
            join stmt in context.BankStatementImports.AsNoTracking()
                on new { rec.CompanyId, Id = rec.BankStatementImportId }
                equals new { stmt.CompanyId, stmt.Id }
            where rec.CompanyId == companyId &&
                  rec.TreasuryAccountId == treasuryAccountId &&
                  rec.Status == finalized
            select (DateOnly?)stmt.StatementEndDate)
            .MaxAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<string>> GetStatementFingerprintsAsync(
        long companyId,
        long treasuryAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.BankStatementImports
            .AsNoTracking()
            .Where(s => s.CompanyId == companyId && s.TreasuryAccountId == treasuryAccountId)
            .Select(s => s.FingerprintSha256)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<(BankStatementImportRecord Import, IReadOnlyList<BankStatementLineRecord> Lines)> ImportBankStatementAsync(
        BankStatementImportRecord importRecord,
        IReadOnlyList<BankStatementLineRecord> lines,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(importRecord);
        ArgumentNullException.ThrowIfNull(lines);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var duplicateExists = await context.BankStatementImports
            .AsNoTracking()
            .AnyAsync(
                s => s.CompanyId == importRecord.CompanyId &&
                     s.TreasuryAccountId == importRecord.TreasuryAccountId &&
                     s.FingerprintSha256 == importRecord.FingerprintSha256,
                cancellationToken);
        if (duplicateExists)
        {
            throw new TreasuryDomainException(
                BankStatementParserRules.DuplicateStatementErrorCode,
                $"Duplicate bank statement detected with fingerprint '{importRecord.FingerprintSha256}'.");
        }

        context.BankStatementImports.Add(importRecord);
        await context.SaveChangesAsync(cancellationToken);

        foreach (var line in lines)
        {
            line.BankStatementImportId = importRecord.Id;
        }

        context.BankStatementLines.AddRange(lines);
        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = importRecord.CompanyId,
            UserId = userId,
            EventType = "TREASURY_STATEMENT_IMPORTED",
            EntityType = "BankStatementImport",
            EntityId = importRecord.Id,
            DocumentNo = importRecord.StatementReference,
            OccurredAtUtc = importRecord.ImportedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (importRecord, lines);
    }

    public async Task<BankStatementImportRecord?> GetBankStatementImportAsync(
        long companyId,
        long importId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.BankStatementImports
            .AsNoTracking()
            .SingleOrDefaultAsync(
                s => s.CompanyId == companyId && s.Id == importId,
                cancellationToken);
    }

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

    private static async Task<(long FiscalYearId, long AccountingPeriodId)> ResolveOpenPostingPeriodAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        var periods = await context.AccountingPeriods
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[AccountingPeriod] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [StartDate] <= {postingDate}
                   AND [EndDate] >= {postingDate}
                 """)
            .AsNoTracking()
            .ToArrayAsync(cancellationToken);

        if (periods.Length != 1)
        {
            throw new TreasuryDomainException(
                PeriodNotFoundErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not resolve to a unique accounting period.");
        }

        var period = periods[0];
        var fiscalYear = await context.FiscalYears
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[FiscalYear] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [Id] = {period.FiscalYearId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        if (fiscalYear is null ||
            fiscalYear.Status != 0 ||
            fiscalYear.ClosedAtUtc.HasValue ||
            postingDate < fiscalYear.StartDate ||
            postingDate > fiscalYear.EndDate)
        {
            throw new TreasuryDomainException(
                PeriodLockedErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not belong to an open fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new TreasuryDomainException(
                PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period for {postingDate:yyyy-MM-dd} is soft-closed."
                    : $"Accounting period for {postingDate:yyyy-MM-dd} is locked.");
        }

        return (fiscalYear.Id, period.Id);
    }

    private static async Task<(decimal BaseAmount, decimal EffectiveRate)> ConvertToBaseForPostingAsync(
        LedgerFlowDbContext context,
        long companyId,
        string currencyCode,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        decimal amount,
        DateOnly effectiveDate,
        CancellationToken cancellationToken)
    {
        if (string.Equals(currencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return (CurrencyRules.RoundMonetary(amount, baseCurrencyScale), 1m);
        }

        var currencyMaster = await context.CurrencyMasters
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == companyId && c.Code == currencyCode,
                cancellationToken);
        var scale = currencyMaster?.Scale ?? 2;

        var rateRecord = await context.ExchangeRateRecords
            .AsNoTracking()
            .Where(r => r.CompanyId == companyId &&
                        r.TransactionCurrencyCode == currencyCode &&
                        r.BaseCurrencyCode == baseCurrencyCode &&
                        r.EffectiveDate <= effectiveDate)
            .OrderByDescending(r => r.EffectiveDate)
            .ThenByDescending(r => r.Id)
            .FirstOrDefaultAsync(cancellationToken);
        if (rateRecord is null)
        {
            throw new TreasuryDomainException(
                ExchangeRateNotFoundErrorCode,
                $"No exchange rate from {currencyCode} to {baseCurrencyCode} was found on or before {effectiveDate:yyyy-MM-dd}.");
        }

        var quote = new ExchangeRateQuote(
            currencyCode,
            baseCurrencyCode,
            rateRecord.Rate,
            rateRecord.EffectiveDate,
            rateRecord.Source,
            rateRecord.SourceReference);

        var conversion = CurrencyMath.ConvertToBase(
            new CurrencyAmount(currencyCode, amount),
            new CurrencyDefinition(currencyCode, scale),
            new CurrencyDefinition(baseCurrencyCode, baseCurrencyScale),
            quote);

        if (!conversion.IsValid || conversion.Result is null)
        {
            throw new TreasuryDomainException(
                ExchangeRateNotFoundErrorCode,
                string.Join(" ", conversion.Errors));
        }

        return (conversion.Result.BaseAmount.Amount, rateRecord.Rate);
    }

    private static JournalLineCurrencyFact BuildCurrencyFact(
        long companyId,
        long journalEntryLineId,
        string transactionCurrencyCode,
        decimal transactionAmount,
        string baseCurrencyCode,
        decimal rate,
        DateOnly rateEffectiveDate,
        string rateSource,
        DateTime createdAtUtc) =>
        new()
        {
            CompanyId = companyId,
            JournalEntryLineId = journalEntryLineId,
            TransactionCurrencyCode = transactionCurrencyCode,
            TransactionAmount = transactionAmount,
            BaseCurrencyCode = baseCurrencyCode,
            Rate = rate,
            RateEffectiveDate = rateEffectiveDate,
            RateSource = rateSource,
            CreatedAtUtc = createdAtUtc
        };

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new TreasuryDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new TreasuryDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static void EnsureRowVersionMatches(byte[] current, byte[] expected, string entityName)
    {
        if (!current.SequenceEqual(expected))
        {
            throw new TreasuryDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified by another user or process.");
        }
    }

    private static async Task SaveWithConcurrencyGuardAsync(
        LedgerFlowDbContext context,
        string entityName,
        CancellationToken cancellationToken)
    {
        try
        {
            await context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException ex)
        {
            throw new TreasuryDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified concurrently.",
                ex);
        }
    }
}
