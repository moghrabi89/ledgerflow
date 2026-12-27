using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.Inventory;

public sealed record InventoryGlAccountBinding(
    Guid AccountId,
    bool IsActive,
    bool IsPosting);

public sealed record InventoryItemSetup(
    string Sku,
    string Name,
    string BaseUomCode,
    bool IsStockable,
    InventoryItemTrackingMode TrackingMode,
    InventoryGlAccountBinding? InventoryAssetAccount,
    InventoryGlAccountBinding? CogsAccount,
    InventoryGlAccountBinding? AdjustmentVarianceAccount,
    InventoryGlAccountBinding? GrniAccount);

public sealed record WarehouseSetup(
    string Code,
    string Name,
    Guid? BranchId = null,
    Guid? CostCenterId = null);

public sealed record UomConversionRule(
    string FromUomCode,
    string ToBaseUomCode,
    decimal ConversionFactor);

public sealed record ReorderRule(
    decimal ReorderPoint,
    decimal ReorderQuantity);

public sealed record ReorderEvaluation(
    decimal OnHandQuantity,
    decimal ReorderPoint,
    decimal ReorderQuantity,
    bool NeedsReorder,
    decimal SuggestedOrderQuantity);

public static class InventoryMasterRules
{
    public const string InvalidItemSetupErrorCode = "INV_INVALID_ITEM_SETUP";
    public const string InvalidWarehouseSetupErrorCode = "INV_INVALID_WAREHOUSE_SETUP";
    public const string InvalidUomConversionErrorCode = "INV_INVALID_UOM_CONVERSION";
    public const string InvalidReorderRuleErrorCode = "INV_INVALID_REORDER_RULE";
    public const string InvalidSlowMovingInputErrorCode = "INV_INVALID_SLOW_MOVING_INPUT";

    public const int MaximumSkuLength = 64;
    public const int MaximumItemNameLength = 200;
    public const int MaximumUomCodeLength = 16;
    public const int MaximumWarehouseCodeLength = 32;
    public const int MaximumWarehouseNameLength = 150;
    public const int QuantityScale = 4;

    public static IReadOnlyList<string> ValidateItemSetup(InventoryItemSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(setup.Sku))
        {
            errors.Add("Item SKU is required.");
        }
        else if (setup.Sku.Trim().Length > MaximumSkuLength)
        {
            errors.Add($"Item SKU must not exceed {MaximumSkuLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.Name))
        {
            errors.Add("Item name is required.");
        }
        else if (setup.Name.Trim().Length > MaximumItemNameLength)
        {
            errors.Add($"Item name must not exceed {MaximumItemNameLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.BaseUomCode))
        {
            errors.Add("Base unit of measure code is required.");
        }
        else if (setup.BaseUomCode.Trim().Length > MaximumUomCodeLength)
        {
            errors.Add($"Base unit of measure code must not exceed {MaximumUomCodeLength} characters.");
        }

        if (!Enum.IsDefined(setup.TrackingMode))
        {
            errors.Add($"Item tracking mode '{setup.TrackingMode}' is not supported.");
        }
        else if (!setup.IsStockable && setup.TrackingMode != InventoryItemTrackingMode.None)
        {
            errors.Add("Non-stockable items cannot enable batch/lot or serial tracking.");
        }

        ValidateGlBinding(setup.InventoryAssetAccount, "Inventory asset", setup.IsStockable, errors);
        ValidateGlBinding(setup.CogsAccount, "COGS", setup.IsStockable, errors);
        ValidateGlBinding(setup.AdjustmentVarianceAccount, "Adjustment/variance", setup.IsStockable, errors);
        ValidateGlBinding(setup.GrniAccount, "GRNI", setup.IsStockable, errors);

        return errors;
    }

    public static void EnsureValidItemSetup(InventoryItemSetup setup)
    {
        var errors = ValidateItemSetup(setup);
        if (errors.Count > 0)
        {
            throw new InventoryDomainException(
                InvalidItemSetupErrorCode,
                string.Join(" ", errors));
        }
    }

    public static IReadOnlyList<string> ValidateWarehouseSetup(WarehouseSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(setup.Code))
        {
            errors.Add("Warehouse code is required.");
        }
        else if (setup.Code.Trim().Length > MaximumWarehouseCodeLength)
        {
            errors.Add($"Warehouse code must not exceed {MaximumWarehouseCodeLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.Name))
        {
            errors.Add("Warehouse name is required.");
        }
        else if (setup.Name.Trim().Length > MaximumWarehouseNameLength)
        {
            errors.Add($"Warehouse name must not exceed {MaximumWarehouseNameLength} characters.");
        }

        if (setup.BranchId.HasValue && setup.BranchId.Value == Guid.Empty)
        {
            errors.Add("Warehouse branch ID must not be empty when specified.");
        }

        if (setup.CostCenterId.HasValue && setup.CostCenterId.Value == Guid.Empty)
        {
            errors.Add("Warehouse cost center ID must not be empty when specified.");
        }

        return errors;
    }

    public static void EnsureValidWarehouseSetup(WarehouseSetup setup)
    {
        var errors = ValidateWarehouseSetup(setup);
        if (errors.Count > 0)
        {
            throw new InventoryDomainException(
                InvalidWarehouseSetupErrorCode,
                string.Join(" ", errors));
        }
    }

    public static IReadOnlyList<string> ValidateUomConversion(UomConversionRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(rule.FromUomCode))
        {
            errors.Add("Source unit of measure code is required.");
        }
        else if (rule.FromUomCode.Trim().Length > MaximumUomCodeLength)
        {
            errors.Add($"Source unit of measure code must not exceed {MaximumUomCodeLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(rule.ToBaseUomCode))
        {
            errors.Add("Target base unit of measure code is required.");
        }
        else if (rule.ToBaseUomCode.Trim().Length > MaximumUomCodeLength)
        {
            errors.Add($"Target base unit of measure code must not exceed {MaximumUomCodeLength} characters.");
        }

        if (rule.ConversionFactor <= 0m)
        {
            errors.Add("Unit of measure conversion factor must be greater than zero.");
        }

        if (!string.IsNullOrWhiteSpace(rule.FromUomCode) &&
            !string.IsNullOrWhiteSpace(rule.ToBaseUomCode) &&
            string.Equals(rule.FromUomCode.Trim(), rule.ToBaseUomCode.Trim(), StringComparison.OrdinalIgnoreCase) &&
            rule.ConversionFactor != 1m)
        {
            errors.Add("Identity unit of measure conversion must have a conversion factor of 1.");
        }

        return errors;
    }

    public static void EnsureValidUomConversion(UomConversionRule rule)
    {
        var errors = ValidateUomConversion(rule);
        if (errors.Count > 0)
        {
            throw new InventoryDomainException(
                InvalidUomConversionErrorCode,
                string.Join(" ", errors));
        }
    }

    public static decimal ConvertToBaseUom(decimal quantity, decimal conversionFactor)
    {
        if (quantity < 0m)
        {
            throw new InventoryDomainException(
                InvalidUomConversionErrorCode,
                "Quantity to convert must be non-negative.");
        }

        if (conversionFactor <= 0m)
        {
            throw new InventoryDomainException(
                InvalidUomConversionErrorCode,
                "Unit of measure conversion factor must be greater than zero.");
        }

        try
        {
            return decimal.Round(quantity * conversionFactor, QuantityScale, CurrencyRules.MonetaryRounding);
        }
        catch (OverflowException ex)
        {
            throw new InventoryDomainException(
                InvalidUomConversionErrorCode,
                "Unit of measure conversion exceeds the supported decimal range.",
                ex);
        }
    }

    public static decimal ConvertToBaseUom(decimal quantity, UomConversionRule rule)
    {
        EnsureValidUomConversion(rule);
        return ConvertToBaseUom(quantity, rule.ConversionFactor);
    }

    public static IReadOnlyList<string> ValidateReorderRule(ReorderRule rule)
    {
        ArgumentNullException.ThrowIfNull(rule);

        var errors = new List<string>();

        if (rule.ReorderPoint < 0m)
        {
            errors.Add("Reorder point must be non-negative.");
        }

        if (rule.ReorderQuantity < 0m)
        {
            errors.Add("Reorder quantity must be non-negative.");
        }

        return errors;
    }

    public static void EnsureValidReorderRule(ReorderRule rule)
    {
        var errors = ValidateReorderRule(rule);
        if (errors.Count > 0)
        {
            throw new InventoryDomainException(
                InvalidReorderRuleErrorCode,
                string.Join(" ", errors));
        }
    }

    public static ReorderEvaluation EvaluateReorder(decimal onHandQuantity, ReorderRule rule)
    {
        EnsureValidReorderRule(rule);

        var needsReorder = onHandQuantity <= rule.ReorderPoint;
        var suggestedOrderQuantity = needsReorder ? rule.ReorderQuantity : 0m;

        return new ReorderEvaluation(
            onHandQuantity,
            rule.ReorderPoint,
            rule.ReorderQuantity,
            needsReorder,
            suggestedOrderQuantity);
    }

    public static SlowMovingClassification ClassifySlowMoving(
        int daysSinceLastIssue,
        int slowMovingThresholdDays = 90,
        int nonMovingThresholdDays = 180)
    {
        if (daysSinceLastIssue < 0)
        {
            throw new InventoryDomainException(
                InvalidSlowMovingInputErrorCode,
                "Days since last issue must be non-negative.");
        }

        if (slowMovingThresholdDays <= 0)
        {
            throw new InventoryDomainException(
                InvalidSlowMovingInputErrorCode,
                "Slow-moving threshold days must be greater than zero.");
        }

        if (nonMovingThresholdDays < slowMovingThresholdDays)
        {
            throw new InventoryDomainException(
                InvalidSlowMovingInputErrorCode,
                "Non-moving threshold days must be greater than or equal to the slow-moving threshold.");
        }

        if (daysSinceLastIssue >= nonMovingThresholdDays)
        {
            return SlowMovingClassification.NonMoving;
        }

        if (daysSinceLastIssue >= slowMovingThresholdDays)
        {
            return SlowMovingClassification.SlowMoving;
        }

        return SlowMovingClassification.Active;
    }

    public static SlowMovingClassification ClassifySlowMoving(
        DateOnly asOfDate,
        DateOnly? lastIssueDate,
        DateOnly firstReceiptDate,
        int slowMovingThresholdDays = 90,
        int nonMovingThresholdDays = 180)
    {
        var referenceDate = lastIssueDate ?? firstReceiptDate;
        var daysSinceLastIssue = Math.Max(0, asOfDate.DayNumber - referenceDate.DayNumber);

        return ClassifySlowMoving(daysSinceLastIssue, slowMovingThresholdDays, nonMovingThresholdDays);
    }

    private static void ValidateGlBinding(
        InventoryGlAccountBinding? binding,
        string accountRole,
        bool isRequired,
        List<string> errors)
    {
        if (binding is null)
        {
            if (isRequired)
            {
                errors.Add($"{accountRole} GL account is required for stockable items.");
            }

            return;
        }

        if (binding.AccountId == Guid.Empty)
        {
            errors.Add($"{accountRole} GL account ID must not be empty.");
        }

        if (!binding.IsActive)
        {
            errors.Add($"{accountRole} GL account must be active.");
        }

        if (!binding.IsPosting)
        {
            errors.Add($"{accountRole} GL account must be a posting account.");
        }
    }
}
