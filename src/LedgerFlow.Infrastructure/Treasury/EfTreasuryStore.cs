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

public sealed partial class EfTreasuryStore : ITreasuryStore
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
