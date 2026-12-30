using System.Buffers.Binary;
using System.Globalization;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Application.FixedAssets;

public sealed class FixedAssetsService(
    IFixedAssetsStore store,
    TimeProvider? timeProvider = null,
    WorkflowApprovalGate? workflowApprovalGate = null) : IFixedAssetsService
{
    public const string PermissionDeniedErrorCode = "FA_PERMISSION_DENIED";
    public const string WorkflowApprovalRequiredErrorCode = "FA_WORKFLOW_APPROVAL_REQUIRED";
    public const string ImpairmentWorkflowPolicyKey = "fixed-asset-impairment";
    public const string DisposalWorkflowPolicyKey = "fixed-asset-disposal";
    public const string AssetWorkflowSubjectType = "FixedAsset";
    public const string CompanyNotFoundErrorCode = "FA_COMPANY_NOT_FOUND";
    public const string CategoryNotFoundErrorCode = "FA_CATEGORY_NOT_FOUND";
    public const string CategoryInactiveErrorCode = "FA_CATEGORY_INACTIVE";
    public const string AssetNotFoundErrorCode = "FA_ASSET_NOT_FOUND";
    public const string GlAccountNotFoundErrorCode = "FA_GL_ACCOUNT_NOT_FOUND";
    public const string GlAccountInvalidErrorCode = "FA_GL_ACCOUNT_INVALID";
    public const string CurrencyNotFoundErrorCode = "FA_CURRENCY_NOT_FOUND";
    public const string InvalidCommandErrorCode = "FA_INVALID_COMMAND";
    public const string InvalidRowVersionErrorCode = "FA_INVALID_ROW_VERSION";
    public const string NoEligibleAssetsForPeriodErrorCode = "FA_NO_ELIGIBLE_ASSETS_FOR_PERIOD";
    public const string ExchangeRateMismatchErrorCode = "FA_EXCHANGE_RATE_MISMATCH";
    public const string ControlAccountNotAllowedErrorCode = "FIXED_ASSET_CONTROL_ACCOUNT_NOT_ALLOWED";

    private readonly IFixedAssetsStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;
    private readonly WorkflowApprovalGate? _workflowApprovalGate = workflowApprovalGate;

    public static WorkflowPayloadBinding BuildImpairmentWorkflowBinding(
        byte[] rowVersion,
        long assetId,
        DateOnly impairmentDate,
        decimal impairmentAmountBase) =>
        WorkflowPayloadBindingFactory.Create(
            rowVersion,
            [
                "impairment",
                assetId.ToString(CultureInfo.InvariantCulture),
                impairmentDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                impairmentAmountBase.ToString(CultureInfo.InvariantCulture)
            ]);

    public static WorkflowPayloadBinding BuildDisposalWorkflowBinding(
        byte[] rowVersion,
        long assetId,
        DateOnly disposalDate,
        AssetDisposalKind disposalKind,
        decimal proceedsBase) =>
        WorkflowPayloadBindingFactory.Create(
            rowVersion,
            [
                "disposal",
                assetId.ToString(CultureInfo.InvariantCulture),
                disposalDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
                disposalKind.ToString(),
                proceedsBase.ToString(CultureInfo.InvariantCulture)
            ]);

    public async Task<AssetCategoryView> CreateCategoryAsync(
        FixedAssetActor actor,
        CreateAssetCategoryCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);

        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var assetCostAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.AssetCostAccountId,
            "Asset cost",
            cancellationToken);
        var accumDeprAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.AccumulatedDepreciationAccountId,
            "Accumulated depreciation",
            cancellationToken);
        var deprExpenseAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.DepreciationExpenseAccountId,
            "Depreciation expense",
            cancellationToken);
        var disposalGainAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.DisposalGainAccountId,
            "Disposal gain",
            cancellationToken);
        var disposalLossAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.DisposalLossAccountId,
            "Disposal loss",
            cancellationToken);
        var impairmentLossAccount = await RequireGlAccountBindingAsync(
            actor.CompanyId,
            command.ImpairmentLossAccountId,
            "Impairment loss",
            cancellationToken);

        var setup = new AssetCategorySetup(
            command.Code,
            command.Name,
            command.DefaultUsefulLifeMonths,
            command.DefaultDepreciationMethod,
            command.DefaultDecliningBalanceRatePercent,
            assetCostAccount,
            accumDeprAccount,
            deprExpenseAccount,
            disposalGainAccount,
            disposalLossAccount,
            impairmentLossAccount);
        FixedAssetMasterRules.EnsureValidCategorySetup(setup);

        var now = _timeProvider.GetUtcNow();
        var record = new FixedAssetCategoryRecord
        {
            CompanyId = actor.CompanyId,
            Code = command.Code.Trim(),
            Name = command.Name.Trim(),
            DefaultUsefulLifeMonths = command.DefaultUsefulLifeMonths,
            DefaultDepreciationMethod = (byte)command.DefaultDepreciationMethod,
            DefaultDecliningBalanceRatePercent = command.DefaultDecliningBalanceRatePercent,
            AssetCostAccountId = command.AssetCostAccountId,
            AccumulatedDepreciationAccountId = command.AccumulatedDepreciationAccountId,
            DepreciationExpenseAccountId = command.DepreciationExpenseAccountId,
            DisposalGainAccountId = command.DisposalGainAccountId,
            DisposalLossAccountId = command.DisposalLossAccountId,
            ImpairmentLossAccountId = command.ImpairmentLossAccountId,
            IsActive = true,
            CreatedAtUtc = now,
            UpdatedAtUtc = now
        };

        var created = await _store.CreateCategoryAsync(
            record,
            actor.UserId,
            actor.ClientMachine,
            cancellationToken);
        return MapCategoryView(created);
    }

    public async Task<IReadOnlyList<AssetCategoryView>> ListCategoriesAsync(
        FixedAssetActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.FixedAssetsView);

        var categories = await _store.ListCategoriesAsync(actor.CompanyId, cancellationToken);
        return categories.Select(MapCategoryView).ToArray();
    }

    public async Task<FixedAssetView> CapitalizeAssetAsync(
        FixedAssetActor actor,
        CapitalizeFixedAssetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Description, "Capitalization description is required.");

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var category = await RequireActiveCategoryAsync(actor.CompanyId, command.CategoryId, cancellationToken);
        await RequirePostingGlAccountAsync(actor.CompanyId, command.OffsetAccountId, "Offset", cancellationToken);

        var normalizedCurrency = NormalizeCurrencyCode(command.CurrencyCode);
        var txCurrencyInfo = await ResolveCurrencyAsync(actor.CompanyId, normalizedCurrency, company, cancellationToken);

        var txCurrencyDef = new CurrencyDefinition(txCurrencyInfo.Code, txCurrencyInfo.Scale);
        var baseCurrencyDef = new CurrencyDefinition(company.BaseCurrencyCode, company.BaseCurrencyScale);

        ExchangeRateQuote? quote = null;
        if (string.Equals(txCurrencyDef.Code, baseCurrencyDef.Code, StringComparison.Ordinal))
        {
            if (command.ExchangeRate != 1m)
            {
                throw new FixedAssetDomainException(
                    FixedAssetMasterRules.InvalidCurrencyConversionErrorCode,
                    "Exchange rate must be 1 when acquiring a fixed asset in base currency.");
            }
        }
        else
        {
            var activeRate = await _store.GetActiveExchangeRateAsync(
                actor.CompanyId,
                txCurrencyDef.Code,
                baseCurrencyDef.Code,
                command.AcquisitionDate,
                cancellationToken);
            if (activeRate.HasValue && command.ExchangeRate != activeRate.Value)
            {
                throw new FixedAssetDomainException(
                    ExchangeRateMismatchErrorCode,
                    $"Exchange rate {command.ExchangeRate} for {txCurrencyDef.Code}/{baseCurrencyDef.Code} does not match the active registered rate {activeRate.Value} on or before {command.AcquisitionDate:yyyy-MM-dd}.");
            }

            quote = new ExchangeRateQuote(
                txCurrencyDef.Code,
                baseCurrencyDef.Code,
                command.ExchangeRate,
                command.AcquisitionDate,
                "FixedAssetCapitalization",
                null);
        }

        var conversion = FixedAssetMasterRules.ConvertAcquisitionCostToBase(
            new CurrencyAmount(txCurrencyDef.Code, command.AcquisitionCostTransaction),
            txCurrencyDef,
            baseCurrencyDef,
            quote);

        var usefulLifeMonths = command.UsefulLifeMonths ?? category.DefaultUsefulLifeMonths;
        var method = command.DepreciationMethod ?? (DepreciationMethod)category.DefaultDepreciationMethod;
        var decliningRate = command.DecliningBalanceRatePercent
            ?? (method == DepreciationMethod.DecliningBalance
                ? category.DefaultDecliningBalanceRatePercent
                : null);

        var acquisitionSetup = new FixedAssetAcquisitionSetup(
            AssetCode: command.AssetCode,
            Name: command.Name,
            AcquisitionDate: command.AcquisitionDate,
            InServiceDate: command.InServiceDate,
            AcquisitionCostBase: conversion.BaseAmount.Amount,
            SalvageValueBase: command.SalvageValueBase,
            UsefulLifeMonths: usefulLifeMonths,
            DepreciationMethod: method,
            DecliningBalanceRatePercent: decliningRate,
            ParentAssetId: command.ParentAssetId.HasValue ? ToDeterministicGuid(command.ParentAssetId.Value) : null,
            AssetId: null,
            BranchId: command.BranchId.HasValue ? ToDeterministicGuid(command.BranchId.Value) : null,
            CostCenterId: command.CostCenterId.HasValue ? ToDeterministicGuid(command.CostCenterId.Value) : null,
            ProjectId: command.ProjectId.HasValue ? ToDeterministicGuid(command.ProjectId.Value) : null,
            DepartmentId: command.DepartmentId.HasValue ? ToDeterministicGuid(command.DepartmentId.Value) : null,
            Location: command.Location,
            Custodian: command.CustodianName);
        FixedAssetMasterRules.EnsureValidAssetAcquisition(acquisitionSetup);

        var details = await _store.CapitalizeAssetAsync(
            actor.CompanyId,
            command.CommandId,
            category,
            command.AssetCode.Trim(),
            command.Name.Trim(),
            command.ParentAssetId,
            NormalizeOptional(command.SerialNumber),
            NormalizeOptional(command.Location),
            NormalizeOptional(command.CustodianName),
            command.BranchId,
            command.DepartmentId,
            command.CostCenterId,
            command.ProjectId,
            command.SupplierDocumentLineId,
            command.AcquisitionDate,
            command.InServiceDate,
            txCurrencyDef.Code,
            command.AcquisitionCostTransaction,
            conversion.ExchangeRate,
            conversion.BaseAmount.Amount,
            CurrencyRules.RoundMonetary(command.SalvageValueBase, company.BaseCurrencyScale),
            usefulLifeMonths,
            method,
            decliningRate,
            command.OffsetAccountId,
            company.BaseCurrencyCode,
            command.Description.Trim(),
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapAssetView(details);
    }

    public async Task<IReadOnlyList<FixedAssetView>> ListAssetsAsync(
        FixedAssetActor actor,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.FixedAssetsView);

        var assets = await _store.ListAssetsAsync(actor.CompanyId, cancellationToken);
        return assets.Select(MapAssetView).ToArray();
    }

    public async Task<FixedAssetView?> GetAssetAsync(
        FixedAssetActor actor,
        long assetId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.FixedAssetsView);

        var details = await _store.GetAssetByIdAsync(actor.CompanyId, assetId, cancellationToken);
        return details is null ? null : MapAssetView(details);
    }

    public async Task<FixedAssetView> ReverseCapitalizationAsync(
        FixedAssetActor actor,
        ReverseCapitalizationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Reason, "Reversal reason is required.");

        if (command.ReversalDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Reversal date is required.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var details = await _store.ReverseCapitalizationAsync(
            actor.CompanyId,
            command.AssetId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapAssetView(details);
    }

    public async Task<DepreciationRunView> RunPeriodDepreciationAsync(
        FixedAssetActor actor,
        RunPeriodDepreciationCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsDepreciate);
        EnsureValidCommandId(command.CommandId);

        if (command.AccountingPeriodId <= 0)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Accounting period ID must be positive.");
        }

        if (command.RunDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Depreciation run date is required.");
        }

        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var result = await _store.RunPeriodDepreciationAsync(
            actor.CompanyId,
            command.CommandId,
            command.AccountingPeriodId,
            command.RunDate,
            NormalizeOptional(command.Notes),
            company.BaseCurrencyScale,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapDepreciationRunView(result);
    }

    public async Task<DepreciationRunView> ReverseDepreciationRunAsync(
        FixedAssetActor actor,
        ReverseDepreciationRunCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsDepreciate);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Reason, "Reversal reason is required.");

        if (command.ReversalDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Reversal date is required.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var result = await _store.ReverseDepreciationRunAsync(
            actor.CompanyId,
            command.DepreciationRunId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapDepreciationRunView(result);
    }

    public async Task<AssetTransferView> TransferAssetAsync(
        FixedAssetActor actor,
        TransferFixedAssetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureRequiredText(command.Notes, "Transfer notes are required.");

        if (command.CommandId.HasValue && command.CommandId.Value == Guid.Empty)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID when provided.");
        }

        if (command.TransferDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Transfer date is required.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var transfer = await _store.TransferAssetAsync(
            actor.CompanyId,
            command.AssetId,
            command.TransferDate,
            NormalizeOptional(command.ToLocation),
            NormalizeOptional(command.ToCustodianName),
            command.ToBranchId,
            command.ToDepartmentId,
            command.ToCostCenterId,
            command.ToProjectId,
            command.Notes.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken,
            command.CommandId);

        return MapTransferView(transfer);
    }

    public async Task<AssetDisposalView> DisposeAssetAsync(
        FixedAssetActor actor,
        DisposeFixedAssetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsDispose);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Reason, "Disposal reason is required.");

        if (command.DisposalDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Disposal date is required.");
        }

        if (command.ProceedsBase < 0m)
        {
            throw new FixedAssetDomainException(
                AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                "Disposal proceeds in base currency must be non-negative.");
        }

        if (command.ProceedsBase > 0m && !command.ProceedsAccountId.HasValue)
        {
            throw new FixedAssetDomainException(
                AssetDisposalAndImpairmentCalculator.InvalidDisposalInputErrorCode,
                "Proceeds GL account is required when disposal proceeds are greater than zero.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        if (command.ProceedsAccountId.HasValue)
        {
            await RequirePostingGlAccountAsync(
                actor.CompanyId,
                command.ProceedsAccountId.Value,
                "Proceeds",
                cancellationToken);
        }

        var occurredAtUtc = _timeProvider.GetUtcNow();
        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            DisposalWorkflowPolicyKey,
            AssetWorkflowSubjectType,
            command.AssetId,
            BuildDisposalWorkflowBinding(
                expectedRowVersion,
                command.AssetId,
                command.DisposalDate,
                command.DisposalKind,
                command.ProceedsBase),
            occurredAtUtc,
            cancellationToken);

        var disposal = await _store.DisposeAssetAsync(
            actor.CompanyId,
            command.AssetId,
            command.CommandId,
            command.DisposalDate,
            command.DisposalKind,
            command.ProceedsBase,
            command.ProceedsAccountId,
            command.Reason.Trim(),
            expectedRowVersion,
            company.BaseCurrencyScale,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);

        return MapDisposalView(disposal);
    }

    public async Task<AssetDisposalView> ReverseDisposalAsync(
        FixedAssetActor actor,
        ReverseDisposalCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsDispose);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Reason, "Reversal reason is required.");

        if (command.ReversalDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Reversal date is required.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var disposal = await _store.ReverseDisposalAsync(
            actor.CompanyId,
            command.DisposalId,
            command.CommandId,
            command.ReversalDate,
            command.Reason.Trim(),
            expectedRowVersion,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);

        return MapDisposalView(disposal);
    }

    public async Task<AssetImpairmentView> ImpairAssetAsync(
        FixedAssetActor actor,
        ImpairFixedAssetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureValidCommandId(command.CommandId);
        EnsureRequiredText(command.Reason, "Impairment reason is required.");

        if (command.ImpairmentDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "Impairment date is required.");
        }

        if (command.ImpairmentAmountBase <= 0m)
        {
            throw new FixedAssetDomainException(
                AssetDisposalAndImpairmentCalculator.InvalidImpairmentInputErrorCode,
                "Impairment amount in base currency must be greater than zero.");
        }

        var expectedRowVersion = DecodeRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);

        var occurredAtUtc = _timeProvider.GetUtcNow();
        await EnsureWorkflowApprovedIfRequiredAsync(
            actor.CompanyId,
            ImpairmentWorkflowPolicyKey,
            AssetWorkflowSubjectType,
            command.AssetId,
            BuildImpairmentWorkflowBinding(
                expectedRowVersion,
                command.AssetId,
                command.ImpairmentDate,
                command.ImpairmentAmountBase),
            occurredAtUtc,
            cancellationToken);

        var impairment = await _store.ImpairAssetAsync(
            actor.CompanyId,
            command.AssetId,
            command.CommandId,
            command.ImpairmentDate,
            command.ImpairmentAmountBase,
            command.Reason.Trim(),
            expectedRowVersion,
            company.BaseCurrencyScale,
            actor.UserId,
            occurredAtUtc,
            actor.ClientMachine,
            cancellationToken);

        return MapImpairmentView(impairment);
    }

    public async Task<FixedAssetRegisterReportView> GetRegisterReportAsync(
        FixedAssetActor actor,
        DateOnly asOfDate,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.FixedAssetsView);

        if (asOfDate == default)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "As-of date is required for the fixed asset register report.");
        }

        var data = await _store.LoadRegisterReportDataAsync(actor.CompanyId, asOfDate, cancellationToken);
        if (data is null)
        {
            throw new FixedAssetDomainException(
                CompanyNotFoundErrorCode,
                $"Company {actor.CompanyId} was not found.");
        }

        var summaryItems = new List<AssetRegisterSummaryItemView>(data.Assets.Count);
        var activeCount = 0;
        var subledgerTotalCost = 0m;
        var subledgerTotalAccumDepr = 0m;

        foreach (var row in data.Assets)
        {
            var status = (FixedAssetStatus)row.Asset.Status;
            if (status is FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated)
            {
                activeCount++;
                subledgerTotalCost += row.Asset.AcquisitionCostBase;
                subledgerTotalAccumDepr += row.Asset.AccumulatedDepreciationBase;
            }

            summaryItems.Add(new AssetRegisterSummaryItemView(
                row.Asset.Id,
                row.Asset.AssetCode,
                row.Asset.Name,
                row.CategoryCode,
                status.ToString(),
                row.Asset.InServiceDate,
                row.Asset.AcquisitionCostBase,
                row.Asset.AccumulatedDepreciationBase,
                row.ImpairmentTotalBase,
                row.Asset.NetBookValueBase,
                row.Asset.SalvageValueBase));
        }

        var proof = AssetDisposalAndImpairmentCalculator.EvaluateGlReconciliation(
            subledgerTotalCost,
            subledgerTotalAccumDepr,
            data.GlAssetCostBalanceBase,
            data.GlAccumulatedDepreciationBalanceBase,
            data.Company.BaseCurrencyScale);

        return new FixedAssetRegisterReportView(
            AsOfDate: asOfDate,
            BaseCurrencyCode: data.Company.BaseCurrencyCode,
            TotalAssetCount: summaryItems.Count,
            ActiveAssetCount: activeCount,
            SubledgerTotalCostBase: proof.SubledgerTotalCost,
            SubledgerTotalAccumulatedDepreciationBase: proof.SubledgerTotalAccumulatedDepreciation,
            SubledgerTotalNetBookValueBase: proof.SubledgerTotalNetBookValue,
            GlAssetCostBalanceBase: proof.GlAssetCostBalance,
            GlAccumulatedDepreciationBalanceBase: proof.GlAccumulatedDepreciationBalance,
            CostDifferenceBase: proof.CostDifference,
            AccumulatedDepreciationDifferenceBase: proof.AccumulatedDepreciationDifference,
            NetBookValueDifferenceBase: proof.NetBookValueDifference,
            IsReconciled: proof.IsReconciled,
            Assets: summaryItems);
    }

    private async Task<FixedAssetCompanyContext> RequireCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        var company = await _store.GetCompanyContextAsync(companyId, cancellationToken);
        if (company is null)
        {
            throw new FixedAssetDomainException(
                CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }

        return company;
    }

    private async Task<FixedAssetCategoryRecord> RequireActiveCategoryAsync(
        long companyId,
        long categoryId,
        CancellationToken cancellationToken)
    {
        var category = await _store.GetCategoryByIdAsync(companyId, categoryId, cancellationToken);
        if (category is null)
        {
            throw new FixedAssetDomainException(
                CategoryNotFoundErrorCode,
                $"Asset category {categoryId} was not found.");
        }

        if (!category.IsActive)
        {
            throw new FixedAssetDomainException(
                CategoryInactiveErrorCode,
                $"Asset category '{category.Code}' is inactive.");
        }

        return category;
    }

    private async Task<FixedAssetGlAccountBinding> RequireGlAccountBindingAsync(
        long companyId,
        long glAccountId,
        string role,
        CancellationToken cancellationToken)
    {
        var account = await _store.GetGlAccountAsync(companyId, glAccountId, cancellationToken);
        if (account is null)
        {
            throw new FixedAssetDomainException(
                GlAccountNotFoundErrorCode,
                $"{role} GL account {glAccountId} was not found.");
        }

        if (account.IsControlAccount || account.RequiresParty)
        {
            throw new FixedAssetDomainException(
                ControlAccountNotAllowedErrorCode,
                $"{role} GL account '{account.Code}' cannot be a control or party-required account.");
        }

        return new FixedAssetGlAccountBinding(
            ToDeterministicGuid(account.Id),
            account.IsActive,
            account.IsPostingAccount);
    }

    private async Task RequirePostingGlAccountAsync(
        long companyId,
        long glAccountId,
        string role,
        CancellationToken cancellationToken)
    {
        var account = await _store.GetGlAccountAsync(companyId, glAccountId, cancellationToken);
        if (account is null)
        {
            throw new FixedAssetDomainException(
                GlAccountNotFoundErrorCode,
                $"{role} GL account {glAccountId} was not found.");
        }

        if (!account.IsActive || !account.IsPostingAccount)
        {
            throw new FixedAssetDomainException(
                GlAccountInvalidErrorCode,
                $"{role} GL account '{account.Code}' must be active and postable.");
        }

        if (account.IsControlAccount || account.RequiresParty)
        {
            throw new FixedAssetDomainException(
                ControlAccountNotAllowedErrorCode,
                $"{role} GL account '{account.Code}' cannot be a control or party-required account.");
        }
    }

    private async Task<FixedAssetCurrencyInfo> ResolveCurrencyAsync(
        long companyId,
        string currencyCode,
        FixedAssetCompanyContext company,
        CancellationToken cancellationToken)
    {
        if (string.Equals(currencyCode, company.BaseCurrencyCode, StringComparison.OrdinalIgnoreCase))
        {
            return new FixedAssetCurrencyInfo(company.BaseCurrencyCode, company.BaseCurrencyScale, true);
        }

        var currency = await _store.GetCurrencyAsync(companyId, currencyCode, cancellationToken);
        if (currency is null || !currency.IsActive)
        {
            throw new FixedAssetDomainException(
                CurrencyNotFoundErrorCode,
                $"Currency '{currencyCode}' was not found or is inactive.");
        }

        return currency;
    }

    private static void EnsurePermission(FixedAssetActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new FixedAssetDomainException(
                PermissionDeniedErrorCode,
                $"Actor does not have required permission '{permission}'.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new FixedAssetDomainException(
                InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID.");
        }
    }

    private static void EnsureRequiredText(string? text, string message)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new FixedAssetDomainException(InvalidCommandErrorCode, message);
        }
    }

    private static string NormalizeCurrencyCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new FixedAssetDomainException(
                FixedAssetMasterRules.InvalidCurrencyConversionErrorCode,
                "Currency code is required.");
        }

        return code.Trim().ToUpperInvariant();
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[] DecodeRowVersion(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            throw new FixedAssetDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion is required for optimistic concurrency verification.");
        }

        try
        {
            var bytes = Convert.FromBase64String(rowVersion);
            if (bytes.Length == 0)
            {
                throw new FixedAssetDomainException(
                    InvalidRowVersionErrorCode,
                    "RowVersion must not be empty.");
            }

            return bytes;
        }
        catch (FormatException ex)
        {
            throw new FixedAssetDomainException(
                InvalidRowVersionErrorCode,
                "RowVersion is not a valid Base64 string.",
                ex);
        }
    }

    private static string EncodeRowVersion(byte[]? rowVersion) =>
        rowVersion is { Length: > 0 } ? Convert.ToBase64String(rowVersion) : string.Empty;

    private static Guid ToDeterministicGuid(long id)
    {
        Span<byte> bytes = stackalloc byte[16];
        BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
        return new Guid(bytes);
    }

    private static AssetCategoryView MapCategoryView(FixedAssetCategoryRecord record) =>
        new(
            record.Id,
            record.CompanyId,
            record.Code,
            record.Name,
            record.DefaultUsefulLifeMonths,
            ((DepreciationMethod)record.DefaultDepreciationMethod).ToString(),
            record.DefaultDecliningBalanceRatePercent,
            record.AssetCostAccountId,
            record.AccumulatedDepreciationAccountId,
            record.DepreciationExpenseAccountId,
            record.DisposalGainAccountId,
            record.DisposalLossAccountId,
            record.ImpairmentLossAccountId,
            record.IsActive,
            EncodeRowVersion(record.RowVersion));

    private static FixedAssetView MapAssetView(FixedAssetDetailsRow details) =>
        new(
            details.Asset.Id,
            details.Asset.CompanyId,
            details.Asset.AssetCode,
            details.Asset.Name,
            details.Asset.CategoryId,
            details.Asset.ParentAssetId,
            details.Asset.SerialNumber,
            details.Asset.Location,
            details.Asset.Custodian,
            details.Asset.BranchId,
            details.Asset.DepartmentId,
            details.Asset.CostCenterId,
            details.Asset.ProjectId,
            details.Asset.SupplierDocumentLineId,
            details.Asset.AcquisitionJournalEntryId,
            details.Asset.AcquisitionDate,
            details.Asset.InServiceDate,
            details.Asset.CurrencyCode,
            details.Asset.AcquisitionCostTransaction,
            details.Asset.ExchangeRate,
            details.Asset.AcquisitionCostBase,
            details.Asset.SalvageValueBase,
            details.Asset.UsefulLifeMonths,
            ((DepreciationMethod)details.Asset.DepreciationMethod).ToString(),
            details.Asset.DecliningBalanceRatePercent,
            details.Asset.AccumulatedDepreciationBase,
            details.ImpairmentTotalBase,
            details.Asset.NetBookValueBase,
            details.DepreciationPeriodsPosted,
            ((FixedAssetStatus)details.Asset.Status).ToString(),
            EncodeRowVersion(details.Asset.RowVersion));

    private static DepreciationRunView MapDepreciationRunView(FixedAssetDepreciationRunResult result) =>
        new(
            result.Run.Id,
            result.Run.RunNumber,
            result.Run.AccountingPeriodId,
            result.Run.RunDate,
            result.Run.AssetCount,
            result.Run.TotalDepreciationBase,
            result.Run.JournalEntryId,
            ((DepreciationRunStatus)result.Run.Status).ToString(),
            result.Lines
                .Select(l => new DepreciationRunLineView(
                    l.Line.Id,
                    l.Line.FixedAssetId,
                    l.AssetCode,
                    l.AssetName,
                    l.Line.DepreciationAmountBase,
                    l.Line.AccumulatedDepreciationAfterBase,
                    l.Line.NetBookValueAfterBase,
                    l.Line.WasProRata,
                    l.Line.WasCappedAtSalvage))
                .ToArray(),
            EncodeRowVersion(result.Run.RowVersion));

    private static AssetTransferView MapTransferView(FixedAssetTransferRecord record) =>
        new(
            record.Id,
            record.FixedAssetId,
            record.TransferDate,
            record.FromLocation,
            record.ToLocation,
            record.FromCustodian,
            record.ToCustodian,
            record.FromBranchId,
            record.ToBranchId,
            record.FromDepartmentId,
            record.ToDepartmentId,
            record.FromCostCenterId,
            record.ToCostCenterId,
            record.FromProjectId,
            record.ToProjectId,
            record.Reason ?? string.Empty,
            record.CreatedAtUtc);

    private static AssetDisposalView MapDisposalView(FixedAssetDisposalRecord record) =>
        new(
            record.Id,
            record.DisposalNumber,
            record.FixedAssetId,
            record.DisposalDate,
            ((AssetDisposalKind)record.DisposalKind).ToString(),
            record.ProceedsBase,
            record.AcquisitionCostBase,
            record.AccumulatedDepreciationBase,
            record.NetBookValueBase,
            record.GainOrLossBase,
            record.JournalEntryId,
            ((FixedAssetDisposalStatus)record.Status).ToString(),
            record.Notes ?? string.Empty,
            EncodeRowVersion(record.RowVersion));

    private static AssetImpairmentView MapImpairmentView(FixedAssetImpairmentRecord record) =>
        new(
            record.Id,
            record.ImpairmentNumber,
            record.FixedAssetId,
            record.ImpairmentDate,
            record.ImpairmentAmountBase,
            record.NetBookValueBeforeBase,
            record.NetBookValueAfterBase,
            record.JournalEntryId,
            ((FixedAssetImpairmentStatus)record.Status).ToString(),
            record.Reason ?? string.Empty,
            EncodeRowVersion(record.RowVersion));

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
            throw new FixedAssetDomainException(
                WorkflowApprovalRequiredErrorCode,
                gateResult.Message ?? $"An approved '{policyKey}' workflow is required before posting this fixed asset operation.");
        }
    }
}
