using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Application.Inventory;

public sealed class InventoryService(
    IInventoryStore store,
    TimeProvider? timeProvider = null,
    WorkflowApprovalGate? workflowApprovalGate = null) : IInventoryService
{
    public const string PermissionDeniedErrorCode = "INV_PERMISSION_DENIED";
    public const string WorkflowApprovalRequiredErrorCode = "INV_WORKFLOW_APPROVAL_REQUIRED";
    public const string AdjustmentWorkflowPolicyKey = "inventory-adjustment";
    public const string AdjustmentWorkflowSubjectType = "InventoryItem";
    public const string CompanyNotFoundErrorCode = "INV_COMPANY_NOT_FOUND";
    public const string ItemNotFoundErrorCode = "INV_ITEM_NOT_FOUND";
    public const string ItemInactiveErrorCode = "INV_ITEM_INACTIVE";
    public const string ItemNotStockableErrorCode = "INV_ITEM_NOT_STOCKABLE";
    public const string WarehouseNotFoundErrorCode = "INV_WAREHOUSE_NOT_FOUND";
    public const string WarehouseInactiveErrorCode = "INV_WAREHOUSE_INACTIVE";
    public const string GlAccountNotFoundErrorCode = "INV_GL_ACCOUNT_NOT_FOUND";
    public const string GlAccountInvalidErrorCode = "INV_GL_ACCOUNT_INVALID";
    public const string CurrencyNotFoundErrorCode = "INV_CURRENCY_NOT_FOUND";
    public const string UomConversionNotFoundErrorCode = "INV_UOM_CONVERSION_NOT_FOUND";
    public const string LedgerEntryNotFoundErrorCode = "INV_LEDGER_ENTRY_NOT_FOUND";
    public const string InvalidCommandErrorCode = "INV_INVALID_COMMAND";
    public const string InvalidRowVersionErrorCode = "INV_INVALID_ROW_VERSION";
    public const string SameWarehouseTransferErrorCode = "INV_SAME_WAREHOUSE_TRANSFER";
    public const string InvalidReturnKindErrorCode = "INV_INVALID_RETURN_KIND";
    public const string ReversalInsufficientOnHandErrorCode = "INV_REVERSAL_INSUFFICIENT_ON_HAND";
    public const string BaseCurrencyRateMustBeOneErrorCode = "INVENTORY_BASE_CURRENCY_RATE_MUST_BE_ONE";
    public const string ExchangeRateMismatchErrorCode = "INVENTORY_EXCHANGE_RATE_MISMATCH";
    public const string ControlAccountNotAllowedErrorCode = "INVENTORY_CONTROL_ACCOUNT_NOT_ALLOWED";

    private const int DefaultSlowMovingDays = 90;
    private const int DefaultNonMovingDays = 180;

    private readonly IInventoryStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;

    public static WorkflowPayloadBinding BuildAdjustmentWorkflowBinding(
        long warehouseId,
        long itemId,
        DateOnly adjustmentDate,
        decimal quantityDelta)
    {
        var canonicalJson = JsonSerializer.Serialize(new[]
        {
            "adjustment",
            warehouseId.ToString(CultureInfo.InvariantCulture),
            itemId.ToString(CultureInfo.InvariantCulture),
            adjustmentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            quantityDelta.ToString(CultureInfo.InvariantCulture)
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return new WorkflowPayloadBinding(1L, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public static WorkflowPayloadBinding BuildPhysicalCountWorkflowBinding(
        long warehouseId,
        long itemId,
        DateOnly countDate,
        decimal countedQuantity)
    {
        var canonicalJson = JsonSerializer.Serialize(new[]
        {
            "physical-count",
            warehouseId.ToString(CultureInfo.InvariantCulture),
            itemId.ToString(CultureInfo.InvariantCulture),
            countDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            countedQuantity.ToString(CultureInfo.InvariantCulture)
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(canonicalJson));
        return new WorkflowPayloadBinding(1L, Convert.ToHexString(hash).ToLowerInvariant());
    }

    public async Task<InventoryItemView> CreateItemAsync(
        InventoryActor actor,
        CreateInventoryItemCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryManage);

        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var assetAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.InventoryAssetAccountId,
            "Inventory asset",
            cancellationToken);
        var cogsAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.CogsAccountId,
            "COGS",
            cancellationToken);
        var varianceAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.VarianceAccountId,
            "Adjustment/variance",
            cancellationToken);
        var grniAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.GrniAccountId,
            "GRNI",
            cancellationToken);

        var setup = new InventoryItemSetup(
            command.Sku,
            command.Name,
            command.BaseUomCode,
            command.IsStockable,
            command.TrackingMode,
            assetAccount,
            cogsAccount,
            varianceAccount,
            grniAccount);
        InventoryMasterRules.EnsureValidItemSetup(setup);
        InventoryMasterRules.EnsureValidReorderRule(
            new ReorderRule(command.ReorderPoint, command.ReorderQuantity));

        if (command.SlowMovingDays <= 0 || command.NonMovingDays < command.SlowMovingDays)
        {
            throw new InventoryDomainException(
                InventoryMasterRules.InvalidSlowMovingInputErrorCode,
                "Slow-moving threshold days must be positive and non-moving threshold days must be greater than or equal to slow-moving days.");
        }

        var now = _timeProvider.GetUtcNow();
        var record = new InventoryItemRecord
        {
            CompanyId = actor.CompanyId,
            Sku = command.Sku.Trim(),
            Name = command.Name.Trim(),
            Description = NormalizeOptional(command.CategoryCode),
            BaseUomCode = command.BaseUomCode.Trim().ToUpperInvariant(),
            IsStockable = command.IsStockable,
            TrackingMode = (int)command.TrackingMode,
            InventoryAssetAccountId = command.InventoryAssetAccountId,
            CogsAccountId = command.CogsAccountId,
            AdjustmentVarianceAccountId = command.VarianceAccountId,
            GrniAccountId = command.GrniAccountId,
            ReorderPoint = command.ReorderPoint,
            ReorderQuantity = command.ReorderQuantity,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.CreateItemAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapItemView(created, command.SlowMovingDays, command.NonMovingDays);
    }

    public async Task<IReadOnlyList<InventoryItemView>> ListItemsAsync(
        InventoryActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.InventoryView);

        var items = await _store.ListItemsAsync(actor.CompanyId, cancellationToken);
        return items
            .Select(item => MapItemView(item, DefaultSlowMovingDays, DefaultNonMovingDays))
            .ToArray();
    }

    public async Task<UomConversionView> AddUomConversionAsync(
        InventoryActor actor,
        AddUomConversionCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryManage);

        var item = await RequireItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        var normalizedUom = command.UomCode?.Trim().ToUpperInvariant() ?? string.Empty;

        InventoryMasterRules.EnsureValidUomConversion(
            new UomConversionRule(normalizedUom, item.BaseUomCode, command.ConversionFactor));

        var now = _timeProvider.GetUtcNow();
        var record = new InventoryUomConversionRecord
        {
            CompanyId = actor.CompanyId,
            ItemId = item.Id,
            UomCode = normalizedUom,
            ConversionFactor = command.ConversionFactor,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.AddUomConversionAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapUomConversionView(created);
    }

    public async Task<WarehouseView> CreateWarehouseAsync(
        InventoryActor actor,
        CreateWarehouseCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryManage);

        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var setup = new WarehouseSetup(
            command.Code,
            command.Name,
            command.BranchId.HasValue ? ToDeterministicGuid(command.BranchId.Value) : null,
            command.CostCenterId.HasValue ? ToDeterministicGuid(command.CostCenterId.Value) : null);
        InventoryMasterRules.EnsureValidWarehouseSetup(setup);

        var now = _timeProvider.GetUtcNow();
        var record = new WarehouseRecord
        {
            CompanyId = actor.CompanyId,
            Code = command.Code.Trim(),
            Name = command.Name.Trim(),
            BranchId = command.BranchId,
            CostCenterId = command.CostCenterId,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.CreateWarehouseAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapWarehouseView(created);
    }

    public async Task<IReadOnlyList<WarehouseView>> ListWarehousesAsync(
        InventoryActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.InventoryView);

        var warehouses = await _store.ListWarehousesAsync(actor.CompanyId, cancellationToken);
        return warehouses.Select(MapWarehouseView).ToArray();
    }

    public async Task<ValuationPolicyView> SetValuationPolicyAsync(
        InventoryActor actor,
        SetValuationPolicyCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryManage);

        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var proposed = new ValuationPolicyDefinition(
            command.EffectiveFromDate,
            command.ValuationMethod,
            command.AllowNegativeStock);
        var lastMovementDate = await _store.GetLastPostedMovementDateAsync(
            actor.CompanyId,
            cancellationToken);
        ValuationPolicyRules.EnsureNonRetroactivePolicyChange(proposed, lastMovementDate);

        var now = _timeProvider.GetUtcNow();
        var record = new InventoryValuationPolicyRecord
        {
            CompanyId = actor.CompanyId,
            EffectiveFromDate = command.EffectiveFromDate,
            ValuationMethod = (int)command.ValuationMethod,
            AllowNegativeStock = command.AllowNegativeStock,
            CreatedByUserId = actor.UserId,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.SetValuationPolicyAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapValuationPolicyView(created, NormalizeOptional(command.Notes));
    }

    public async Task<ValuationPolicyView?> GetActiveValuationPolicyAsync(
        InventoryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.InventoryView);

        if (asOfDate == default)
        {
            throw new InventoryDomainException(
                ValuationPolicyRules.InvalidPolicyErrorCode,
                "As-of date is required to resolve the active valuation policy.");
        }

        var policies = await _store.ListValuationPoliciesAsync(actor.CompanyId, cancellationToken);
        var active = policies
            .Where(p => p.EffectiveFromDate <= asOfDate)
            .OrderByDescending(p => p.EffectiveFromDate)
            .FirstOrDefault();

        return active is null ? null : MapValuationPolicyView(active, notes: null);
    }

    public async Task<StockLedgerEntryView> PostReceiptAsync(
        InventoryActor actor,
        PostStockReceiptCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryTransact);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredDescription(command.Description);

        if (command.MovementDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Movement date is required.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var warehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.WarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        await RequirePostingGlAccountAsync(actor.CompanyId, command.OffsetAccountId, "Offset", cancellationToken);

        var normalizedCurrency = NormalizeCurrencyCode(command.CurrencyCode);
        await ResolveCurrencyAsync(actor.CompanyId, normalizedCurrency, company, cancellationToken);

        if (string.Equals(normalizedCurrency, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            if (command.ExchangeRate != 1m)
            {
                throw new InventoryDomainException(
                    BaseCurrencyRateMustBeOneErrorCode,
                    "Exchange rate must be 1 for base-currency inventory receipts.");
            }
        }
        else
        {
            var activeRate = await _store.GetActiveExchangeRateAsync(
                actor.CompanyId,
                normalizedCurrency,
                company.BaseCurrencyCode,
                command.MovementDate,
                cancellationToken);
            if (activeRate.HasValue && command.ExchangeRate != activeRate.Value)
            {
                throw new InventoryDomainException(
                    ExchangeRateMismatchErrorCode,
                    $"Exchange rate {command.ExchangeRate} for {normalizedCurrency}/{company.BaseCurrencyCode} does not match the active registered rate {activeRate.Value} on or before {command.MovementDate:yyyy-MM-dd}.");
            }
        }

        var (qtyBaseUom, enteredUom) = await ConvertEnteredQuantityToBaseAsync(
            actor.CompanyId,
            item,
            command.Quantity,
            command.UomCode,
            cancellationToken);

        // Pre-validate costing inputs via domain engine before entering serializable persistence.
        InventoryCostingEngine.ApplyReceipt(
            currentQty: 0m,
            currentTotalValue: 0m,
            qtyBaseUom,
            command.UnitCost,
            command.ExchangeRate,
            command.LandedCostBase,
            company.BaseCurrencyScale);

        var entry = await _store.PostReceiptAsync(
            actor.CompanyId,
            command.CommandId,
            warehouse,
            item,
            command.MovementDate,
            qtyBaseUom,
            command.Quantity,
            enteredUom,
            command.UnitCost,
            normalizedCurrency,
            command.ExchangeRate,
            command.LandedCostBase,
            command.OffsetAccountId,
            NormalizeOptional(command.BatchOrSerialNumber),
            command.ExpiryDate,
            command.GoodsReceiptLineId,
            command.SupplierDocumentLineId,
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            command.Description.Trim(),
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapLedgerEntryView(entry);
    }

    public async Task<StockLedgerEntryView> PostIssueAsync(
        InventoryActor actor,
        PostStockIssueCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryTransact);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredDescription(command.Description);

        if (command.MovementDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Movement date is required.");
        }

        if (command.Quantity <= 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Issue quantity must be greater than zero.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var warehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.WarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        var effectivePolicy = await ResolveEffectivePolicyAsync(actor.CompanyId, command.MovementDate, cancellationToken);

        var (qtyBaseUom, enteredUom) = await ConvertEnteredQuantityToBaseAsync(
            actor.CompanyId,
            item,
            command.Quantity,
            command.UomCode,
            cancellationToken);

        var entry = await _store.PostIssueAsync(
            actor.CompanyId,
            command.CommandId,
            warehouse,
            item,
            effectivePolicy,
            command.MovementDate,
            qtyBaseUom,
            command.Quantity,
            enteredUom,
            command.CustomerDocumentLineId,
            NormalizeOptional(command.BatchOrSerialNumber),
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            command.Description.Trim(),
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapLedgerEntryView(entry);
    }

    public async Task<StockTransferView> PostTransferAsync(
        InventoryActor actor,
        PostStockTransferCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryTransact);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredDescription(command.Description);

        if (command.TransferDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Transfer date is required.");
        }

        if (command.SourceWarehouseId == command.DestinationWarehouseId)
        {
            throw new InventoryDomainException(
                SameWarehouseTransferErrorCode,
                "Source and destination warehouses must be distinct for a stock transfer.");
        }

        if (command.Quantity <= 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Transfer quantity must be greater than zero.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var sourceWarehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.SourceWarehouseId, cancellationToken);
        var destinationWarehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.DestinationWarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        var effectivePolicy = await ResolveEffectivePolicyAsync(actor.CompanyId, command.TransferDate, cancellationToken);

        var (qtyBaseUom, enteredUom) = await ConvertEnteredQuantityToBaseAsync(
            actor.CompanyId,
            item,
            command.Quantity,
            command.UomCode,
            cancellationToken);

        var (transferOut, transferIn) = await _store.PostTransferAsync(
            actor.CompanyId,
            command.CommandId,
            sourceWarehouse,
            destinationWarehouse,
            item,
            effectivePolicy,
            command.TransferDate,
            qtyBaseUom,
            command.Quantity,
            enteredUom,
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            command.Description.Trim(),
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return new StockTransferView(
            MapLedgerEntryView(transferOut),
            MapLedgerEntryView(transferIn));
    }

    public async Task<StockLedgerEntryView> PostAdjustmentAsync(
        InventoryActor actor,
        PostStockAdjustmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryAdjust);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredDescription(command.Description);

        if (command.AdjustmentDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Adjustment date is required.");
        }

        if (command.QuantityDelta == 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Adjustment quantity delta must be non-zero.");
        }

        if (command.UnitCostBaseIfIncrease.HasValue && command.UnitCostBaseIfIncrease.Value < 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Adjustment increase unit cost must be non-negative.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var warehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.WarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        var effectivePolicy = await ResolveEffectivePolicyAsync(actor.CompanyId, command.AdjustmentDate, cancellationToken);

        var absEntered = Math.Abs(command.QuantityDelta);
        var (absBaseUom, enteredUom) = await ConvertEnteredQuantityToBaseAsync(
            actor.CompanyId,
            item,
            absEntered,
            command.UomCode,
            cancellationToken);
        var signedBaseUom = command.QuantityDelta > 0m ? absBaseUom : -absBaseUom;
        var occurredAtUtc = _timeProvider.GetUtcNow();

        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            AdjustmentWorkflowPolicyKey,
            AdjustmentWorkflowSubjectType,
            item.Id,
            BuildAdjustmentWorkflowBinding(warehouse.Id, item.Id, command.AdjustmentDate, command.QuantityDelta),
            occurredAtUtc,
            cancellationToken);

        var entry = await _store.PostAdjustmentAsync(
            actor.CompanyId,
            command.CommandId,
            warehouse,
            item,
            effectivePolicy,
            command.AdjustmentDate,
            signedBaseUom,
            command.QuantityDelta,
            enteredUom,
            command.UnitCostBaseIfIncrease,
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            command.Description.Trim(),
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);

        return MapLedgerEntryView(entry);
    }

    public async Task<StockLedgerEntryView> PostPartialReturnAsync(
        InventoryActor actor,
        PostPartialReturnCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryTransact);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredDescription(command.Description);

        if (command.ReturnKind is not (StockMovementType.SalesReturn or StockMovementType.PurchaseReturn))
        {
            throw new InventoryDomainException(
                InvalidReturnKindErrorCode,
                "Partial return kind must be either SalesReturn or PurchaseReturn.");
        }

        if (command.ReturnDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Return date is required.");
        }

        if (command.Quantity <= 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Return quantity must be greater than zero.");
        }

        if (command.OriginalUnitCostBase < 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Original unit cost must be non-negative.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var warehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.WarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        await RequirePostingGlAccountAsync(actor.CompanyId, command.OffsetAccountId, "Offset", cancellationToken);
        var effectivePolicy = await ResolveEffectivePolicyAsync(actor.CompanyId, command.ReturnDate, cancellationToken);

        var (qtyBaseUom, enteredUom) = await ConvertEnteredQuantityToBaseAsync(
            actor.CompanyId,
            item,
            command.Quantity,
            command.UomCode,
            cancellationToken);

        var entry = await _store.PostPartialReturnAsync(
            actor.CompanyId,
            command.CommandId,
            command.ReturnKind,
            warehouse,
            item,
            effectivePolicy,
            command.ReturnDate,
            qtyBaseUom,
            command.Quantity,
            enteredUom,
            command.OriginalUnitCostBase,
            command.OffsetAccountId,
            command.ReferenceDocumentLineId,
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            command.Description.Trim(),
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapLedgerEntryView(entry);
    }

    public async Task<PhysicalCountView> RecordPhysicalCountAsync(
        InventoryActor actor,
        RecordPhysicalCountCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryAdjust);
        EnsureValidCommandId(command.CommandId);

        if (command.CountDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Physical count date is required.");
        }

        if (command.CountedQuantity < 0m)
        {
            throw new InventoryDomainException(
                InventoryCostingEngine.InvalidCostingInputErrorCode,
                "Counted quantity must be non-negative.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var warehouse = await RequireActiveWarehouseAsync(actor.CompanyId, command.WarehouseId, cancellationToken);
        var item = await RequireActiveStockableItemAsync(actor.CompanyId, command.ItemId, cancellationToken);
        var effectivePolicy = await ResolveEffectivePolicyAsync(actor.CompanyId, command.CountDate, cancellationToken);
        var occurredAtUtc = _timeProvider.GetUtcNow();

        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            AdjustmentWorkflowPolicyKey,
            AdjustmentWorkflowSubjectType,
            item.Id,
            BuildPhysicalCountWorkflowBinding(warehouse.Id, item.Id, command.CountDate, command.CountedQuantity),
            occurredAtUtc,
            cancellationToken);

        var countRecord = await _store.RecordPhysicalCountAsync(
            actor.CompanyId,
            command.CommandId,
            warehouse,
            item,
            effectivePolicy,
            command.CountDate,
            command.CountedQuantity,
            company.BaseCurrencyCode,
            company.BaseCurrencyScale,
            NormalizeOptional(command.Notes),
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);

        return MapPhysicalCountView(countRecord);
    }

    public async Task<StockLedgerEntryView> ReverseMovementAsync(
        InventoryActor actor,
        ReverseStockMovementCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.InventoryTransact);
        EnsureValidCommandId(command.CommandId);

        if (command.ReversalDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Reversal date is required.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Reversal reason is required.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var existingEntry = await _store.GetLedgerEntryByIdAsync(
            actor.CompanyId,
            command.EntryId,
            cancellationToken);
        if (existingEntry is null)
        {
            throw new InventoryDomainException(
                LedgerEntryNotFoundErrorCode,
                $"Stock ledger entry {command.EntryId} was not found.");
        }

        var movementType = (StockMovementType)existingEntry.MovementType;
        if (IsInboundMovement(movementType))
        {
            var balance = await _store.GetStockBalanceAsync(
                actor.CompanyId,
                existingEntry.WarehouseId,
                existingEntry.ItemId,
                cancellationToken);
            var onHand = balance?.QuantityOnHand ?? 0m;
            if (onHand < existingEntry.QuantityBaseUom)
            {
                throw new InventoryDomainException(
                    ReversalInsufficientOnHandErrorCode,
                    $"Cannot reverse inbound movement '{existingEntry.DocumentNumber}' of {existingEntry.QuantityBaseUom} units when only {onHand} units are on hand.");
            }
        }

        var reversed = await _store.ReverseMovementAsync(
            actor.CompanyId,
            command.EntryId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            company.BaseCurrencyScale,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapLedgerEntryView(reversed);
    }

    public async Task<InventoryValuationReportView> GetValuationReportAsync(
        InventoryActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.InventoryView);

        if (asOfDate == default)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "As-of date is required for the inventory valuation report.");
        }

        var data = await _store.LoadValuationReportDataAsync(actor.CompanyId, asOfDate, cancellationToken);
        if (data is null)
        {
            throw new InventoryDomainException(
                CompanyNotFoundErrorCode,
                $"Company {actor.CompanyId} was not found.");
        }

        var items = new List<StockBalanceItemView>(data.Balances.Count);
        var totalSubledgerValuation = 0m;

        foreach (var row in data.Balances)
        {
            var reorder = InventoryMasterRules.EvaluateReorder(
                row.Balance.QuantityOnHand,
                new ReorderRule(row.Item.ReorderPoint, row.Item.ReorderQuantity));

            DateOnly? lastIssueDate = row.Balance.LastIssueAtUtc.HasValue
                ? DateOnly.FromDateTime(row.Balance.LastIssueAtUtc.Value.UtcDateTime)
                : null;
            var firstReceiptDate = row.FirstReceiptDate
                ?? DateOnly.FromDateTime(row.Balance.UpdatedAtUtc.UtcDateTime);

            var slowMoving = InventoryMasterRules.ClassifySlowMoving(
                asOfDate,
                lastIssueDate,
                firstReceiptDate,
                DefaultSlowMovingDays,
                DefaultNonMovingDays);

            totalSubledgerValuation += row.Balance.TotalCostValue;

            items.Add(new StockBalanceItemView(
                row.Balance.WarehouseId,
                row.Warehouse.Code,
                row.Balance.ItemId,
                row.Item.Sku,
                row.Item.Name,
                row.Balance.QuantityOnHand,
                row.Balance.AverageUnitCost,
                row.Balance.TotalCostValue,
                row.Item.ReorderPoint,
                reorder.NeedsReorder,
                slowMoving.ToString()));
        }

        var proof = InventoryCostingEngine.EvaluateGlReconciliation(
            totalSubledgerValuation,
            data.GlInventoryControlBalance);

        var methodName = data.ActivePolicy is not null
            ? ((InventoryValuationMethod)data.ActivePolicy.ValuationMethod).ToString()
            : InventoryValuationMethod.WeightedAverage.ToString();

        return new InventoryValuationReportView(
            asOfDate,
            data.Company.BaseCurrencyCode,
            methodName,
            proof.TotalSubledgerValuation,
            proof.GlInventoryControlBalance,
            proof.Difference,
            proof.IsReconciled,
            items);
    }

    private static void EnsurePermission(InventoryActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new InventoryDomainException(
                PermissionDeniedErrorCode,
                $"Permission '{permission}' is required for this inventory operation.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID.");
        }
    }

    private static void EnsureRequiredDescription(string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Movement description is required.");
        }
    }

    private async Task<InventoryCompanyContext> RequireCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        return await _store.GetCompanyContextAsync(companyId, cancellationToken)
            ?? throw new InventoryDomainException(
                CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
    }

    private async Task<InventoryItemRecord> RequireItemAsync(
        long companyId,
        long itemId,
        CancellationToken cancellationToken)
    {
        return await _store.GetItemByIdAsync(companyId, itemId, cancellationToken)
            ?? throw new InventoryDomainException(
                ItemNotFoundErrorCode,
                $"Inventory item {itemId} was not found.");
    }

    private async Task<InventoryItemRecord> RequireActiveStockableItemAsync(
        long companyId,
        long itemId,
        CancellationToken cancellationToken)
    {
        var item = await RequireItemAsync(companyId, itemId, cancellationToken);
        if (!item.IsActive)
        {
            throw new InventoryDomainException(
                ItemInactiveErrorCode,
                $"Inventory item '{item.Sku}' is inactive.");
        }

        if (!item.IsStockable)
        {
            throw new InventoryDomainException(
                ItemNotStockableErrorCode,
                $"Inventory item '{item.Sku}' is not stockable.");
        }

        return item;
    }

    private async Task<WarehouseRecord> RequireActiveWarehouseAsync(
        long companyId,
        long warehouseId,
        CancellationToken cancellationToken)
    {
        var warehouse = await _store.GetWarehouseByIdAsync(companyId, warehouseId, cancellationToken)
            ?? throw new InventoryDomainException(
                WarehouseNotFoundErrorCode,
                $"Warehouse {warehouseId} was not found.");

        if (!warehouse.IsActive)
        {
            throw new InventoryDomainException(
                WarehouseInactiveErrorCode,
                $"Warehouse '{warehouse.Code}' is inactive.");
        }

        return warehouse;
    }

    private async Task<InventoryGlAccountBinding> RequireGlAccountBindingAsync(
        long companyId,
        long glAccountId,
        string roleLabel,
        CancellationToken cancellationToken)
    {
        var account = await _store.GetGlAccountAsync(companyId, glAccountId, cancellationToken);
        if (account is null)
        {
            throw new InventoryDomainException(
                GlAccountNotFoundErrorCode,
                $"{roleLabel} GL account {glAccountId} was not found.");
        }

        if (account.IsControlAccount || account.RequiresParty)
        {
            throw new InventoryDomainException(
                ControlAccountNotAllowedErrorCode,
                $"{roleLabel} GL account '{account.Code}' cannot be a control or party-required account.");
        }

        return new InventoryGlAccountBinding(
            ToDeterministicGuid(account.Id),
            account.IsActive,
            account.IsPostingAccount);
    }

    private async Task RequirePostingGlAccountAsync(
        long companyId,
        long glAccountId,
        string roleLabel,
        CancellationToken cancellationToken)
    {
        var account = await _store.GetGlAccountAsync(companyId, glAccountId, cancellationToken);
        if (account is null)
        {
            throw new InventoryDomainException(
                GlAccountNotFoundErrorCode,
                $"{roleLabel} GL account {glAccountId} was not found.");
        }

        if (!account.IsActive || !account.IsPostingAccount)
        {
            throw new InventoryDomainException(
                GlAccountInvalidErrorCode,
                $"{roleLabel} GL account '{account.Code}' must be an active posting account.");
        }

        if (account.IsControlAccount || account.RequiresParty)
        {
            throw new InventoryDomainException(
                ControlAccountNotAllowedErrorCode,
                $"{roleLabel} GL account '{account.Code}' cannot be a control or party-required account.");
        }
    }

    private async Task<InventoryCurrencyInfo> ResolveCurrencyAsync(
        long companyId,
        string currencyCode,
        InventoryCompanyContext company,
        CancellationToken cancellationToken)
    {
        if (string.Equals(currencyCode, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return new InventoryCurrencyInfo(company.BaseCurrencyCode, company.BaseCurrencyScale, true);
        }

        var currency = await _store.GetCurrencyAsync(companyId, currencyCode, cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            throw new InventoryDomainException(
                CurrencyNotFoundErrorCode,
                $"Currency '{currencyCode}' was not found or is inactive.");
        }

        return currency;
    }

    private async Task<(decimal QuantityBaseUom, string NormalizedUomCode)> ConvertEnteredQuantityToBaseAsync(
        long companyId,
        InventoryItemRecord item,
        decimal quantity,
        string uomCode,
        CancellationToken cancellationToken)
    {
        var normalizedUom = string.IsNullOrWhiteSpace(uomCode)
            ? item.BaseUomCode
            : uomCode.Trim().ToUpperInvariant();

        if (string.Equals(normalizedUom, item.BaseUomCode, StringComparison.OrdinalIgnoreCase))
        {
            return (InventoryMasterRules.ConvertToBaseUom(quantity, 1m), item.BaseUomCode);
        }

        var conversion = await _store.GetUomConversionAsync(
            companyId,
            item.Id,
            normalizedUom,
            cancellationToken);
        if (conversion is null || !conversion.IsActive)
        {
            throw new InventoryDomainException(
                UomConversionNotFoundErrorCode,
                $"No active UOM conversion from '{normalizedUom}' to base UOM '{item.BaseUomCode}' exists for item '{item.Sku}'.");
        }

        var baseQty = InventoryMasterRules.ConvertToBaseUom(
            quantity,
            new UomConversionRule(conversion.UomCode, item.BaseUomCode, conversion.ConversionFactor));
        return (baseQty, conversion.UomCode);
    }

    private async Task<ValuationPolicyDefinition> ResolveEffectivePolicyAsync(
        long companyId,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        var records = await _store.ListValuationPoliciesAsync(companyId, cancellationToken);
        if (records.Count == 0)
        {
            return new ValuationPolicyDefinition(
                DateOnly.MinValue,
                InventoryValuationMethod.WeightedAverage,
                AllowNegativeStock: false);
        }

        var definitions = records
            .Select(r => new ValuationPolicyDefinition(
                r.EffectiveFromDate,
                (InventoryValuationMethod)r.ValuationMethod,
                r.AllowNegativeStock))
            .ToArray();

        return ValuationPolicyRules.ResolveEffectivePolicy(definitions, asOfDate);
    }

    private static bool IsInboundMovement(StockMovementType movementType) =>
        movementType is StockMovementType.Receipt
            or StockMovementType.TransferIn
            or StockMovementType.AdjustmentIncrease
            or StockMovementType.SalesReturn;

    private static string NormalizeCurrencyCode(string currencyCode)
    {
        if (string.IsNullOrWhiteSpace(currencyCode))
        {
            throw new InventoryDomainException(
                InvalidCommandErrorCode,
                "Currency code is required.");
        }

        return currencyCode.Trim().ToUpperInvariant();
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] DecodeRowVersion(string rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            throw new InventoryDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion is required.");
        }

        try
        {
            var bytes = Convert.FromBase64String(rowVersion.Trim());
            if (bytes.Length == 0)
            {
                throw new InventoryDomainException(
                    InvalidRowVersionErrorCode,
                    "RowVersion must not be empty.");
            }

            return bytes;
        }
        catch (FormatException ex)
        {
            throw new InventoryDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion must be a valid base64-encoded token.",
                ex);
        }
    }

    private static Guid ToDeterministicGuid(long id)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
        return new Guid(bytes);
    }

    private static InventoryItemView MapItemView(
        InventoryItemRecord record,
        int slowMovingDays,
        int nonMovingDays) =>
        new(
            record.Id,
            record.CompanyId,
            record.Sku,
            record.Name,
            record.Description,
            record.BaseUomCode,
            record.IsStockable,
            ((InventoryItemTrackingMode)record.TrackingMode).ToString(),
            record.InventoryAssetAccountId ?? 0,
            record.CogsAccountId ?? 0,
            record.AdjustmentVarianceAccountId ?? 0,
            record.GrniAccountId ?? 0,
            record.ReorderPoint,
            record.ReorderQuantity,
            slowMovingDays,
            nonMovingDays,
            record.IsActive,
            Convert.ToBase64String(record.RowVersion));

    private static UomConversionView MapUomConversionView(InventoryUomConversionRecord record) =>
        new(
            record.Id,
            record.ItemId,
            record.UomCode,
            record.ConversionFactor,
            record.IsActive,
            Convert.ToBase64String(record.RowVersion));

    private static WarehouseView MapWarehouseView(WarehouseRecord record) =>
        new(
            record.Id,
            record.CompanyId,
            record.Code,
            record.Name,
            record.BranchId,
            record.CostCenterId,
            record.IsActive,
            Convert.ToBase64String(record.RowVersion));

    private static ValuationPolicyView MapValuationPolicyView(
        InventoryValuationPolicyRecord record,
        string? notes) =>
        new(
            record.Id,
            record.CompanyId,
            record.EffectiveFromDate,
            ((InventoryValuationMethod)record.ValuationMethod).ToString(),
            record.AllowNegativeStock,
            notes,
            record.CreatedAtUtc,
            Convert.ToBase64String(record.RowVersion));

    private static StockLedgerEntryView MapLedgerEntryView(StockLedgerEntryRecord record) =>
        new(
            record.Id,
            record.DocumentNumber,
            ((StockMovementType)record.MovementType).ToString(),
            record.WarehouseId,
            record.ItemId,
            record.MovementDate,
            record.QuantityBaseUom,
            record.EnteredQuantity,
            record.EnteredUomCode,
            record.UnitCostBase,
            record.TotalCostBase,
            record.CurrencyCode,
            record.ExchangeRate,
            record.LandedCostBase,
            record.BatchOrSerialNumber,
            record.JournalEntryId,
            ((InventoryDocumentStatus)record.Status).ToString(),
            record.Description,
            Convert.ToBase64String(record.RowVersion));

    private static PhysicalCountView MapPhysicalCountView(PhysicalInventoryCountRecord record) =>
        new(
            record.Id,
            record.CountNumber,
            record.WarehouseId,
            record.ItemId,
            record.CountDate,
            record.SystemQuantity,
            record.CountedQuantity,
            record.VarianceQuantity,
            record.VarianceValueBase,
            record.AdjustmentLedgerEntryId,
            record.JournalEntryId,
            ((PhysicalCountStatus)record.Status).ToString(),
            record.Notes,
            Convert.ToBase64String(record.RowVersion));

    private async Task EnsureWorkflowApprovedIfRequiredAsync(
        long companyId,
        string policyKey,
        string subjectType,
        long subjectId,
        WorkflowPayloadBinding binding,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken)
    {
        if (_workflowApprovalGate is null)
        {
            return;
        }

        var isPolicyRequired = await _workflowApprovalGate.IsPolicyRequiredAsync(
            companyId,
            policyKey,
            occurredAtUtc.UtcDateTime,
            cancellationToken);
        if (!isPolicyRequired)
        {
            return;
        }

        var gateResult = await _workflowApprovalGate.CheckAsync(
            companyId,
            policyKey,
            subjectType,
            subjectId,
            binding,
            cancellationToken);
        if (gateResult.Status != WorkflowApprovalGateStatus.Approved)
        {
            throw new InventoryDomainException(
                WorkflowApprovalRequiredErrorCode,
                gateResult.Message ?? $"An approved '{policyKey}' workflow is required before posting this inventory operation.");
        }
    }
}
