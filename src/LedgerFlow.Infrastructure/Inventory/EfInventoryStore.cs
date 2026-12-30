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

public sealed partial class EfInventoryStore : IInventoryStore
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
}
