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
}
