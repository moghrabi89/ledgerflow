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
