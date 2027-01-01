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

public sealed partial class EfInventoryStore
{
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

        var movementType = (StockMovementType)entry.MovementType;
        if (movementType is StockMovementType.TransferOut or StockMovementType.TransferIn)
        {
            return await ReverseTransferPairAsync(
                context,
                transaction,
                commandExecution,
                companyId,
                entry,
                movementType,
                fiscalYearId,
                periodId,
                reversalDate,
                reason,
                baseCurrencyScale,
                userId,
                occurredAtUtc,
                occurredUtc,
                clientMachine,
                cancellationToken);
        }

        var balance = await LockOrCreateStockBalanceAsync(
            context,
            companyId,
            entry.WarehouseId,
            entry.ItemId,
            occurredAtUtc,
            cancellationToken);

        var isInbound = movementType is StockMovementType.Receipt
            or StockMovementType.AdjustmentIncrease
            or StockMovementType.SalesReturn;

        var costVariance = 0m;
        if (isInbound)
        {
            if (balance.QuantityOnHand < entry.QuantityBaseUom)
            {
                throw new InventoryDomainException(
                    InventoryService.ReversalInsufficientOnHandErrorCode,
                    $"Cannot reverse inbound movement '{entry.DocumentNumber}' of {entry.QuantityBaseUom} units when only {balance.QuantityOnHand} units are on hand.");
            }

            var previousBalanceTotalCost = balance.TotalCostValue;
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

            var actualSubledgerValueRemoved = CurrencyRules.RoundMonetary(
                previousBalanceTotalCost - balance.TotalCostValue,
                baseCurrencyScale);
            costVariance = CurrencyRules.RoundMonetary(
                entry.TotalCostBase - actualSubledgerValueRemoved,
                baseCurrencyScale);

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

        if (costVariance != 0m)
        {
            await PostReversalCostVarianceJournalAsync(
                context,
                companyId,
                fiscalYearId,
                periodId,
                entry.WarehouseId,
                entry.ItemId,
                reversalDate,
                costVariance,
                entry.DocumentNumber,
                reason,
                userId,
                occurredUtc,
                cancellationToken);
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

    private async Task<StockLedgerEntryRecord> ReverseTransferPairAsync(
        LedgerFlowDbContext context,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction,
        CommandExecution commandExecution,
        long companyId,
        StockLedgerEntryRecord entry,
        StockMovementType movementType,
        long fiscalYearId,
        long periodId,
        DateOnly reversalDate,
        string reason,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        DateTime occurredUtc,
        string? clientMachine,
        CancellationToken cancellationToken)
    {
        var counterpart = await FindPairedTransferCounterpartAsync(
            context,
            companyId,
            entry,
            movementType,
            cancellationToken);

        var (transferOut, transferIn) = movementType == StockMovementType.TransferOut
            ? (entry, counterpart)
            : (counterpart, entry);

        // Lock both StockBalance rows in deterministic ascending (ItemId, WarehouseId) order to avoid deadlocks.
        StockBalanceRecord sourceBalance;
        StockBalanceRecord destinationBalance;
        if (transferOut.WarehouseId == transferIn.WarehouseId)
        {
            sourceBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                transferOut.WarehouseId,
                transferOut.ItemId,
                occurredAtUtc,
                cancellationToken);
            destinationBalance = sourceBalance;
        }
        else if (transferOut.WarehouseId < transferIn.WarehouseId)
        {
            sourceBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                transferOut.WarehouseId,
                transferOut.ItemId,
                occurredAtUtc,
                cancellationToken);
            destinationBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                transferIn.WarehouseId,
                transferIn.ItemId,
                occurredAtUtc,
                cancellationToken);
        }
        else
        {
            destinationBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                transferIn.WarehouseId,
                transferIn.ItemId,
                occurredAtUtc,
                cancellationToken);
            sourceBalance = await LockOrCreateStockBalanceAsync(
                context,
                companyId,
                transferOut.WarehouseId,
                transferOut.ItemId,
                occurredAtUtc,
                cancellationToken);
        }

        if (destinationBalance.QuantityOnHand < transferIn.QuantityBaseUom)
        {
            throw new InventoryDomainException(
                InventoryService.ReversalInsufficientOnHandErrorCode,
                $"Cannot reverse transfer '{transferIn.DocumentNumber}' of {transferIn.QuantityBaseUom} units when destination warehouse only has {destinationBalance.QuantityOnHand} units on hand.");
        }

        // Reverse destination leg (TransferIn -> subtract qty/value from destination warehouse).
        var destPreviousTotalCost = destinationBalance.TotalCostValue;
        var destNewQty = destinationBalance.QuantityOnHand - transferIn.QuantityBaseUom;
        if (destNewQty == 0m)
        {
            destinationBalance.QuantityOnHand = 0m;
            destinationBalance.TotalCostValue = 0m;
            destinationBalance.AverageUnitCost = 0m;
        }
        else
        {
            var destNewVal = CurrencyRules.RoundMonetary(
                Math.Max(0m, destinationBalance.TotalCostValue - transferIn.TotalCostBase),
                baseCurrencyScale);
            destinationBalance.QuantityOnHand = destNewQty;
            destinationBalance.TotalCostValue = destNewVal;
            destinationBalance.AverageUnitCost = ComputeAverageUnitCost(destNewQty, destNewVal);
        }

        var actualDestValueRemoved = CurrencyRules.RoundMonetary(
            destPreviousTotalCost - destinationBalance.TotalCostValue,
            baseCurrencyScale);
        var transferCostVariance = CurrencyRules.RoundMonetary(
            transferIn.TotalCostBase - actualDestValueRemoved,
            baseCurrencyScale);

        var destLayer = await context.StockCostLayers
            .SingleOrDefaultAsync(
                l => l.CompanyId == companyId && l.ReceiptLedgerEntryId == transferIn.Id,
                cancellationToken);
        if (destLayer is not null)
        {
            var qtyToReduce = Math.Min(destLayer.RemainingQuantity, transferIn.QuantityBaseUom);
            destLayer.RemainingQuantity -= qtyToReduce;
            destLayer.RemainingValueBase = destLayer.RemainingQuantity == 0m
                ? 0m
                : CurrencyRules.RoundMonetary(
                    Math.Max(0m, destLayer.RemainingValueBase - transferIn.TotalCostBase),
                    baseCurrencyScale);
        }

        destinationBalance.LastMovementAtUtc = occurredAtUtc;
        destinationBalance.UpdatedAtUtc = occurredAtUtc;

        // Reverse source leg (TransferOut -> restore qty/value to source warehouse).
        var srcNewQty = sourceBalance.QuantityOnHand + transferOut.QuantityBaseUom;
        var srcNewVal = CurrencyRules.RoundMonetary(
            sourceBalance.TotalCostValue + transferOut.TotalCostBase,
            baseCurrencyScale);
        sourceBalance.QuantityOnHand = srcNewQty;
        sourceBalance.TotalCostValue = srcNewVal;
        sourceBalance.AverageUnitCost = ComputeAverageUnitCost(srcNewQty, srcNewVal);
        sourceBalance.LastMovementAtUtc = occurredAtUtc;
        sourceBalance.UpdatedAtUtc = occurredAtUtc;

        context.StockCostLayers.Add(new StockCostLayerRecord
        {
            CompanyId = companyId,
            WarehouseId = transferOut.WarehouseId,
            ItemId = transferOut.ItemId,
            ReceiptLedgerEntryId = transferOut.Id,
            BatchOrSerialNumber = transferOut.BatchOrSerialNumber,
            ReceivedAtUtc = occurredAtUtc,
            OriginalQuantity = transferOut.QuantityBaseUom,
            RemainingQuantity = transferOut.QuantityBaseUom,
            UnitCostBase = transferOut.UnitCostBase,
            RemainingValueBase = transferOut.TotalCostBase
        });

        // Reverse the single paired JournalEntry once.
        long? reversalJournalEntryId = null;
        var pairedJournalEntryId = transferOut.JournalEntryId ?? transferIn.JournalEntryId;
        if (pairedJournalEntryId.HasValue)
        {
            var reversalResult = await FinancialReversalPersistence.CreateAsync(
                context,
                companyId,
                pairedJournalEntryId.Value,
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
                    ?? new FinancialReversalPersistenceIssue("INV_REVERSAL_FAILED", "Failed to reverse inventory transfer journal entry.");
                throw new InventoryDomainException(issue.Code, issue.Message);
            }

            reversalJournalEntryId = reversalResult.Write?.ReversalJournal.Id;
        }

        if (transferCostVariance != 0m)
        {
            await PostReversalCostVarianceJournalAsync(
                context,
                companyId,
                fiscalYearId,
                periodId,
                transferIn.WarehouseId,
                transferIn.ItemId,
                reversalDate,
                transferCostVariance,
                transferIn.DocumentNumber,
                reason,
                userId,
                occurredUtc,
                cancellationToken);
        }

        // Only update Status from Posted -> Reversed so TR_StockLedgerEntry_ImmutablePosted allows the transition.
        transferOut.Status = (int)InventoryDocumentStatus.Reversed;
        transferIn.Status = (int)InventoryDocumentStatus.Reversed;

        var compensatingOut = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = $"{transferOut.DocumentNumber}-REV",
            MovementType = (int)GetReversalMovementType(StockMovementType.TransferOut),
            WarehouseId = transferOut.WarehouseId,
            ItemId = transferOut.ItemId,
            MovementDate = reversalDate,
            QuantityBaseUom = transferOut.QuantityBaseUom,
            EnteredQuantity = transferOut.EnteredQuantity,
            EnteredUomCode = transferOut.EnteredUomCode,
            UnitCostBase = transferOut.UnitCostBase,
            TotalCostBase = transferOut.TotalCostBase,
            CurrencyCode = transferOut.CurrencyCode,
            ExchangeRate = transferOut.ExchangeRate,
            LandedCostBase = transferOut.LandedCostBase,
            BatchOrSerialNumber = transferOut.BatchOrSerialNumber,
            JournalEntryId = reversalJournalEntryId,
            ReversalOfEntryId = transferOut.Id,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = $"Reversal of {transferOut.DocumentNumber}: {reason}",
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };

        var compensatingIn = new StockLedgerEntryRecord
        {
            CompanyId = companyId,
            DocumentNumber = $"{transferIn.DocumentNumber}-REV",
            MovementType = (int)GetReversalMovementType(StockMovementType.TransferIn),
            WarehouseId = transferIn.WarehouseId,
            ItemId = transferIn.ItemId,
            MovementDate = reversalDate,
            QuantityBaseUom = transferIn.QuantityBaseUom,
            EnteredQuantity = transferIn.EnteredQuantity,
            EnteredUomCode = transferIn.EnteredUomCode,
            UnitCostBase = transferIn.UnitCostBase,
            TotalCostBase = transferIn.TotalCostBase,
            CurrencyCode = transferIn.CurrencyCode,
            ExchangeRate = transferIn.ExchangeRate,
            LandedCostBase = transferIn.LandedCostBase,
            BatchOrSerialNumber = transferIn.BatchOrSerialNumber,
            JournalEntryId = reversalJournalEntryId,
            ReversalOfEntryId = transferIn.Id,
            Status = (int)InventoryDocumentStatus.Posted,
            Description = $"Reversal of {transferIn.DocumentNumber}: {reason}",
            CreatedAtUtc = occurredAtUtc,
            CreatedByUserId = userId
        };

        context.StockLedgerEntries.AddRange(compensatingOut, compensatingIn);

        commandExecution.Status = FinancialCommandStates.Succeeded;
        commandExecution.CompletedAtUtc = occurredUtc;

        var correlationId = Guid.NewGuid();
        context.AuditEvents.AddRange(
            new AuditEvent
            {
                CompanyId = companyId,
                UserId = userId,
                EventType = "INVENTORY_MOVEMENT_REVERSED",
                EntityType = TargetTypeStockLedgerEntry,
                EntityId = entry.Id,
                DocumentNo = entry.DocumentNumber,
                OccurredAtUtc = occurredUtc,
                ClientMachine = clientMachine,
                CorrelationId = correlationId,
                Reason = reason
            },
            new AuditEvent
            {
                CompanyId = companyId,
                UserId = userId,
                EventType = "INVENTORY_MOVEMENT_REVERSED",
                EntityType = TargetTypeStockLedgerEntry,
                EntityId = counterpart.Id,
                DocumentNo = counterpart.DocumentNumber,
                OccurredAtUtc = occurredUtc,
                ClientMachine = clientMachine,
                CorrelationId = correlationId,
                Reason = reason
            });

        await SaveWithConcurrencyGuardAsync(context, TargetTypeStockLedgerEntry, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return entry;
    }

    private static async Task<StockLedgerEntryRecord> FindPairedTransferCounterpartAsync(
        LedgerFlowDbContext context,
        long companyId,
        StockLedgerEntryRecord entry,
        StockMovementType movementType,
        CancellationToken cancellationToken)
    {
        if (entry.ReversalOfEntryId.HasValue)
        {
            throw new InventoryDomainException(
                EntryNotPostedErrorCode,
                $"Reversal transfer entry '{entry.DocumentNumber}' cannot be reversed.");
        }

        var counterpartMovementType = movementType == StockMovementType.TransferOut
            ? (int)StockMovementType.TransferIn
            : (int)StockMovementType.TransferOut;
        var postedStatus = (int)InventoryDocumentStatus.Posted;

        StockLedgerEntryRecord? counterpart = null;
        if (entry.JournalEntryId.HasValue)
        {
            counterpart = await context.StockLedgerEntries
                .SingleOrDefaultAsync(
                    e => e.CompanyId == companyId &&
                         e.JournalEntryId == entry.JournalEntryId &&
                         e.ItemId == entry.ItemId &&
                         e.MovementType == counterpartMovementType &&
                         e.Id != entry.Id &&
                         e.ReversalOfEntryId == null &&
                         e.Status == postedStatus,
                    cancellationToken);
        }

        if (counterpart is null)
        {
            string? counterpartDocNo = null;
            if (movementType == StockMovementType.TransferOut &&
                entry.DocumentNumber.EndsWith("-OUT", StringComparison.Ordinal))
            {
                counterpartDocNo = $"{entry.DocumentNumber[..^4]}-IN";
            }
            else if (movementType == StockMovementType.TransferIn &&
                     entry.DocumentNumber.EndsWith("-IN", StringComparison.Ordinal))
            {
                counterpartDocNo = $"{entry.DocumentNumber[..^3]}-OUT";
            }

            if (counterpartDocNo is not null)
            {
                counterpart = await context.StockLedgerEntries
                    .SingleOrDefaultAsync(
                        e => e.CompanyId == companyId &&
                             e.DocumentNumber == counterpartDocNo &&
                             e.ItemId == entry.ItemId &&
                             e.MovementType == counterpartMovementType &&
                             e.Id != entry.Id &&
                             e.ReversalOfEntryId == null &&
                             e.Status == postedStatus,
                        cancellationToken);
            }
        }

        if (counterpart is null)
        {
            throw new InventoryDomainException(
                EntryNotPostedErrorCode,
                $"Paired transfer leg for '{entry.DocumentNumber}' was not found in Posted status.");
        }

        return counterpart;
    }

    private static async Task<long> PostReversalCostVarianceJournalAsync(
        LedgerFlowDbContext context,
        long companyId,
        long fiscalYearId,
        long periodId,
        long warehouseId,
        long itemId,
        DateOnly reversalDate,
        decimal costVariance,
        string sourceDocumentNumber,
        string reason,
        long userId,
        DateTime occurredUtc,
        CancellationToken cancellationToken)
    {
        var item = await context.InventoryItems
            .AsNoTracking()
            .SingleOrDefaultAsync(
                i => i.CompanyId == companyId && i.Id == itemId,
                cancellationToken);
        var varianceAccountId = item?.AdjustmentVarianceAccountId ?? item?.CogsAccountId;
        if (item is null || !item.InventoryAssetAccountId.HasValue || !varianceAccountId.HasValue)
        {
            throw new InventoryDomainException(
                InventoryService.GlAccountNotFoundErrorCode,
                $"Inventory asset and variance/COGS accounts are required to post reversal cost variance for '{sourceDocumentNumber}'.");
        }

        var warehouse = await context.Warehouses
            .AsNoTracking()
            .SingleOrDefaultAsync(
                w => w.CompanyId == companyId && w.Id == warehouseId,
                cancellationToken);

        var varianceDocNo = await FinancialPostingPersistence.AllocateDocumentNumberAsync(
            context,
            companyId,
            fiscalYearId,
            FinancialDocumentType.InventoryAdjustment,
            "ADJ",
            cancellationToken);

        var absVariance = Math.Abs(costVariance);
        var inventoryAssetAccountId = item.InventoryAssetAccountId.Value;
        var debitAccountId = costVariance > 0m ? inventoryAssetAccountId : varianceAccountId.Value;
        var creditAccountId = costVariance > 0m ? varianceAccountId.Value : inventoryAssetAccountId;

        var description = $"Inventory reversal cost variance for {sourceDocumentNumber}: {reason}";
        if (description.Length > 250)
        {
            description = description[..250];
        }

        var journal = new JournalEntry
        {
            CompanyId = companyId,
            JournalNo = varianceDocNo,
            JournalType = (byte)JournalType.InventoryAdjustment,
            DocumentDate = reversalDate,
            PostingDate = reversalDate,
            FiscalYearId = fiscalYearId,
            AccountingPeriodId = periodId,
            ReferenceNo = sourceDocumentNumber,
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
                AccountId = debitAccountId,
                BranchId = warehouse?.BranchId,
                CostCenterId = warehouse?.CostCenterId,
                Debit = absVariance,
                Credit = 0m,
                Description = description,
                ReferenceNo = sourceDocumentNumber,
                CreatedAtUtc = occurredUtc
            },
            new JournalEntryLine
            {
                CompanyId = companyId,
                JournalEntryId = journal.Id,
                LineNo = 2,
                AccountId = creditAccountId,
                BranchId = warehouse?.BranchId,
                CostCenterId = warehouse?.CostCenterId,
                Debit = 0m,
                Credit = absVariance,
                Description = description,
                ReferenceNo = sourceDocumentNumber,
                CreatedAtUtc = occurredUtc
            });
        await context.SaveChangesAsync(cancellationToken);

        journal.Status = (byte)JournalStatus.Posted;
        journal.TotalDebit = absVariance;
        journal.TotalCredit = absVariance;
        journal.PostedByUserId = userId;
        journal.PostedAtUtc = occurredUtc;
        await context.SaveChangesAsync(cancellationToken);

        return journal.Id;
    }
}
