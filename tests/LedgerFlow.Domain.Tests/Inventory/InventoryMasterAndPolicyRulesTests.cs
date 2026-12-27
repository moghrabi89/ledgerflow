using LedgerFlow.Domain.Inventory;

namespace LedgerFlow.Domain.Tests.Inventory;

public sealed class InventoryMasterAndPolicyRulesTests
{
    private static InventoryGlAccountBinding ValidGlAccount() =>
        new(Guid.NewGuid(), IsActive: true, IsPosting: true);

    private static InventoryItemSetup ValidStockableItem() =>
        new(
            Sku: "SKU-LAPTOP-001",
            Name: "ThinkPad X1 Carbon",
            BaseUomCode: "EA",
            IsStockable: true,
            TrackingMode: InventoryItemTrackingMode.Serial,
            InventoryAssetAccount: ValidGlAccount(),
            CogsAccount: ValidGlAccount(),
            AdjustmentVarianceAccount: ValidGlAccount(),
            GrniAccount: ValidGlAccount());

    [Fact]
    public void ValidStockableAndNonStockableItemSetupsPassValidation()
    {
        var stockable = ValidStockableItem();
        var nonStockable = new InventoryItemSetup(
            Sku: "SRV-INSTALL",
            Name: "On-Site Installation Service",
            BaseUomCode: "HR",
            IsStockable: false,
            TrackingMode: InventoryItemTrackingMode.None,
            InventoryAssetAccount: null,
            CogsAccount: null,
            AdjustmentVarianceAccount: null,
            GrniAccount: null);

        Assert.Empty(InventoryMasterRules.ValidateItemSetup(stockable));
        Assert.Empty(InventoryMasterRules.ValidateItemSetup(nonStockable));

        InventoryMasterRules.EnsureValidItemSetup(stockable);
        InventoryMasterRules.EnsureValidItemSetup(nonStockable);
    }

    [Fact]
    public void StockableItemRejectsMissingFieldsAndInactiveOrNonPostingGlAccounts()
    {
        var invalid = new InventoryItemSetup(
            Sku: " ",
            Name: "",
            BaseUomCode: " ",
            IsStockable: true,
            TrackingMode: InventoryItemTrackingMode.BatchLot,
            InventoryAssetAccount: null,
            CogsAccount: new InventoryGlAccountBinding(Guid.NewGuid(), IsActive: false, IsPosting: true),
            AdjustmentVarianceAccount: new InventoryGlAccountBinding(Guid.NewGuid(), IsActive: true, IsPosting: false),
            GrniAccount: new InventoryGlAccountBinding(Guid.Empty, IsActive: true, IsPosting: true));

        var errors = InventoryMasterRules.ValidateItemSetup(invalid);

        Assert.Contains(errors, e => e.Contains("SKU", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Item name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Base unit of measure", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Inventory asset GL account is required", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("COGS GL account must be active", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Adjustment/variance GL account must be a posting", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("GRNI GL account ID must not be empty", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<InventoryDomainException>(() => InventoryMasterRules.EnsureValidItemSetup(invalid));
        Assert.Equal(InventoryMasterRules.InvalidItemSetupErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void NonStockableItemCannotEnableBatchOrSerialTracking()
    {
        var invalid = new InventoryItemSetup(
            Sku: "SRV-001",
            Name: "Consulting",
            BaseUomCode: "HR",
            IsStockable: false,
            TrackingMode: InventoryItemTrackingMode.BatchLot,
            InventoryAssetAccount: null,
            CogsAccount: null,
            AdjustmentVarianceAccount: null,
            GrniAccount: null);

        var errors = InventoryMasterRules.ValidateItemSetup(invalid);
        Assert.Contains(errors, e => e.Contains("Non-stockable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void WarehouseSetupValidatesCodeNameAndOptionalDimensionIds()
    {
        var validMinimal = new WarehouseSetup("WH-MAIN", "Amman Central Warehouse");
        var validWithDims = new WarehouseSetup("WH-AQB", "Aqaba Port Warehouse", Guid.NewGuid(), Guid.NewGuid());

        Assert.Empty(InventoryMasterRules.ValidateWarehouseSetup(validMinimal));
        Assert.Empty(InventoryMasterRules.ValidateWarehouseSetup(validWithDims));

        var invalid = new WarehouseSetup(" ", "", Guid.Empty, Guid.Empty);
        var errors = InventoryMasterRules.ValidateWarehouseSetup(invalid);

        Assert.Contains(errors, e => e.Contains("Warehouse code", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Warehouse name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("branch ID", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("cost center ID", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<InventoryDomainException>(() => InventoryMasterRules.EnsureValidWarehouseSetup(invalid));
        Assert.Equal(InventoryMasterRules.InvalidWarehouseSetupErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void UomConversionRoundsToFourDecimalsUsingToEvenAndRejectsNonPositiveFactor()
    {
        var cartonToEach = new UomConversionRule("CTN", "EA", 12m);
        Assert.Equal(30.0000m, InventoryMasterRules.ConvertToBaseUom(2.5m, cartonToEach));

        // 0.00015 rounds to 0.0002 (even), 0.00025 rounds to 0.0002 (even)
        Assert.Equal(0.0002m, InventoryMasterRules.ConvertToBaseUom(0.0015m, 0.1m));
        Assert.Equal(0.0002m, InventoryMasterRules.ConvertToBaseUom(0.0025m, 0.1m));

        var zeroFactor = Assert.Throws<InventoryDomainException>(() =>
            InventoryMasterRules.ConvertToBaseUom(5m, 0m));
        Assert.Equal(InventoryMasterRules.InvalidUomConversionErrorCode, zeroFactor.ErrorCode);

        var negativeQty = Assert.Throws<InventoryDomainException>(() =>
            InventoryMasterRules.ConvertToBaseUom(-1m, 12m));
        Assert.Equal(InventoryMasterRules.InvalidUomConversionErrorCode, negativeQty.ErrorCode);

        var badIdentity = InventoryMasterRules.ValidateUomConversion(new UomConversionRule("EA", "ea", 2m));
        Assert.Contains(badIdentity, e => e.Contains("factor of 1", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void ReorderRulesTriggerWhenOnHandIsAtOrBelowReorderPoint()
    {
        var rule = new ReorderRule(ReorderPoint: 25m, ReorderQuantity: 100m);

        var above = InventoryMasterRules.EvaluateReorder(26m, rule);
        Assert.False(above.NeedsReorder);
        Assert.Equal(0m, above.SuggestedOrderQuantity);

        var exact = InventoryMasterRules.EvaluateReorder(25m, rule);
        Assert.True(exact.NeedsReorder);
        Assert.Equal(100m, exact.SuggestedOrderQuantity);

        var below = InventoryMasterRules.EvaluateReorder(10m, rule);
        Assert.True(below.NeedsReorder);
        Assert.Equal(100m, below.SuggestedOrderQuantity);

        var ex = Assert.Throws<InventoryDomainException>(() =>
            InventoryMasterRules.EnsureValidReorderRule(new ReorderRule(-1m, -5m)));
        Assert.Equal(InventoryMasterRules.InvalidReorderRuleErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void SlowAndNonMovingClassificationAppliesConfiguredDayThresholds()
    {
        Assert.Equal(SlowMovingClassification.Active, InventoryMasterRules.ClassifySlowMoving(0));
        Assert.Equal(SlowMovingClassification.Active, InventoryMasterRules.ClassifySlowMoving(89));
        Assert.Equal(SlowMovingClassification.SlowMoving, InventoryMasterRules.ClassifySlowMoving(90));
        Assert.Equal(SlowMovingClassification.SlowMoving, InventoryMasterRules.ClassifySlowMoving(179));
        Assert.Equal(SlowMovingClassification.NonMoving, InventoryMasterRules.ClassifySlowMoving(180));
        Assert.Equal(SlowMovingClassification.NonMoving, InventoryMasterRules.ClassifySlowMoving(365));

        var byDate = InventoryMasterRules.ClassifySlowMoving(
            asOfDate: new DateOnly(2026, 12, 27),
            lastIssueDate: null,
            firstReceiptDate: new DateOnly(2026, 6, 1),
            slowMovingThresholdDays: 90,
            nonMovingThresholdDays: 180);
        Assert.Equal(SlowMovingClassification.NonMoving, byDate);

        var ex = Assert.Throws<InventoryDomainException>(() =>
            InventoryMasterRules.ClassifySlowMoving(10, slowMovingThresholdDays: 120, nonMovingThresholdDays: 60));
        Assert.Equal(InventoryMasterRules.InvalidSlowMovingInputErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void ValuationPolicyDefaultsNegativeStockToFalseAndBlocksRetroactiveChanges()
    {
        var defaultPolicy = new ValuationPolicyDefinition(
            new DateOnly(2026, 1, 1),
            InventoryValuationMethod.WeightedAverage);
        Assert.False(defaultPolicy.AllowNegativeStock);

        // Initial policy with no posted movements is allowed
        ValuationPolicyRules.EnsureNonRetroactivePolicyChange(defaultPolicy, lastPostedMovementDate: null);

        var lastPosted = new DateOnly(2026, 12, 15);

        // Prospective policy change after last posted movement is allowed
        var prospective = new ValuationPolicyDefinition(
            new DateOnly(2026, 12, 16),
            InventoryValuationMethod.Fifo);
        ValuationPolicyRules.EnsureNonRetroactivePolicyChange(prospective, lastPosted);

        // Same-date retroactive policy change is strictly blocked
        var sameDay = new ValuationPolicyDefinition(lastPosted, InventoryValuationMethod.Fifo);
        var sameDayEx = Assert.Throws<InventoryDomainException>(() =>
            ValuationPolicyRules.EnsureNonRetroactivePolicyChange(sameDay, lastPosted));
        Assert.Equal(ValuationPolicyRules.RetroactivePolicyChangeBlockedErrorCode, sameDayEx.ErrorCode);

        // Earlier-date retroactive policy change is strictly blocked
        var earlier = new ValuationPolicyDefinition(new DateOnly(2026, 11, 1), InventoryValuationMethod.Fifo);
        var earlierEx = Assert.Throws<InventoryDomainException>(() =>
            ValuationPolicyRules.EnsureNonRetroactivePolicyChange(earlier, lastPosted));
        Assert.Equal(ValuationPolicyRules.RetroactivePolicyChangeBlockedErrorCode, earlierEx.ErrorCode);
    }

    [Fact]
    public void ResolveEffectivePolicySelectsLatestEffectiveDateOnOrBeforeAsOfDate()
    {
        var policies = new[]
        {
            new ValuationPolicyDefinition(new DateOnly(2026, 1, 1), InventoryValuationMethod.WeightedAverage),
            new ValuationPolicyDefinition(new DateOnly(2026, 7, 1), InventoryValuationMethod.Fifo, AllowNegativeStock: false)
        };

        var q1 = ValuationPolicyRules.ResolveEffectivePolicy(policies, new DateOnly(2026, 3, 15));
        Assert.Equal(InventoryValuationMethod.WeightedAverage, q1.Method);

        var q3 = ValuationPolicyRules.ResolveEffectivePolicy(policies, new DateOnly(2026, 7, 1));
        Assert.Equal(InventoryValuationMethod.Fifo, q3.Method);

        var beforeAny = Assert.Throws<InventoryDomainException>(() =>
            ValuationPolicyRules.ResolveEffectivePolicy(policies, new DateOnly(2025, 12, 31)));
        Assert.Equal(ValuationPolicyRules.InvalidPolicyErrorCode, beforeAny.ErrorCode);
    }
}
