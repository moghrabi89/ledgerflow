using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Domain.Tests.FixedAssets;

public sealed class FixedAssetMasterAndDisposalTests
{
    private static FixedAssetGlAccountBinding ValidGlAccount() =>
        new(Guid.NewGuid(), IsActive: true, IsPosting: true);

    private static AssetCategorySetup ValidStraightLineCategory() =>
        new(
            Code: "IT-EQP",
            Name: "IT & Computer Equipment",
            DefaultUsefulLifeMonths: 36,
            DefaultDepreciationMethod: DepreciationMethod.StraightLine,
            DecliningBalanceRatePercent: null,
            AssetCostAccount: ValidGlAccount(),
            AccumulatedDepreciationAccount: ValidGlAccount(),
            DepreciationExpenseAccount: ValidGlAccount(),
            DisposalGainAccount: ValidGlAccount(),
            DisposalLossAccount: ValidGlAccount(),
            ImpairmentLossAccount: ValidGlAccount());

    [Fact]
    public void ValidStraightLineAndDecliningBalanceCategoriesPassValidation()
    {
        var straightLine = ValidStraightLineCategory();
        var declining = straightLine with
        {
            Code = "MACH-IND",
            Name = "Industrial Machinery",
            DefaultUsefulLifeMonths = 120,
            DefaultDepreciationMethod = DepreciationMethod.DecliningBalance,
            DecliningBalanceRatePercent = 20m
        };

        Assert.Empty(FixedAssetMasterRules.ValidateCategorySetup(straightLine));
        Assert.Empty(FixedAssetMasterRules.ValidateCategorySetup(declining));

        FixedAssetMasterRules.EnsureValidCategorySetup(straightLine);
        FixedAssetMasterRules.EnsureValidCategorySetup(declining);
    }

    [Fact]
    public void CategoryValidationRejectsMissingFieldsInvalidRatesAndInvalidGlAccounts()
    {
        var invalid = new AssetCategorySetup(
            Code: " ",
            Name: "",
            DefaultUsefulLifeMonths: 0,
            DefaultDepreciationMethod: DepreciationMethod.DecliningBalance,
            DecliningBalanceRatePercent: 120m,
            AssetCostAccount: null,
            AccumulatedDepreciationAccount: new FixedAssetGlAccountBinding(Guid.NewGuid(), IsActive: false, IsPosting: true),
            DepreciationExpenseAccount: new FixedAssetGlAccountBinding(Guid.NewGuid(), IsActive: true, IsPosting: false),
            DisposalGainAccount: new FixedAssetGlAccountBinding(Guid.Empty, IsActive: true, IsPosting: true),
            DisposalLossAccount: null,
            ImpairmentLossAccount: null);

        var errors = FixedAssetMasterRules.ValidateCategorySetup(invalid);

        Assert.Contains(errors, e => e.Contains("category code", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("category name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("useful life", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Declining balance rate", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Asset cost GL account is required", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Accumulated depreciation GL account must be active", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Depreciation expense GL account must be a posting", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Disposal gain GL account ID must not be empty", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Disposal loss GL account is required", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Impairment loss GL account is required", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<FixedAssetDomainException>(() => FixedAssetMasterRules.EnsureValidCategorySetup(invalid));
        Assert.Equal(FixedAssetMasterRules.InvalidCategorySetupErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void CategoryRejectsDecliningBalanceRateOnStraightLineMethod()
    {
        var invalid = ValidStraightLineCategory() with { DecliningBalanceRatePercent = 15m };

        var errors = FixedAssetMasterRules.ValidateCategorySetup(invalid);
        Assert.Contains(errors, e => e.Contains("must not be specified for straight-line", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void AssetAcquisitionValidatesStandaloneAndComponentizedAssets()
    {
        var parentId = Guid.NewGuid();
        var childId = Guid.NewGuid();

        var parent = new FixedAssetAcquisitionSetup(
            AssetCode: "FA-2026-0001",
            Name: "Commercial Delivery Truck",
            AcquisitionDate: new DateOnly(2026, 1, 10),
            InServiceDate: new DateOnly(2026, 1, 15),
            AcquisitionCostBase: 35000.000m,
            SalvageValueBase: 5000.000m,
            UsefulLifeMonths: 60,
            DepreciationMethod: DepreciationMethod.StraightLine,
            AssetId: parentId,
            BranchId: Guid.NewGuid(),
            Location: "Amman Fleet Yard",
            Custodian: "Logistics Operations");

        var component = new FixedAssetAcquisitionSetup(
            AssetCode: "FA-2026-0001-ENG",
            Name: "Diesel Engine Component",
            AcquisitionDate: new DateOnly(2026, 1, 10),
            InServiceDate: new DateOnly(2026, 1, 15),
            AcquisitionCostBase: 8500.000m,
            SalvageValueBase: 500.000m,
            UsefulLifeMonths: 36,
            DepreciationMethod: DepreciationMethod.DecliningBalance,
            DecliningBalanceRatePercent: 25m,
            ParentAssetId: parentId,
            AssetId: childId);

        Assert.Empty(FixedAssetMasterRules.ValidateAssetAcquisition(parent));
        Assert.Empty(FixedAssetMasterRules.ValidateAssetAcquisition(component));

        FixedAssetMasterRules.EnsureValidAssetAcquisition(parent);
        FixedAssetMasterRules.EnsureValidAssetAcquisition(component);
    }

    [Fact]
    public void AssetAcquisitionRejectsInvalidDatesCostsSalvageAndSelfComponentization()
    {
        var selfId = Guid.NewGuid();
        var invalid = new FixedAssetAcquisitionSetup(
            AssetCode: " ",
            Name: "",
            AcquisitionDate: new DateOnly(2026, 2, 1),
            InServiceDate: new DateOnly(2026, 1, 15),
            AcquisitionCostBase: 1000.000m,
            SalvageValueBase: 1200.000m,
            UsefulLifeMonths: 0,
            DepreciationMethod: DepreciationMethod.StraightLine,
            ParentAssetId: selfId,
            AssetId: selfId,
            BranchId: Guid.Empty);

        var errors = FixedAssetMasterRules.ValidateAssetAcquisition(invalid);

        Assert.Contains(errors, e => e.Contains("Asset code", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Asset name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Acquisition date must be on or before", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Salvage value", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Useful life", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("cannot reference itself", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Branch ID", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<FixedAssetDomainException>(() => FixedAssetMasterRules.EnsureValidAssetAcquisition(invalid));
        Assert.Equal(FixedAssetMasterRules.InvalidAssetAcquisitionErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void FxCapitalizationConvertsForeignCurrencyToJodUsingCurrencyMath()
    {
        var usd = new CurrencyDefinition("USD", 2);
        var jod = new CurrencyDefinition("JOD", 3);
        var quote = new ExchangeRateQuote(
            TransactionCurrencyCode: "USD",
            BaseCurrencyCode: "JOD",
            Rate: 0.709m,
            EffectiveDate: new DateOnly(2026, 1, 15),
            Source: "CBJ",
            SourceReference: "CBJ-2026-01-15");

        var converted = FixedAssetMasterRules.ConvertAcquisitionCostToBase(
            new CurrencyAmount("USD", 10000.00m),
            usd,
            jod,
            quote);

        Assert.Equal("USD", converted.TransactionAmount.CurrencyCode);
        Assert.Equal(10000.00m, converted.TransactionAmount.Amount);
        Assert.Equal("JOD", converted.BaseAmount.CurrencyCode);
        Assert.Equal(7090.000m, converted.BaseAmount.Amount);
        Assert.Equal(0.709m, converted.ExchangeRate);
        Assert.Equal(new DateOnly(2026, 1, 15), converted.EffectiveDate);

        // Base currency acquisition requires no quote
        var baseOnly = FixedAssetMasterRules.ConvertAcquisitionCostToBase(
            new CurrencyAmount("JOD", 2500.500m),
            jod,
            jod);

        Assert.Equal(2500.500m, baseOnly.BaseAmount.Amount);
        Assert.Equal(1m, baseOnly.ExchangeRate);
        Assert.Null(baseOnly.EffectiveDate);

        // Missing quote for foreign currency is rejected
        var ex = Assert.Throws<FixedAssetDomainException>(() =>
            FixedAssetMasterRules.ConvertAcquisitionCostToBase(
                new CurrencyAmount("USD", 1000.00m),
                usd,
                jod,
                quote: null));
        Assert.Equal(FixedAssetMasterRules.InvalidCurrencyConversionErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void AssetTransferValidatesStatusDatesAndRequiresActualChange()
    {
        var oldBranch = Guid.NewGuid();
        var newBranch = Guid.NewGuid();

        var validActiveTransfer = new FixedAssetTransferRequest(
            AssetStatus: FixedAssetStatus.Active,
            InServiceDate: new DateOnly(2026, 1, 1),
            TransferDate: new DateOnly(2026, 3, 1),
            CurrentBranchId: oldBranch,
            TargetBranchId: newBranch,
            CurrentLocation: "Amman HQ",
            TargetLocation: "Amman HQ");

        var validFullyDepreciatedTransfer = new FixedAssetTransferRequest(
            AssetStatus: FixedAssetStatus.FullyDepreciated,
            InServiceDate: new DateOnly(2020, 1, 1),
            TransferDate: new DateOnly(2026, 3, 1),
            CurrentCustodian: "Warehouse A",
            TargetCustodian: "Archive Storage");

        FixedAssetMasterRules.EnsureValidTransfer(validActiveTransfer);
        FixedAssetMasterRules.EnsureValidTransfer(validFullyDepreciatedTransfer);

        var noOpAndInvalid = new FixedAssetTransferRequest(
            AssetStatus: FixedAssetStatus.Disposed,
            InServiceDate: new DateOnly(2026, 3, 1),
            TransferDate: new DateOnly(2026, 2, 15),
            CurrentBranchId: oldBranch,
            TargetBranchId: oldBranch,
            CurrentLocation: "  ",
            TargetLocation: null);

        var errors = FixedAssetMasterRules.ValidateTransfer(noOpAndInvalid);
        Assert.Contains(errors, e => e.Contains("active or fully depreciated", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("on or after the asset in-service date", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("at least one dimension, location, or custodian", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<FixedAssetDomainException>(() => FixedAssetMasterRules.EnsureValidTransfer(noOpAndInvalid));
        Assert.Equal(FixedAssetMasterRules.InvalidAssetTransferErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void DisposalCalculatorComputesFourLegGainEntry()
    {
        var result = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DisposalKind: AssetDisposalKind.Sale,
                InServiceDate: new DateOnly(2024, 1, 1),
                DisposalDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 10000.000m,
                AccumulatedDepreciationBase: 6000.000m,
                ProceedsBase: 5500.000m));

        Assert.Equal(4000.000m, result.NetBookValueBase);
        Assert.Equal(1500.000m, result.GainOrLossBase);
        Assert.Equal(1500.000m, result.DisposalGainBase);
        Assert.Equal(0m, result.DisposalLossBase);
        Assert.Equal(11500.000m, result.TotalDebitBase);
        Assert.Equal(11500.000m, result.TotalCreditBase);
        Assert.True(result.TotalDebitBase >= result.AcquisitionCostBase);
        Assert.Equal(4, result.Legs.Count);
        Assert.All(result.Legs, leg => Assert.True(leg.AmountBase > 0m));
        Assert.Contains(result.Legs, l => l is { Role: AssetDisposalLegRole.ProceedsReceivableOrCash, IsDebit: true, AmountBase: 5500.000m });
        Assert.Contains(result.Legs, l => l is { Role: AssetDisposalLegRole.AccumulatedDepreciationDerecognition, IsDebit: true, AmountBase: 6000.000m });
        Assert.Contains(result.Legs, l => l is { Role: AssetDisposalLegRole.AssetCostDerecognition, IsDebit: false, AmountBase: 10000.000m });
        Assert.Contains(result.Legs, l => l is { Role: AssetDisposalLegRole.DisposalGain, IsDebit: false, AmountBase: 1500.000m });
    }

    [Fact]
    public void DisposalCalculatorComputesFourLegLossEntry()
    {
        var result = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DisposalKind: AssetDisposalKind.Sale,
                InServiceDate: new DateOnly(2024, 1, 1),
                DisposalDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 10000.000m,
                AccumulatedDepreciationBase: 6000.000m,
                ProceedsBase: 2500.000m));

        Assert.Equal(4000.000m, result.NetBookValueBase);
        Assert.Equal(-1500.000m, result.GainOrLossBase);
        Assert.Equal(0m, result.DisposalGainBase);
        Assert.Equal(1500.000m, result.DisposalLossBase);
        Assert.Equal(10000.000m, result.TotalDebitBase);
        Assert.Equal(10000.000m, result.TotalCreditBase);
        Assert.Equal(4, result.Legs.Count);
        Assert.Contains(result.Legs, l => l is { Role: AssetDisposalLegRole.DisposalLoss, IsDebit: true, AmountBase: 1500.000m });
    }

    [Fact]
    public void DisposalCalculatorComputesBreakEvenAndZeroProceedsScrappingEntries()
    {
        var breakEven = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DisposalKind: AssetDisposalKind.Sale,
                InServiceDate: new DateOnly(2024, 1, 1),
                DisposalDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 10000.000m,
                AccumulatedDepreciationBase: 6000.000m,
                ProceedsBase: 4000.000m));

        Assert.Equal(0m, breakEven.GainOrLossBase);
        Assert.Equal(3, breakEven.Legs.Count);
        Assert.Equal(10000.000m, breakEven.TotalDebitBase);
        Assert.Equal(10000.000m, breakEven.TotalCreditBase);

        var partialScrapping = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                DisposalKind: AssetDisposalKind.Scrapping,
                InServiceDate: new DateOnly(2024, 1, 1),
                DisposalDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 5000.000m,
                AccumulatedDepreciationBase: 3200.000m,
                ProceedsBase: 0m));

        Assert.Equal(-1800.000m, partialScrapping.GainOrLossBase);
        Assert.Equal(1800.000m, partialScrapping.DisposalLossBase);
        Assert.Equal(3, partialScrapping.Legs.Count);
        Assert.Equal(5000.000m, partialScrapping.TotalDebitBase);
        Assert.Equal(5000.000m, partialScrapping.TotalCreditBase);

        var fullyDepreciatedRetirement = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
            new AssetDisposalCalculationInput(
                AssetStatus: FixedAssetStatus.FullyDepreciated,
                DisposalKind: AssetDisposalKind.Retirement,
                InServiceDate: new DateOnly(2020, 1, 1),
                DisposalDate: new DateOnly(2026, 6, 30),
                AcquisitionCostBase: 5000.000m,
                AccumulatedDepreciationBase: 5000.000m,
                ProceedsBase: 0m));

        Assert.Equal(0m, fullyDepreciatedRetirement.NetBookValueBase);
        Assert.Equal(0m, fullyDepreciatedRetirement.GainOrLossBase);
        Assert.Equal(2, fullyDepreciatedRetirement.Legs.Count);
        Assert.Equal(5000.000m, fullyDepreciatedRetirement.TotalDebitBase);
        Assert.Equal(5000.000m, fullyDepreciatedRetirement.TotalCreditBase);
    }

    [Fact]
    public void ImpairmentCalculatorEnforcesRecoverableHeadroomAboveSalvage()
    {
        var partial = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
            new AssetImpairmentCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                AcquisitionCostBase: 10000.000m,
                AccumulatedDepreciationBase: 3000.000m,
                SalvageValueBase: 1000.000m,
                ImpairmentAmountBase: 2500.000m));

        Assert.Equal(5500.000m, partial.NewAccumulatedDepreciationBase);
        Assert.Equal(4500.000m, partial.NewNetBookValueBase);
        Assert.False(partial.BecomesFullyDepreciated);

        var exactHeadroom = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
            new AssetImpairmentCalculationInput(
                AssetStatus: FixedAssetStatus.Active,
                AcquisitionCostBase: 10000.000m,
                AccumulatedDepreciationBase: 3000.000m,
                SalvageValueBase: 1000.000m,
                ImpairmentAmountBase: 6000.000m));

        Assert.Equal(9000.000m, exactHeadroom.NewAccumulatedDepreciationBase);
        Assert.Equal(1000.000m, exactHeadroom.NewNetBookValueBase);
        Assert.True(exactHeadroom.BecomesFullyDepreciated);

        var ex = Assert.Throws<FixedAssetDomainException>(() =>
            AssetDisposalAndImpairmentCalculator.CalculateImpairment(
                new AssetImpairmentCalculationInput(
                    AssetStatus: FixedAssetStatus.Active,
                    AcquisitionCostBase: 10000.000m,
                    AccumulatedDepreciationBase: 3000.000m,
                    SalvageValueBase: 1000.000m,
                    ImpairmentAmountBase: 6000.001m)));

        Assert.Equal(
            AssetDisposalAndImpairmentCalculator.ImpairmentExceedsRecoverableHeadroomErrorCode,
            ex.ErrorCode);
    }

    [Fact]
    public void GlReconciliationProofDetectsExactMatchAndVariances()
    {
        var reconciled = AssetDisposalAndImpairmentCalculator.EvaluateGlReconciliation(
            subledgerTotalCost: 125000.500m,
            subledgerTotalAccumulatedDepreciation: 42350.250m,
            glAssetCostBalance: 125000.500m,
            glAccumulatedDepreciationBalance: 42350.250m);

        Assert.True(reconciled.IsReconciled);
        Assert.Equal(82650.250m, reconciled.SubledgerTotalNetBookValue);
        Assert.Equal(82650.250m, reconciled.GlNetBookValueBalance);
        Assert.Equal(0m, reconciled.CostDifference);
        Assert.Equal(0m, reconciled.AccumulatedDepreciationDifference);
        Assert.Equal(0m, reconciled.NetBookValueDifference);

        var mismatched = AssetDisposalAndImpairmentCalculator.EvaluateGlReconciliation(
            subledgerTotalCost: 125000.500m,
            subledgerTotalAccumulatedDepreciation: 42350.250m,
            glAssetCostBalance: 125000.000m,
            glAccumulatedDepreciationBalance: 42300.250m);

        Assert.False(mismatched.IsReconciled);
        Assert.Equal(0.500m, mismatched.CostDifference);
        Assert.Equal(50.000m, mismatched.AccumulatedDepreciationDifference);
        Assert.Equal(-49.500m, mismatched.NetBookValueDifference);
    }
}
