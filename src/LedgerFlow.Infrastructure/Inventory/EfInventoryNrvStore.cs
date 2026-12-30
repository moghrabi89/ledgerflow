using System.Data;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FinancialCommands;
using LedgerFlow.Application.Inventory;
using LedgerFlow.Domain.Accounting;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.FiscalPeriods;
using LedgerFlow.Domain.Inventory;
using LedgerFlow.Domain.Journals;
using LedgerFlow.Infrastructure.FinancialCommands;
using LedgerFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace LedgerFlow.Infrastructure.Inventory;

public sealed class EfInventoryNrvStore : IInventoryNrvStore
{
    private const string CommandTypeReverseNrvAdjustment = "ReverseInventoryNrvAdjustment";
    private const string EntityTypeInventoryNrvAdjustment = "InventoryNrvAdjustment";

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfInventoryNrvStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfInventoryNrvStore(
        DbContextOptions<LedgerFlowDbContext> options,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(() => new LedgerFlowDbContext(options), faultInjector)
    {
        ArgumentNullException.ThrowIfNull(options);
    }

    private EfInventoryNrvStore(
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

    public async Task<IReadOnlyList<InventoryNrvAdjustment>> ListAdjustmentsAsync(
        long companyId,
        long? itemId,
        long? warehouseId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var query = context.InventoryNrvAdjustments
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId);

        if (itemId.HasValue)
        {
            query = query.Where(x => x.InventoryItemId == itemId.Value);
        }

        if (warehouseId.HasValue)
        {
            query = query.Where(x => x.WarehouseId == warehouseId.Value);
        }

        return await query
            .OrderByDescending(x => x.AdjustmentDate)
            .ThenByDescending(x => x.Id)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<InventoryNrvAdjustment?> FindByCommandIdAsync(
        long companyId,
        Guid commandId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.InventoryNrvAdjustments
            .AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CompanyId == companyId && x.CommandId == commandId,
                cancellationToken);
    }

    public async Task<InventoryNrvAssessmentContext?> GetAssessmentContextAsync(
        long companyId,
        long itemId,
        long warehouseId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new { c.Id, c.CurrencyScale })
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            return null;
        }

        var balance = await context.StockBalances
            .AsNoTracking()
            .SingleOrDefaultAsync(
                b => b.CompanyId == companyId &&
                     b.WarehouseId == warehouseId &&
                     b.ItemId == itemId,
                cancellationToken);
        if (balance is null)
        {
            return null;
        }

        var priorCumulativeWriteDown = await ComputePriorCumulativeWriteDownAsync(
            context,
            companyId,
            itemId,
            warehouseId,
            company.CurrencyScale,
            cancellationToken);

        return new InventoryNrvAssessmentContext(
            companyId,
            company.CurrencyScale,
            itemId,
            warehouseId,
            balance.QuantityOnHand,
            balance.AverageUnitCost,
            priorCumulativeWriteDown);
    }

    public async Task<InventoryNrvAdjustment?> PostAdjustmentAsync(
        InventoryNrvPostRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var existing = await context.InventoryNrvAdjustments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[InventoryNrvAdjustment] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [CommandId] = {request.CommandId}
                 """)
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);
        if (existing is not null)
        {
            EnsureIdempotentPostMatch(existing, request);
            await transaction.CommitAsync(cancellationToken);
            return existing;
        }

        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == request.CompanyId)
            .Select(c => new { c.Id, c.CurrencyScale })
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            throw new InventoryDomainException(
                InventoryService.CompanyNotFoundErrorCode,
                $"Company {request.CompanyId} was not found.");
        }

        var item = await context.InventoryItems
            .AsNoTracking()
            .SingleOrDefaultAsync(
                i => i.CompanyId == request.CompanyId && i.Id == request.InventoryItemId,
                cancellationToken);
        if (item is null)
        {
            throw new InventoryDomainException(
                InventoryService.ItemNotFoundErrorCode,
                $"Inventory item {request.InventoryItemId} was not found.");
        }

        if (!item.IsActive)
        {
            throw new InventoryDomainException(
                InventoryService.ItemInactiveErrorCode,
                $"Inventory item '{item.Sku}' is inactive.");
        }

        if (!item.IsStockable)
        {
            throw new InventoryDomainException(
                InventoryService.ItemNotStockableErrorCode,
                $"Inventory item '{item.Sku}' is not stockable.");
        }

        var warehouse = await context.Warehouses
            .AsNoTracking()
            .SingleOrDefaultAsync(
                w => w.CompanyId == request.CompanyId && w.Id == request.WarehouseId,
                cancellationToken);
        if (warehouse is null)
        {
            throw new InventoryDomainException(
                InventoryService.WarehouseNotFoundErrorCode,
                $"Warehouse {request.WarehouseId} was not found.");
        }

        if (!warehouse.IsActive)
        {
            throw new InventoryDomainException(
                InventoryService.WarehouseInactiveErrorCode,
                $"Warehouse '{warehouse.Code}' is inactive.");
        }

        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.ContraInventoryAccountId,
            "Contra inventory",
            cancellationToken);
        await RequireValidPostingAccountAsync(
            context,
            request.CompanyId,
            request.ExpenseOrRecoveryAccountId,
            "NRV expense or recovery",
            cancellationToken);

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            request.CompanyId,
            request.AdjustmentDate,
            cancellationToken);

        var balance = await context.StockBalances
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[StockBalance] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [WarehouseId] = {request.WarehouseId}
                   AND [ItemId] = {request.InventoryItemId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (balance is null)
        {
            throw new InventoryDomainException(
                InventoryNrvService.StockBalanceNotFoundErrorCode,
                $"Stock balance was not found for item {request.InventoryItemId} in warehouse {request.WarehouseId}.");
        }

        var priorCumulativeWriteDown = await ComputePriorCumulativeWriteDownAsync(
            context,
            request.CompanyId,
            request.InventoryItemId,
            request.WarehouseId,
            company.CurrencyScale,
            cancellationToken);

        var assessment = InventoryNrvEngine.Evaluate(new InventoryNrvAssessmentRequest(
            balance.QuantityOnHand,
            balance.AverageUnitCost,
            priorCumulativeWriteDown,
            request.EstimatedSellingPricePerUnit,
            request.EstimatedCompletionCostPerUnit,
            request.EstimatedSellingCostPerUnit,
            company.CurrencyScale));

        if (!assessment.RequiresPosting || !assessment.Kind.HasValue)
        {
            await transaction.RollbackAsync(cancellationToken);
            return null;
        }

        var adjustmentKind = assessment.Kind.Value;
        var occurredUtc = request.OccurredAtUtc.UtcDateTime;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var adjustmentNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            request.CompanyId,
            fiscalYearId,
            FinancialDocumentType.InventoryAdjustment,
            "NRV",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        var description = adjustmentKind == InventoryNrvAdjustmentKind.WriteDown
            ? $"IAS 2 NRV write-down for {item.Sku} in {warehouse.Code}"
            : $"IAS 2.33 NRV write-down reversal for {item.Sku} in {warehouse.Code}";

        var journal = new JournalEntry
        {
            CompanyId = request.CompanyId,
            JournalNo = adjustmentNo,
            JournalType = (byte)JournalType.InventoryAdjustment,
            DocumentDate = request.AdjustmentDate,
            PostingDate = request.AdjustmentDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = adjustmentNo,
            Description = description,
            Status = (byte)JournalStatus.Draft,
            TotalDebit = 0m,
            TotalCredit = 0m,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = occurredUtc,
            PostedByUserId = null,
            PostedAtUtc = null
        };
        context.JournalEntries.Add(journal);
        await context.SaveChangesAsync(cancellationToken);

        var debitAccountId = adjustmentKind == InventoryNrvAdjustmentKind.WriteDown
            ? request.ExpenseOrRecoveryAccountId
            : request.ContraInventoryAccountId;
        var creditAccountId = adjustmentKind == InventoryNrvAdjustmentKind.WriteDown
            ? request.ContraInventoryAccountId
            : request.ExpenseOrRecoveryAccountId;

        var debitLine = new JournalEntryLine
        {
            CompanyId = request.CompanyId,
            JournalEntryId = journal.Id,
            LineNo = 1,
            AccountId = debitAccountId,
            BranchId = warehouse.BranchId,
            CostCenterId = warehouse.CostCenterId,
            Debit = assessment.AdjustmentAmount,
            Credit = 0m,
            Description = description,
            ReferenceNo = adjustmentNo,
            CreatedAtUtc = occurredUtc
        };
        var creditLine = new JournalEntryLine
        {
            CompanyId = request.CompanyId,
            JournalEntryId = journal.Id,
            LineNo = 2,
            AccountId = creditAccountId,
            BranchId = warehouse.BranchId,
            CostCenterId = warehouse.CostCenterId,
            Debit = 0m,
            Credit = assessment.AdjustmentAmount,
            Description = description,
            ReferenceNo = adjustmentNo,
            CreatedAtUtc = occurredUtc
        };
        context.JournalEntryLines.AddRange(debitLine, creditLine);
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = assessment.AdjustmentAmount;
        journal.TotalCredit = assessment.AdjustmentAmount;
        journal.PostedByUserId = request.UserId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        var adjustment = new InventoryNrvAdjustment
        {
            CompanyId = request.CompanyId,
            InventoryItemId = request.InventoryItemId,
            WarehouseId = request.WarehouseId,
            AdjustmentNo = adjustmentNo,
            AdjustmentDate = request.AdjustmentDate,
            Kind = (byte)adjustmentKind,
            QuantityOnHand = assessment.QuantityOnHand,
            HistoricalUnitCost = assessment.HistoricalUnitCost,
            NetRealizableValuePerUnit = assessment.NetRealizableValuePerUnit,
            AdjustmentAmount = assessment.AdjustmentAmount,
            CumulativeWriteDownAfter = assessment.NewCumulativeWriteDown,
            ContraInventoryAccountId = request.ContraInventoryAccountId,
            ExpenseOrRecoveryAccountId = request.ExpenseOrRecoveryAccountId,
            JournalEntryId = journal.Id,
            Status = (byte)InventoryNrvAdjustmentStatus.Posted,
            ReversalJournalEntryId = null,
            CommandId = request.CommandId,
            Notes = request.Notes,
            CreatedByUserId = request.UserId,
            CreatedAtUtc = request.OccurredAtUtc,
            ReversedByUserId = null,
            ReversedAtUtc = null
        };
        context.InventoryNrvAdjustments.Add(adjustment);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = adjustmentKind == InventoryNrvAdjustmentKind.WriteDown
                ? "INVENTORY_NRV_WRITEDOWN_POSTED"
                : "INVENTORY_NRV_REVERSAL_POSTED",
            EntityType = EntityTypeInventoryNrvAdjustment,
            EntityId = adjustment.Id,
            DocumentNo = adjustment.AdjustmentNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return adjustment;
    }

    public async Task<InventoryNrvAdjustment> ReverseAdjustmentAsync(
        InventoryNrvReverseRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeReverseNrvAdjustment}|{request.CompanyId}|{request.AdjustmentId}|{request.ReversalDate:yyyy-MM-dd}|{request.Reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            request.CompanyId,
            request.CommandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var alreadyReversed = await context.InventoryNrvAdjustments
                .AsNoTracking()
                .SingleAsync(
                    x => x.CompanyId == request.CompanyId && x.Id == request.AdjustmentId,
                    cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return alreadyReversed;
        }

        var adjustment = await context.InventoryNrvAdjustments
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[InventoryNrvAdjustment] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {request.CompanyId}
                   AND [Id] = {request.AdjustmentId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);
        if (adjustment is null)
        {
            throw new InventoryDomainException(
                InventoryNrvService.AdjustmentNotFoundErrorCode,
                $"Inventory NRV adjustment {request.AdjustmentId} was not found.");
        }

        if (adjustment.Status != (byte)InventoryNrvAdjustmentStatus.Posted)
        {
            throw new InventoryDomainException(
                InventoryNrvService.AdjustmentAlreadyReversedErrorCode,
                $"Inventory NRV adjustment '{adjustment.AdjustmentNo}' is already reversed.");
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
            CommandType = CommandTypeReverseNrvAdjustment,
            TargetEntityType = EntityTypeInventoryNrvAdjustment,
            TargetEntityId = adjustment.Id,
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
            adjustment.JournalEntryId,
            request.UserId,
            occurredUtc,
            request.ReversalDate,
            fiscalYearId,
            periodId,
            request.Reason,
            _faultInjector,
            rejectVoucherLinkedSource: true,
            rejectFxRevaluationLinkedSource: true,
            requiredSourceType: JournalType.InventoryAdjustment,
            requiredSourceJournalNo: adjustment.AdjustmentNo,
            requiredSourceAmount: adjustment.AdjustmentAmount,
            rejectTreasuryLinkedSource: true,
            rejectInventoryLinkedSource: false,
            cancellationToken: cancellationToken);

        if (reversalResult.Status != FinancialReversalPersistenceStatus.Success ||
            reversalResult.Write is null)
        {
            var issue = reversalResult.Issue
                ?? new FinancialReversalPersistenceIssue(
                    "INV_NRV_REVERSAL_FAILED",
                    "Failed to reverse inventory NRV journal entry.");
            throw new InventoryDomainException(issue.Code, issue.Message);
        }

        adjustment.Status = (byte)InventoryNrvAdjustmentStatus.Reversed;
        adjustment.ReversalJournalEntryId = reversalResult.Write.ReversalJournal.Id;
        adjustment.ReversedByUserId = request.UserId;
        adjustment.ReversedAtUtc = request.OccurredAtUtc;

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = request.CompanyId,
            UserId = request.UserId,
            EventType = "INVENTORY_NRV_ADJUSTMENT_REVERSED",
            EntityType = EntityTypeInventoryNrvAdjustment,
            EntityId = adjustment.Id,
            DocumentNo = adjustment.AdjustmentNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = request.ClientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return adjustment;
    }

    private static async Task<decimal> ComputePriorCumulativeWriteDownAsync(
        LedgerFlowDbContext context,
        long companyId,
        long itemId,
        long warehouseId,
        byte currencyScale,
        CancellationToken cancellationToken)
    {
        var postedStatus = (byte)InventoryNrvAdjustmentStatus.Posted;
        var writeDownKind = (byte)InventoryNrvAdjustmentKind.WriteDown;

        var postedAdjustments = await context.InventoryNrvAdjustments
            .AsNoTracking()
            .Where(x => x.CompanyId == companyId &&
                        x.InventoryItemId == itemId &&
                        x.WarehouseId == warehouseId &&
                        x.Status == postedStatus)
            .Select(x => new { x.Kind, x.AdjustmentAmount })
            .ToArrayAsync(cancellationToken);

        var cumulative = 0m;
        foreach (var row in postedAdjustments)
        {
            cumulative += row.Kind == writeDownKind
                ? row.AdjustmentAmount
                : -row.AdjustmentAmount;
        }

        return CurrencyRules.RoundMonetary(Math.Max(0m, cumulative), currencyScale);
    }

    private static async Task RequireValidPostingAccountAsync(
        LedgerFlowDbContext context,
        long companyId,
        long accountId,
        string roleName,
        CancellationToken cancellationToken)
    {
        var account = await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == accountId)
            .Select(a => new
            {
                a.Id,
                a.Code,
                a.IsActive,
                a.IsPostingAccount,
                a.IsControlAccount,
                a.RequiresParty
            })
            .SingleOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            throw new InventoryDomainException(
                InventoryService.GlAccountNotFoundErrorCode,
                $"{roleName} GL account {accountId} was not found.");
        }

        if (!account.IsActive || !account.IsPostingAccount || account.RequiresParty)
        {
            throw new InventoryDomainException(
                InventoryService.GlAccountInvalidErrorCode,
                $"{roleName} GL account '{account.Code}' must be an active non-party posting account.");
        }

        if (account.IsControlAccount)
        {
            throw new InventoryDomainException(
                InventoryService.ControlAccountNotAllowedErrorCode,
                $"{roleName} GL account '{account.Code}' cannot be a control account.");
        }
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
            throw new InventoryDomainException(
                EfInventoryStore.PeriodNotFoundErrorCode,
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
            throw new InventoryDomainException(
                EfInventoryStore.PeriodLockedErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not belong to an open fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new InventoryDomainException(
                EfInventoryStore.PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period for {postingDate:yyyy-MM-dd} is soft-closed."
                    : $"Accounting period for {postingDate:yyyy-MM-dd} is locked.");
        }

        return (fiscalYear.Id, period.Id);
    }

    private static void EnsureIdempotentPostMatch(
        InventoryNrvAdjustment existing,
        InventoryNrvPostRequest request)
    {
        if (existing.InventoryItemId != request.InventoryItemId ||
            existing.WarehouseId != request.WarehouseId ||
            existing.AdjustmentDate != request.AdjustmentDate ||
            existing.ContraInventoryAccountId != request.ContraInventoryAccountId ||
            existing.ExpenseOrRecoveryAccountId != request.ExpenseOrRecoveryAccountId)
        {
            throw new InventoryDomainException(
                EfInventoryStore.CommandIdReuseMismatchErrorCode,
                $"CommandId '{request.CommandId}' was already used with different inventory NRV adjustment parameters.");
        }
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new InventoryDomainException(
                EfInventoryStore.CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new InventoryDomainException(
                EfInventoryStore.CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }
}
