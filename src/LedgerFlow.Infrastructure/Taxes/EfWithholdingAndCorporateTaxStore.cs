using System.Data;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Domain.Taxes;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Taxes;

public sealed class EfWithholdingAndCorporateTaxStore : IWithholdingAndCorporateTaxStore
{
    private const string EntityTypeWhtRule = "WithholdingTaxRule";
    private const string EntityTypeWhtTransaction = "WithholdingTaxTransaction";
    private const string EntityTypeCitRule = "CorporateTaxRule";
    private const string EntityTypeCitProvision = "CorporateTaxProvision";
    private const string CommandTypeReverseWht = "ReverseWithholdingTaxTransaction";
    private const string CommandTypeReverseCit = "ReverseCorporateTaxProvision";

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfWithholdingAndCorporateTaxStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfWithholdingAndCorporateTaxStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfWithholdingAndCorporateTaxStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    private static DbContextOptions<LedgerFlowDbContext> BuildOptions(string? connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);
        return new DbContextOptionsBuilder<LedgerFlowDbContext>()
            .UseSqlServer(connectionString)
            .Options;
    }

    public async Task<IReadOnlyList<WithholdingTaxRule>> ListWithholdingRulesAsync(
        long companyId,
        bool? activeOnly,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.WithholdingTaxRules
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (activeOnly == true)
        {
            query = query.Where(x => x.IsActive);
        }

        return await query
            .OrderBy(x => x.Code)
            .ThenByDescending(x => x.EffectiveFrom)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<WithholdingTaxRule> CreateWithholdingRuleAsync(
        CreateWithholdingTaxRuleStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await RequireCompanyExistsAsync(context, request.CompanyId, cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.TaxLiabilityAccountId,
            "Withholding tax liability",
            cancellationToken);

        var duplicateExists = await context.WithholdingTaxRules
            .AsNoTracking()
            .AnyAsync(
                x => x.CompanyId == request.CompanyId &&
                     x.Code == request.Code &&
                     x.EffectiveFrom == request.EffectiveFrom,
                cancellationToken);
        if (duplicateExists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.DuplicateRuleErrorCode,
                $"Withholding tax rule '{request.Code}' effective {request.EffectiveFrom:yyyy-MM-dd} already exists.");
        }

        var rule = new WithholdingTaxRule
        {
            CompanyId = request.CompanyId,
            Code = request.Code,
            NameEn = request.NameEn,
            NameAr = request.NameAr,
            RatePercent = request.RatePercent,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            AuthorityReference = request.AuthorityReference,
            TaxLiabilityAccountId = request.TaxLiabilityAccountId,
            IsActive = true,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = request.OccurredAtUtc
        };
        context.WithholdingTaxRules.Add(rule);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "WHT_RULE_CREATED",
            EntityType = EntityTypeWhtRule,
            EntityId = rule.Id,
            DocumentNo = rule.Code,
            OccurredAtUtc = request.OccurredAtUtc.UtcDateTime,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rule;
    }

    public async Task<IReadOnlyList<WithholdingTaxTransaction>> ListWithholdingTransactionsAsync(
        long companyId,
        long? supplierPartyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.WithholdingTaxTransactions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (supplierPartyId.HasValue)
        {
            query = query.Where(x => x.SupplierPartyId == supplierPartyId.Value);
        }

        return await query
            .OrderByDescending(x => x.TransactionDate)
            .ThenByDescending(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<WithholdingTaxTransaction> PostWithholdingTransactionAsync(
        PostWithholdingTaxTransactionStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = await context.WithholdingTaxTransactions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[WithholdingTaxTransaction] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [CommandId] = {request.CommandId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            EnsureIdempotentWhtPostMatch(existing, request);
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        var currencyScale = await RequireCompanyCurrencyScaleAsync(context, request.CompanyId, cancellationToken);
        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var rule = await context.WithholdingTaxRules
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CompanyId == request.CompanyId && x.Id == request.WithholdingTaxRuleId,
                cancellationToken);
        if (rule is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingRuleNotFoundErrorCode,
                $"Withholding tax rule {request.WithholdingTaxRuleId} was not found.");
        }

        if (!rule.IsActive)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingRuleInactiveErrorCode,
                $"Withholding tax rule '{rule.Code}' is inactive.");
        }

        if (request.TransactionDate < rule.EffectiveFrom ||
            (rule.EffectiveTo.HasValue && request.TransactionDate > rule.EffectiveTo.Value))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingRuleNotEffectiveErrorCode,
                $"Withholding tax rule '{rule.Code}' is not effective on {request.TransactionDate:yyyy-MM-dd}.");
        }

        var supplierExists = await context.Parties
            .AsNoTracking()
            .AnyAsync(
                x => x.CompanyId == request.CompanyId && x.Id == request.SupplierPartyId,
                cancellationToken);
        if (!supplierExists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.SupplierNotFoundErrorCode,
                $"Supplier party {request.SupplierPartyId} was not found.");
        }

        if (request.SupplierDocumentId.HasValue)
        {
            var documentExists = await context.SupplierDocuments
                .AsNoTracking()
                .AnyAsync(
                    x => x.CompanyId == request.CompanyId &&
                         x.Id == request.SupplierDocumentId.Value &&
                         x.SupplierPartyId == request.SupplierPartyId,
                    cancellationToken);
            if (!documentExists)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.SupplierDocumentNotFoundErrorCode,
                    $"Supplier document {request.SupplierDocumentId.Value} was not found for supplier {request.SupplierPartyId}.");
            }
        }

        if (request.ExpenseOrPayableAccountId == rule.TaxLiabilityAccountId)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.DuplicateAccountErrorCode,
                "Expense/payable account and withholding tax liability account must be distinct.");
        }

        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.ExpenseOrPayableAccountId,
            "Expense or payable",
            cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            rule.TaxLiabilityAccountId,
            "Withholding tax liability",
            cancellationToken);

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            request.CompanyId,
            request.TransactionDate,
            cancellationToken);

        var calculation = WithholdingAndCorporateTaxEngine.CalculateWithholding(
            request.GrossAmount,
            rule.RatePercent,
            currencyScale);
        if (calculation.WithheldAmount <= 0m)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.ValidationFailedErrorCode,
                "Calculated withheld amount must be greater than zero.");
        }

        var occurredUtc = request.OccurredAtUtc.UtcDateTime;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var transactionNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            request.CompanyId,
            fiscalYearId,
            FinancialDocumentType.TaxDocument,
            "WHT",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var description = $"Jordan ISTD WHT {rule.Code} ({rule.RatePercent:0.####}%) on supplier payment";
        var journal = new JournalEntry
        {
            CompanyId = request.CompanyId,
            JournalNo = transactionNo,
            JournalType = (byte)JournalType.General,
            DocumentDate = request.TransactionDate,
            PostingDate = request.TransactionDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = transactionNo,
            Description = description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = occurredUtc
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var debitLine = new JournalEntryLine
        {
            CompanyId = request.CompanyId,
            JournalEntryId = journal.Id,
            LineNo = 1,
            AccountId = request.ExpenseOrPayableAccountId,
            PartyId = request.SupplierPartyId,
            Debit = calculation.WithheldAmount,
            Credit = 0m,
            Description = description,
            ReferenceNo = transactionNo,
            CreatedAtUtc = occurredUtc
        };
        var creditLine = new JournalEntryLine
        {
            CompanyId = request.CompanyId,
            JournalEntryId = journal.Id,
            LineNo = 2,
            AccountId = rule.TaxLiabilityAccountId,
            PartyId = request.SupplierPartyId,
            Debit = 0m,
            Credit = calculation.WithheldAmount,
            Description = description,
            ReferenceNo = transactionNo,
            CreatedAtUtc = occurredUtc
        };
        context.JournalEntryLines.AddRange(debitLine, creditLine);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = calculation.WithheldAmount;
        journal.TotalCredit = calculation.WithheldAmount;
        journal.PostedByUserId = request.UserId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        var entity = new WithholdingTaxTransaction
        {
            CompanyId = request.CompanyId,
            TransactionNo = transactionNo,
            WithholdingTaxRuleId = rule.Id,
            SupplierPartyId = request.SupplierPartyId,
            SupplierDocumentId = request.SupplierDocumentId,
            TransactionDate = request.TransactionDate,
            GrossAmount = calculation.GrossAmount,
            RatePercent = calculation.RatePercent,
            WithheldAmount = calculation.WithheldAmount,
            NetPayableAmount = calculation.NetPayableAmount,
            ExpenseOrPayableAccountId = request.ExpenseOrPayableAccountId,
            TaxLiabilityAccountId = rule.TaxLiabilityAccountId,
            JournalEntryId = journal.Id,
            Status = (byte)WithholdingTaxTransactionStatus.Posted,
            CommandId = request.CommandId,
            Notes = request.Notes,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = request.OccurredAtUtc
        };
        context.WithholdingTaxTransactions.Add(entity);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "WHT_TRANSACTION_POSTED",
            EntityType = EntityTypeWhtTransaction,
            EntityId = entity.Id,
            DocumentNo = entity.TransactionNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entity;
    }

    public async Task<WithholdingTaxTransaction> ReverseWithholdingTransactionAsync(
        ReverseWithholdingTaxTransactionStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseWht}|{request.CompanyId}|{request.TransactionId}|{request.ReversalDate:yyyy-MM-dd}|{request.Reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            request.CompanyId,
            request.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var alreadyReversed = await context.WithholdingTaxTransactions
                .AsNoTracking()
                .SingleAsync(
                    x => x.CompanyId == request.CompanyId && x.Id == request.TransactionId,
                    cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return alreadyReversed;
        }

        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var entity = await context.WithholdingTaxTransactions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[WithholdingTaxTransaction] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [Id] = {request.TransactionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (entity is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingTransactionNotFoundErrorCode,
                $"Withholding tax transaction {request.TransactionId} was not found.");
        }

        if (entity.Status != (byte)WithholdingTaxTransactionStatus.Posted)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode,
                $"Withholding tax transaction '{entity.TransactionNo}' cannot be reversed from status {(WithholdingTaxTransactionStatus)entity.Status}.");
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            request.CompanyId,
            request.ReversalDate,
            cancellationToken);

        var occurredUtc = request.OccurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = request.CompanyId,
            CommandId = request.CommandId,
            CommandType = CommandTypeReverseWht,
            TargetEntityType = EntityTypeWhtTransaction,
            TargetEntityId = entity.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var reversalResult = await FinancialReversalPersistence.CreateAsync(
            context,
            request.CompanyId,
            entity.JournalEntryId,
            request.UserId,
            occurredUtc,
            request.ReversalDate,
            fiscalYearId,
            periodId,
            request.Reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.General,
            requiredSourceJournalNo: entity.TransactionNo,
            requiredSourceAmount: entity.WithheldAmount,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: true,
            rejectWithholdingAndCorporateTaxLinkedSource: false,
            cancellationToken: cancellationToken);
        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
            reversalResult.Write is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode,
                reversalResult.Issue?.Message ?? "Unable to create reversal journal for withholding tax transaction.");
        }

        entity.Status = (byte)WithholdingTaxTransactionStatus.Reversed;
        entity.ReversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
        entity.ReversedByUserId = request.UserId;
        entity.ReversedAtUtc = request.OccurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "WHT_TRANSACTION_REVERSED",
            EntityType = EntityTypeWhtTransaction,
            EntityId = entity.Id,
            DocumentNo = entity.TransactionNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entity;
    }

    public async Task<WithholdingTaxTransaction> MarkWithholdingRemittedAsync(
        MarkWithholdingTaxRemittedStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var entity = await context.WithholdingTaxTransactions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[WithholdingTaxTransaction] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [Id] = {request.TransactionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (entity is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingTransactionNotFoundErrorCode,
                $"Withholding tax transaction {request.TransactionId} was not found.");
        }

        if (entity.Status != (byte)WithholdingTaxTransactionStatus.Posted)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode,
                $"Withholding tax transaction '{entity.TransactionNo}' cannot be marked remitted from status {(WithholdingTaxTransactionStatus)entity.Status}.");
        }

        entity.Status = (byte)WithholdingTaxTransactionStatus.Remitted;
        entity.RemittanceReference = request.RemittanceReference;
        entity.RemittedAtUtc = request.RemittedAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "WHT_TRANSACTION_REMITTED",
            EntityType = EntityTypeWhtTransaction,
            EntityId = entity.Id,
            DocumentNo = entity.TransactionNo,
            OccurredAtUtc = request.OccurredAtUtc.UtcDateTime,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entity;
    }

    public async Task<IReadOnlyList<CorporateTaxRule>> ListCorporateTaxRulesAsync(
        long companyId,
        bool? activeOnly,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.CorporateTaxRules
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (activeOnly == true)
        {
            query = query.Where(x => x.IsActive);
        }

        return await query
            .OrderBy(x => x.Code)
            .ThenByDescending(x => x.EffectiveFrom)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<CorporateTaxRule> CreateCorporateTaxRuleAsync(
        CreateCorporateTaxRuleStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await RequireCompanyExistsAsync(context, request.CompanyId, cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.TaxExpenseAccountId,
            "Corporate tax expense",
            cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.TaxPayableAccountId,
            "Corporate tax payable",
            cancellationToken);

        var duplicateExists = await context.CorporateTaxRules
            .AsNoTracking()
            .AnyAsync(
                x => x.CompanyId == request.CompanyId &&
                     x.Code == request.Code &&
                     x.EffectiveFrom == request.EffectiveFrom,
                cancellationToken);
        if (duplicateExists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.DuplicateRuleErrorCode,
                $"Corporate tax rule '{request.Code}' effective {request.EffectiveFrom:yyyy-MM-dd} already exists.");
        }

        var rule = new CorporateTaxRule
        {
            CompanyId = request.CompanyId,
            Code = request.Code,
            SectorName = request.SectorName,
            TaxRatePercent = request.TaxRatePercent,
            NationalContributionRatePercent = request.NationalContributionRatePercent,
            LossCarryforwardLimitYears = request.LossCarryforwardLimitYears,
            EffectiveFrom = request.EffectiveFrom,
            EffectiveTo = request.EffectiveTo,
            AuthorityReference = request.AuthorityReference,
            TaxExpenseAccountId = request.TaxExpenseAccountId,
            TaxPayableAccountId = request.TaxPayableAccountId,
            IsActive = true,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = request.OccurredAtUtc
        };
        context.CorporateTaxRules.Add(rule);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "CIT_RULE_CREATED",
            EntityType = EntityTypeCitRule,
            EntityId = rule.Id,
            DocumentNo = rule.Code,
            OccurredAtUtc = request.OccurredAtUtc.UtcDateTime,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return rule;
    }

    public async Task<IReadOnlyList<CorporateTaxProvision>> ListCorporateTaxProvisionsAsync(
        long companyId,
        long? fiscalYearId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.CorporateTaxProvisions
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (fiscalYearId.HasValue)
        {
            query = query.Where(x => x.FiscalYearId == fiscalYearId.Value);
        }

        return await query
            .OrderByDescending(x => x.AssessmentDate)
            .ThenByDescending(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<CorporateTaxProvision> CreateAndPostCorporateTaxProvisionAsync(
        CreateAndPostCorporateTaxProvisionStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = await context.CorporateTaxProvisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CorporateTaxProvision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [CommandId] = {request.CommandId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            EnsureIdempotentCitProvisionMatch(existing, request);
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        var currencyScale = await RequireCompanyCurrencyScaleAsync(context, request.CompanyId, cancellationToken);
        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var fiscalYearExists = await context.FiscalYears
            .AsNoTracking()
            .AnyAsync(
                x => x.CompanyId == request.CompanyId && x.Id == request.FiscalYearId,
                cancellationToken);
        if (!fiscalYearExists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.FiscalYearNotFoundErrorCode,
                $"Fiscal year {request.FiscalYearId} was not found.");
        }

        var activeProvisionExists = await context.CorporateTaxProvisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CorporateTaxProvision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [FiscalYearId] = {request.FiscalYearId}
                   AND [Status] IN (1, 2, 4)
                 """)
            .AsNoTracking()
            .AnyAsync(cancellationToken);
        if (activeProvisionExists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxProvisionDuplicateFiscalYearErrorCode,
                $"An active corporate tax provision already exists for fiscal year {request.FiscalYearId}. Reverse the existing provision before creating a new one.");
        }

        var rule = await context.CorporateTaxRules
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CompanyId == request.CompanyId && x.Id == request.CorporateTaxRuleId,
                cancellationToken);
        if (rule is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxRuleNotFoundErrorCode,
                $"Corporate tax rule {request.CorporateTaxRuleId} was not found.");
        }

        if (!rule.IsActive)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxRuleInactiveErrorCode,
                $"Corporate tax rule '{rule.Code}' is inactive.");
        }

        if (request.AssessmentDate < rule.EffectiveFrom ||
            (rule.EffectiveTo.HasValue && request.AssessmentDate > rule.EffectiveTo.Value))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxRuleNotEffectiveErrorCode,
                $"Corporate tax rule '{rule.Code}' is not effective on {request.AssessmentDate:yyyy-MM-dd}.");
        }

        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            rule.TaxExpenseAccountId,
            "Corporate tax expense",
            cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            rule.TaxPayableAccountId,
            "Corporate tax payable",
            cancellationToken);

        var (postingFiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            request.CompanyId,
            request.AssessmentDate,
            cancellationToken);

        var assessment = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(
            new CorporateTaxAssessmentRequest(
                request.AccountingProfitBeforeTax,
                request.NonDeductibleExpenses,
                request.TaxExemptIncome,
                request.PriorLossCarryforwardApplied,
                request.AdvanceTaxPayments,
                request.WithholdingTaxCredits,
                rule.TaxRatePercent,
                rule.NationalContributionRatePercent,
                currencyScale));

        var occurredUtc = request.OccurredAtUtc.UtcDateTime;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var provisionNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            request.CompanyId,
            postingFiscalYearId,
            FinancialDocumentType.TaxDocument,
            "CIT",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? journalEntryId = null;
        if (assessment.TotalTaxProvision > 0m)
        {
            var description = $"Jordan ISTD CIT & National Contribution provision ({rule.Code} - {rule.SectorName})";
            var journal = new JournalEntry
            {
                CompanyId = request.CompanyId,
                JournalNo = provisionNo,
                JournalType = (byte)JournalType.General,
                DocumentDate = request.AssessmentDate,
                PostingDate = request.AssessmentDate,
                FiscalYearId = postingFiscalYearId,
                AccountingPeriodId = periodId,
                ReferenceNo = provisionNo,
                Description = description,
                Status = (byte)JournalStatus.Draft,
                TotalDebit = 0m,
                TotalCredit = 0m,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = occurredUtc
            };
            context.JournalEntries.Add(journal);
            await context.SaveChangesAsync(cancellationToken);

            var debitLine = new JournalEntryLine
            {
                CompanyId = request.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = 1,
                AccountId = rule.TaxExpenseAccountId,
                Debit = assessment.TotalTaxProvision,
                Credit = 0m,
                Description = description,
                ReferenceNo = provisionNo,
                CreatedAtUtc = occurredUtc
            };
            var creditLine = new JournalEntryLine
            {
                CompanyId = request.CompanyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = rule.TaxPayableAccountId,
                Debit = 0m,
                Credit = assessment.TotalTaxProvision,
                Description = description,
                ReferenceNo = provisionNo,
                CreatedAtUtc = occurredUtc
            };
            context.JournalEntryLines.AddRange(debitLine, creditLine);
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = assessment.TotalTaxProvision;
            journal.TotalCredit = assessment.TotalTaxProvision;
            journal.PostedByUserId = request.UserId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);

            journalEntryId = journal.Id;
        }

        var provision = new CorporateTaxProvision
        {
            CompanyId = request.CompanyId,
            ProvisionNo = provisionNo,
            FiscalYearId = request.FiscalYearId,
            CorporateTaxRuleId = rule.Id,
            AssessmentDate = request.AssessmentDate,
            AccountingProfitBeforeTax = request.AccountingProfitBeforeTax,
            NonDeductibleExpenses = request.NonDeductibleExpenses,
            TaxExemptIncome = request.TaxExemptIncome,
            PriorLossCarryforwardApplied = request.PriorLossCarryforwardApplied,
            TaxableIncome = assessment.TaxableIncome,
            CorporateTaxAmount = assessment.CorporateTaxAmount,
            NationalContributionAmount = assessment.NationalContributionAmount,
            TotalTaxProvision = assessment.TotalTaxProvision,
            AdvanceTaxPayments = request.AdvanceTaxPayments,
            WithholdingTaxCredits = request.WithholdingTaxCredits,
            NetTaxPayable = assessment.NetTaxPayable,
            JournalEntryId = journalEntryId,
            Status = (byte)CorporateTaxProvisionStatus.Posted,
            CommandId = request.CommandId,
            Notes = request.Notes,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = request.OccurredAtUtc,
            PostedByUserId = request.UserId,
            PostedAtUtc = request.OccurredAtUtc
        };
        context.CorporateTaxProvisions.Add(provision);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "CIT_PROVISION_POSTED",
            EntityType = EntityTypeCitProvision,
            EntityId = provision.Id,
            DocumentNo = provision.ProvisionNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });
        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return provision;
    }

    public async Task<CorporateTaxProvision> MarkCorporateTaxFiledAsync(
        MarkCorporateTaxProvisionFiledStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var provision = await context.CorporateTaxProvisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CorporateTaxProvision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [Id] = {request.ProvisionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (provision is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxProvisionNotFoundErrorCode,
                $"Corporate tax provision {request.ProvisionId} was not found.");
        }

        if (provision.Status != (byte)CorporateTaxProvisionStatus.Posted)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode,
                $"Corporate tax provision '{provision.ProvisionNo}' cannot be marked filed from status {(CorporateTaxProvisionStatus)provision.Status}.");
        }

        provision.Status = (byte)CorporateTaxProvisionStatus.Filed;
        provision.FilingReference = request.FilingReference;
        provision.FiledAtUtc = request.FiledAtUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "CIT_PROVISION_FILED",
            EntityType = EntityTypeCitProvision,
            EntityId = provision.Id,
            DocumentNo = provision.ProvisionNo,
            OccurredAtUtc = request.OccurredAtUtc.UtcDateTime,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return provision;
    }

    public async Task<CorporateTaxProvision> ReverseCorporateTaxProvisionAsync(
        ReverseCorporateTaxProvisionStoreRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseCit}|{request.CompanyId}|{request.ProvisionId}|{request.ReversalDate:yyyy-MM-dd}|{request.Reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            request.CompanyId,
            request.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var alreadyReversed = await context.CorporateTaxProvisions
                .AsNoTracking()
                .SingleAsync(
                    x => x.CompanyId == request.CompanyId && x.Id == request.ProvisionId,
                    cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return alreadyReversed;
        }

        await RequireActiveTaxRegimeActivationAsync(
            context,
            request.CompanyId,
            request.OccurredAtUtc.UtcDateTime,
            cancellationToken);

        var provision = await context.CorporateTaxProvisions
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[CorporateTaxProvision] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [Id] = {request.ProvisionId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (provision is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxProvisionNotFoundErrorCode,
                $"Corporate tax provision {request.ProvisionId} was not found.");
        }

        if (provision.Status != (byte)CorporateTaxProvisionStatus.Posted)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode,
                $"Corporate tax provision '{provision.ProvisionNo}' cannot be reversed from status {(CorporateTaxProvisionStatus)provision.Status}.");
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            request.CompanyId,
            request.ReversalDate,
            cancellationToken);

        var occurredUtc = request.OccurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = request.CompanyId,
            CommandId = request.CommandId,
            CommandType = CommandTypeReverseCit,
            TargetEntityType = EntityTypeCitProvision,
            TargetEntityId = provision.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        if (provision.JournalEntryId is { } journalEntryId)
        {
            var reversalResult = await FinancialReversalPersistence.CreateAsync(
                context,
                request.CompanyId,
                journalEntryId,
                request.UserId,
                occurredUtc,
                request.ReversalDate,
                fiscalYearId,
                periodId,
                request.Reason,
                _faultInjector,
                rejectVoucherLinkedSource: true,
                rejectFxRevaluationLinkedSource: true,
                requiredSourceType: JournalType.General,
                requiredSourceJournalNo: provision.ProvisionNo,
                requiredSourceAmount: provision.TotalTaxProvision,
                rejectTreasuryLinkedSource: true,
                rejectInventoryLinkedSource: true,
                rejectWithholdingAndCorporateTaxLinkedSource: false,
                cancellationToken: cancellationToken);
            if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
                reversalResult.Write is null)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode,
                    reversalResult.Issue?.Message ?? "Unable to create reversal journal for corporate tax provision.");
            }

            provision.ReversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
        }

        provision.Status = (byte)CorporateTaxProvisionStatus.Reversed;
        provision.ReversedByUserId = request.UserId;
        provision.ReversedAtUtc = request.OccurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "CIT_PROVISION_REVERSED",
            EntityType = EntityTypeCitProvision,
            EntityId = provision.Id,
            DocumentNo = provision.ProvisionNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return provision;
    }

    private static async Task RequireCompanyExistsAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken)
    {
        var exists = await context.Companies
            .AsNoTracking()
            .AnyAsync(c => c.Id == companyId, cancellationToken);
        if (!exists)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }
    }

    private static async Task<byte> RequireCompanyCurrencyScaleAsync(
        LedgerFlowDbContext context,
        long companyId,
        CancellationToken cancellationToken)
    {
        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new { c.Id, c.CurrencyScale })
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }

        return company.CurrencyScale;
    }

    private static async Task RequireActiveTaxRegimeActivationAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateTime operationAtUtc,
        CancellationToken cancellationToken)
    {
        var activationRecord = await context.TaxRegimeActivations
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[TaxRegimeActivation] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        var gate = TaxActivationRules.Evaluate(
            activationRecord is null ? null : TaxCompliancePersistence.ToActivationDefinition(activationRecord),
            DateOnly.FromDateTime(operationAtUtc));
        if (gate != TaxActivationGateStatus.Allowed)
        {
            var message = gate switch
            {
                TaxActivationGateStatus.NotConfigured =>
                    "Direct tax posting is blocked (PR-TAX): no verified tax authority activation is recorded for the company.",
                TaxActivationGateStatus.Inactive =>
                    "Direct tax posting is blocked (PR-TAX): tax regime activation is deactivated for the company.",
                TaxActivationGateStatus.AuthorityNotYetVerified =>
                    "Direct tax posting is blocked (PR-TAX): tax authority verification is not yet effective.",
                TaxActivationGateStatus.AuthorityExpired =>
                    "Direct tax posting is blocked (PR-TAX): tax authority verification and professional review have expired.",
                _ => "Direct tax posting is blocked by the fail-closed PR-TAX activation gate."
            };
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.TaxActivationRequiredErrorCode,
                message);
        }
    }

    private static async Task RequireValidPostingAccountAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountId,
        string label,
        CancellationToken cancellationToken)
    {
        var account = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == accountId)
            .Select(a => new { a.Id, a.Code, a.IsActive, a.IsPostingAccount })
            .SingleOrDefaultAsync(cancellationToken);
        if (account is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.AccountNotFoundErrorCode,
                $"{label} account {accountId} was not found.");
        }

        if (!account.IsActive || !account.IsPostingAccount)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.AccountInvalidErrorCode,
                $"{label} account '{account.Code}' must be active and allow direct posting.");
        }
    }

    private static async Task<(long FiscalYearId, long PeriodId)> ResolveOpenPostingPeriodAsync(
        LedgerFlowDbContext context,
        long companyId,
        DateOnly postingDate,
        CancellationToken cancellationToken)
    {
        var period = await context.AccountingPeriods
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId &&
                        p.StartDate <= postingDate &&
                        p.EndDate >= postingDate)
            .Select(p => new { p.Id, p.FiscalYearId, p.Status })
            .SingleOrDefaultAsync(cancellationToken);
        if (period is null)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.PeriodLockedErrorCode,
                $"No accounting period covers {postingDate:yyyy-MM-dd}.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.PeriodLockedErrorCode,
                $"Accounting period covering {postingDate:yyyy-MM-dd} is locked.");
        }

        return (period.FiscalYearId, period.Id);
    }

    private static void EnsureIdempotentWhtPostMatch(
        WithholdingTaxTransaction existing,
        PostWithholdingTaxTransactionStoreRequest request)
    {
        if (existing.WithholdingTaxRuleId != request.WithholdingTaxRuleId ||
            existing.SupplierPartyId != request.SupplierPartyId ||
            existing.SupplierDocumentId != request.SupplierDocumentId ||
            existing.TransactionDate != request.TransactionDate ||
            existing.GrossAmount != request.GrossAmount ||
            existing.ExpenseOrPayableAccountId != request.ExpenseOrPayableAccountId)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.IdempotencyConflictErrorCode,
                $"CommandId {request.CommandId} was already used for a different withholding tax transaction.");
        }
    }

    private static void EnsureIdempotentCitProvisionMatch(
        CorporateTaxProvision existing,
        CreateAndPostCorporateTaxProvisionStoreRequest request)
    {
        if (existing.FiscalYearId != request.FiscalYearId ||
            existing.CorporateTaxRuleId != request.CorporateTaxRuleId ||
            existing.AssessmentDate != request.AssessmentDate ||
            existing.AccountingProfitBeforeTax != request.AccountingProfitBeforeTax ||
            existing.NonDeductibleExpenses != request.NonDeductibleExpenses ||
            existing.TaxExemptIncome != request.TaxExemptIncome ||
            existing.PriorLossCarryforwardApplied != request.PriorLossCarryforwardApplied ||
            existing.AdvanceTaxPayments != request.AdvanceTaxPayments ||
            existing.WithholdingTaxCredits != request.WithholdingTaxCredits)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.IdempotencyConflictErrorCode,
                $"CommandId {request.CommandId} was already used for a different corporate tax provision.");
        }
    }

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.IdempotencyConflictErrorCode,
                $"CommandId {existing.CommandId} was already used with a different payload.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded)
        {
            throw new WithholdingAndCorporateTaxDomainException(
                WithholdingAndCorporateTaxService.IdempotencyConflictErrorCode,
                $"CommandId {existing.CommandId} is still in progress.");
        }
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));
}
