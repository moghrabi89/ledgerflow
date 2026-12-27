using LedgerFlow.Domain.Currencies;

namespace LedgerFlow.Domain.FixedAssets;

public sealed record FixedAssetGlAccountBinding(
    Guid AccountId,
    bool IsActive,
    bool IsPosting);

public sealed record AssetCategorySetup(
    string Code,
    string Name,
    int DefaultUsefulLifeMonths,
    DepreciationMethod DefaultDepreciationMethod,
    decimal? DecliningBalanceRatePercent,
    FixedAssetGlAccountBinding? AssetCostAccount,
    FixedAssetGlAccountBinding? AccumulatedDepreciationAccount,
    FixedAssetGlAccountBinding? DepreciationExpenseAccount,
    FixedAssetGlAccountBinding? DisposalGainAccount,
    FixedAssetGlAccountBinding? DisposalLossAccount,
    FixedAssetGlAccountBinding? ImpairmentLossAccount);

public sealed record FixedAssetAcquisitionSetup(
    string AssetCode,
    string Name,
    DateOnly AcquisitionDate,
    DateOnly InServiceDate,
    decimal AcquisitionCostBase,
    decimal SalvageValueBase,
    int UsefulLifeMonths,
    DepreciationMethod DepreciationMethod,
    decimal? DecliningBalanceRatePercent = null,
    Guid? ParentAssetId = null,
    Guid? AssetId = null,
    Guid? BranchId = null,
    Guid? CostCenterId = null,
    Guid? ProjectId = null,
    Guid? DepartmentId = null,
    string? Location = null,
    string? Custodian = null);

public sealed record FixedAssetAcquisitionConversionResult(
    CurrencyAmount TransactionAmount,
    CurrencyAmount BaseAmount,
    decimal ExchangeRate,
    DateOnly? EffectiveDate);

public sealed record FixedAssetTransferRequest(
    FixedAssetStatus AssetStatus,
    DateOnly InServiceDate,
    DateOnly TransferDate,
    Guid? CurrentBranchId = null,
    Guid? TargetBranchId = null,
    Guid? CurrentCostCenterId = null,
    Guid? TargetCostCenterId = null,
    Guid? CurrentProjectId = null,
    Guid? TargetProjectId = null,
    Guid? CurrentDepartmentId = null,
    Guid? TargetDepartmentId = null,
    string? CurrentLocation = null,
    string? TargetLocation = null,
    string? CurrentCustodian = null,
    string? TargetCustodian = null);

public static class FixedAssetMasterRules
{
    public const string InvalidCategorySetupErrorCode = "FA_INVALID_CATEGORY_SETUP";
    public const string InvalidAssetAcquisitionErrorCode = "FA_INVALID_ASSET_ACQUISITION";
    public const string InvalidCurrencyConversionErrorCode = "FA_INVALID_CURRENCY_CONVERSION";
    public const string InvalidAssetTransferErrorCode = "FA_INVALID_ASSET_TRANSFER";

    public const int MaximumCategoryCodeLength = 32;
    public const int MaximumAssetCodeLength = 64;
    public const int MaximumNameLength = 200;
    public const int MaximumLocationLength = 200;
    public const int MaximumCustodianLength = 200;

    public static IReadOnlyList<string> ValidateCategorySetup(AssetCategorySetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(setup.Code))
        {
            errors.Add("Asset category code is required.");
        }
        else if (setup.Code.Trim().Length > MaximumCategoryCodeLength)
        {
            errors.Add($"Asset category code must not exceed {MaximumCategoryCodeLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.Name))
        {
            errors.Add("Asset category name is required.");
        }
        else if (setup.Name.Trim().Length > MaximumNameLength)
        {
            errors.Add($"Asset category name must not exceed {MaximumNameLength} characters.");
        }

        if (setup.DefaultUsefulLifeMonths <= 0)
        {
            errors.Add("Default useful life in months must be greater than zero.");
        }

        ValidateDepreciationMethodAndRate(
            setup.DefaultDepreciationMethod,
            setup.DecliningBalanceRatePercent,
            errors);

        ValidateRequiredGlBinding(setup.AssetCostAccount, "Asset cost", errors);
        ValidateRequiredGlBinding(setup.AccumulatedDepreciationAccount, "Accumulated depreciation", errors);
        ValidateRequiredGlBinding(setup.DepreciationExpenseAccount, "Depreciation expense", errors);
        ValidateRequiredGlBinding(setup.DisposalGainAccount, "Disposal gain", errors);
        ValidateRequiredGlBinding(setup.DisposalLossAccount, "Disposal loss", errors);
        ValidateRequiredGlBinding(setup.ImpairmentLossAccount, "Impairment loss", errors);

        return errors;
    }

    public static void EnsureValidCategorySetup(AssetCategorySetup setup)
    {
        var errors = ValidateCategorySetup(setup);
        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidCategorySetupErrorCode,
                string.Join(" ", errors));
        }
    }

    public static IReadOnlyList<string> ValidateAssetAcquisition(FixedAssetAcquisitionSetup setup)
    {
        ArgumentNullException.ThrowIfNull(setup);

        var errors = new List<string>();

        if (string.IsNullOrWhiteSpace(setup.AssetCode))
        {
            errors.Add("Asset code is required.");
        }
        else if (setup.AssetCode.Trim().Length > MaximumAssetCodeLength)
        {
            errors.Add($"Asset code must not exceed {MaximumAssetCodeLength} characters.");
        }

        if (string.IsNullOrWhiteSpace(setup.Name))
        {
            errors.Add("Asset name is required.");
        }
        else if (setup.Name.Trim().Length > MaximumNameLength)
        {
            errors.Add($"Asset name must not exceed {MaximumNameLength} characters.");
        }

        if (setup.AcquisitionDate == default)
        {
            errors.Add("Acquisition date is required.");
        }

        if (setup.InServiceDate == default)
        {
            errors.Add("In-service date is required.");
        }

        if (setup.AcquisitionDate != default &&
            setup.InServiceDate != default &&
            setup.AcquisitionDate > setup.InServiceDate)
        {
            errors.Add("Acquisition date must be on or before the in-service date.");
        }

        if (setup.AcquisitionCostBase <= 0m)
        {
            errors.Add("Acquisition cost in base currency must be greater than zero.");
        }

        if (setup.SalvageValueBase < 0m)
        {
            errors.Add("Salvage value in base currency must be non-negative.");
        }
        else if (setup.AcquisitionCostBase > 0m && setup.SalvageValueBase > setup.AcquisitionCostBase)
        {
            errors.Add("Salvage value in base currency must not exceed acquisition cost.");
        }

        if (setup.UsefulLifeMonths <= 0)
        {
            errors.Add("Useful life in months must be greater than zero.");
        }

        ValidateDepreciationMethodAndRate(
            setup.DepreciationMethod,
            setup.DecliningBalanceRatePercent,
            errors);

        if (setup.AssetId.HasValue && setup.AssetId.Value == Guid.Empty)
        {
            errors.Add("Asset ID must not be empty when specified.");
        }

        if (setup.ParentAssetId.HasValue)
        {
            if (setup.ParentAssetId.Value == Guid.Empty)
            {
                errors.Add("Parent asset ID must not be empty when specified.");
            }
            else if (setup.AssetId.HasValue && setup.ParentAssetId.Value == setup.AssetId.Value)
            {
                errors.Add("An asset cannot reference itself as its parent component asset.");
            }
        }

        ValidateOptionalGuid(setup.BranchId, "Branch ID", errors);
        ValidateOptionalGuid(setup.CostCenterId, "Cost center ID", errors);
        ValidateOptionalGuid(setup.ProjectId, "Project ID", errors);
        ValidateOptionalGuid(setup.DepartmentId, "Department ID", errors);

        if (setup.Location is not null && setup.Location.Trim().Length > MaximumLocationLength)
        {
            errors.Add($"Asset location must not exceed {MaximumLocationLength} characters.");
        }

        if (setup.Custodian is not null && setup.Custodian.Trim().Length > MaximumCustodianLength)
        {
            errors.Add($"Asset custodian must not exceed {MaximumCustodianLength} characters.");
        }

        return errors;
    }

    public static void EnsureValidAssetAcquisition(FixedAssetAcquisitionSetup setup)
    {
        var errors = ValidateAssetAcquisition(setup);
        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidAssetAcquisitionErrorCode,
                string.Join(" ", errors));
        }
    }

    public static FixedAssetAcquisitionConversionResult ConvertAcquisitionCostToBase(
        CurrencyAmount transactionAmount,
        CurrencyDefinition transactionCurrency,
        CurrencyDefinition baseCurrency,
        ExchangeRateQuote? quote = null)
    {
        ArgumentNullException.ThrowIfNull(transactionAmount);
        ArgumentNullException.ThrowIfNull(transactionCurrency);
        ArgumentNullException.ThrowIfNull(baseCurrency);

        if (transactionAmount.Amount <= 0m)
        {
            throw new FixedAssetDomainException(
                InvalidCurrencyConversionErrorCode,
                "Acquisition transaction amount must be greater than zero.");
        }

        if (string.Equals(transactionCurrency.Code, baseCurrency.Code, StringComparison.Ordinal))
        {
            var sameCurrencyErrors = new List<string>();
            sameCurrencyErrors.AddRange(CurrencyRules.Validate(transactionCurrency));
            sameCurrencyErrors.AddRange(CurrencyRules.Validate(baseCurrency));

            if (!string.Equals(transactionAmount.CurrencyCode, transactionCurrency.Code, StringComparison.Ordinal))
            {
                sameCurrencyErrors.Add("Transaction amount currency must match the transaction currency definition.");
            }

            if (transactionCurrency.Scale <= CurrencyRules.MaximumCurrencyScale &&
                !CurrencyRules.HasScale(transactionAmount.Amount, transactionCurrency.Scale))
            {
                sameCurrencyErrors.Add(
                    $"Transaction amount must not exceed {transactionCurrency.Scale} decimal places.");
            }

            if (quote is not null)
            {
                sameCurrencyErrors.Add("An exchange-rate quote must not be provided when acquiring in base currency.");
            }

            if (sameCurrencyErrors.Count > 0)
            {
                throw new FixedAssetDomainException(
                    InvalidCurrencyConversionErrorCode,
                    string.Join(" ", sameCurrencyErrors));
            }

            var roundedBase = CurrencyRules.RoundMonetary(transactionAmount.Amount, baseCurrency.Scale);
            return new FixedAssetAcquisitionConversionResult(
                transactionAmount,
                new CurrencyAmount(baseCurrency.Code, roundedBase),
                1m,
                null);
        }

        if (quote is null)
        {
            throw new FixedAssetDomainException(
                InvalidCurrencyConversionErrorCode,
                "An exchange-rate quote is required when acquiring an asset in a foreign currency.");
        }

        var evaluation = CurrencyMath.ConvertToBase(
            transactionAmount,
            transactionCurrency,
            baseCurrency,
            quote);

        if (!evaluation.IsValid || evaluation.Result is null)
        {
            throw new FixedAssetDomainException(
                InvalidCurrencyConversionErrorCode,
                string.Join(" ", evaluation.Errors));
        }

        if (evaluation.Result.BaseAmount.Amount <= 0m)
        {
            throw new FixedAssetDomainException(
                InvalidCurrencyConversionErrorCode,
                "Converted base currency acquisition cost must be greater than zero.");
        }

        return new FixedAssetAcquisitionConversionResult(
            evaluation.Result.TransactionAmount,
            evaluation.Result.BaseAmount,
            evaluation.Result.Quote.Rate,
            evaluation.Result.Quote.EffectiveDate);
    }

    public static IReadOnlyList<string> ValidateTransfer(FixedAssetTransferRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var errors = new List<string>();

        if (request.AssetStatus is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            errors.Add("Only active or fully depreciated assets can be transferred.");
        }

        if (request.InServiceDate == default)
        {
            errors.Add("Asset in-service date is required.");
        }

        if (request.TransferDate == default)
        {
            errors.Add("Transfer date is required.");
        }

        if (request.InServiceDate != default &&
            request.TransferDate != default &&
            request.TransferDate < request.InServiceDate)
        {
            errors.Add("Transfer date must be on or after the asset in-service date.");
        }

        ValidateOptionalGuid(request.TargetBranchId, "Target branch ID", errors);
        ValidateOptionalGuid(request.TargetCostCenterId, "Target cost center ID", errors);
        ValidateOptionalGuid(request.TargetProjectId, "Target project ID", errors);
        ValidateOptionalGuid(request.TargetDepartmentId, "Target department ID", errors);

        if (request.TargetLocation is not null && request.TargetLocation.Trim().Length > MaximumLocationLength)
        {
            errors.Add($"Target location must not exceed {MaximumLocationLength} characters.");
        }

        if (request.TargetCustodian is not null && request.TargetCustodian.Trim().Length > MaximumCustodianLength)
        {
            errors.Add($"Target custodian must not exceed {MaximumCustodianLength} characters.");
        }

        var hasChange =
            request.CurrentBranchId != request.TargetBranchId ||
            request.CurrentCostCenterId != request.TargetCostCenterId ||
            request.CurrentProjectId != request.TargetProjectId ||
            request.CurrentDepartmentId != request.TargetDepartmentId ||
            !string.Equals(
                NormalizeOptionalText(request.CurrentLocation),
                NormalizeOptionalText(request.TargetLocation),
                StringComparison.Ordinal) ||
            !string.Equals(
                NormalizeOptionalText(request.CurrentCustodian),
                NormalizeOptionalText(request.TargetCustodian),
                StringComparison.Ordinal);

        if (!hasChange)
        {
            errors.Add("Asset transfer must change at least one dimension, location, or custodian.");
        }

        return errors;
    }

    public static void EnsureValidTransfer(FixedAssetTransferRequest request)
    {
        var errors = ValidateTransfer(request);
        if (errors.Count > 0)
        {
            throw new FixedAssetDomainException(
                InvalidAssetTransferErrorCode,
                string.Join(" ", errors));
        }
    }

    private static void ValidateDepreciationMethodAndRate(
        DepreciationMethod method,
        decimal? decliningBalanceRatePercent,
        List<string> errors)
    {
        if (!Enum.IsDefined(method))
        {
            errors.Add($"Depreciation method '{method}' is not supported.");
            return;
        }

        if (method == DepreciationMethod.DecliningBalance)
        {
            if (!decliningBalanceRatePercent.HasValue ||
                decliningBalanceRatePercent.Value <= 0m ||
                decliningBalanceRatePercent.Value > 100m)
            {
                errors.Add(
                    "Declining balance rate percent must be greater than 0 and less than or equal to 100.");
            }
        }
        else if (decliningBalanceRatePercent.HasValue)
        {
            errors.Add(
                "Declining balance rate percent must not be specified for straight-line depreciation.");
        }
    }

    private static void ValidateRequiredGlBinding(
        FixedAssetGlAccountBinding? binding,
        string accountRole,
        List<string> errors)
    {
        if (binding is null)
        {
            errors.Add($"{accountRole} GL account is required.");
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

    private static void ValidateOptionalGuid(Guid? value, string fieldName, List<string> errors)
    {
        if (value.HasValue && value.Value == Guid.Empty)
        {
            errors.Add($"{fieldName} must not be empty when specified.");
        }
    }

    private static string? NormalizeOptionalText(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
