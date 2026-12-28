using System.Buffers.Binary;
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

public sealed class EfInventoryStore : IInventoryStore
{
    public const string ConcurrencyConflictErrorCode = "INV_CONCURRENCY_CONFLICT";
    public const string CommandIdReuseMismatchErrorCode = "INV_COMMAND_ID_REUSE_MISMATCH";
    public const string CommandInProgressErrorCode = "INV_COMMAND_IN_PROGRESS";
    public const string PeriodNotFoundErrorCode = "INV_PERIOD_NOT_FOUND";
    public const string PeriodLockedErrorCode = "INV_PERIOD_LOCKED";
    public const string EntryNotPostedErrorCode = "INV_ENTRY_NOT_POSTED";
    public const string BackdatedMovementNotAllowedErrorCode = "INVENTORY_BACKDATED_MOVEMENT_NOT_ALLOWED";

    private const string CommandTypePostReceipt = "PostInventoryReceipt";
    private const string CommandTypePostIssue = "PostInventoryIssue";
    private const string CommandTypePostTransfer = "PostInventoryTransfer";
    private const string CommandTypePostAdjustment = "PostInventoryAdjustment";
    private const string CommandTypePostPartialReturn = "PostInventoryPartialReturn";
    private const string CommandTypeRecordPhysicalCount = "RecordPhysicalInventoryCount";
    private const string CommandTypeReverseMovement = "ReverseInventoryMovement";

    private const string TargetTypeStockLedgerEntry = "StockLedgerEntry";
    private const string TargetTypePhysicalInventoryCount = "PhysicalInventoryCount";

    private readonly Func<LedgerFlowDbContext> _contextFactory;
    private readonly IFinancialTransactionFaultInjector _faultInjector;

    public EfInventoryStore(
        string? connectionString,
        IFinancialTransactionFaultInjector? faultInjector = null)
        : this(BuildOptions(connectionString), faultInjector)
    {
    }

    public EfInventoryStore(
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

    private EfInventoryStore(
        Func<LedgerFlowDbContext> contextFactory,
        IFinancialTransactionFaultInjector? faultInjector)
    {
        _contextFactory = contextFactory ?? throw new ArgumentNullException(nameof(contextFactory));
        _faultInjector = faultInjector ?? NoOpFinancialTransactionFaultInjector.Instance;
    }

    public async Task<InventoryCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new InventoryCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<InventoryCurrencyInfo?> GetCurrencyAsync(
        long companyId,
        string currencyCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.CurrencyMasters
            .AsNoTracking()
            .Where(c => c.CompanyId == companyId && c.Code == currencyCode)
            .Select(c => new InventoryCurrencyInfo(c.Code, c.Scale, c.IsActive))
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

    public async Task<InventoryGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Accounts
            .AsNoTracking()
            .Where(a => a.CompanyId == companyId && a.Id == glAccountId)
            .Select(a => new InventoryGlAccountInfo(
                a.Id,
                a.Code,
                a.NameEn,
                a.IsActive,
                a.IsPostingAccount,
                a.IsControlAccount,
                a.RequiresParty))
            .SingleOrDefaultAsync(cancellationToken);
    }

    public async Task<InventoryItemRecord?> GetItemByIdAsync(
        long companyId,
        long itemId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.InventoryItems
            .AsNoTracking()
            .SingleOrDefaultAsync(
                i => i.CompanyId == companyId && i.Id == itemId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<InventoryItemRecord>> ListItemsAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.InventoryItems
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId)
            .OrderBy(i => i.Sku)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<InventoryItemRecord> CreateItemAsync(
        InventoryItemRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.InventoryItems.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "INVENTORY_ITEM_CREATED",
            EntityType = "InventoryItem",
            EntityId = record.Id,
            DocumentNo = record.Sku,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<InventoryUomConversionRecord?> GetUomConversionAsync(
        long companyId,
        long itemId,
        string uomCode,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.InventoryUomConversions
            .AsNoTracking()
            .SingleOrDefaultAsync(
                c => c.CompanyId == companyId && c.ItemId == itemId && c.UomCode == uomCode,
                cancellationToken);
    }

    public async Task<InventoryUomConversionRecord> AddUomConversionAsync(
        InventoryUomConversionRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.InventoryUomConversions.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "INVENTORY_UOM_CONVERSION_CREATED",
            EntityType = "InventoryUomConversion",
            EntityId = record.Id,
            DocumentNo = record.UomCode,
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<WarehouseRecord?> GetWarehouseByIdAsync(
        long companyId,
        long warehouseId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Warehouses
            .AsNoTracking()
            .SingleOrDefaultAsync(
                w => w.CompanyId == companyId && w.Id == warehouseId,
                cancellationToken);
    }

    public async Task<IReadOnlyList<WarehouseRecord>> ListWarehousesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.Warehouses
            .AsNoTracking()
            .Where(w => w.CompanyId == companyId)
            .OrderBy(w => w.Code)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<WarehouseRecord> CreateWarehouseAsync(
        WarehouseRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        context.Warehouses.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "INVENTORY_WAREHOUSE_CREATED",
            EntityType = "Warehouse",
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

    public async Task<IReadOnlyList<InventoryValuationPolicyRecord>> ListValuationPoliciesAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.InventoryValuationPolicies
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId)
            .OrderBy(p => p.EffectiveFromDate)
            .ToArrayAsync(cancellationToken);
    }

    public async Task<DateOnly?> GetLastPostedMovementDateAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        var postedStatus = (int)InventoryDocumentStatus.Posted;
        return await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId && e.Status == postedStatus)
            .Select(e => (DateOnly?)e.MovementDate)
            .MaxAsync(cancellationToken);
    }

    public async Task<InventoryValuationPolicyRecord> SetValuationPolicyAsync(
        InventoryValuationPolicyRecord record,
        long userId,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(record);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var lastMovementDate = await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == record.CompanyId && e.Status == (int)InventoryDocumentStatus.Posted)
            .Select(e => (DateOnly?)e.MovementDate)
            .MaxAsync(cancellationToken);

        ValuationPolicyRules.EnsureNonRetroactivePolicyChange(
            new ValuationPolicyDefinition(
                record.EffectiveFromDate,
                (InventoryValuationMethod)record.ValuationMethod,
                record.AllowNegativeStock),
            lastMovementDate);

        context.InventoryValuationPolicies.Add(record);
        await context.SaveChangesAsync(cancellationToken);

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = record.CompanyId,
            UserId = userId,
            EventType = "INVENTORY_VALUATION_POLICY_SET",
            EntityType = "InventoryValuationPolicy",
            EntityId = record.Id,
            DocumentNo = record.EffectiveFromDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            OccurredAtUtc = record.CreatedAtUtc.UtcDateTime,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return record;
    }

    public async Task<StockLedgerEntryRecord?> GetLedgerEntryByIdAsync(
        long companyId,
        long entryId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.StockLedgerEntries
            .AsNoTracking()
            .SingleOrDefaultAsync(
                e => e.CompanyId == companyId && e.Id == entryId,
                cancellationToken);
    }

    public async Task<StockBalanceRecord?> GetStockBalanceAsync(
        long companyId,
        long warehouseId,
        long itemId,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();
        return await context.StockBalances
            .AsNoTracking()
            .SingleOrDefaultAsync(
                b => b.CompanyId == companyId && b.WarehouseId == warehouseId && b.ItemId == itemId,
                cancellationToken);
    }

    public async Task<StockLedgerEntryRecord> PostReceiptAsync(
        long companyId,
        Guid commandId,
        WarehouseRecord warehouse,
        InventoryItemRecord item,
        DateOnly movementDate,
        decimal quantityBaseUom,
        decimal enteredQuantity,
        string enteredUomCode,
        decimal unitCostInTxCurrency,
        string currencyCode,
        decimal exchangeRate,
        decimal landedCostBase,
        long offsetAccountId,
        string? batchOrSerialNumber,
        DateOnly? expiryDate,
        long? goodsReceiptLineId,
        long? supplierDocumentLineId,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        ArgumentNullException.ThrowIfNull(item);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostReceipt}|{companyId}|{warehouse.Id}|{item.Id}|{movementDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{unitCostInTxCurrency.ToString(CultureInfo.InvariantCulture)}|{currencyCode}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{landedCostBase.ToString(CultureInfo.InvariantCulture)}|{offsetAccountId}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            movementDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostReceipt,
            TargetEntityType = TargetTypeStockLedgerEntry,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            occurredAtUtc,
            cancellationToken);

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            movementDate,
            cancellationToken);

        var receiptCalc = InventoryCostingEngine.ApplyReceipt(
            balance.QuantityOnHand,
            balance.TotalCostValue,
            quantityBaseUom,
            unitCostInTxCurrency,
            exchangeRate,
            landedCostBase,
            baseCurrencyScale);

        var receiptUnitCostBase = decimal.Round(
            receiptCalc.TotalReceiptCostBase / quantityBaseUom,
            InventoryCostingEngine.AverageUnitCostScale,
            CurrencyRules.MonetaryRounding);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryReceipt,
            "GRN",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? journalEntryId = null;
        if (receiptCalc.TotalReceiptCostBase > 0m)
        {
            var journal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = docNo,
                JournalType = (byte)JournalType.InventoryReceipt,
                DocumentDate = movementDate,
                PostingDate = movementDate,
                FiscalYearId = fiscalYearId,
                AccountingPeriodId = periodId,
                ReferenceNo = docNo,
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
                AccountId = item.InventoryAssetAccountId!.Value,
                BranchId = warehouse.BranchId,
                CostCenterId = warehouse.CostCenterId,
                Debit = receiptCalc.TotalReceiptCostBase,
                Credit = 0m,
                Description = description,
                ReferenceNo = docNo,
                CreatedAtUtc = occurredUtc
            };
            var creditLine = new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = offsetAccountId,
                BranchId = warehouse.BranchId,
                CostCenterId = warehouse.CostCenterId,
                Debit = 0m,
                Credit = receiptCalc.TotalReceiptCostBase,
                Description = description,
                ReferenceNo = docNo,
                CreatedAtUtc = occurredUtc
            };
            context.JournalEntryLines.AddRange(debitLine, creditLine);
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = receiptCalc.TotalReceiptCostBase;
            journal.TotalCredit = receiptCalc.TotalReceiptCostBase;
            journal.PostedByUserId = userId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);

            if (!string.Equals(currencyCode, baseCurrencyCode, StringComparison.OrdinalIgnoreCase))
            {
                var txAmount = decimal.Round(
                    quantityBaseUom * unitCostInTxCurrency,
                    CurrencyRules.MaximumCurrencyScale,
                    CurrencyRules.MonetaryRounding);
                context.JournalLineCurrencyFacts.AddRange(
                    BuildCurrencyFact(companyId, debitLine.Id, currencyCode, txAmount, baseCurrencyCode, exchangeRate, movementDate, "InventoryReceipt", occurredUtc),
                    BuildCurrencyFact(companyId, creditLine.Id, currencyCode, txAmount, baseCurrencyCode, exchangeRate, movementDate, "InventoryReceipt", occurredUtc));
            }

            journalEntryId = journal.Id;
        }

        balance.QuantityOnHand = receiptCalc.QuantityOnHand;
        balance.TotalCostValue = receiptCalc.TotalCostValue;
        balance.AverageUnitCost = receiptCalc.AverageUnitCost;
        balance.LastMovementAtUtc = occurredAtUtc;
        balance.UpdatedAtUtc = occurredAtUtc;

        var entry = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = docNo,
            MovementType = (int)StockMovementType.Receipt,
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            MovementDate = movementDate,
            QuantityBaseUom = quantityBaseUom,
            EnteredQuantity = enteredQuantity,
            EnteredUomCode = enteredUomCode,
            UnitCostBase = receiptUnitCostBase,
            TotalCostBase = receiptCalc.TotalReceiptCostBase,
            CurrencyCode = currencyCode,
            ExchangeRate = exchangeRate,
            LandedCostBase = receiptCalc.LandedCostBase,
            BatchOrSerialNumber = batchOrSerialNumber,
            JournalEntryId = journalEntryId,
            GoodsReceiptLineId = goodsReceiptLineId,
            SupplierDocumentLineId = supplierDocumentLineId,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };
        context.StockLedgerEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken);

        context.StockCostLayers.Add(new StockCostLayerRecord
        {
            CompanyId = companyId,
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            ReceiptLedgerEntryId = entry.Id,
            BatchOrSerialNumber = batchOrSerialNumber,
            ExpiryDate = expiryDate,
            ReceivedAtUtc = occurredAtUtc,
            OriginalQuantity = quantityBaseUom,
            RemainingQuantity = quantityBaseUom,
            UnitCostBase = receiptUnitCostBase,
            RemainingValueBase = receiptCalc.TotalReceiptCostBase
        });

        commandExecution.TargetEntityId = entry.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_RECEIPT_POSTED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = entry.Id,
            DocumentNo = entry.DocumentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    public async Task<StockLedgerEntryRecord> PostIssueAsync(
        long companyId,
        Guid commandId,
        WarehouseRecord warehouse,
        InventoryItemRecord item,
        ValuationPolicyDefinition effectivePolicy,
        DateOnly movementDate,
        decimal quantityBaseUom,
        decimal enteredQuantity,
        string enteredUomCode,
        long? customerDocumentLineId,
        string? batchOrSerialNumber,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(effectivePolicy);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostIssue}|{companyId}|{warehouse.Id}|{item.Id}|{movementDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{enteredUomCode}|{customerDocumentLineId}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            movementDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostIssue,
            TargetEntityType = TargetTypeStockLedgerEntry,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            occurredAtUtc,
            cancellationToken);

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            movementDate,
            cancellationToken);

        var (issueTotalCostBase, effectiveUnitCostBase) = await ApplyOutboundCostingAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            balance,
            effectivePolicy,
            quantityBaseUom,
            baseCurrencyScale,
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryIssue,
            "ISS",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? journalEntryId = null;
        if (issueTotalCostBase > 0m)
        {
            var journal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = docNo,
                JournalType = (byte)JournalType.InventoryIssue,
                DocumentDate = movementDate,
                PostingDate = movementDate,
                FiscalYearId = fiscalYearId,
                AccountingPeriodId = periodId,
                ReferenceNo = docNo,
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

            context.JournalEntryLines.AddRange(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 1,
                    AccountId = item.CogsAccountId!.Value,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = issueTotalCostBase,
                    Credit = 0m,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                },
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 2,
                    AccountId = item.InventoryAssetAccountId!.Value,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = 0m,
                    Credit = issueTotalCostBase,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                });
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = issueTotalCostBase;
            journal.TotalCredit = issueTotalCostBase;
            journal.PostedByUserId = userId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);
            journalEntryId = journal.Id;
        }

        balance.LastMovementAtUtc = occurredAtUtc;
        balance.LastIssueAtUtc = occurredAtUtc;
        balance.UpdatedAtUtc = occurredAtUtc;

        var entry = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = docNo,
            MovementType = (int)StockMovementType.Issue,
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            MovementDate = movementDate,
            QuantityBaseUom = quantityBaseUom,
            EnteredQuantity = enteredQuantity,
            EnteredUomCode = enteredUomCode,
            UnitCostBase = effectiveUnitCostBase,
            TotalCostBase = issueTotalCostBase,
            CurrencyCode = baseCurrencyCode,
            ExchangeRate = 1m,
            LandedCostBase = 0m,
            BatchOrSerialNumber = batchOrSerialNumber,
            JournalEntryId = journalEntryId,
            CustomerDocumentLineId = customerDocumentLineId,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };
        context.StockLedgerEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken);

        commandExecution.TargetEntityId = entry.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_ISSUE_POSTED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = entry.Id,
            DocumentNo = entry.DocumentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    public async Task<(StockLedgerEntryRecord TransferOut, StockLedgerEntryRecord TransferIn)> PostTransferAsync(
        long companyId,
        Guid commandId,
        WarehouseRecord sourceWarehouse,
        WarehouseRecord destinationWarehouse,
        InventoryItemRecord item,
        ValuationPolicyDefinition effectivePolicy,
        DateOnly transferDate,
        decimal quantityBaseUom,
        decimal enteredQuantity,
        string enteredUomCode,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(sourceWarehouse);
        ArgumentNullException.ThrowIfNull(destinationWarehouse);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(effectivePolicy);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostTransfer}|{companyId}|{sourceWarehouse.Id}|{destinationWarehouse.Id}|{item.Id}|{transferDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{enteredUomCode}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            var existingOut = await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
            var inDocNo = existingOut.DocumentNumber.EndsWith("-OUT", StringComparison.Ordinal)
                ? string.Concat(existingOut.DocumentNumber.AsSpan(0, existingOut.DocumentNumber.Length - 4), "-IN")
                : $"{existingOut.DocumentNumber}-IN";
            var existingIn = await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.DocumentNumber == inDocNo,
                    cancellationToken);
            return (existingOut, existingIn);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            transferDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostTransfer,
            TargetEntityType = TargetTypeStockLedgerEntry,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        // Lock both StockBalance rows in deterministic ascending (WarehouseId, ItemId) order to prevent deadlocks.
        StockBalanceRecord sourceBalance;
        StockBalanceRecord destinationBalance;
        if (sourceWarehouse.Id < destinationWarehouse.Id)
        {
            sourceBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                sourceWarehouse.Id,
                item.Id,
                occurredAtUtc,
                cancellationToken);
            destinationBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                destinationWarehouse.Id,
                item.Id,
                occurredAtUtc,
                cancellationToken);
        }
        else
        {
            destinationBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                destinationWarehouse.Id,
                item.Id,
                occurredAtUtc,
                cancellationToken);
            sourceBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                sourceWarehouse.Id,
                item.Id,
                occurredAtUtc,
                cancellationToken);
        }

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            sourceWarehouse.Id,
            item.Id,
            transferDate,
            cancellationToken);
        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            destinationWarehouse.Id,
            item.Id,
            transferDate,
            cancellationToken);

        var (transferCostBase, effectiveUnitCostBase) = await ApplyOutboundCostingAsync(
            context,
            companyId,
            sourceWarehouse.Id,
            item.Id,
            sourceBalance,
            effectivePolicy,
            quantityBaseUom,
            baseCurrencyScale,
            cancellationToken);

        var destNewQty = destinationBalance.QuantityOnHand + quantityBaseUom;
        var destNewValue = CurrencyRules.RoundMonetary(
            destinationBalance.TotalCostValue + transferCostBase,
            baseCurrencyScale);
        destinationBalance.QuantityOnHand = destNewQty;
        destinationBalance.TotalCostValue = destNewValue;
        destinationBalance.AverageUnitCost = ComputeAverageUnitCost(destNewQty, destNewValue);
        destinationBalance.LastMovementAtUtc = occurredAtUtc;
        destinationBalance.UpdatedAtUtc = occurredAtUtc;

        sourceBalance.LastMovementAtUtc = occurredAtUtc;
        sourceBalance.UpdatedAtUtc = occurredAtUtc;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var transferNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryTransfer,
            "WHT",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? journalEntryId = null;
        if (transferCostBase > 0m)
        {
            var journal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = transferNo,
                JournalType = (byte)JournalType.InventoryTransfer,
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

            context.JournalEntryLines.AddRange(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 1,
                    AccountId = item.InventoryAssetAccountId!.Value,
                    BranchId = destinationWarehouse.BranchId,
                    CostCenterId = destinationWarehouse.CostCenterId,
                    Debit = transferCostBase,
                    Credit = 0m,
                    Description = description,
                    ReferenceNo = transferNo,
                    CreatedAtUtc = occurredUtc
                },
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 2,
                    AccountId = item.InventoryAssetAccountId!.Value,
                    BranchId = sourceWarehouse.BranchId,
                    CostCenterId = sourceWarehouse.CostCenterId,
                    Debit = 0m,
                    Credit = transferCostBase,
                    Description = description,
                    ReferenceNo = transferNo,
                    CreatedAtUtc = occurredUtc
                });
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = transferCostBase;
            journal.TotalCredit = transferCostBase;
            journal.PostedByUserId = userId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);
            journalEntryId = journal.Id;
        }

        var transferOut = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = $"{transferNo}-OUT",
            MovementType = (int)StockMovementType.TransferOut,
            WarehouseId = sourceWarehouse.Id,
            ItemId = item.Id,
            MovementDate = transferDate,
            QuantityBaseUom = quantityBaseUom,
            EnteredQuantity = enteredQuantity,
            EnteredUomCode = enteredUomCode,
            UnitCostBase = effectiveUnitCostBase,
            TotalCostBase = transferCostBase,
            CurrencyCode = baseCurrencyCode,
            ExchangeRate = 1m,
            LandedCostBase = 0m,
            JournalEntryId = journalEntryId,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };

        var transferIn = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = $"{transferNo}-IN",
            MovementType = (int)StockMovementType.TransferIn,
            WarehouseId = destinationWarehouse.Id,
            ItemId = item.Id,
            MovementDate = transferDate,
            QuantityBaseUom = quantityBaseUom,
            EnteredQuantity = enteredQuantity,
            EnteredUomCode = enteredUomCode,
            UnitCostBase = effectiveUnitCostBase,
            TotalCostBase = transferCostBase,
            CurrencyCode = baseCurrencyCode,
            ExchangeRate = 1m,
            LandedCostBase = 0m,
            JournalEntryId = journalEntryId,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };

        context.StockLedgerEntries.AddRange(transferOut, transferIn);
        await context.SaveChangesAsync(cancellationToken);

        context.StockCostLayers.Add(new StockCostLayerRecord
        {
            CompanyId = companyId,
            WarehouseId = destinationWarehouse.Id,
            ItemId = item.Id,
            ReceiptLedgerEntryId = transferIn.Id,
            ReceivedAtUtc = occurredAtUtc,
            OriginalQuantity = quantityBaseUom,
            RemainingQuantity = quantityBaseUom,
            UnitCostBase = effectiveUnitCostBase,
            RemainingValueBase = transferCostBase
        });

        commandExecution.TargetEntityId = transferOut.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_TRANSFER_POSTED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = transferOut.Id,
            DocumentNo = transferNo,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return (transferOut, transferIn);
    }

    public async Task<StockLedgerEntryRecord> PostAdjustmentAsync(
        long companyId,
        Guid commandId,
        WarehouseRecord warehouse,
        InventoryItemRecord item,
        ValuationPolicyDefinition effectivePolicy,
        DateOnly adjustmentDate,
        decimal quantityDeltaBaseUom,
        decimal enteredQuantityDelta,
        string enteredUomCode,
        decimal? unitCostBaseIfIncrease,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(effectivePolicy);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostAdjustment}|{companyId}|{warehouse.Id}|{item.Id}|{adjustmentDate:yyyy-MM-dd}|{quantityDeltaBaseUom.ToString(CultureInfo.InvariantCulture)}|{unitCostBaseIfIncrease?.ToString(CultureInfo.InvariantCulture)}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == existingCommand.TargetEntityId!.Value,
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
            TargetEntityType = TargetTypeStockLedgerEntry,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            occurredAtUtc,
            cancellationToken);

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            adjustmentDate,
            cancellationToken);

        var isIncrease = quantityDeltaBaseUom > 0m;
        var absQtyBaseUom = Math.Abs(quantityDeltaBaseUom);
        decimal totalCostBase;
        decimal effectiveUnitCostBase;

        if (isIncrease)
        {
            var unitCost = unitCostBaseIfIncrease
                ?? (balance.QuantityOnHand > 0m ? balance.AverageUnitCost : 0m);
            var receiptCalc = InventoryCostingEngine.ApplyReceipt(
                balance.QuantityOnHand,
                balance.TotalCostValue,
                absQtyBaseUom,
                unitCost,
                exchangeRate: 1m,
                landedCostBase: 0m,
                baseCurrencyScale);

            balance.QuantityOnHand = receiptCalc.QuantityOnHand;
            balance.TotalCostValue = receiptCalc.TotalCostValue;
            balance.AverageUnitCost = receiptCalc.AverageUnitCost;
            totalCostBase = receiptCalc.TotalReceiptCostBase;
            effectiveUnitCostBase = decimal.Round(
                totalCostBase / absQtyBaseUom,
                InventoryCostingEngine.AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);
        }
        else
        {
            (totalCostBase, effectiveUnitCostBase) = await ApplyOutboundCostingAsync(
                context,
                companyId,
                warehouse.Id,
                item.Id,
                balance,
                effectivePolicy,
                absQtyBaseUom,
                baseCurrencyScale,
                cancellationToken);
        }

        balance.LastMovementAtUtc = occurredAtUtc;
        balance.UpdatedAtUtc = occurredAtUtc;

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryAdjustment,
            "ADJ",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? journalEntryId = null;
        if (totalCostBase > 0m)
        {
            var journal = new JournalEntry
            {
                CompanyId = companyId,
                JournalNo = docNo,
                JournalType = (byte)JournalType.InventoryAdjustment,
                DocumentDate = adjustmentDate,
                PostingDate = adjustmentDate,
                FiscalYearId = fiscalYearId,
                AccountingPeriodId = periodId,
                ReferenceNo = docNo,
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

            var debitAccountId = isIncrease
                ? item.InventoryAssetAccountId!.Value
                : item.AdjustmentVarianceAccountId!.Value;
            var creditAccountId = isIncrease
                ? item.AdjustmentVarianceAccountId!.Value
                : item.InventoryAssetAccountId!.Value;

            context.JournalEntryLines.AddRange(
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 1,
                    AccountId = debitAccountId,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = totalCostBase,
                    Credit = 0m,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                },
                new JournalEntryLine
                {
                    CompanyId = companyId,
                    JournalEntryId = journal.Id,
                    LineNo = 2,
                    AccountId = creditAccountId,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = 0m,
                    Credit = totalCostBase,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                });
            await context.SaveChangesAsync(cancellationToken);

            journal.Status = (byte)JournalStatus.Posted;
            journal.TotalDebit = totalCostBase;
            journal.TotalCredit = totalCostBase;
            journal.PostedByUserId = userId;
            journal.PostedAtUtc = occurredUtc;
            await context.SaveChangesAsync(cancellationToken);
            journalEntryId = journal.Id;
        }

        var entry = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = docNo,
            MovementType = (int)(isIncrease ? StockMovementType.AdjustmentIncrease : StockMovementType.AdjustmentDecrease),
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            MovementDate = adjustmentDate,
            QuantityBaseUom = absQtyBaseUom,
            EnteredQuantity = Math.Abs(enteredQuantityDelta),
            EnteredUomCode = enteredUomCode,
            UnitCostBase = effectiveUnitCostBase,
            TotalCostBase = totalCostBase,
            CurrencyCode = baseCurrencyCode,
            ExchangeRate = 1m,
            LandedCostBase = 0m,
            JournalEntryId = journalEntryId,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };
        context.StockLedgerEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken);

        if (isIncrease)
        {
            context.StockCostLayers.Add(new StockCostLayerRecord
            {
                CompanyId = companyId,
                WarehouseId = warehouse.Id,
                ItemId = item.Id,
                ReceiptLedgerEntryId = entry.Id,
                ReceivedAtUtc = occurredAtUtc,
                OriginalQuantity = absQtyBaseUom,
                RemainingQuantity = absQtyBaseUom,
                UnitCostBase = effectiveUnitCostBase,
                RemainingValueBase = totalCostBase
            });
        }

        commandExecution.TargetEntityId = entry.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_ADJUSTMENT_POSTED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = entry.Id,
            DocumentNo = entry.DocumentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    public async Task<StockLedgerEntryRecord> PostPartialReturnAsync(
        long companyId,
        Guid commandId,
        StockMovementType returnKind,
        WarehouseRecord warehouse,
        InventoryItemRecord item,
        ValuationPolicyDefinition effectivePolicy,
        DateOnly returnDate,
        decimal quantityBaseUom,
        decimal enteredQuantity,
        string enteredUomCode,
        decimal originalUnitCostBase,
        long offsetAccountId,
        long? referenceDocumentLineId,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string description,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(effectivePolicy);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypePostPartialReturn}|{companyId}|{(int)returnKind}|{warehouse.Id}|{item.Id}|{returnDate:yyyy-MM-dd}|{quantityBaseUom.ToString(CultureInfo.InvariantCulture)}|{originalUnitCostBase.ToString(CultureInfo.InvariantCulture)}|{offsetAccountId}|{description}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            returnDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypePostPartialReturn,
            TargetEntityType = TargetTypeStockLedgerEntry,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            occurredAtUtc,
            cancellationToken);

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            returnDate,
            cancellationToken);

        decimal ledgerTotalCostBase;
        decimal ledgerUnitCostBase;
        string docNo;
        long? journalEntryId = null;

        if (returnKind == StockMovementType.SalesReturn)
        {
            var salesReturn = InventoryCostingEngine.EvaluateSalesReturn(
                balance.QuantityOnHand,
                balance.TotalCostValue,
                quantityBaseUom,
                originalUnitCostBase,
                baseCurrencyScale);

            balance.QuantityOnHand = salesReturn.NewQuantityOnHand;
            balance.TotalCostValue = salesReturn.NewTotalCostValue;
            balance.AverageUnitCost = salesReturn.NewAverageUnitCost;
            balance.LastMovementAtUtc = occurredAtUtc;
            balance.UpdatedAtUtc = occurredAtUtc;

            ledgerTotalCostBase = salesReturn.RestoredInventoryValueBase;
            ledgerUnitCostBase = decimal.Round(
                ledgerTotalCostBase / quantityBaseUom,
                InventoryCostingEngine.AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.BeforeSequenceAllocation,
                cancellationToken);

            docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                context,
                companyId,
                fiscalYearId,
                FinancialDocumentType.InventoryReceipt,
                "GRN",
                cancellationToken);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
                cancellationToken);

            if (ledgerTotalCostBase > 0m)
            {
                var journal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = docNo,
                    JournalType = (byte)JournalType.InventoryReceipt,
                    DocumentDate = returnDate,
                    PostingDate = returnDate,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    ReferenceNo = docNo,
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

                context.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journal.Id,
                        LineNo = 1,
                        AccountId = item.InventoryAssetAccountId!.Value,
                        BranchId = warehouse.BranchId,
                        CostCenterId = warehouse.CostCenterId,
                        Debit = ledgerTotalCostBase,
                        Credit = 0m,
                        Description = description,
                        ReferenceNo = docNo,
                        CreatedAtUtc = occurredUtc
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journal.Id,
                        LineNo = 2,
                        AccountId = offsetAccountId,
                        BranchId = warehouse.BranchId,
                        CostCenterId = warehouse.CostCenterId,
                        Debit = 0m,
                        Credit = ledgerTotalCostBase,
                        Description = description,
                        ReferenceNo = docNo,
                        CreatedAtUtc = occurredUtc
                    });
                await context.SaveChangesAsync(cancellationToken);

                journal.Status = (byte)JournalStatus.Posted;
                journal.TotalDebit = ledgerTotalCostBase;
                journal.TotalCredit = ledgerTotalCostBase;
                journal.PostedByUserId = userId;
                journal.PostedAtUtc = occurredUtc;
                await context.SaveChangesAsync(cancellationToken);
                journalEntryId = journal.Id;
            }
        }
        else
        {
            var purchaseReturn = InventoryCostingEngine.EvaluatePurchaseReturn(
                balance.QuantityOnHand,
                balance.TotalCostValue,
                quantityBaseUom,
                originalUnitCostBase,
                baseCurrencyScale);

            if (effectivePolicy.Method == InventoryValuationMethod.Fifo)
            {
                await DepleteFifoLayersBestEffortAsync(
                    context,
                    companyId,
                    warehouse.Id,
                    item.Id,
                    quantityBaseUom,
                    baseCurrencyScale,
                    cancellationToken);
            }

            balance.QuantityOnHand = purchaseReturn.NewQuantityOnHand;
            balance.TotalCostValue = purchaseReturn.NewTotalCostValue;
            balance.AverageUnitCost = purchaseReturn.NewAverageUnitCost;
            balance.LastMovementAtUtc = occurredAtUtc;
            balance.UpdatedAtUtc = occurredAtUtc;

            ledgerTotalCostBase = purchaseReturn.InventoryCreditBase;
            ledgerUnitCostBase = decimal.Round(
                ledgerTotalCostBase / quantityBaseUom,
                InventoryCostingEngine.AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.BeforeSequenceAllocation,
                cancellationToken);

            docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
                context,
                companyId,
                fiscalYearId,
                FinancialDocumentType.InventoryIssue,
                "ISS",
                cancellationToken);

            await _faultInjector.CheckpointAsync(
                FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
                cancellationToken);

            var journalLines = new List<JournalEntryLine>();
            var lineNo = 1;
            if (purchaseReturn.VendorCreditBase > 0m)
            {
                journalLines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    LineNo = lineNo++,
                    AccountId = offsetAccountId,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = purchaseReturn.VendorCreditBase,
                    Credit = 0m,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            if (purchaseReturn.InventoryCreditBase > 0m)
            {
                journalLines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    LineNo = lineNo++,
                    AccountId = item.InventoryAssetAccountId!.Value,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = 0m,
                    Credit = purchaseReturn.InventoryCreditBase,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            if (purchaseReturn.PriceVarianceBase != 0m)
            {
                journalLines.Add(new JournalEntryLine
                {
                    CompanyId = companyId,
                    LineNo = lineNo++,
                    AccountId = item.AdjustmentVarianceAccountId!.Value,
                    BranchId = warehouse.BranchId,
                    CostCenterId = warehouse.CostCenterId,
                    Debit = purchaseReturn.PriceVarianceBase < 0m ? -purchaseReturn.PriceVarianceBase : 0m,
                    Credit = purchaseReturn.PriceVarianceBase > 0m ? purchaseReturn.PriceVarianceBase : 0m,
                    Description = description,
                    ReferenceNo = docNo,
                    CreatedAtUtc = occurredUtc
                });
            }

            if (journalLines.Count >= 2)
            {
                var totalDebit = journalLines.Sum(l => l.Debit);
                var journal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = docNo,
                    JournalType = (byte)JournalType.InventoryIssue,
                    DocumentDate = returnDate,
                    PostingDate = returnDate,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    ReferenceNo = docNo,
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

                foreach (var line in journalLines)
                {
                    line.JournalEntryId = journal.Id;
                }

                context.JournalEntryLines.AddRange(journalLines);
                await context.SaveChangesAsync(cancellationToken);

                journal.Status = (byte)JournalStatus.Posted;
                journal.TotalDebit = totalDebit;
                journal.TotalCredit = totalDebit;
                journal.PostedByUserId = userId;
                journal.PostedAtUtc = occurredUtc;
                await context.SaveChangesAsync(cancellationToken);
                journalEntryId = journal.Id;
            }
        }

        var entry = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = docNo,
            MovementType = (int)returnKind,
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            MovementDate = returnDate,
            QuantityBaseUom = quantityBaseUom,
            EnteredQuantity = enteredQuantity,
            EnteredUomCode = enteredUomCode,
            UnitCostBase = ledgerUnitCostBase,
            TotalCostBase = ledgerTotalCostBase,
            CurrencyCode = baseCurrencyCode,
            ExchangeRate = 1m,
            LandedCostBase = 0m,
            JournalEntryId = journalEntryId,
            CustomerDocumentLineId = returnKind == StockMovementType.SalesReturn ? referenceDocumentLineId : null,
            SupplierDocumentLineId = returnKind == StockMovementType.PurchaseReturn ? referenceDocumentLineId : null,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = description,
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };
        context.StockLedgerEntries.Add(entry);
        await context.SaveChangesAsync(cancellationToken);

        if (returnKind == StockMovementType.SalesReturn)
        {
            context.StockCostLayers.Add(new StockCostLayerRecord
            {
                CompanyId = companyId,
                WarehouseId = warehouse.Id,
                ItemId = item.Id,
                ReceiptLedgerEntryId = entry.Id,
                ReceivedAtUtc = occurredAtUtc,
                OriginalQuantity = quantityBaseUom,
                RemainingQuantity = quantityBaseUom,
                UnitCostBase = ledgerUnitCostBase,
                RemainingValueBase = ledgerTotalCostBase
            });
        }

        commandExecution.TargetEntityId = entry.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = returnKind == StockMovementType.SalesReturn
                ? "INVENTORY_SALES_RETURN_POSTED"
                : "INVENTORY_PURCHASE_RETURN_POSTED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = entry.Id,
            DocumentNo = entry.DocumentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    public async Task<PhysicalInventoryCountRecord> RecordPhysicalCountAsync(
        long companyId,
        Guid commandId,
        WarehouseRecord warehouse,
        InventoryItemRecord item,
        ValuationPolicyDefinition effectivePolicy,
        DateOnly countDate,
        decimal countedQuantity,
        string baseCurrencyCode,
        byte baseCurrencyScale,
        string? notes,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(warehouse);
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(effectivePolicy);

        await using var context = _contextFactory();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);

        var requestHash = ComputeRequestHash(
            $"{CommandTypeRecordPhysicalCount}|{companyId}|{warehouse.Id}|{item.Id}|{countDate:yyyy-MM-dd}|{countedQuantity.ToString(CultureInfo.InvariantCulture)}|{notes}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.PhysicalInventoryCounts
                .AsNoTracking()
                .SingleAsync(
                    c => c.CompanyId == companyId && c.Id == existingCommand.TargetEntityId!.Value,
                    cancellationToken);
        }

        var (fiscalYearId, periodId) = await ResolveOpenPostingPeriodAsync(
            context,
            companyId,
            countDate,
            cancellationToken);

        var occurredUtc = occurredAtUtc.UtcDateTime;
        var commandExecution = new CommandExecution
        {
            CompanyId = companyId,
            CommandId = commandId,
            CommandType = CommandTypeRecordPhysicalCount,
            TargetEntityType = TargetTypePhysicalInventoryCount,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            occurredAtUtc,
            cancellationToken);

        await EnsureChronologicalMovementDateAsync(
            context,
            companyId,
            warehouse.Id,
            item.Id,
            countDate,
            cancellationToken);

        var variance = InventoryCostingEngine.EvaluateCountVariance(
            balance.QuantityOnHand,
            countedQuantity,
            balance.TotalCostValue,
            baseCurrencyScale,
            fallbackUnitCostBase: balance.AverageUnitCost);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.BeforeSequenceAllocation,
            cancellationToken);

        var docNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryAdjustment,
            "ADJ",
            cancellationToken);

        await _faultInjector.CheckpointAsync(
            FinancialTransactionCheckpoint.AfterSequenceAllocationBeforeFinancialWrite,
            cancellationToken);

        long? adjustmentLedgerEntryId = null;
        long? journalEntryId = null;

        if (variance.VarianceQuantity != 0m && variance.AdjustmentMovementType.HasValue)
        {
            var isIncrease = variance.VarianceQuantity > 0m;
            var absVarianceQty = Math.Abs(variance.VarianceQuantity);
            var absVarianceVal = variance.AbsoluteVarianceValueBase;
            var description = string.IsNullOrWhiteSpace(notes)
                ? $"Physical inventory count variance ({docNo})"
                : notes;

            if (!isIncrease && effectivePolicy.Method == InventoryValuationMethod.Fifo)
            {
                await DepleteFifoLayersBestEffortAsync(
                    context,
                    companyId,
                    warehouse.Id,
                    item.Id,
                    absVarianceQty,
                    baseCurrencyScale,
                    cancellationToken);
            }

            balance.QuantityOnHand = variance.NewQuantityOnHand;
            balance.TotalCostValue = variance.NewTotalCostValue;
            balance.AverageUnitCost = variance.NewAverageUnitCost;
            balance.LastMovementAtUtc = occurredAtUtc;
            balance.UpdatedAtUtc = occurredAtUtc;

            if (absVarianceVal > 0m)
            {
                var journal = new JournalEntry
                {
                    CompanyId = companyId,
                    JournalNo = docNo,
                    JournalType = (byte)JournalType.InventoryAdjustment,
                    DocumentDate = countDate,
                    PostingDate = countDate,
                    FiscalYearId = fiscalYearId,
                    AccountingPeriodId = periodId,
                    ReferenceNo = docNo,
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

                var debitAccountId = isIncrease
                    ? item.InventoryAssetAccountId!.Value
                    : item.AdjustmentVarianceAccountId!.Value;
                var creditAccountId = isIncrease
                    ? item.AdjustmentVarianceAccountId!.Value
                    : item.InventoryAssetAccountId!.Value;

                context.JournalEntryLines.AddRange(
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journal.Id,
                        LineNo = 1,
                        AccountId = debitAccountId,
                        BranchId = warehouse.BranchId,
                        CostCenterId = warehouse.CostCenterId,
                        Debit = absVarianceVal,
                        Credit = 0m,
                        Description = description,
                        ReferenceNo = docNo,
                        CreatedAtUtc = occurredUtc
                    },
                    new JournalEntryLine
                    {
                        CompanyId = companyId,
                        JournalEntryId = journal.Id,
                        LineNo = 2,
                        AccountId = creditAccountId,
                        BranchId = warehouse.BranchId,
                        CostCenterId = warehouse.CostCenterId,
                        Debit = 0m,
                        Credit = absVarianceVal,
                        Description = description,
                        ReferenceNo = docNo,
                        CreatedAtUtc = occurredUtc
                    });
                await context.SaveChangesAsync(cancellationToken);

                journal.Status = (byte)JournalStatus.Posted;
                journal.TotalDebit = absVarianceVal;
                journal.TotalCredit = absVarianceVal;
                journal.PostedByUserId = userId;
                journal.PostedAtUtc = occurredUtc;
                await context.SaveChangesAsync(cancellationToken);
                journalEntryId = journal.Id;
            }

            var unitCostBase = decimal.Round(
                absVarianceVal / absVarianceQty,
                InventoryCostingEngine.AverageUnitCostScale,
                CurrencyRules.MonetaryRounding);

            var adjEntry = new StockLedgerEntryRecord
            {
                CompanyId = companyId,
                DocumentNumber = docNo,
                MovementType = (int)variance.AdjustmentMovementType.Value,
                WarehouseId = warehouse.Id,
                ItemId = item.Id,
                MovementDate = countDate,
                QuantityBaseUom = absVarianceQty,
                EnteredQuantity = absVarianceQty,
                EnteredUomCode = item.BaseUomCode,
                UnitCostBase = unitCostBase,
                TotalCostBase = absVarianceVal,
                CurrencyCode = baseCurrencyCode,
                ExchangeRate = 1m,
                LandedCostBase = 0m,
                JournalEntryId = journalEntryId,
                Status = (int)InventoryDocumentStatus.Posted,
                Description = description,
                CreatedAtUtc = occurredAtUtc,
                CreatedByUserId = userId
            };
            context.StockLedgerEntries.Add(adjEntry);
            await context.SaveChangesAsync(cancellationToken);
            adjustmentLedgerEntryId = adjEntry.Id;

            if (isIncrease)
            {
                context.StockCostLayers.Add(new StockCostLayerRecord
                {
                    CompanyId = companyId,
                    WarehouseId = warehouse.Id,
                    ItemId = item.Id,
                    ReceiptLedgerEntryId = adjEntry.Id,
                    ReceivedAtUtc = occurredAtUtc,
                    OriginalQuantity = absVarianceQty,
                    RemainingQuantity = absVarianceQty,
                    UnitCostBase = unitCostBase,
                    RemainingValueBase = absVarianceVal
                });
            }
        }

        var countRecord = new PhysicalInventoryCountRecord
        {
            CompanyId = companyId,
            CountNumber = $"CNT-{docNo}",
            WarehouseId = warehouse.Id,
            ItemId = item.Id,
            CountDate = countDate,
            SystemQuantity = variance.SystemQuantity,
            CountedQuantity = variance.CountedQuantity,
            VarianceQuantity = variance.VarianceQuantity,
            VarianceValueBase = variance.SignedVarianceValueBase,
            AdjustmentLedgerEntryId = adjustmentLedgerEntryId,
            JournalEntryId = journalEntryId,
            Status = (int)PhysicalCountStatus.Posted,
            Notes = notes,
            CreatedAtUtc = occurredAtUtc,
            PostedAtUtc = occurredAtUtc
        };
        context.PhysicalInventoryCounts.Add(countRecord);
        await context.SaveChangesAsync(cancellationToken);

        commandExecution.TargetEntityId = countRecord.Id;
        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_PHYSICAL_COUNT_POSTED",
            EntityType = TargetTypePhysicalInventoryCount,
            EntityId = countRecord.Id,
            DocumentNo = countRecord.CountNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid()
        });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return countRecord;
    }

    public async Task<StockLedgerEntryRecord> ReverseMovementAsync(
        long companyId,
        long entryId,
        Guid commandId,
        DateOnly reversalDate,
        string reason,
        byte[] expectedRowVersion,
        byte baseCurrencyScale,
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
            $"{CommandTypeReverseMovement}|{companyId}|{entryId}|{reversalDate:yyyy-MM-dd}|{reason}");

        var existingCommand = await FinancialPostingPersistence.LockCommandExecutionAsync(
            context,
            companyId,
            commandId,
            cancellationToken);
        if (existingCommand is not null)
        {
            EnsureIdempotentCommandMatch(existingCommand, requestHash);
            return await context.StockLedgerEntries
                .AsNoTracking()
                .SingleAsync(
                    e => e.CompanyId == companyId && e.Id == entryId,
                    cancellationToken);
        }

        var entry = await context.StockLedgerEntries
            .SingleOrDefaultAsync(
                e => e.CompanyId == companyId && e.Id == entryId,
                cancellationToken);
        if (entry is null)
        {
            throw new InventoryDomainException(
                InventoryService.LedgerEntryNotFoundErrorCode,
                $"Stock ledger entry {entryId} was not found.");
        }

        EnsureRowVersionMatches(entry.RowVersion, expectedRowVersion, TargetTypeStockLedgerEntry);
        context.Entry(entry).Property(e => e.RowVersion).OriginalValue = expectedRowVersion;

        if ((InventoryDocumentStatus)entry.Status != InventoryDocumentStatus.Posted)
        {
            throw new InventoryDomainException(
                EntryNotPostedErrorCode,
                $"Stock ledger entry '{entry.DocumentNumber}' is not in Posted status and cannot be reversed.");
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
            CommandType = CommandTypeReverseMovement,
            TargetEntityType = TargetTypeStockLedgerEntry,
            TargetEntityId = entry.Id,
            RequestHash = requestHash,
            Status = FinancialCommandStates.Pending,
            CreatedByUserId = userId,
            CreatedAtUtc = occurredUtc
        };
        context.CommandExecutions.Add(commandExecution);
        await context.SaveChangesAsync(cancellationToken);

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            entry.WarehouseId,
            entry.ItemId,
            occurredAtUtc,
            cancellationToken);

        var movementType = (StockMovementType)entry.MovementType;
        var isInbound = movementType is StockMovementType.Receipt
            or StockMovementType.TransferIn
            or StockMovementType.AdjustmentIncrease
            or StockMovementType.SalesReturn;

        if (isInbound)
        {
            if (balance.QuantityOnHand < entry.QuantityBaseUom)
            {
                throw new InventoryDomainException(
                    InventoryService.ReversalInsufficientOnHandErrorCode,
                    $"Cannot reverse inbound movement '{entry.DocumentNumber}' of {entry.QuantityBaseUom} units when only {balance.QuantityOnHand} units are on hand.");
            }

            var newQty = balance.QuantityOnHand - entry.QuantityBaseUom;
            if (newQty == 0m)
            {
                balance.QuantityOnHand = 0m;
                balance.TotalCostValue = 0m;
                balance.AverageUnitCost = 0m;
            }
            else
            {
                var newVal = CurrencyRules.RoundMonetary(
                    Math.Max(0m, balance.TotalCostValue - entry.TotalCostBase),
                    baseCurrencyScale);
                balance.QuantityOnHand = newQty;
                balance.TotalCostValue = newVal;
                balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);
            }

            var layer = await context.StockCostLayers
                .SingleOrDefaultAsync(
                    l => l.CompanyId == companyId && l.ReceiptLedgerEntryId == entry.Id,
                    cancellationToken);
            if (layer is not null)
            {
                var qtyToReduce = Math.Min(layer.RemainingQuantity, entry.QuantityBaseUom);
                layer.RemainingQuantity -= qtyToReduce;
                layer.RemainingValueBase = layer.RemainingQuantity == 0m
                    ? 0m
                    : CurrencyRules.RoundMonetary(
                        Math.Max(0m, layer.RemainingValueBase - entry.TotalCostBase),
                        baseCurrencyScale);
            }
        }
        else
        {
            var newQty = balance.QuantityOnHand + entry.QuantityBaseUom;
            var newVal = CurrencyRules.RoundMonetary(
                balance.TotalCostValue + entry.TotalCostBase,
                baseCurrencyScale);
            balance.QuantityOnHand = newQty;
            balance.TotalCostValue = newVal;
            balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);

            context.StockCostLayers.Add(new StockCostLayerRecord
            {
                CompanyId = companyId,
                WarehouseId = entry.WarehouseId,
                ItemId = entry.ItemId,
                ReceiptLedgerEntryId = entry.Id,
                BatchOrSerialNumber = entry.BatchOrSerialNumber,
                ReceivedAtUtc = occurredAtUtc,
                OriginalQuantity = entry.QuantityBaseUom,
                RemainingQuantity = entry.QuantityBaseUom,
                UnitCostBase = entry.UnitCostBase,
                RemainingValueBase = entry.TotalCostBase
            });
        }

        balance.LastMovementAtUtc = occurredAtUtc;
        balance.UpdatedAtUtc = occurredAtUtc;

        long? reversalJournalEntryId = null;
        if (entry.JournalEntryId.HasValue)
        {
            var reversalResult = await FinancialReversalPersistence.CreateAsync(
                context,
                companyId,
                entry.JournalEntryId.Value,
                userId,
                occurredUtc,
                reversalDate,
                fiscalYearId,
                periodId,
                reason,
                _faultInjector,
                rejectVoucherLinkedSource: true,
                rejectFxRevaluationLinkedSource: true,
                requiredSourceType: null,
                requiredSourceJournalNo: null,
                requiredSourceAmount: null,
                rejectTreasuryLinkedSource: true,
                rejectInventoryLinkedSource: false,
                cancellationToken: cancellationToken);

            if (reversalResult.Status != FinancialReversalPersistenceStatus.Success)
            {
                var issue = reversalResult.Issue
                    ?? new FinancialReversalPersistenceIssue("INV_REVERSAL_FAILED", "Failed to reverse inventory journal entry.");
                throw new InventoryDomainException(issue.Code, issue.Message);
            }

            reversalJournalEntryId = reversalResult.Write?.ReversalJournal.Id;
        }

        // Only update Status from Posted -> Reversed so TR_StockLedgerEntry_ImmutablePosted allows the transition.
        entry.Status = (int)InventoryDocumentStatus.Reversed;

        var compensatingEntry = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = $"{entry.DocumentNumber}-REV",
            MovementType = (int)GetReversalMovementType(movementType),
            WarehouseId = entry.WarehouseId,
            ItemId = entry.ItemId,
            MovementDate = reversalDate,
            QuantityBaseUom = entry.QuantityBaseUom,
            EnteredQuantity = entry.EnteredQuantity,
            EnteredUomCode = entry.EnteredUomCode,
            UnitCostBase = entry.UnitCostBase,
            TotalCostBase = entry.TotalCostBase,
            CurrencyCode = entry.CurrencyCode,
            ExchangeRate = entry.ExchangeRate,
            LandedCostBase = entry.LandedCostBase,
            BatchOrSerialNumber = entry.BatchOrSerialNumber,
            JournalEntryId = reversalJournalEntryId,
            ReversalOfEntryId = entry.Id,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = $"Reversal of {entry.DocumentNumber}: {reason}",
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };
        context.StockLedgerEntries.Add(compensatingEntry);

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        context.AuditEvents.Add(new AuditEvent
        {
            CompanyId = companyId,
            UserId = userId,
            EventType = "INVENTORY_MOVEMENT_REVERSED",
            EntityType = TargetTypeStockLedgerEntry,
            EntityId = entry.Id,
            DocumentNo = entry.DocumentNumber,
            OccurredAtUtc = occurredUtc,
            ClientMachine = clientMachine,
            CorrelationId = Guid.NewGuid(),
            Reason = reason
        });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeStockLedgerEntry, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    public async Task<InventoryValuationReportData?> LoadValuationReportDataAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        await using var context = _contextFactory();

        var company = await context.Companies
            .AsNoTracking()
            .Where(c => c.Id == companyId)
            .Select(c => new InventoryCompanyContext(c.Id, c.BaseCurrencyCode, c.CurrencyScale))
            .SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            return null;
        }

        var activePolicy = await context.InventoryValuationPolicies
            .AsNoTracking()
            .Where(p => p.CompanyId == companyId && p.EffectiveFromDate <= asOfDate)
            .OrderByDescending(p => p.EffectiveFromDate)
            .FirstOrDefaultAsync(cancellationToken);

        var joinedBalances = await (
            from balance in context.StockBalances.AsNoTracking()
            join warehouse in context.Warehouses.AsNoTracking()
                on new { balance.CompanyId, Id = balance.WarehouseId }
                equals new { warehouse.CompanyId, warehouse.Id }
            join item in context.InventoryItems.AsNoTracking()
                on new { balance.CompanyId, Id = balance.ItemId }
                equals new { item.CompanyId, item.Id }
            where balance.CompanyId == companyId
            orderby warehouse.Code, item.Sku
            select new
            {
                Balance = balance,
                Warehouse = warehouse,
                Item = item
            })
            .ToArrayAsync(cancellationToken);

        var firstReceipts = await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId &&
                        e.Status == (int)InventoryDocumentStatus.Posted &&
                        (e.MovementType == (int)StockMovementType.Receipt ||
                         e.MovementType == (int)StockMovementType.TransferIn ||
                         e.MovementType == (int)StockMovementType.AdjustmentIncrease))
            .GroupBy(e => new { e.WarehouseId, e.ItemId })
            .Select(g => new
            {
                g.Key.WarehouseId,
                g.Key.ItemId,
                FirstDate = g.Min(e => e.MovementDate)
            })
            .ToDictionaryAsync(
                x => (x.WarehouseId, x.ItemId),
                x => (DateOnly?)x.FirstDate,
                cancellationToken);

        var balanceRows = joinedBalances
            .Select(row => new InventoryValuationBalanceRow(
                row.Balance,
                row.Warehouse,
                row.Item,
                firstReceipts.GetValueOrDefault((row.Balance.WarehouseId, row.Balance.ItemId))))
            .ToArray();

        var inventoryAssetAccountIds = await context.InventoryItems
            .AsNoTracking()
            .Where(i => i.CompanyId == companyId && i.InventoryAssetAccountId.HasValue)
            .Select(i => i.InventoryAssetAccountId!.Value)
            .Distinct()
            .ToArrayAsync(cancellationToken);

        var glControlBalance = 0m;
        if (inventoryAssetAccountIds.Length > 0)
        {
            var postedStatus = (byte)JournalStatus.Posted;
            glControlBalance = await (
                from line in context.JournalEntryLines.AsNoTracking()
                join entry in context.JournalEntries.AsNoTracking()
                    on new { line.CompanyId, Id = line.JournalEntryId }
                    equals new { entry.CompanyId, entry.Id }
                where line.CompanyId == companyId &&
                      inventoryAssetAccountIds.Contains(line.AccountId) &&
                      entry.Status == postedStatus &&
                      entry.PostingDate <= asOfDate
                select (decimal?)(line.Debit - line.Credit))
                .SumAsync(cancellationToken) ?? 0m;
        }

        return new InventoryValuationReportData(
            company,
            activePolicy,
            balanceRows,
            glControlBalance);
    }

    private static async Task<StockBalanceRecord> LockOrCreateStockBalanceAsync(
        LedgerFlowDbContext context,
        long companyId,
        long warehouseId,
        long itemId,
        DateTimeOffset nowUtc,
        CancellationToken cancellationToken)
    {
        var existing = await context.StockBalances
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[StockBalance] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [WarehouseId] = {warehouseId}
                   AND [ItemId] = {itemId}
                 """)
            .SingleOrDefaultAsync(cancellationToken);

        if (existing is not null)
        {
            return existing;
        }

        var created = new StockBalanceRecord
        {
            CompanyId = companyId,
            WarehouseId = warehouseId,
            ItemId = itemId,
            QuantityOnHand = 0m,
            TotalCostValue = 0m,
            AverageUnitCost = 0m,
            UpdatedAtUtc = nowUtc
        };
        context.StockBalances.Add(created);
        await context.SaveChangesAsync(cancellationToken);
        return created;
    }

    private static async Task<(decimal TotalCostBase, decimal EffectiveUnitCostBase)> ApplyOutboundCostingAsync(
        LedgerFlowDbContext context,
        long companyId,
        long warehouseId,
        long itemId,
        StockBalanceRecord balance,
        ValuationPolicyDefinition effectivePolicy,
        decimal quantityBaseUom,
        byte baseCurrencyScale,
        CancellationToken cancellationToken)
    {
        if (effectivePolicy.Method == InventoryValuationMethod.WeightedAverage)
        {
            var wacIssue = InventoryCostingEngine.ApplyIssue(
                balance.QuantityOnHand,
                balance.TotalCostValue,
                quantityBaseUom,
                effectivePolicy.AllowNegativeStock,
                baseCurrencyScale);

            balance.QuantityOnHand = wacIssue.QuantityOnHand;
            balance.TotalCostValue = wacIssue.TotalCostValue;
            balance.AverageUnitCost = wacIssue.AverageUnitCost;
            return (wacIssue.IssueTotalCostBase, wacIssue.EffectiveUnitCostBase);
        }

        var lockedLayers = await context.StockCostLayers
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[StockCostLayer] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [WarehouseId] = {warehouseId}
                   AND [ItemId] = {itemId}
                   AND [RemainingQuantity] > 0
                 ORDER BY [ReceivedAtUtc] ASC, [Id] ASC
                 """)
            .ToArrayAsync(cancellationToken);

        var layerMap = new Dictionary<Guid, StockCostLayerRecord>(lockedLayers.Length);
        var fifoInputs = new List<FifoLayerInput>(lockedLayers.Length);
        foreach (var layer in lockedLayers)
        {
            var guid = ToDeterministicGuid(layer.Id);
            layerMap[guid] = layer;
            fifoInputs.Add(new FifoLayerInput(
                guid,
                layer.ReceivedAtUtc,
                layer.RemainingQuantity,
                layer.RemainingValueBase));
        }

        var consumption = InventoryCostingEngine.ConsumeFifoLayers(
            fifoInputs,
            quantityBaseUom,
            effectivePolicy.AllowNegativeStock,
            baseCurrencyScale);

        foreach (var item in consumption.Consumptions)
        {
            var layer = layerMap[item.LayerId];
            if (item.LayerDepleted)
            {
                layer.RemainingQuantity = 0m;
                layer.RemainingValueBase = 0m;
            }
            else
            {
                layer.RemainingQuantity -= item.ConsumedQuantity;
                layer.RemainingValueBase = CurrencyRules.RoundMonetary(
                    layer.RemainingValueBase - item.ConsumedValueBase,
                    baseCurrencyScale);
            }
        }

        var newQty = balance.QuantityOnHand - quantityBaseUom;
        decimal issueCostBase;
        if (newQty == 0m)
        {
            // Last-Unit Residual Absorption guarantees zero qty => zero value invariant.
            issueCostBase = CurrencyRules.RoundMonetary(balance.TotalCostValue, baseCurrencyScale);
            balance.QuantityOnHand = 0m;
            balance.TotalCostValue = 0m;
            balance.AverageUnitCost = 0m;
        }
        else
        {
            issueCostBase = consumption.TotalCogsBase;
            var newVal = CurrencyRules.RoundMonetary(
                balance.TotalCostValue - issueCostBase,
                baseCurrencyScale);
            balance.QuantityOnHand = newQty;
            balance.TotalCostValue = newVal;
            balance.AverageUnitCost = ComputeAverageUnitCost(newQty, newVal);
        }

        var effectiveUnitCost = decimal.Round(
            issueCostBase / quantityBaseUom,
            InventoryCostingEngine.AverageUnitCostScale,
            CurrencyRules.MonetaryRounding);

        return (issueCostBase, effectiveUnitCost);
    }

    private static async Task DepleteFifoLayersBestEffortAsync(
        LedgerFlowDbContext context,
        long companyId,
        long warehouseId,
        long itemId,
        decimal quantityBaseUom,
        byte baseCurrencyScale,
        CancellationToken cancellationToken)
    {
        var lockedLayers = await context.StockCostLayers
            .FromSql(
                $"""
                 SELECT *
                 FROM [acct].[StockCostLayer] WITH (UPDLOCK, HOLDLOCK)
                 WHERE [CompanyId] = {companyId}
                   AND [WarehouseId] = {warehouseId}
                   AND [ItemId] = {itemId}
                   AND [RemainingQuantity] > 0
                 ORDER BY [ReceivedAtUtc] ASC, [Id] ASC
                 """)
            .ToArrayAsync(cancellationToken);

        if (lockedLayers.Length == 0)
        {
            return;
        }

        var layerMap = new Dictionary<Guid, StockCostLayerRecord>(lockedLayers.Length);
        var fifoInputs = new List<FifoLayerInput>(lockedLayers.Length);
        foreach (var layer in lockedLayers)
        {
            var guid = ToDeterministicGuid(layer.Id);
            layerMap[guid] = layer;
            fifoInputs.Add(new FifoLayerInput(
                guid,
                layer.ReceivedAtUtc,
                layer.RemainingQuantity,
                layer.RemainingValueBase));
        }

        var consumption = InventoryCostingEngine.ConsumeFifoLayers(
            fifoInputs,
            quantityBaseUom,
            allowNegativeStock: true,
            baseCurrencyScale);

        foreach (var consumed in consumption.Consumptions)
        {
            var layer = layerMap[consumed.LayerId];
            if (consumed.LayerDepleted)
            {
                layer.RemainingQuantity = 0m;
                layer.RemainingValueBase = 0m;
            }
            else
            {
                layer.RemainingQuantity -= consumed.ConsumedQuantity;
                layer.RemainingValueBase = CurrencyRules.RoundMonetary(
                    layer.RemainingValueBase - consumed.ConsumedValueBase,
                    baseCurrencyScale);
            }
        }
    }

    private static StockMovementType GetReversalMovementType(StockMovementType original) =>
        original switch
        {
            StockMovementType.Receipt => StockMovementType.PurchaseReturn,
            StockMovementType.Issue => StockMovementType.SalesReturn,
            StockMovementType.TransferOut => StockMovementType.TransferIn,
            StockMovementType.TransferIn => StockMovementType.TransferOut,
            StockMovementType.AdjustmentIncrease => StockMovementType.AdjustmentDecrease,
            StockMovementType.AdjustmentDecrease => StockMovementType.AdjustmentIncrease,
            StockMovementType.SalesReturn => StockMovementType.Issue,
            StockMovementType.PurchaseReturn => StockMovementType.Receipt,
            _ => StockMovementType.AdjustmentDecrease
        };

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
            throw new InventoryDomainException(
                PeriodLockedErrorCode,
                $"Posting date {postingDate:yyyy-MM-dd} does not belong to an open fiscal year.");
        }

        if (period.Status != (byte)AccountingPeriodStatus.Open)
        {
            throw new InventoryDomainException(
                PeriodLockedErrorCode,
                period.Status == (byte)AccountingPeriodStatus.SoftClosed
                    ? $"Accounting period for {postingDate:yyyy-MM-dd} is soft-closed."
                    : $"Accounting period for {postingDate:yyyy-MM-dd} is locked.");
        }

        return (fiscalYear.Id, period.Id);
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

    private static decimal ComputeAverageUnitCost(decimal quantity, decimal totalValue) =>
        quantity != 0m
            ? decimal.Round(totalValue / quantity, InventoryCostingEngine.AverageUnitCostScale, CurrencyRules.MonetaryRounding)
            : 0m;

    private static Guid ToDeterministicGuid(long id)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
        return new Guid(bytes);
    }

    private static byte[] ComputeRequestHash(string payload) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(payload));

    private static void EnsureIdempotentCommandMatch(CommandExecution existing, byte[] requestHash)
    {
        if (!existing.RequestHash.SequenceEqual(requestHash))
        {
            throw new InventoryDomainException(
                CommandIdReuseMismatchErrorCode,
                $"CommandId '{existing.CommandId}' was already used with different request parameters.");
        }

        if (existing.Status != FinancialCommandStates.Succeeded || !existing.TargetEntityId.HasValue)
        {
            throw new InventoryDomainException(
                CommandInProgressErrorCode,
                $"CommandId '{existing.CommandId}' is currently in progress.");
        }
    }

    private static void EnsureRowVersionMatches(byte[] current, byte[] expected, string entityName)
    {
        if (!current.SequenceEqual(expected))
        {
            throw new InventoryDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified by another user or process.");
        }
    }

    private static async Task EnsureChronologicalMovementDateAsync(
        LedgerFlowDbContext context,
        long companyId,
        long warehouseId,
        long itemId,
        DateOnly movementDate,
        CancellationToken cancellationToken)
    {
        var postedStatus = (int)InventoryDocumentStatus.Posted;
        var latestMovementDate = await context.StockLedgerEntries
            .AsNoTracking()
            .Where(e => e.CompanyId == companyId &&
                        e.WarehouseId == warehouseId &&
                        e.ItemId == itemId &&
                        e.Status == postedStatus)
            .Select(e => (DateOnly?)e.MovementDate)
            .MaxAsync(cancellationToken);

        if (latestMovementDate.HasValue && movementDate < latestMovementDate.Value)
        {
            throw new InventoryDomainException(
                BackdatedMovementNotAllowedErrorCode,
                $"Movement date {movementDate:yyyy-MM-dd} cannot precede the latest posted movement date {latestMovementDate.Value:yyyy-MM-dd} for item {itemId} in warehouse {warehouseId}.");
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
            throw new InventoryDomainException(
                ConcurrencyConflictErrorCode,
                $"{entityName} has been modified concurrently.",
                ex);
        }
    }
}
