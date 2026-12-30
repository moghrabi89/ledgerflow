using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Security;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;

namespace LedgerFlow.Application.Tests.FixedAssets;

public sealed class FixedAssetsRevaluationServiceTests
{
    private const long CompanyId = 401;
    private const long UserId = 71;
    private const string ClientMachine = "FA-REVAL-TEST";

    private const long AssetCostGlId = 1501;
    private const long AccumDeprGlId = 1509;
    private const long AccumImpairmentGlId = 1510;
    private const long RevalSurplusOciGlId = 3201;
    private const long RevalPnlGlId = 4910;
    private const long ReversalGainGlId = 4911;
    private const long InactiveGlId = 9998;
    private const long ControlGlId = 9999;

    private static readonly FixedAssetActor ManageActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView,
            PermissionKeys.FixedAssetsManage
        },
        ClientMachine);

    private static readonly FixedAssetActor ViewOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView
        },
        ClientMachine);

    [Fact]
    public async Task RevalueAssetUpwardRecognizesOciSurplusAndUpdatesBalances()
    {
        var (store, service) = CreateHarness();
        var asset = store.SeedAsset(
            assetCode: "FA-BLD-01",
            acquisitionCost: 100_000.000m,
            accumulatedDepreciation: 20_000.000m,
            salvageValue: 10_000.000m);

        var result = await service.RevalueAssetAsync(
            ManageActor,
            new RevalueFixedAssetCommand(
                AssetId: asset.Id,
                CommandId: Guid.NewGuid(),
                RevaluationDate: new DateOnly(2026, 6, 30),
                FairValue: 95_000.000m,
                RevaluationSurplusAccountId: RevalSurplusOciGlId,
                RevaluationPnlAccountId: RevalPnlGlId,
                Notes: "Independent appraisal uplift"),
            CancellationToken.None);

        Assert.Equal(80_000.000m, result.PreviousCarryingAmount);
        Assert.Equal(95_000.000m, result.FairValue);
        Assert.Equal(15_000.000m, result.OciDelta);
        Assert.Equal(0.000m, result.PnlDelta);
        Assert.Equal(15_000.000m, result.NewRevaluationSurplus);
        Assert.Equal(0.000m, result.NewPriorRevaluationLossInPnl);
        Assert.Equal("Posted", result.Status);

        var updatedAsset = store.GetAsset(asset.Id);
        Assert.Equal(115_000.000m, updatedAsset.AcquisitionCostBase);
        Assert.Equal(95_000.000m, updatedAsset.NetBookValueBase);
        Assert.Equal(15_000.000m, updatedAsset.CumulativeRevaluationSurplus);

        var listed = await service.ListRevaluationsAsync(ViewOnlyActor, asset.Id, CancellationToken.None);
        Assert.Single(listed);
        Assert.Equal(result.RevaluationNo, listed[0].RevaluationNo);
    }

    [Fact]
    public async Task RevalueAssetDownwardReducesOciSurplusFirstThenRecognizesPnlLoss()
    {
        var (store, service) = CreateHarness();
        var asset = store.SeedAsset(
            assetCode: "FA-BLD-02",
            acquisitionCost: 115_000.000m,
            accumulatedDepreciation: 20_000.000m,
            salvageValue: 10_000.000m,
            cumulativeRevaluationSurplus: 15_000.000m);

        var result = await service.RevalueAssetAsync(
            ManageActor,
            new RevalueFixedAssetCommand(
                AssetId: asset.Id,
                CommandId: Guid.NewGuid(),
                RevaluationDate: new DateOnly(2026, 12, 31),
                FairValue: 70_000.000m,
                RevaluationSurplusAccountId: null,
                RevaluationPnlAccountId: null,
                Notes: "Market downturn appraisal"),
            CancellationToken.None);

        Assert.Equal(95_000.000m, result.PreviousCarryingAmount);
        Assert.Equal(70_000.000m, result.FairValue);
        Assert.Equal(-15_000.000m, result.OciDelta);
        Assert.Equal(-10_000.000m, result.PnlDelta);
        Assert.Equal(0.000m, result.NewRevaluationSurplus);
        Assert.Equal(10_000.000m, result.NewPriorRevaluationLossInPnl);

        var updatedAsset = store.GetAsset(asset.Id);
        Assert.Equal(90_000.000m, updatedAsset.AcquisitionCostBase);
        Assert.Equal(70_000.000m, updatedAsset.NetBookValueBase);
        Assert.Equal(0.000m, updatedAsset.CumulativeRevaluationSurplus);
        Assert.Equal(10_000.000m, updatedAsset.PriorRevaluationLossInPnl);
    }

    [Fact]
    public async Task ReverseImpairmentCapsAtIas36UndepreciatedHistoricalCarryingCeiling()
    {
        var (store, service) = CreateHarness();
        var asset = store.SeedAsset(
            assetCode: "FA-MCH-01",
            acquisitionCost: 100_000.000m,
            accumulatedDepreciation: 50_000.000m,
            salvageValue: 5_000.000m,
            cumulativeImpairment: 25_000.000m);

        var impairment = store.SeedImpairment(
            assetId: asset.Id,
            impairmentDate: new DateOnly(2026, 3, 31),
            impairmentAmount: 25_000.000m);

        // Current carrying = 50,000; recoverable = 80,000; IAS 36 ceiling = 68,000 -> max reversal = 18,000
        var result = await service.ReverseImpairmentAsync(
            ManageActor,
            new ReverseImpairmentCommand(
                ImpairmentId: impairment.Id,
                CommandId: Guid.NewGuid(),
                ReversalDate: new DateOnly(2026, 9, 30),
                RecoverableAmount: 80_000.000m,
                UndepreciatedHistoricalCarryingCeiling: 68_000.000m,
                ReversalGainAccountId: ReversalGainGlId,
                Reason: "Cash-generating unit recovery"),
            CancellationToken.None);

        Assert.Equal(50_000.000m, result.PreviousCarryingAmount);
        Assert.Equal(18_000.000m, result.ReversalAmount);
        Assert.Equal(68_000.000m, result.NewCarryingAmount);
        Assert.Equal(7_000.000m, result.RemainingImpairmentBalance);
        Assert.Equal(FixedAssetImpairmentStatus.Reversed.ToString(), result.Status);

        var updatedAsset = store.GetAsset(asset.Id);
        Assert.Equal(68_000.000m, updatedAsset.NetBookValueBase);
        Assert.Equal(7_000.000m, updatedAsset.CumulativeImpairment);
        Assert.Equal(32_000.000m, updatedAsset.AccumulatedDepreciationBase);
    }

    [Fact]
    public async Task RevalueAssetRejectsValidationErrorsAndPermissionDenial()
    {
        var (store, service) = CreateHarness();
        var asset = store.SeedAsset(
            assetCode: "FA-VAL-01",
            acquisitionCost: 50_000.000m,
            accumulatedDepreciation: 10_000.000m,
            salvageValue: 5_000.000m);

        var permEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RevalueAssetAsync(
                ViewOnlyActor,
                new RevalueFixedAssetCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    45_000.000m,
                    RevalSurplusOciGlId,
                    RevalPnlGlId,
                    null),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, permEx.ErrorCode);

        var sameValueEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RevalueAssetAsync(
                ManageActor,
                new RevalueFixedAssetCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    40_000.000m,
                    RevalSurplusOciGlId,
                    RevalPnlGlId,
                    null),
                CancellationToken.None));
        Assert.Equal(AssetRevaluationCalculator.InvalidRevaluationInputErrorCode, sameValueEx.ErrorCode);

        var salvageFloorEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RevalueAssetAsync(
                ManageActor,
                new RevalueFixedAssetCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    4_000.000m,
                    RevalSurplusOciGlId,
                    RevalPnlGlId,
                    null),
                CancellationToken.None));
        Assert.Equal(AssetRevaluationCalculator.InvalidRevaluationInputErrorCode, salvageFloorEx.ErrorCode);

        var inactiveGlEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RevalueAssetAsync(
                ManageActor,
                new RevalueFixedAssetCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    45_000.000m,
                    InactiveGlId,
                    RevalPnlGlId,
                    null),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.GlAccountInvalidErrorCode, inactiveGlEx.ErrorCode);

        var controlGlEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RevalueAssetAsync(
                ManageActor,
                new RevalueFixedAssetCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 30),
                    45_000.000m,
                    RevalSurplusOciGlId,
                    ControlGlId,
                    null),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.ControlAccountNotAllowedErrorCode, controlGlEx.ErrorCode);
    }

    [Fact]
    public async Task ReverseImpairmentRejectsAlreadyReversedAndInvalidCeilingOrDate()
    {
        var (store, service) = CreateHarness();
        var asset = store.SeedAsset(
            assetCode: "FA-IMP-VAL",
            acquisitionCost: 80_000.000m,
            accumulatedDepreciation: 30_000.000m,
            salvageValue: 5_000.000m,
            cumulativeImpairment: 10_000.000m);

        var impairment = store.SeedImpairment(
            assetId: asset.Id,
            impairmentDate: new DateOnly(2026, 5, 1),
            impairmentAmount: 10_000.000m);

        var dateEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseImpairmentAsync(
                ManageActor,
                new ReverseImpairmentCommand(
                    impairment.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 4, 30),
                    60_000.000m,
                    60_000.000m,
                    ReversalGainGlId,
                    "Too early"),
                CancellationToken.None));
        Assert.Equal(AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode, dateEx.ErrorCode);

        var zeroReversalEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseImpairmentAsync(
                ManageActor,
                new ReverseImpairmentCommand(
                    impairment.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 1),
                    60_000.000m,
                    50_000.000m,
                    ReversalGainGlId,
                    "Ceiling equals carrying amount"),
                CancellationToken.None));
        Assert.Equal(AssetRevaluationCalculator.InvalidImpairmentReversalInputErrorCode, zeroReversalEx.ErrorCode);

        await service.ReverseImpairmentAsync(
            ManageActor,
            new ReverseImpairmentCommand(
                impairment.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 6, 1),
                58_000.000m,
                58_000.000m,
                ReversalGainGlId,
                "Valid reversal"),
            CancellationToken.None);

        var alreadyReversedEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseImpairmentAsync(
                ManageActor,
                new ReverseImpairmentCommand(
                    impairment.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 2),
                    60_000.000m,
                    60_000.000m,
                    ReversalGainGlId,
                    "Duplicate reversal"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsRevaluationService.ImpairmentNotPostedErrorCode, alreadyReversedEx.ErrorCode);
    }

    private static (InMemoryRevaluationStore Store, FixedAssetsRevaluationService Service) CreateHarness()
    {
        var store = new InMemoryRevaluationStore();
        var service = new FixedAssetsRevaluationService(store, TimeProvider.System);
        return (store, service);
    }

    private sealed class InMemoryRevaluationStore : IFixedAssetsRevaluationStore
    {
        private readonly Dictionary<long, FixedAssetGlAccountInfo> _accounts = new()
        {
            [AssetCostGlId] = new(AssetCostGlId, "1501", "Asset Cost", true, true, false, false),
            [AccumDeprGlId] = new(AccumDeprGlId, "1509", "Accumulated Depreciation", true, true, false, false),
            [AccumImpairmentGlId] = new(AccumImpairmentGlId, "1510", "Accumulated Impairment", true, true, false, false),
            [RevalSurplusOciGlId] = new(RevalSurplusOciGlId, "3201", "Revaluation Surplus OCI", true, true, false, false),
            [RevalPnlGlId] = new(RevalPnlGlId, "4910", "Revaluation Gain/Loss P&L", true, true, false, false),
            [ReversalGainGlId] = new(ReversalGainGlId, "4911", "Impairment Reversal Gain", true, true, false, false),
            [InactiveGlId] = new(InactiveGlId, "9998", "Inactive Account", false, true, false, false),
            [ControlGlId] = new(ControlGlId, "9999", "Control Account", true, true, true, false)
        };

        private readonly FixedAssetCategoryRecord _category = new()
        {
            Id = 10,
            CompanyId = CompanyId,
            Code = "CAT-BLD",
            Name = "Buildings",
            DefaultUsefulLifeMonths = 120,
            DefaultDepreciationMethod = (byte)DepreciationMethod.StraightLine,
            AssetCostAccountId = AssetCostGlId,
            AccumulatedDepreciationAccountId = AccumDeprGlId,
            AccumulatedImpairmentAccountId = AccumImpairmentGlId,
            RevaluationSurplusAccountId = RevalSurplusOciGlId,
            RevaluationGainLossAccountId = RevalPnlGlId,
            IsActive = true
        };

        private readonly Dictionary<long, FixedAssetRecord> _assets = [];
        private readonly Dictionary<long, FixedAssetImpairmentRecord> _impairments = [];
        private readonly List<FixedAssetRevaluationSummary> _revaluations = [];
        private long _nextAssetId = 100;
        private long _nextImpairmentId = 500;
        private long _nextRevaluationId = 900;
        private long _nextJournalId = 7000;

        public FixedAssetRecord SeedAsset(
            string assetCode,
            decimal acquisitionCost,
            decimal accumulatedDepreciation,
            decimal salvageValue,
            decimal cumulativeRevaluationSurplus = 0m,
            decimal priorRevaluationLossInPnl = 0m,
            decimal cumulativeImpairment = 0m)
        {
            var id = ++_nextAssetId;
            var asset = new FixedAssetRecord
            {
                Id = id,
                CompanyId = CompanyId,
                AssetCode = assetCode,
                Name = assetCode,
                CategoryId = _category.Id,
                AcquisitionDate = new DateOnly(2025, 1, 1),
                InServiceDate = new DateOnly(2025, 1, 1),
                CurrencyCode = "JOD",
                ExchangeRate = 1m,
                AcquisitionCostTransaction = acquisitionCost,
                AcquisitionCostBase = acquisitionCost,
                SalvageValueBase = salvageValue,
                AccumulatedDepreciationBase = accumulatedDepreciation,
                NetBookValueBase = acquisitionCost - accumulatedDepreciation,
                CumulativeRevaluationSurplus = cumulativeRevaluationSurplus,
                PriorRevaluationLossInPnl = priorRevaluationLossInPnl,
                CumulativeImpairment = cumulativeImpairment,
                UsefulLifeMonths = 120,
                DepreciationMethod = (byte)DepreciationMethod.StraightLine,
                Status = (byte)FixedAssetStatus.Active,
                RowVersion = [1, 0, 0, 0, 0, 0, 0, 1]
            };
            _assets[id] = asset;
            return asset;
        }

        public FixedAssetImpairmentRecord SeedImpairment(
            long assetId,
            DateOnly impairmentDate,
            decimal impairmentAmount)
        {
            var id = ++_nextImpairmentId;
            var impairment = new FixedAssetImpairmentRecord
            {
                Id = id,
                CompanyId = CompanyId,
                ImpairmentNumber = $"FAA-2026-{id}",
                FixedAssetId = assetId,
                ImpairmentDate = impairmentDate,
                ImpairmentAmountBase = impairmentAmount,
                Status = (byte)FixedAssetImpairmentStatus.Posted,
                JournalEntryId = ++_nextJournalId,
                RowVersion = [1, 0, 0, 0, 0, 0, 0, 2]
            };
            _impairments[id] = impairment;
            return impairment;
        }

        public FixedAssetRecord GetAsset(long assetId) => _assets[assetId];

        public Task<FixedAssetCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<FixedAssetCompanyContext?>(
                companyId == CompanyId
                    ? new FixedAssetCompanyContext(CompanyId, "JOD", CurrencyRules.JordanBaseCurrencyScale)
                    : null);

        public Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(long companyId, long glAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(_accounts.GetValueOrDefault(glAccountId));

        public Task<FixedAssetRevaluationAssetSnapshot?> GetAssetSnapshotAsync(long companyId, long assetId, CancellationToken cancellationToken) =>
            Task.FromResult(
                _assets.TryGetValue(assetId, out var asset)
                    ? new FixedAssetRevaluationAssetSnapshot(asset, _category)
                    : null);

        public Task<FixedAssetImpairmentSnapshot?> GetImpairmentSnapshotAsync(long companyId, long impairmentId, CancellationToken cancellationToken) =>
            Task.FromResult(
                _impairments.TryGetValue(impairmentId, out var imp)
                    ? new FixedAssetImpairmentSnapshot(imp, _assets[imp.FixedAssetId], _category)
                    : null);

        public Task<IReadOnlyList<FixedAssetRevaluationSummary>> ListRevaluationsAsync(
            long companyId,
            long? assetId,
            CancellationToken cancellationToken)
        {
            var results = _revaluations
                .Where(r => r.CompanyId == companyId && (!assetId.HasValue || r.FixedAssetId == assetId.Value))
                .ToArray();
            return Task.FromResult<IReadOnlyList<FixedAssetRevaluationSummary>>(results);
        }

        public Task<FixedAssetRevaluationSummary> RevalueAssetAsync(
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
            CancellationToken cancellationToken)
        {
            var asset = _assets[assetId];
            var previousCarrying = CurrencyRules.RoundMonetary(asset.NetBookValueBase, baseCurrencyScale);
            var calc = AssetRevaluationCalculator.CalculateRevaluation(
                new AssetRevaluationRequest(
                    previousCarrying,
                    fairValue,
                    asset.CumulativeRevaluationSurplus,
                    asset.PriorRevaluationLossInPnl,
                    baseCurrencyScale));

            var delta = CurrencyRules.RoundMonetary(calc.NewCarryingAmount - previousCarrying, baseCurrencyScale);
            asset.AcquisitionCostBase = CurrencyRules.RoundMonetary(asset.AcquisitionCostBase + delta, baseCurrencyScale);
            asset.NetBookValueBase = calc.NewCarryingAmount;
            asset.CumulativeRevaluationSurplus = calc.NewRevaluationSurplus;
            asset.PriorRevaluationLossInPnl = calc.NewPriorRevaluationLossInPnl;

            var id = ++_nextRevaluationId;
            var summary = new FixedAssetRevaluationSummary(
                Id: id,
                CompanyId: companyId,
                FixedAssetId: asset.Id,
                AssetCode: asset.AssetCode,
                RevaluationNo: $"FAR-2026-{id}",
                RevaluationDate: revaluationDate,
                PreviousCarryingAmount: previousCarrying,
                FairValue: calc.NewCarryingAmount,
                OciDelta: calc.OciDelta,
                PnlDelta: calc.PnlDelta,
                NewRevaluationSurplus: calc.NewRevaluationSurplus,
                NewPriorRevaluationLossInPnl: calc.NewPriorRevaluationLossInPnl,
                RevaluationSurplusAccountId: revaluationSurplusAccountId,
                RevaluationPnlAccountId: revaluationPnlAccountId,
                JournalEntryId: ++_nextJournalId,
                Status: "Posted",
                Notes: notes,
                CreatedAtUtc: occurredAtUtc,
                RowVersion: Convert.ToBase64String(asset.RowVersion));

            _revaluations.Add(summary);
            return Task.FromResult(summary);
        }

        public Task<FixedAssetImpairmentReversalSummary> ReverseImpairmentAsync(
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
            CancellationToken cancellationToken)
        {
            var impairment = _impairments[impairmentId];
            var asset = _assets[impairment.FixedAssetId];
            var previousCarrying = CurrencyRules.RoundMonetary(asset.NetBookValueBase, baseCurrencyScale);
            var cumulative = asset.CumulativeImpairment > 0m ? asset.CumulativeImpairment : impairment.ImpairmentAmountBase;

            var calc = AssetRevaluationCalculator.CalculateImpairmentReversal(
                new AssetImpairmentReversalRequest(
                    previousCarrying,
                    recoverableAmount,
                    cumulative,
                    undepreciatedHistoricalCarryingCeiling,
                    baseCurrencyScale));

            var journalId = ++_nextJournalId;
            impairment.Status = (byte)FixedAssetImpairmentStatus.Reversed;
            impairment.ReversalJournalEntryId = journalId;
            impairment.ReversalReason = reason;
            impairment.ReversedByUserId = userId;
            impairment.ReversedAtUtc = occurredAtUtc;

            asset.CumulativeImpairment = calc.RemainingImpairmentBalance;
            asset.AccumulatedDepreciationBase = Math.Max(
                0m,
                CurrencyRules.RoundMonetary(asset.AccumulatedDepreciationBase - calc.ReversalAmount, baseCurrencyScale));
            asset.NetBookValueBase = calc.NewCarryingAmount;

            return Task.FromResult(new FixedAssetImpairmentReversalSummary(
                ImpairmentId: impairment.Id,
                CompanyId: companyId,
                FixedAssetId: asset.Id,
                AssetCode: asset.AssetCode,
                ImpairmentNumber: impairment.ImpairmentNumber,
                ReversalDate: reversalDate,
                PreviousCarryingAmount: previousCarrying,
                RecoverableAmount: CurrencyRules.RoundMonetary(recoverableAmount, baseCurrencyScale),
                UndepreciatedHistoricalCarryingCeiling: CurrencyRules.RoundMonetary(undepreciatedHistoricalCarryingCeiling, baseCurrencyScale),
                ReversalAmount: calc.ReversalAmount,
                NewCarryingAmount: calc.NewCarryingAmount,
                RemainingImpairmentBalance: calc.RemainingImpairmentBalance,
                ReversalJournalEntryId: journalId,
                ReversalGainAccountId: reversalGainAccountId,
                Status: FixedAssetImpairmentStatus.Reversed.ToString(),
                Reason: reason,
                ReversedAtUtc: occurredAtUtc,
                RowVersion: Convert.ToBase64String(impairment.RowVersion)));
        }
    }
}
