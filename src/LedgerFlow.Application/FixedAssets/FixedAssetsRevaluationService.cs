using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Application.FixedAssets;

public sealed record RevalueFixedAssetCommand(
    long AssetId,
    Guid CommandId,
    DateOnly RevaluationDate,
    decimal FairValue,
    long? RevaluationSurplusAccountId,
    long? RevaluationPnlAccountId,
    string? Notes,
    string? RowVersion = null);

public sealed record ReverseImpairmentCommand(
    long ImpairmentId,
    Guid CommandId,
    DateOnly ReversalDate,
    decimal RecoverableAmount,
    decimal UndepreciatedHistoricalCarryingCeiling,
    long ReversalGainAccountId,
    string Reason,
    string? RowVersion = null);

public sealed record FixedAssetRevaluationSummary(
    long Id,
    long CompanyId,
    long FixedAssetId,
    string AssetCode,
    string RevaluationNo,
    DateOnly RevaluationDate,
    decimal PreviousCarryingAmount,
    decimal FairValue,
    decimal OciDelta,
    decimal PnlDelta,
    decimal NewRevaluationSurplus,
    decimal NewPriorRevaluationLossInPnl,
    long RevaluationSurplusAccountId,
    long RevaluationPnlAccountId,
    long JournalEntryId,
    string Status,
    string? Notes,
    DateTimeOffset CreatedAtUtc,
    string RowVersion);

public sealed record FixedAssetImpairmentReversalSummary(
    long ImpairmentId,
    long CompanyId,
    long FixedAssetId,
    string AssetCode,
    string ImpairmentNumber,
    DateOnly ReversalDate,
    decimal PreviousCarryingAmount,
    decimal RecoverableAmount,
    decimal UndepreciatedHistoricalCarryingCeiling,
    decimal ReversalAmount,
    decimal NewCarryingAmount,
    decimal RemainingImpairmentBalance,
    long ReversalJournalEntryId,
    long ReversalGainAccountId,
    string Status,
    string Reason,
    DateTimeOffset ReversedAtUtc,
    string RowVersion);

public sealed record FixedAssetRevaluationAssetSnapshot(
    FixedAssetRecord Asset,
    FixedAssetCategoryRecord Category);

public sealed record FixedAssetImpairmentSnapshot(
    FixedAssetImpairmentRecord Impairment,
    FixedAssetRecord Asset,
    FixedAssetCategoryRecord Category);

public interface IFixedAssetsRevaluationStore
{
    Task<FixedAssetCompanyContext?> GetCompanyContextAsync(
        long companyId,
        CancellationToken cancellationToken);

    Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(
        long companyId,
        long glAccountId,
        CancellationToken cancellationToken);

    Task<FixedAssetRevaluationAssetSnapshot?> GetAssetSnapshotAsync(
        long companyId,
        long assetId,
        CancellationToken cancellationToken);

    Task<FixedAssetImpairmentSnapshot?> GetImpairmentSnapshotAsync(
        long companyId,
        long impairmentId,
        CancellationToken cancellationToken);

    Task<IReadOnlyList<FixedAssetRevaluationSummary>> ListRevaluationsAsync(
        long companyId,
        long? assetId,
        CancellationToken cancellationToken);

    Task<FixedAssetRevaluationSummary> RevalueAssetAsync(
        long companyId,
        long assetId,
        Guid commandId,
        DateOnly revaluationDate,
        decimal fairValue,
        long revaluationSurplusAccountId,
        long revaluationPnlAccountId,
        string? notes,
        byte[]? expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);

    Task<FixedAssetImpairmentReversalSummary> ReverseImpairmentAsync(
        long companyId,
        long impairmentId,
        Guid commandId,
        DateOnly reversalDate,
        decimal recoverableAmount,
        decimal undepreciatedHistoricalCarryingCeiling,
        long reversalGainAccountId,
        string reason,
        byte[]? expectedRowVersion,
        byte baseCurrencyScale,
        long userId,
        DateTimeOffset occurredAtUtc,
        string? clientMachine,
        CancellationToken cancellationToken);
}

public interface IFixedAssetsRevaluationService
{
    Task<IReadOnlyList<FixedAssetRevaluationSummary>> ListRevaluationsAsync(
        FixedAssetActor actor,
        long? assetId,
        CancellationToken cancellationToken);

    Task<FixedAssetRevaluationSummary> RevalueAssetAsync(
        FixedAssetActor actor,
        RevalueFixedAssetCommand command,
        CancellationToken cancellationToken);

    Task<FixedAssetImpairmentReversalSummary> ReverseImpairmentAsync(
        FixedAssetActor actor,
        ReverseImpairmentCommand command,
        CancellationToken cancellationToken);
}

public sealed class FixedAssetsRevaluationService(
    IFixedAssetsRevaluationStore store,
    TimeProvider? timeProvider = null) : IFixedAssetsRevaluationService
{
    public const string AssetNotActiveErrorCode = "FA_ASSET_NOT_ACTIVE";
    public const string ImpairmentNotFoundErrorCode = "FA_IMPAIRMENT_NOT_FOUND";
    public const string ImpairmentNotPostedErrorCode = "FA_IMPAIRMENT_NOT_POSTED";
    public const string RevaluationAccountRequiredErrorCode = "FA_REVALUATION_ACCOUNT_REQUIRED";

    private readonly IFixedAssetsRevaluationStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    public async Task<IReadOnlyList<FixedAssetRevaluationSummary>> ListRevaluationsAsync(
        FixedAssetActor actor,
        long? assetId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        EnsurePermission(actor, PermissionKeys.FixedAssetsView);

        if (assetId.HasValue && assetId.Value <= 0)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Asset ID filter must be positive when specified.");
        }

        return await _store.ListRevaluationsAsync(actor.CompanyId, assetId, cancellationToken);
    }

    public async Task<FixedAssetRevaluationSummary> RevalueAssetAsync(
        FixedAssetActor actor,
        RevalueFixedAssetCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureValidCommandId(command.CommandId);

        if (command.AssetId <= 0)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Asset ID must be positive.");
        }

        if (command.RevaluationDate == default)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Revaluation date is required.");
        }

        var expectedRowVersion = DecodeOptionalRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var snapshot = await _store.GetAssetSnapshotAsync(actor.CompanyId, command.AssetId, cancellationToken);
        if (snapshot is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.AssetNotFoundErrorCode,
                $"Fixed asset {command.AssetId} was not found.");
        }

        var asset = snapshot.Asset;
        var category = snapshot.Category;

        if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            throw new FixedAssetDomainException(
                AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' cannot be revalued from status '{(FixedAssetStatus)asset.Status}'.");
        }

        if (command.RevaluationDate < asset.InServiceDate)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidRevaluationInputErrorCode,
                "Revaluation date must be on or after the asset in-service date.");
        }

        var surplusAccountId = command.RevaluationSurplusAccountId ?? category.RevaluationSurplusAccountId;
        if (!surplusAccountId.HasValue || surplusAccountId.Value <= 0)
        {
            throw new FixedAssetDomainException(
                RevaluationAccountRequiredErrorCode,
                "A revaluation surplus (OCI) GL account must be provided or configured on the asset category.");
        }

        var pnlAccountId = command.RevaluationPnlAccountId ?? category.RevaluationGainLossAccountId;
        if (!pnlAccountId.HasValue || pnlAccountId.Value <= 0)
        {
            throw new FixedAssetDomainException(
                RevaluationAccountRequiredErrorCode,
                "A revaluation P&L gain/loss GL account must be provided or configured on the asset category.");
        }

        await RequirePostingGlAccountAsync(
            actor.CompanyId,
            surplusAccountId.Value,
            "Revaluation surplus (OCI)",
            cancellationToken);
        await RequirePostingGlAccountAsync(
            actor.CompanyId,
            pnlAccountId.Value,
            "Revaluation P&L",
            cancellationToken);

        var calculation = AssetRevaluationCalculator.CalculateRevaluation(
            new AssetRevaluationRequest(
                CurrentCarryingAmount: asset.NetBookValueBase,
                FairValue: command.FairValue,
                ExistingRevaluationSurplus: asset.CumulativeRevaluationSurplus,
                PriorRevaluationLossInPnl: asset.PriorRevaluationLossInPnl,
                CurrencyScale: company.BaseCurrencyScale));

        var totalDelta = CurrencyRules.RoundMonetary(
            calculation.NewCarryingAmount - CurrencyRules.RoundMonetary(asset.NetBookValueBase, company.BaseCurrencyScale),
            company.BaseCurrencyScale);
        var projectedAcquisitionCost = CurrencyRules.RoundMonetary(
            asset.AcquisitionCostBase + totalDelta,
            company.BaseCurrencyScale);

        if (calculation.NewCarryingAmount < asset.SalvageValueBase || projectedAcquisitionCost < asset.SalvageValueBase)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidRevaluationInputErrorCode,
                "Revalued carrying amount and adjusted acquisition cost cannot fall below the asset salvage value.");
        }

        return await _store.RevalueAssetAsync(
            actor.CompanyId,
            command.AssetId,
            command.CommandId,
            command.RevaluationDate,
            calculation.NewCarryingAmount,
            surplusAccountId.Value,
            pnlAccountId.Value,
            NormalizeOptional(command.Notes),
            expectedRowVersion,
            company.BaseCurrencyScale,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    public async Task<FixedAssetImpairmentReversalSummary> ReverseImpairmentAsync(
        FixedAssetActor actor,
        ReverseImpairmentCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(actor);
        ArgumentNullException.ThrowIfNull(command);
        EnsurePermission(actor, PermissionKeys.FixedAssetsManage);
        EnsureValidCommandId(command.CommandId);

        if (command.ImpairmentId <= 0)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Impairment ID must be positive.");
        }

        if (command.ReversalDate == default)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Reversal date is required.");
        }

        if (string.IsNullOrWhiteSpace(command.Reason))
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Impairment reversal reason is required.");
        }

        if (command.ReversalGainAccountId <= 0)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "Reversal gain GL account ID must be positive.");
        }

        var expectedRowVersion = DecodeOptionalRowVersion(command.RowVersion);
        var company = await RequireCompanyAsync(actor.CompanyId, cancellationToken);
        var snapshot = await _store.GetImpairmentSnapshotAsync(actor.CompanyId, command.ImpairmentId, cancellationToken);
        if (snapshot is null)
        {
            throw new FixedAssetDomainException(
                ImpairmentNotFoundErrorCode,
                $"Fixed asset impairment {command.ImpairmentId} was not found.");
        }

        var impairment = snapshot.Impairment;
        var asset = snapshot.Asset;

        if ((FixedAssetImpairmentStatus)impairment.Status != FixedAssetImpairmentStatus.Posted)
        {
            throw new FixedAssetDomainException(
                ImpairmentNotPostedErrorCode,
                $"Fixed asset impairment '{impairment.ImpairmentNumber}' is not in Posted status.");
        }

        if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
        {
            throw new FixedAssetDomainException(
                AssetNotActiveErrorCode,
                $"Fixed asset '{asset.AssetCode}' cannot reverse impairment from status '{(FixedAssetStatus)asset.Status}'.");
        }

        if (command.ReversalDate < impairment.ImpairmentDate)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode,
                "Impairment reversal date must be on or after the original impairment date.");
        }

        await RequirePostingGlAccountAsync(
            actor.CompanyId,
            command.ReversalGainAccountId,
            "Impairment reversal gain",
            cancellationToken);

        var cumulativeImpairmentBalance = asset.CumulativeImpairment > 0m
            ? asset.CumulativeImpairment
            : impairment.ImpairmentAmountBase;

        var calculation = AssetRevaluationCalculator.CalculateImpairmentReversal(
            new AssetImpairmentReversalRequest(
                CurrentCarryingAmount: asset.NetBookValueBase,
                RecoverableAmount: command.RecoverableAmount,
                CumulativeImpairmentBalance: cumulativeImpairmentBalance,
                UndepreciatedHistoricalCarryingCeiling: command.UndepreciatedHistoricalCarryingCeiling,
                CurrencyScale: company.BaseCurrencyScale));

        if (calculation.ReversalAmount <= 0m)
        {
            throw new FixedAssetDomainException(
                AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode,
                "Calculated impairment reversal amount must be greater than zero.");
        }

        return await _store.ReverseImpairmentAsync(
            actor.CompanyId,
            command.ImpairmentId,
            command.CommandId,
            command.ReversalDate,
            command.RecoverableAmount,
            command.UndepreciatedHistoricalCarryingCeiling,
            command.ReversalGainAccountId,
            command.Reason.Trim(),
            expectedRowVersion,
            company.BaseCurrencyScale,
            actor.UserId,
            _timeProvider.GetUtcNow(),
            actor.ClientMachine,
            cancellationToken);
    }

    private async Task<FixedAssetCompanyContext> RequireCompanyAsync(
        long companyId,
        CancellationToken cancellationToken)
    {
        var company = await _store.GetCompanyContextAsync(companyId, cancellationToken);
        if (company is null)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.CompanyNotFoundErrorCode,
                $"Company {companyId} was not found.");
        }

        return company;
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
                FixedAssetsService.GlAccountNotFoundErrorCode,
                $"{role} GL account {glAccountId} was not found.");
        }

        if (!account.IsActive || !account.IsPostingAccount)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.GlAccountInvalidErrorCode,
                $"{role} GL account '{account.Code}' must be active and postable.");
        }

        if (account.IsControlAccount || account.RequiresParty)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.ControlAccountNotAllowedErrorCode,
                $"{role} GL account '{account.Code}' cannot be a control or party-required account.");
        }
    }

    private static void EnsurePermission(FixedAssetActor actor, string permission)
    {
        if (!actor.HasPermission(permission))
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.PermissionDeniedErrorCode,
                $"Actor does not have required permission '{permission}'.");
        }
    }

    private static void EnsureValidCommandId(Guid commandId)
    {
        if (commandId == Guid.Empty)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidCommandErrorCode,
                "CommandId must be a non-empty GUID.");
        }
    }

    private static string? NormalizeOptional(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static byte[]? DecodeOptionalRowVersion(string? rowVersion)
    {
        if (string.IsNullOrWhiteSpace(rowVersion))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(rowVersion);
            if (bytes.Length == 0)
            {
                throw new FixedAssetDomainException(
                    FixedAssetsService.InvalidRowVersionErrorCode,
                    "RowVersion must not be empty.");
            }

            return bytes;
        }
        catch (FormatException ex)
        {
            throw new FixedAssetDomainException(
                FixedAssetsService.InvalidRowVersionErrorCode,
                "RowVersion is not a valid Base64 string.",
                ex);
        }
    }
}
