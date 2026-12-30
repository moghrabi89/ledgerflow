using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using LedgerFlow.Application.FixedAssets;
using LedgerFlow.Application.Security;
using LedgerFlow.Application.Workflow;
using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.FixedAssets;
using LedgerFlow.Domain.Workflow;

namespace LedgerFlow.Application.Tests.FixedAssets;

public sealed class FixedAssetsMandatoryScenariosTests
{
    private const long CompanyId = 301;
    private const long UserId = 41;
    private const string ClientMachine = "FIXED-ASSETS-TEST-WORKSTATION";

    private const long AssetCostGlId = 1501;
    private const long AccumDeprGlId = 1509;
    private const long DeprExpenseGlId = 5401;
    private const long DisposalGainGlId = 4901;
    private const long DisposalLossGlId = 5901;
    private const long ImpairmentLossGlId = 5402;
    private const long CashBankGlId = 1101;
    private const long ApVendorGlId = 2101;
    private const long ControlApGlId = 2199;

    private static readonly FixedAssetActor FullAccessActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView,
            PermissionKeys.FixedAssetsManage,
            PermissionKeys.FixedAssetsDepreciate,
            PermissionKeys.FixedAssetsDispose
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

    private static readonly FixedAssetActor ManageOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView,
            PermissionKeys.FixedAssetsManage
        },
        ClientMachine);

    private static readonly FixedAssetActor DepreciateOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView,
            PermissionKeys.FixedAssetsDepreciate
        },
        ClientMachine);

    private static readonly FixedAssetActor DisposeOnlyActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal)
        {
            PermissionKeys.FixedAssetsView,
            PermissionKeys.FixedAssetsDispose
        },
        ClientMachine);

    private static readonly FixedAssetActor NoPermissionsActor = new(
        UserId,
        CompanyId,
        new HashSet<string>(StringComparer.Ordinal),
        ClientMachine);

    [Fact]
    public async Task DepreciationBoundaryDatesRejectEmptyPeriodAndIncludeEndDateBoundaryAsset()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-EQ", "Equipment", 12);

        // Asset placed in service AFTER January 2026 period end (2026-01-31)
        var febAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-BOUND-01",
                "February Generator",
                category.Id,
                ParentAssetId: null,
                SerialNumber: "SN-B01",
                Location: "Amman Plant",
                CustodianName: "Tariq",
                BranchId: 10,
                DepartmentId: 20,
                CostCenterId: 30,
                ProjectId: null,
                SupplierDocumentLineId: null,
                AcquisitionDate: new DateOnly(2026, 1, 20),
                InServiceDate: new DateOnly(2026, 2, 1),
                CurrencyCode: "JOD",
                AcquisitionCostTransaction: 1200.000m,
                ExchangeRate: 1m,
                SalvageValueBase: 0m,
                UsefulLifeMonths: 12,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: "Capitalize generator entering service in February"),
            CancellationToken.None);

        var journalsBeforeEmptyRun = store.PostedJournals.Length;

        // Running January 2026 depreciation (periodId = 1: 2026-01-01..2026-01-31) must reject with zero eligible assets
        var emptyEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RunPeriodDepreciationAsync(
                FullAccessActor,
                new RunPeriodDepreciationCommand(
                    Guid.NewGuid(),
                    AccountingPeriodId: 1,
                    RunDate: new DateOnly(2026, 1, 31),
                    Notes: "January run with no eligible assets"),
                CancellationToken.None));

        Assert.Equal(FixedAssetsService.NoEligibleAssetsForPeriodErrorCode, emptyEx.ErrorCode);
        Assert.Equal(journalsBeforeEmptyRun, store.PostedJournals.Length);
        Assert.Empty(store.DepreciationRuns);

        // Capitalize a second asset whose InServiceDate is exactly PeriodEndDate (2026-01-31)
        var boundaryAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-BOUND-02",
                "Boundary Scanner",
                category.Id,
                ParentAssetId: null,
                SerialNumber: "SN-B02",
                Location: "Amman Plant",
                CustodianName: "Tariq",
                BranchId: 10,
                DepartmentId: 20,
                CostCenterId: 30,
                ProjectId: null,
                SupplierDocumentLineId: null,
                AcquisitionDate: new DateOnly(2026, 1, 31),
                InServiceDate: new DateOnly(2026, 1, 31),
                CurrencyCode: "JOD",
                AcquisitionCostTransaction: 3100.000m,
                ExchangeRate: 1m,
                SalvageValueBase: 0m,
                UsefulLifeMonths: 10,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: "In service on exact last day of January"),
            CancellationToken.None);

        // Monthly = 310.000; 1 active day out of 31 = 10.000 JOD (pro-rata)
        var janRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(
                Guid.NewGuid(),
                AccountingPeriodId: 1,
                RunDate: new DateOnly(2026, 1, 31),
                Notes: "January boundary run"),
            CancellationToken.None);

        Assert.Equal(1, janRun.AssetCount);
        Assert.Single(janRun.Lines);
        Assert.Equal(boundaryAsset.Id, janRun.Lines[0].FixedAssetId);
        Assert.True(janRun.Lines[0].WasProRata);
        Assert.Equal(10.000m, janRun.Lines[0].DepreciationAmountBase);
        Assert.Equal(10.000m, janRun.TotalDepreciationBase);

        // Confirm February asset remained untouched
        var febReloaded = await service.GetAssetAsync(FullAccessActor, febAsset.Id, CancellationToken.None);
        Assert.NotNull(febReloaded);
        Assert.Equal(0m, febReloaded.AccumulatedDepreciationBase);
        Assert.Equal(1200.000m, febReloaded.NetBookValueBase);
    }

    [Fact]
    public async Task PartialPeriodProRataDepreciationAppliesExactThreeDecimalMidpointRoundingToEven()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-PR", "Precision Instruments", 12);

        // Asset A: Cost = 120.300 JOD, Salvage = 0, Life = 12 months => Monthly = 10.025 JOD.
        // April 2026 has 30 days (periodId = 4). InServiceDate = 2026-04-16 => 15 active days => factor = 15/30 = 0.5.
        // 10.025 * 0.5 = 5.0125 => MidpointRounding.ToEven rounds to 5.012 JOD.
        var evenDownAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-PR-EVEN",
                "Calibrator Alpha",
                category.Id,
                null, null, "Lab A", "Lina", 10, 20, 30, null, null,
                new DateOnly(2026, 4, 16),
                new DateOnly(2026, 4, 16),
                "JOD", 120.300m, 1m, 0m, 12,
                DepreciationMethod.StraightLine, null,
                ApVendorGlId, "Pro-rata midpoint down to even"),
            CancellationToken.None);

        // Asset B: Cost = 120.900 JOD, Salvage = 0, Life = 12 months => Monthly = 10.075 JOD.
        // 10.075 * 0.5 = 5.0375 => MidpointRounding.ToEven rounds to 5.038 JOD.
        var evenUpAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-PR-ODD",
                "Calibrator Beta",
                category.Id,
                null, null, "Lab B", "Lina", 10, 20, 30, null, null,
                new DateOnly(2026, 4, 16),
                new DateOnly(2026, 4, 16),
                "JOD", 120.900m, 1m, 0m, 12,
                DepreciationMethod.StraightLine, null,
                ApVendorGlId, "Pro-rata midpoint up to even"),
            CancellationToken.None);

        // Asset C: Cost = 1200.000 JOD, Salvage = 0, Life = 12 months => Monthly = 100.000 JOD.
        // InServiceDate = 2026-04-11 => 20 active days of 30 => 100 * 20 / 30 = 66.6666... => 66.667 JOD.
        var midMonthAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-PR-MID",
                "Spectrometer",
                category.Id,
                null, null, "Lab C", "Lina", 10, 20, 30, null, null,
                new DateOnly(2026, 4, 11),
                new DateOnly(2026, 4, 11),
                "JOD", 1200.000m, 1m, 0m, 12,
                DepreciationMethod.StraightLine, null,
                ApVendorGlId, "Pro-rata 20 of 30 days"),
            CancellationToken.None);

        var aprilRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(
                Guid.NewGuid(),
                AccountingPeriodId: 4,
                RunDate: new DateOnly(2026, 4, 30),
                Notes: "April pro-rata run"),
            CancellationToken.None);

        Assert.Equal(3, aprilRun.AssetCount);
        Assert.All(aprilRun.Lines, l => Assert.True(l.WasProRata));
        Assert.All(aprilRun.Lines, l => Assert.False(l.WasCappedAtSalvage));

        var lineA = aprilRun.Lines.Single(l => l.FixedAssetId == evenDownAsset.Id);
        var lineB = aprilRun.Lines.Single(l => l.FixedAssetId == evenUpAsset.Id);
        var lineC = aprilRun.Lines.Single(l => l.FixedAssetId == midMonthAsset.Id);

        Assert.Equal(5.012m, lineA.DepreciationAmountBase);
        Assert.Equal(115.288m, lineA.NetBookValueAfterBase);

        Assert.Equal(5.038m, lineB.DepreciationAmountBase);
        Assert.Equal(115.862m, lineB.NetBookValueAfterBase);

        Assert.Equal(66.667m, lineC.DepreciationAmountBase);
        Assert.Equal(1133.333m, lineC.NetBookValueAfterBase);

        Assert.Equal(76.717m, aprilRun.TotalDepreciationBase);

        var journal = store.GetJournal(aprilRun.JournalEntryId!.Value);
        Assert.Equal(76.717m, journal.TotalDebit);
        Assert.Equal(76.717m, journal.TotalCredit);

        // Next period (May 2026, periodId = 5): full month => WasProRata == false
        var mayRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(
                Guid.NewGuid(),
                AccountingPeriodId: 5,
                RunDate: new DateOnly(2026, 5, 31),
                Notes: "May full-month run"),
            CancellationToken.None);

        Assert.All(mayRun.Lines, l => Assert.False(l.WasProRata));
        Assert.Equal(10.025m, mayRun.Lines.Single(l => l.FixedAssetId == evenDownAsset.Id).DepreciationAmountBase);
        Assert.Equal(10.075m, mayRun.Lines.Single(l => l.FixedAssetId == evenUpAsset.Id).DepreciationAmountBase);
        Assert.Equal(100.000m, mayRun.Lines.Single(l => l.FixedAssetId == midMonthAsset.Id).DepreciationAmountBase);
    }

    [Fact]
    public async Task DisposalCoversGainLossBreakEvenZeroProceedsScrappingAndCommandIdIdempotency()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-DISP", "Vehicles", 10);

        // Capitalize 4 identical vehicles: Cost = 1000.000 JOD, Salvage = 0, Life = 10 months => 100.000 JOD/month.
        var gainAsset = await CapitalizeSimpleAssetAsync(service, category.Id, "FA-DISP-GAIN", "Truck Gain", 1000.000m, 0m, 10, new DateOnly(2026, 1, 1));
        var lossAsset = await CapitalizeSimpleAssetAsync(service, category.Id, "FA-DISP-LOSS", "Truck Loss", 1000.000m, 0m, 10, new DateOnly(2026, 1, 1));
        var evenAsset = await CapitalizeSimpleAssetAsync(service, category.Id, "FA-DISP-EVEN", "Truck BreakEven", 1000.000m, 0m, 10, new DateOnly(2026, 1, 1));
        var scrapAsset = await CapitalizeSimpleAssetAsync(service, category.Id, "FA-DISP-SCRAP", "Truck Scrap", 1000.000m, 0m, 10, new DateOnly(2026, 1, 1));

        // Run 2 months of depreciation (Jan & Feb 2026) => each asset has AccumDepr = 200.000, NBV = 800.000.
        await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Jan depr"),
            CancellationToken.None);
        await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Feb depr"),
            CancellationToken.None);

        // Reload RowVersions after depreciation
        gainAsset = (await service.GetAssetAsync(FullAccessActor, gainAsset.Id, CancellationToken.None))!;
        lossAsset = (await service.GetAssetAsync(FullAccessActor, lossAsset.Id, CancellationToken.None))!;
        evenAsset = (await service.GetAssetAsync(FullAccessActor, evenAsset.Id, CancellationToken.None))!;
        scrapAsset = (await service.GetAssetAsync(FullAccessActor, scrapAsset.Id, CancellationToken.None))!;

        // 1. Sale with GAIN: Proceeds = 950.000, NBV = 800.000 => Gain = +150.000 (4 balanced legs)
        var gainCommandId = Guid.NewGuid();
        var gainCommand = new DisposeFixedAssetCommand(
            gainAsset.Id,
            gainCommandId,
            new DateOnly(2026, 3, 15),
            AssetDisposalKind.Sale,
            ProceedsBase: 950.000m,
            ProceedsAccountId: CashBankGlId,
            Reason: "Sold above book value",
            RowVersion: gainAsset.RowVersion);

        var gainDisposal = await service.DisposeAssetAsync(FullAccessActor, gainCommand, CancellationToken.None);
        Assert.Equal(nameof(FixedAssetDisposalStatus.Posted), gainDisposal.Status);
        Assert.Equal(1000.000m, gainDisposal.AcquisitionCostAtDisposalBase);
        Assert.Equal(200.000m, gainDisposal.AccumulatedDepreciationAtDisposalBase);
        Assert.Equal(800.000m, gainDisposal.NetBookValueAtDisposalBase);
        Assert.Equal(950.000m, gainDisposal.ProceedsBase);
        Assert.Equal(150.000m, gainDisposal.GainOrLossBase);

        var gainJournal = store.GetJournal(gainDisposal.JournalEntryId!.Value);
        Assert.Equal(4, gainJournal.Lines.Count);
        Assert.Equal(1150.000m, gainJournal.TotalDebit);
        Assert.Equal(1150.000m, gainJournal.TotalCredit);
        Assert.Contains(gainJournal.Lines, l => l.AccountId == CashBankGlId && l.Debit == 950.000m && l.Credit == 0m);
        Assert.Contains(gainJournal.Lines, l => l.AccountId == AccumDeprGlId && l.Debit == 200.000m && l.Credit == 0m);
        Assert.Contains(gainJournal.Lines, l => l.AccountId == AssetCostGlId && l.Credit == 1000.000m && l.Debit == 0m);
        Assert.Contains(gainJournal.Lines, l => l.AccountId == DisposalGainGlId && l.Credit == 150.000m && l.Debit == 0m);

        // CommandId idempotency replay returns identical disposal without duplicate journal
        var journalCountAfterGain = store.PostedJournals.Length;
        var replayGain = await service.DisposeAssetAsync(FullAccessActor, gainCommand, CancellationToken.None);
        Assert.Equal(gainDisposal.Id, replayGain.Id);
        Assert.Equal(gainDisposal.DisposalNumber, replayGain.DisposalNumber);
        Assert.Equal(gainDisposal.JournalEntryId, replayGain.JournalEntryId);
        Assert.Equal(journalCountAfterGain, store.PostedJournals.Length);

        // Reusing the same CommandId with altered proceeds must be rejected
        var mismatchEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.DisposeAssetAsync(
                FullAccessActor,
                gainCommand with { ProceedsBase = 960.000m },
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.CommandIdReuseMismatchErrorCode, mismatchEx.ErrorCode);

        // 2. Sale with LOSS: Proceeds = 650.000, NBV = 800.000 => Loss = -150.000 (4 balanced legs)
        var lossDisposal = await service.DisposeAssetAsync(
            FullAccessActor,
            new DisposeFixedAssetCommand(
                lossAsset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 16),
                AssetDisposalKind.Sale,
                ProceedsBase: 650.000m,
                ProceedsAccountId: CashBankGlId,
                Reason: "Sold below book value",
                RowVersion: lossAsset.RowVersion),
            CancellationToken.None);

        Assert.Equal(-150.000m, lossDisposal.GainOrLossBase);
        var lossJournal = store.GetJournal(lossDisposal.JournalEntryId!.Value);
        Assert.Equal(4, lossJournal.Lines.Count);
        Assert.Equal(1000.000m, lossJournal.TotalDebit);
        Assert.Equal(1000.000m, lossJournal.TotalCredit);
        Assert.Contains(lossJournal.Lines, l => l.AccountId == CashBankGlId && l.Debit == 650.000m && l.Credit == 0m);
        Assert.Contains(lossJournal.Lines, l => l.AccountId == AccumDeprGlId && l.Debit == 200.000m && l.Credit == 0m);
        Assert.Contains(lossJournal.Lines, l => l.AccountId == DisposalLossGlId && l.Debit == 150.000m && l.Credit == 0m);
        Assert.Contains(lossJournal.Lines, l => l.AccountId == AssetCostGlId && l.Credit == 1000.000m && l.Debit == 0m);

        // 3. Break-even sale: Proceeds = 800.000, NBV = 800.000 => GainOrLoss = 0.000 (3 balanced legs)
        var evenDisposal = await service.DisposeAssetAsync(
            FullAccessActor,
            new DisposeFixedAssetCommand(
                evenAsset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 17),
                AssetDisposalKind.Sale,
                ProceedsBase: 800.000m,
                ProceedsAccountId: CashBankGlId,
                Reason: "Sold at exact net book value",
                RowVersion: evenAsset.RowVersion),
            CancellationToken.None);

        Assert.Equal(0.000m, evenDisposal.GainOrLossBase);
        var evenJournal = store.GetJournal(evenDisposal.JournalEntryId!.Value);
        Assert.Equal(3, evenJournal.Lines.Count);
        Assert.Equal(1000.000m, evenJournal.TotalDebit);
        Assert.Equal(1000.000m, evenJournal.TotalCredit);
        Assert.Contains(evenJournal.Lines, l => l.AccountId == CashBankGlId && l.Debit == 800.000m);
        Assert.Contains(evenJournal.Lines, l => l.AccountId == AccumDeprGlId && l.Debit == 200.000m);
        Assert.Contains(evenJournal.Lines, l => l.AccountId == AssetCostGlId && l.Credit == 1000.000m);

        // 4. Zero-proceeds scrapping: Proceeds = 0, NBV = 800.000 => Loss = -800.000 (3 balanced legs, no proceeds leg)
        var scrapDisposal = await service.DisposeAssetAsync(
            FullAccessActor,
            new DisposeFixedAssetCommand(
                scrapAsset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 18),
                AssetDisposalKind.Scrapping,
                ProceedsBase: 0m,
                ProceedsAccountId: null,
                Reason: "Damaged beyond repair",
                RowVersion: scrapAsset.RowVersion),
            CancellationToken.None);

        Assert.Equal(nameof(AssetDisposalKind.Scrapping), scrapDisposal.DisposalKind);
        Assert.Equal(0.000m, scrapDisposal.ProceedsBase);
        Assert.Equal(-800.000m, scrapDisposal.GainOrLossBase);

        var scrapJournal = store.GetJournal(scrapDisposal.JournalEntryId!.Value);
        Assert.Equal(3, scrapJournal.Lines.Count);
        Assert.Equal(1000.000m, scrapJournal.TotalDebit);
        Assert.Equal(1000.000m, scrapJournal.TotalCredit);
        Assert.Contains(scrapJournal.Lines, l => l.AccountId == AccumDeprGlId && l.Debit == 200.000m);
        Assert.Contains(scrapJournal.Lines, l => l.AccountId == DisposalLossGlId && l.Debit == 800.000m);
        Assert.Contains(scrapJournal.Lines, l => l.AccountId == AssetCostGlId && l.Credit == 1000.000m);

        // All 4 assets must now be in Disposed status
        foreach (var id in new[] { gainAsset.Id, lossAsset.Id, evenAsset.Id, scrapAsset.Id })
        {
            var reloaded = await service.GetAssetAsync(FullAccessActor, id, CancellationToken.None);
            Assert.NotNull(reloaded);
            Assert.Equal(nameof(FixedAssetStatus.Disposed), reloaded.Status);
        }
    }

    [Fact]
    public async Task StraightLineAndDecliningBalanceCapAtSalvageAndGuardDuplicatePeriodUntilReversed()
    {
        var (_, service) = CreateHarness();
        var slCategory = await CreateStraightLineCategoryAsync(service, "CAT-SL", "IT Hardware", 3);
        var dbCategory = await service.CreateCategoryAsync(
            FullAccessActor,
            new CreateAssetCategoryCommand(
                "CAT-DB",
                "Heavy Machinery",
                DefaultUsefulLifeMonths: 3,
                DefaultDepreciationMethod: DepreciationMethod.DecliningBalance,
                DefaultDecliningBalanceRatePercent: 60m,
                AssetCostAccountId: AssetCostGlId,
                AccumulatedDepreciationAccountId: AccumDeprGlId,
                DepreciationExpenseAccountId: DeprExpenseGlId,
                DisposalGainAccountId: DisposalGainGlId,
                DisposalLossAccountId: DisposalLossGlId,
                ImpairmentLossAccountId: ImpairmentLossGlId),
            CancellationToken.None);

        // Straight-Line: Cost 1,000.000, Salvage 100.000, Life 3 months => 300.000/month
        var slAsset = await CapitalizeSimpleAssetAsync(
            service, slCategory.Id, "FA-SL-CAP", "Server Rack", 1000.000m, 100.000m, 3, new DateOnly(2026, 1, 1));

        // Declining Balance: Cost 1,000.000, Salvage 200.000, Life 3 months, Rate 60% annual (5% monthly)
        var dbAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-DB-CAP",
                "CNC Milling Unit",
                dbCategory.Id,
                null, null, "Shop Floor", "Omar", 10, 20, 30, null, null,
                new DateOnly(2026, 1, 1),
                new DateOnly(2026, 1, 1),
                "JOD", 1000.000m, 1m, 200.000m, 3,
                DepreciationMethod.DecliningBalance, 60m,
                ApVendorGlId, "Declining balance machine"),
            CancellationToken.None);

        // Month 1 (Jan 2026): SL = 300.000 (NBV 700), DB = 1000 * 0.60 / 12 = 50.000 (NBV 950)
        var janRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Jan run"),
            CancellationToken.None);

        Assert.Equal(300.000m, janRun.Lines.Single(l => l.FixedAssetId == slAsset.Id).DepreciationAmountBase);
        Assert.Equal(50.000m, janRun.Lines.Single(l => l.FixedAssetId == dbAsset.Id).DepreciationAmountBase);
        Assert.All(janRun.Lines, l => Assert.False(l.WasCappedAtSalvage));

        // Duplicate posted run for period 1 must be rejected
        var duplicateEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RunPeriodDepreciationAsync(
                FullAccessActor,
                new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Duplicate Jan run"),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.DepreciationRunAlreadyPostedErrorCode, duplicateEx.ErrorCode);

        // Reverse period 1 run, then re-run period 1 cleanly
        var reversedJan = await service.ReverseDepreciationRunAsync(
            FullAccessActor,
            new ReverseDepreciationRunCommand(
                janRun.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 1, 31),
                "Correction before re-run",
                janRun.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(DepreciationRunStatus.Reversed), reversedJan.Status);

        var rerunJan = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Re-run Jan after reversal"),
            CancellationToken.None);
        Assert.Equal(nameof(DepreciationRunStatus.Posted), rerunJan.Status);
        Assert.Equal(350.000m, rerunJan.TotalDepreciationBase);

        // Month 2 (Feb 2026): SL = 300.000 (NBV 400), DB = 950 * 0.60 / 12 = 47.500 (NBV 902.500)
        var febRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Feb run"),
            CancellationToken.None);

        Assert.Equal(300.000m, febRun.Lines.Single(l => l.FixedAssetId == slAsset.Id).DepreciationAmountBase);
        Assert.Equal(47.500m, febRun.Lines.Single(l => l.FixedAssetId == dbAsset.Id).DepreciationAmountBase);
        Assert.All(febRun.Lines, l => Assert.False(l.WasCappedAtSalvage));

        // Month 3 (Mar 2026 - final useful life month):
        // SL caps cleanly at salvage 100.000 (depr = 300.000, accum = 900.000, NBV = 100.000)
        // DB caps cleanly at salvage 200.000 (depr = 702.500, accum = 800.000, NBV = 200.000)
        var marRun = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 3, new DateOnly(2026, 3, 31), "Mar final run"),
            CancellationToken.None);

        var slFinalLine = marRun.Lines.Single(l => l.FixedAssetId == slAsset.Id);
        var dbFinalLine = marRun.Lines.Single(l => l.FixedAssetId == dbAsset.Id);

        Assert.True(slFinalLine.WasCappedAtSalvage);
        Assert.Equal(300.000m, slFinalLine.DepreciationAmountBase);
        Assert.Equal(900.000m, slFinalLine.AccumulatedDepreciationAfterBase);
        Assert.Equal(100.000m, slFinalLine.NetBookValueAfterBase);

        Assert.True(dbFinalLine.WasCappedAtSalvage);
        Assert.Equal(702.500m, dbFinalLine.DepreciationAmountBase);
        Assert.Equal(800.000m, dbFinalLine.AccumulatedDepreciationAfterBase);
        Assert.Equal(200.000m, dbFinalLine.NetBookValueAfterBase);

        var slReloaded = (await service.GetAssetAsync(FullAccessActor, slAsset.Id, CancellationToken.None))!;
        var dbReloaded = (await service.GetAssetAsync(FullAccessActor, dbAsset.Id, CancellationToken.None))!;

        Assert.Equal(nameof(FixedAssetStatus.FullyDepreciated), slReloaded.Status);
        Assert.Equal(100.000m, slReloaded.NetBookValueBase);
        Assert.Equal(3, slReloaded.DepreciationPeriodsPosted);

        Assert.Equal(nameof(FixedAssetStatus.FullyDepreciated), dbReloaded.Status);
        Assert.Equal(200.000m, dbReloaded.NetBookValueBase);
        Assert.Equal(3, dbReloaded.DepreciationPeriodsPosted);

        // Month 4 (Apr 2026): both assets are FullyDepreciated => zero eligible assets
        var aprEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RunPeriodDepreciationAsync(
                FullAccessActor,
                new RunPeriodDepreciationCommand(Guid.NewGuid(), 4, new DateOnly(2026, 4, 30), "Apr after full depr"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.NoEligibleAssetsForPeriodErrorCode, aprEx.ErrorCode);
    }

    [Fact]
    public async Task AssetTransferUpdatesDimensionsAndRecordsImmutableHistoryAndRejectsDisposedAsset()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-XFER", "Office Equipment", 24);

        var asset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-XFER-01",
                "Plotter Printer",
                category.Id,
                null, "SN-PLT-1", "Amman HQ - Floor 2", "Rami",
                BranchId: 10, DepartmentId: 20, CostCenterId: 30, ProjectId: 40,
                SupplierDocumentLineId: null,
                AcquisitionDate: new DateOnly(2026, 1, 5),
                InServiceDate: new DateOnly(2026, 1, 5),
                CurrencyCode: "JOD",
                AcquisitionCostTransaction: 2400.000m,
                ExchangeRate: 1m,
                SalvageValueBase: 0m,
                UsefulLifeMonths: 24,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: "Capitalize plotter"),
            CancellationToken.None);

        // Transfer with no change must be rejected
        var noChangeEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.TransferAssetAsync(
                FullAccessActor,
                new TransferFixedAssetCommand(
                    asset.Id,
                    new DateOnly(2026, 1, 10),
                    ToLocation: "Amman HQ - Floor 2",
                    ToCustodianName: "Rami",
                    ToBranchId: 10,
                    ToDepartmentId: 20,
                    ToCostCenterId: 30,
                    ToProjectId: 40,
                    Notes: "No-op transfer",
                    RowVersion: asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetMasterRules.InvalidAssetTransferErrorCode, noChangeEx.ErrorCode);

        // Valid transfer updating location, custodian, and all 4 dimensions
        var transfer1 = await service.TransferAssetAsync(
            FullAccessActor,
            new TransferFixedAssetCommand(
                asset.Id,
                new DateOnly(2026, 1, 15),
                ToLocation: "Irbid Branch - Design Studio",
                ToCustodianName: "Nour",
                ToBranchId: 11,
                ToDepartmentId: 21,
                ToCostCenterId: 31,
                ToProjectId: 41,
                Notes: "Relocated to Irbid design studio",
                RowVersion: asset.RowVersion),
            CancellationToken.None);

        Assert.Equal("Amman HQ - Floor 2", transfer1.FromLocation);
        Assert.Equal("Irbid Branch - Design Studio", transfer1.ToLocation);
        Assert.Equal("Rami", transfer1.FromCustodianName);
        Assert.Equal("Nour", transfer1.ToCustodianName);
        Assert.Equal(10, transfer1.FromBranchId);
        Assert.Equal(11, transfer1.ToBranchId);
        Assert.Equal(20, transfer1.FromDepartmentId);
        Assert.Equal(21, transfer1.ToDepartmentId);
        Assert.Equal(30, transfer1.FromCostCenterId);
        Assert.Equal(31, transfer1.ToCostCenterId);
        Assert.Equal(40, transfer1.FromProjectId);
        Assert.Equal(41, transfer1.ToProjectId);
        Assert.Equal("Relocated to Irbid design studio", transfer1.Notes);

        var updatedAsset = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        Assert.Equal("Irbid Branch - Design Studio", updatedAsset.Location);
        Assert.Equal("Nour", updatedAsset.CustodianName);
        Assert.Equal(11, updatedAsset.BranchId);
        Assert.Equal(21, updatedAsset.DepartmentId);
        Assert.Equal(31, updatedAsset.CostCenterId);
        Assert.Equal(41, updatedAsset.ProjectId);
        Assert.NotEqual(asset.RowVersion, updatedAsset.RowVersion);

        // Second transfer to confirm immutable append-only history
        var transfer2 = await service.TransferAssetAsync(
            FullAccessActor,
            new TransferFixedAssetCommand(
                asset.Id,
                new DateOnly(2026, 2, 1),
                ToLocation: "Aqaba Site Office",
                ToCustodianName: "Fadi",
                ToBranchId: 12,
                ToDepartmentId: 21,
                ToCostCenterId: 32,
                ToProjectId: 41,
                Notes: "Moved to Aqaba project site",
                RowVersion: updatedAsset.RowVersion),
            CancellationToken.None);

        var history = store.GetTransfersForAsset(asset.Id);
        Assert.Equal(2, history.Length);
        Assert.Equal(transfer1.Id, history[0].Id);
        Assert.Equal("Amman HQ - Floor 2", history[0].FromLocation);
        Assert.Equal("Irbid Branch - Design Studio", history[0].ToLocation);
        Assert.Equal(transfer2.Id, history[1].Id);
        Assert.Equal("Irbid Branch - Design Studio", history[1].FromLocation);
        Assert.Equal("Aqaba Site Office", history[1].ToLocation);

        // Dispose the asset, then attempt transfer => must be rejected
        var beforeDispose = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        await service.DisposeAssetAsync(
            FullAccessActor,
            new DisposeFixedAssetCommand(
                asset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 2, 15),
                AssetDisposalKind.Scrapping,
                ProceedsBase: 0m,
                ProceedsAccountId: null,
                Reason: "Retired after flood damage",
                RowVersion: beforeDispose.RowVersion),
            CancellationToken.None);

        var disposedAsset = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        var disposedTransferEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.TransferAssetAsync(
                FullAccessActor,
                new TransferFixedAssetCommand(
                    asset.Id,
                    new DateOnly(2026, 2, 20),
                    ToLocation: "Warehouse Scrap Yard",
                    ToCustodianName: "Storekeeper",
                    ToBranchId: 10,
                    ToDepartmentId: 20,
                    ToCostCenterId: 30,
                    ToProjectId: null,
                    Notes: "Invalid transfer of disposed asset",
                    RowVersion: disposedAsset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetMasterRules.InvalidAssetTransferErrorCode, disposedTransferEx.ErrorCode);
    }

    [Fact]
    public async Task StrictLifoReversalBlocksOutOfOrderReversalsAndRestoresBalancesWhenExecutedInOrder()
    {
        var (_, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-LIFO", "Production Assets", 12);

        // 1. Capitalize: Cost 1,200.000 JOD, Salvage 0, Life 12 months => 100.000/month
        var asset = await CapitalizeSimpleAssetAsync(
            service, category.Id, "FA-LIFO-01", "Packaging Line", 1200.000m, 0m, 12, new DateOnly(2026, 1, 1));

        // 2. Run Period 1 (Jan 2026) depreciation => Accum = 100.000, NBV = 1,100.000
        var run1 = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Jan depr"),
            CancellationToken.None);

        // Capitalization reversal blocked while active depreciation exists
        var assetAfterRun1 = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        var capBlockedByDeprEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseCapitalizationAsync(
                FullAccessActor,
                new ReverseCapitalizationCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 1, 31),
                    "Attempt out-of-order capitalization reversal",
                    assetAfterRun1.RowVersion),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.CapitalizationReversalBlockedErrorCode, capBlockedByDeprEx.ErrorCode);

        // 3. Run Period 2 (Feb 2026) depreciation => Accum = 200.000, NBV = 1,000.000
        var run2 = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Feb depr"),
            CancellationToken.None);

        // Reversing Run 1 while Run 2 is still posted must be blocked by LIFO guard
        var lifoViolationEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseDepreciationRunAsync(
                FullAccessActor,
                new ReverseDepreciationRunCommand(
                    run1.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 2, 28),
                    "Attempt to reverse earlier run before later run",
                    run1.RowVersion),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.DepreciationReversalLifoViolationErrorCode, lifoViolationEx.ErrorCode);

        // 4. Dispose asset in March 2026 => Status = Disposed
        var assetAfterRun2 = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        var disposal = await service.DisposeAssetAsync(
            FullAccessActor,
            new DisposeFixedAssetCommand(
                asset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 10),
                AssetDisposalKind.Sale,
                ProceedsBase: 1050.000m,
                ProceedsAccountId: CashBankGlId,
                Reason: "Sold packaging line",
                RowVersion: assetAfterRun2.RowVersion),
            CancellationToken.None);

        // Reversing Run 2 while active disposal exists must be blocked
        var blockedByDisposalEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseDepreciationRunAsync(
                FullAccessActor,
                new ReverseDepreciationRunCommand(
                    run2.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 3, 10),
                    "Attempt to reverse depreciation while disposal is active",
                    run2.RowVersion),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.DepreciationReversalBlockedByDisposalErrorCode, blockedByDisposalEx.ErrorCode);

        // Now unwind in strict LIFO order: Disposal -> Run 2 -> Run 1 -> Capitalization
        var reversedDisposal = await service.ReverseDisposalAsync(
            FullAccessActor,
            new ReverseDisposalCommand(
                disposal.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 11),
                "LIFO step 1: reverse disposal",
                disposal.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(FixedAssetDisposalStatus.Reversed), reversedDisposal.Status);

        var assetAfterDisposalReversal = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        Assert.Equal(nameof(FixedAssetStatus.Active), assetAfterDisposalReversal.Status);
        Assert.Equal(200.000m, assetAfterDisposalReversal.AccumulatedDepreciationBase);
        Assert.Equal(1000.000m, assetAfterDisposalReversal.NetBookValueBase);

        var reversedRun2 = await service.ReverseDepreciationRunAsync(
            FullAccessActor,
            new ReverseDepreciationRunCommand(
                run2.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 11),
                "LIFO step 2: reverse Feb depreciation",
                run2.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(DepreciationRunStatus.Reversed), reversedRun2.Status);

        var assetAfterRun2Reversal = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        Assert.Equal(100.000m, assetAfterRun2Reversal.AccumulatedDepreciationBase);
        Assert.Equal(1100.000m, assetAfterRun2Reversal.NetBookValueBase);
        Assert.Equal(1, assetAfterRun2Reversal.DepreciationPeriodsPosted);

        // Capitalization reversal still blocked while Run 1 remains posted
        var stillBlockedEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseCapitalizationAsync(
                FullAccessActor,
                new ReverseCapitalizationCommand(
                    asset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 3, 11),
                    "Still blocked by Jan depreciation",
                    assetAfterRun2Reversal.RowVersion),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.CapitalizationReversalBlockedErrorCode, stillBlockedEx.ErrorCode);

        var reversedRun1 = await service.ReverseDepreciationRunAsync(
            FullAccessActor,
            new ReverseDepreciationRunCommand(
                run1.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 11),
                "LIFO step 3: reverse Jan depreciation",
                run1.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(DepreciationRunStatus.Reversed), reversedRun1.Status);

        var assetAfterRun1Reversal = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;
        Assert.Equal(0.000m, assetAfterRun1Reversal.AccumulatedDepreciationBase);
        Assert.Equal(1200.000m, assetAfterRun1Reversal.NetBookValueBase);
        Assert.Equal(0, assetAfterRun1Reversal.DepreciationPeriodsPosted);

        var reversedAsset = await service.ReverseCapitalizationAsync(
            FullAccessActor,
            new ReverseCapitalizationCommand(
                asset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 3, 11),
                "LIFO step 4: reverse capitalization",
                assetAfterRun1Reversal.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(FixedAssetStatus.Reversed), reversedAsset.Status);

        // Verify complete GL zero-out and exact reconciliation
        var report = await service.GetRegisterReportAsync(FullAccessActor, new DateOnly(2026, 3, 31), CancellationToken.None);
        Assert.True(report.IsReconciled);
        Assert.Equal(0, report.TotalAssetCount);
        Assert.Equal(0m, report.SubledgerTotalCostBase);
        Assert.Equal(0m, report.GlAssetCostBalanceBase);
        Assert.Equal(0m, report.SubledgerTotalAccumulatedDepreciationBase);
        Assert.Equal(0m, report.GlAccumulatedDepreciationBalanceBase);
        Assert.Equal(0m, report.CostDifferenceBase);
        Assert.Equal(0m, report.AccumulatedDepreciationDifferenceBase);
        Assert.Equal(0m, report.NetBookValueDifferenceBase);
    }

    [Fact]
    public async Task RegisterReconciliationCoversFxCapitalizationComponentizationImpairmentAndGlProof()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-COMP", "HVAC Systems", 20);

        // 1. Foreign-currency parent asset: 10,000.00 USD * 0.709000000000 = 7,090.000 JOD
        var parentAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-FX-PARENT",
                "Industrial Chiller Plant",
                category.Id,
                ParentAssetId: null,
                SerialNumber: "CHILL-001",
                Location: "Mechanical Room",
                CustodianName: "Chief Engineer",
                BranchId: 10, DepartmentId: 20, CostCenterId: 30, ProjectId: null,
                SupplierDocumentLineId: null,
                AcquisitionDate: new DateOnly(2026, 1, 1),
                InServiceDate: new DateOnly(2026, 1, 1),
                CurrencyCode: "USD",
                AcquisitionCostTransaction: 10000.00m,
                ExchangeRate: 0.709000000000m,
                SalvageValueBase: 1090.000m,
                UsefulLifeMonths: 20,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: "Imported USD chiller plant"),
            CancellationToken.None);

        Assert.Equal("USD", parentAsset.AcquisitionCurrencyCode);
        Assert.Equal(10000.00m, parentAsset.AcquisitionCostTransaction);
        Assert.Equal(0.709000000000m, parentAsset.AcquisitionExchangeRate);
        Assert.Equal(7090.000m, parentAsset.AcquisitionCostBase);
        Assert.Equal(7090.000m, parentAsset.NetBookValueBase);

        // 2. Component asset referencing ParentAssetId with shorter useful life (10 months)
        var componentAsset = await service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-COMP-01",
                "Chiller Compressor Module",
                category.Id,
                ParentAssetId: parentAsset.Id,
                SerialNumber: "COMP-001",
                Location: "Mechanical Room",
                CustodianName: "Chief Engineer",
                BranchId: 10, DepartmentId: 20, CostCenterId: 30, ProjectId: null,
                SupplierDocumentLineId: null,
                AcquisitionDate: new DateOnly(2026, 1, 1),
                InServiceDate: new DateOnly(2026, 1, 1),
                CurrencyCode: "JOD",
                AcquisitionCostTransaction: 1000.000m,
                ExchangeRate: 1m,
                SalvageValueBase: 100.000m,
                UsefulLifeMonths: 10,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: "Major replaceable compressor component"),
            CancellationToken.None);

        Assert.Equal(parentAsset.Id, componentAsset.ParentAssetId);

        // Invalid ParentAssetId must be rejected
        var missingParentEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.CapitalizeAssetAsync(
                FullAccessActor,
                new CapitalizeFixedAssetCommand(
                    Guid.NewGuid(),
                    "FA-COMP-BAD",
                    "Orphan Component",
                    category.Id,
                    ParentAssetId: 999999,
                    null, null, null, null, null, null, null, null,
                    new DateOnly(2026, 1, 1),
                    new DateOnly(2026, 1, 1),
                    "JOD", 500.000m, 1m, 0m, 10,
                    DepreciationMethod.StraightLine, null,
                    ApVendorGlId, "Invalid parent link"),
                CancellationToken.None));
        Assert.Equal(InMemoryFixedAssetsStore.ParentAssetNotFoundErrorCode, missingParentEx.ErrorCode);

        // 3. Run Jan 2026 depreciation:
        // Parent: (7090 - 1090) / 20 = 300.000 => Accum = 300.000, NBV = 6790.000
        // Component: (1000 - 100) / 10 = 90.000 => Accum = 90.000, NBV = 910.000
        await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Jan depr"),
            CancellationToken.None);

        var compAfterDepr = (await service.GetAssetAsync(FullAccessActor, componentAsset.Id, CancellationToken.None))!;
        Assert.Equal(90.000m, compAfterDepr.AccumulatedDepreciationBase);
        Assert.Equal(910.000m, compAfterDepr.NetBookValueBase);

        // 4. Impairment headroom guard: recoverable headroom = NBV (910.000) - Salvage (100.000) = 810.000 JOD.
        // Attempting impairment of 810.001 must throw FA_IMPAIRMENT_EXCEEDS_RECOVERABLE_HEADROOM.
        var headroomEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ImpairAssetAsync(
                FullAccessActor,
                new ImpairFixedAssetCommand(
                    componentAsset.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 2, 10),
                    ImpairmentAmountBase: 810.001m,
                    Reason: "Excessive impairment beyond salvage floor",
                    RowVersion: compAfterDepr.RowVersion),
                CancellationToken.None));
        Assert.Equal(
            AssetDisposalAndImpairmentCalculator.ImpairmentExceedsRecoverableHeadroomErrorCode,
            headroomEx.ErrorCode);

        // Valid impairment of 210.000 JOD => Accum becomes 300.000, NBV becomes 700.000, ImpairmentTotal = 210.000
        var impairment = await service.ImpairAssetAsync(
            FullAccessActor,
            new ImpairFixedAssetCommand(
                componentAsset.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 2, 10),
                ImpairmentAmountBase: 210.000m,
                Reason: "Thermal efficiency degradation",
                RowVersion: compAfterDepr.RowVersion),
            CancellationToken.None);

        Assert.Equal(nameof(FixedAssetImpairmentStatus.Posted), impairment.Status);
        Assert.Equal(210.000m, impairment.ImpairmentAmountBase);
        Assert.Equal(910.000m, impairment.NetBookValueBeforeBase);
        Assert.Equal(700.000m, impairment.NetBookValueAfterBase);

        var impJournal = store.GetJournal(impairment.JournalEntryId!.Value);
        Assert.Equal(210.000m, impJournal.TotalDebit);
        Assert.Equal(210.000m, impJournal.TotalCredit);
        Assert.Contains(impJournal.Lines, l => l.AccountId == ImpairmentLossGlId && l.Debit == 210.000m);
        Assert.Contains(impJournal.Lines, l => l.AccountId == AccumDeprGlId && l.Credit == 210.000m);

        var compAfterImpairment = (await service.GetAssetAsync(FullAccessActor, componentAsset.Id, CancellationToken.None))!;
        Assert.Equal(300.000m, compAfterImpairment.AccumulatedDepreciationBase);
        Assert.Equal(210.000m, compAfterImpairment.ImpairmentTotalBase);
        Assert.Equal(700.000m, compAfterImpairment.NetBookValueBase);

        // 5. Asset-to-GL reconciliation report proof:
        // Subledger active cost = 7,090.000 + 1,000.000 = 8,090.000
        // Subledger active accum depr (incl. impairment) = 300.000 + 300.000 = 600.000
        // Subledger active NBV = 7,490.000
        var report = await service.GetRegisterReportAsync(
            FullAccessActor,
            new DateOnly(2026, 2, 28),
            CancellationToken.None);

        Assert.Equal("JOD", report.BaseCurrencyCode);
        Assert.Equal(2, report.TotalAssetCount);
        Assert.Equal(2, report.ActiveAssetCount);
        Assert.Equal(8090.000m, report.SubledgerTotalCostBase);
        Assert.Equal(600.000m, report.SubledgerTotalAccumulatedDepreciationBase);
        Assert.Equal(7490.000m, report.SubledgerTotalNetBookValueBase);
        Assert.Equal(8090.000m, report.GlAssetCostBalanceBase);
        Assert.Equal(600.000m, report.GlAccumulatedDepreciationBalanceBase);
        Assert.Equal(0m, report.CostDifferenceBase);
        Assert.Equal(0m, report.AccumulatedDepreciationDifferenceBase);
        Assert.Equal(0m, report.NetBookValueDifferenceBase);
        Assert.True(report.IsReconciled);
    }

    [Fact]
    public async Task ServerSidePermissionsEnforceViewManageDepreciateAndDisposeGuards()
    {
        var (_, service) = CreateHarness();

        // Prepare valid fixtures with FullAccessActor
        var category = await CreateStraightLineCategoryAsync(service, "CAT-SEC", "Security Assets", 12);
        var asset = await CapitalizeSimpleAssetAsync(
            service, category.Id, "FA-SEC-01", "Protected Asset", 1200.000m, 0m, 12, new DateOnly(2026, 1, 1));
        var run = await service.RunPeriodDepreciationAsync(
            FullAccessActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 1, new DateOnly(2026, 1, 31), "Seed run"),
            CancellationToken.None);
        asset = (await service.GetAssetAsync(FullAccessActor, asset.Id, CancellationToken.None))!;

        // 1. NoPermissionsActor blocked from all FixedAssets.View operations
        var exView1 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ListCategoriesAsync(NoPermissionsActor, CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exView1.ErrorCode);

        var exView2 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ListAssetsAsync(NoPermissionsActor, CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exView2.ErrorCode);

        var exView3 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.GetAssetAsync(NoPermissionsActor, asset.Id, CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exView3.ErrorCode);

        var exView4 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.GetRegisterReportAsync(NoPermissionsActor, new DateOnly(2026, 1, 31), CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exView4.ErrorCode);

        // 2. ViewOnlyActor allowed all reads, denied all mutations
        Assert.Single(await service.ListCategoriesAsync(ViewOnlyActor, CancellationToken.None));
        Assert.Single(await service.ListAssetsAsync(ViewOnlyActor, CancellationToken.None));
        Assert.NotNull(await service.GetAssetAsync(ViewOnlyActor, asset.Id, CancellationToken.None));
        Assert.True((await service.GetRegisterReportAsync(ViewOnlyActor, new DateOnly(2026, 1, 31), CancellationToken.None)).IsReconciled);

        var exManage1 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.CreateCategoryAsync(
                ViewOnlyActor,
                new CreateAssetCategoryCommand(
                    "CAT-DENY", "Denied", 12, DepreciationMethod.StraightLine, null,
                    AssetCostGlId, AccumDeprGlId, DeprExpenseGlId, DisposalGainGlId, DisposalLossGlId, ImpairmentLossGlId),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exManage1.ErrorCode);

        var exManage2 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.CapitalizeAssetAsync(
                ViewOnlyActor,
                new CapitalizeFixedAssetCommand(
                    Guid.NewGuid(), "FA-DENY", "Denied", category.Id, null, null, null, null, null, null, null, null, null,
                    new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 1), "JOD", 100.000m, 1m, 0m, 12,
                    DepreciationMethod.StraightLine, null, ApVendorGlId, "Denied"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exManage2.ErrorCode);

        var exManage3 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.TransferAssetAsync(
                ViewOnlyActor,
                new TransferFixedAssetCommand(
                    asset.Id, new DateOnly(2026, 2, 1), "New Loc", null, null, null, null, null, "Denied", asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exManage3.ErrorCode);

        var exManage4 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ImpairAssetAsync(
                ViewOnlyActor,
                new ImpairFixedAssetCommand(
                    asset.Id, Guid.NewGuid(), new DateOnly(2026, 2, 1), 10.000m, "Denied", asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exManage4.ErrorCode);

        var exManage5 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseCapitalizationAsync(
                ViewOnlyActor,
                new ReverseCapitalizationCommand(
                    asset.Id, Guid.NewGuid(), new DateOnly(2026, 2, 1), "Denied", asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exManage5.ErrorCode);

        // 3. ManageOnlyActor denied Depreciate and Dispose
        var exDepr1 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.RunPeriodDepreciationAsync(
                ManageOnlyActor,
                new RunPeriodDepreciationCommand(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Denied"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exDepr1.ErrorCode);

        var exDepr2 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseDepreciationRunAsync(
                ManageOnlyActor,
                new ReverseDepreciationRunCommand(run.Id, Guid.NewGuid(), new DateOnly(2026, 2, 1), "Denied", run.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exDepr2.ErrorCode);

        var exDisp1 = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.DisposeAssetAsync(
                ManageOnlyActor,
                new DisposeFixedAssetCommand(
                    asset.Id, Guid.NewGuid(), new DateOnly(2026, 2, 10), AssetDisposalKind.Scrapping, 0m, null, "Denied", asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exDisp1.ErrorCode);

        // 4. DepreciateOnlyActor allowed RunPeriodDepreciationAsync, denied Dispose
        var febRun = await service.RunPeriodDepreciationAsync(
            DepreciateOnlyActor,
            new RunPeriodDepreciationCommand(Guid.NewGuid(), 2, new DateOnly(2026, 2, 28), "Authorized depr"),
            CancellationToken.None);
        Assert.Equal(nameof(DepreciationRunStatus.Posted), febRun.Status);

        asset = (await service.GetAssetAsync(ViewOnlyActor, asset.Id, CancellationToken.None))!;
        var exDeprDispose = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.DisposeAssetAsync(
                DepreciateOnlyActor,
                new DisposeFixedAssetCommand(
                    asset.Id, Guid.NewGuid(), new DateOnly(2026, 3, 1), AssetDisposalKind.Scrapping, 0m, null, "Denied", asset.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exDeprDispose.ErrorCode);

        // 5. DisposeOnlyActor allowed Dispose and ReverseDisposal, denied Depreciate
        var disposal = await service.DisposeAssetAsync(
            DisposeOnlyActor,
            new DisposeFixedAssetCommand(
                asset.Id, Guid.NewGuid(), new DateOnly(2026, 3, 1), AssetDisposalKind.Scrapping, 0m, null, "Authorized scrap", asset.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(FixedAssetDisposalStatus.Posted), disposal.Status);

        var exDispDepr = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.ReverseDepreciationRunAsync(
                DisposeOnlyActor,
                new ReverseDepreciationRunCommand(febRun.Id, Guid.NewGuid(), new DateOnly(2026, 3, 2), "Denied", febRun.RowVersion),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.PermissionDeniedErrorCode, exDispDepr.ErrorCode);

        var reversedDisposal = await service.ReverseDisposalAsync(
            DisposeOnlyActor,
            new ReverseDisposalCommand(disposal.Id, Guid.NewGuid(), new DateOnly(2026, 3, 2), "Authorized reversal", disposal.RowVersion),
            CancellationToken.None);
        Assert.Equal(nameof(FixedAssetDisposalStatus.Reversed), reversedDisposal.Status);
    }

    private static (InMemoryFixedAssetsStore Store, FixedAssetsService Service) CreateHarness(TimeProvider? clock = null)
    {
        var store = new InMemoryFixedAssetsStore(CompanyId);
        var service = new FixedAssetsService(store, clock ?? new MutableTimeProvider(new DateTimeOffset(2026, 1, 15, 10, 0, 0, TimeSpan.Zero)));
        return (store, service);
    }

    private static Task<AssetCategoryView> CreateStraightLineCategoryAsync(
        FixedAssetsService service,
        string code,
        string name,
        int defaultUsefulLifeMonths) =>
        service.CreateCategoryAsync(
            FullAccessActor,
            new CreateAssetCategoryCommand(
                code,
                name,
                defaultUsefulLifeMonths,
                DepreciationMethod.StraightLine,
                DefaultDecliningBalanceRatePercent: null,
                AssetCostAccountId: AssetCostGlId,
                AccumulatedDepreciationAccountId: AccumDeprGlId,
                DepreciationExpenseAccountId: DeprExpenseGlId,
                DisposalGainAccountId: DisposalGainGlId,
                DisposalLossAccountId: DisposalLossGlId,
                ImpairmentLossAccountId: ImpairmentLossGlId),
            CancellationToken.None);

    private static Task<FixedAssetView> CapitalizeSimpleAssetAsync(
        FixedAssetsService service,
        long categoryId,
        string assetCode,
        string name,
        decimal costBase,
        decimal salvageBase,
        int usefulLifeMonths,
        DateOnly inServiceDate) =>
        service.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                assetCode,
                name,
                categoryId,
                ParentAssetId: null,
                SerialNumber: null,
                Location: "Main Facility",
                CustodianName: "Operations",
                BranchId: 10,
                DepartmentId: 20,
                CostCenterId: 30,
                ProjectId: null,
                SupplierDocumentLineId: null,
                AcquisitionDate: inServiceDate,
                InServiceDate: inServiceDate,
                CurrencyCode: "JOD",
                AcquisitionCostTransaction: costBase,
                ExchangeRate: 1m,
                SalvageValueBase: salvageBase,
                UsefulLifeMonths: usefulLifeMonths,
                DepreciationMethod: DepreciationMethod.StraightLine,
                DecliningBalanceRatePercent: null,
                OffsetAccountId: ApVendorGlId,
                Description: $"Capitalize {name}"),
            CancellationToken.None);

    [Fact]
    public async Task ForeignAssetCapitalizationRejectsExchangeRateMismatchAndControlAccounts()
    {
        var (store, service) = CreateHarness();
        var category = await CreateStraightLineCategoryAsync(service, "CAT-FX-CTRL", "Equipment", 24);

        store.SetActiveExchangeRate("USD", 0.709m);

        var mismatchEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.CapitalizeAssetAsync(
                FullAccessActor,
                new CapitalizeFixedAssetCommand(
                    Guid.NewGuid(),
                    "FA-FX-BAD",
                    "Foreign CNC",
                    category.Id,
                    null, null, "Amman", "Tariq", 10, 20, 30, null, null,
                    new DateOnly(2026, 6, 15),
                    new DateOnly(2026, 6, 15),
                    "USD",
                    1000.00m,
                    0.750m,
                    0m,
                    24,
                    DepreciationMethod.StraightLine,
                    null,
                    ApVendorGlId,
                    "Mismatched USD rate"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.ExchangeRateMismatchErrorCode, mismatchEx.ErrorCode);

        var controlEx = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            service.CapitalizeAssetAsync(
                FullAccessActor,
                new CapitalizeFixedAssetCommand(
                    Guid.NewGuid(),
                    "FA-CTRL-BAD",
                    "Control Offset Asset",
                    category.Id,
                    null, null, "Amman", "Tariq", 10, 20, 30, null, null,
                    new DateOnly(2026, 6, 15),
                    new DateOnly(2026, 6, 15),
                    "JOD",
                    1000.000m,
                    1m,
                    0m,
                    24,
                    DepreciationMethod.StraightLine,
                    null,
                    ControlApGlId,
                    "Control account offset"),
                CancellationToken.None));
        Assert.Equal(FixedAssetsService.ControlAccountNotAllowedErrorCode, controlEx.ErrorCode);
    }

    private sealed class MutableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void SetUtcNow(DateTimeOffset utcNow) => _utcNow = utcNow;
    }

    private sealed record PostedJournalLine(long AccountId, decimal Debit, decimal Credit, string Description);

    private sealed record PostedJournal(
        long Id,
        string JournalNo,
        DateOnly PostingDate,
        IReadOnlyList<PostedJournalLine> Lines)
    {
        public decimal TotalDebit => Lines.Sum(l => l.Debit);
        public decimal TotalCredit => Lines.Sum(l => l.Credit);
    }

    private sealed record AccountingPeriodInfo(long Id, DateOnly StartDate, DateOnly EndDate, bool IsOpen);

    private sealed record CommandExecutionRecord(byte[] RequestHash, long TargetEntityId);

    [Fact]
    public async Task ImpairAssetRequiresWorkflowApprovalWhenPolicyIsActive()
    {
        var ct = TestContext.Current.CancellationToken;
        var store = new InMemoryFixedAssetsStore(CompanyId);
        var setupService = new FixedAssetsService(store, TimeProvider.System);

        var category = await setupService.CreateCategoryAsync(
            FullAccessActor,
            new CreateAssetCategoryCommand(
                "CAT-WF-01",
                "Machinery",
                60,
                DepreciationMethod.StraightLine,
                null,
                AssetCostGlId,
                AccumDeprGlId,
                DeprExpenseGlId,
                DisposalGainGlId,
                DisposalLossGlId,
                ImpairmentLossGlId),
            ct);

        var asset = await setupService.CapitalizeAssetAsync(
            FullAccessActor,
            new CapitalizeFixedAssetCommand(
                Guid.NewGuid(),
                "FA-WF-01",
                "CNC Machine",
                category.Id,
                null,
                "SN-WF-01",
                "Plant A",
                "Ops Manager",
                null,
                null,
                null,
                null,
                null,
                new DateOnly(2026, 1, 10),
                new DateOnly(2026, 1, 10),
                "JOD",
                12000.000m,
                1m,
                0m,
                60,
                DepreciationMethod.StraightLine,
                null,
                CashBankGlId,
                "Capitalize CNC machine"),
            ct);

        var policy = new WorkflowPolicyDefinition(
            FixedAssetsService.ImpairmentWorkflowPolicyKey,
            FixedAssetsService.AssetWorkflowSubjectType,
            RequireMakerCheckerSeparation: true,
            [new WorkflowThresholdRoute(0m, null, [new WorkflowApprovalStepDefinition(1, PermissionKeys.WorkflowApproveSupervisor)])]);

        var impairmentDate = new DateOnly(2026, 2, 15);
        var command = new ImpairFixedAssetCommand(
            asset.Id,
            Guid.NewGuid(),
            impairmentDate,
            1000.000m,
            "Recoverable amount decline",
            asset.RowVersion);

        var blockedService = new FixedAssetsService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubFixedAssetWorkflowStore(policy, null)));

        var ex = await Assert.ThrowsAsync<FixedAssetDomainException>(() =>
            blockedService.ImpairAssetAsync(FullAccessActor, command, ct));
        Assert.Equal(FixedAssetsService.WorkflowApprovalRequiredErrorCode, ex.ErrorCode);

        var binding = FixedAssetsService.BuildImpairmentWorkflowBinding(
            Convert.FromBase64String(asset.RowVersion),
            asset.Id,
            impairmentDate,
            1000.000m);
        var approvedSnapshot = new WorkflowSnapshot(
            Id: 701,
            CompanyId: CompanyId,
            PolicyKey: FixedAssetsService.ImpairmentWorkflowPolicyKey,
            SubjectType: FixedAssetsService.AssetWorkflowSubjectType,
            SubjectId: asset.Id,
            State: WorkflowState.Approved,
            Amount: 1000.000m,
            MakerUserId: UserId,
            PayloadVersion: binding.PayloadVersion,
            PayloadHash: binding.PayloadHash,
            CurrentStepSequence: 1,
            RequireMakerCheckerSeparation: true,
            Steps: [],
            RowVersion: [0, 0, 0, 0, 0, 0, 0, 1]);

        var approvedService = new FixedAssetsService(
            store,
            TimeProvider.System,
            new WorkflowApprovalGate(new StubFixedAssetWorkflowStore(policy, approvedSnapshot)));

        var impairment = await approvedService.ImpairAssetAsync(FullAccessActor, command, ct);
        Assert.Equal("Posted", impairment.Status);
        Assert.Equal(1000.000m, impairment.ImpairmentAmountBase);
    }

    private sealed class StubFixedAssetWorkflowStore(
        WorkflowPolicyDefinition? policyDefinition,
        WorkflowSnapshot? latestWorkflow) : IWorkflowStore
    {
        public Task<WorkflowPolicyDefinition?> GetEffectivePolicyAsync(long companyId, string policyKey, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(policyDefinition);
        public Task<WorkflowSnapshot?> GetAsync(long companyId, long workflowId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
        public Task<WorkflowSnapshot?> FindLatestBySubjectAsync(long companyId, string policyKey, string subjectType, long subjectId, CancellationToken cancellationToken) =>
            Task.FromResult(latestWorkflow);
        public Task<IReadOnlyList<WorkflowSnapshot>> ListSubmittedAsync(long companyId, int limit, CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WorkflowSnapshot>>([]);
        public Task<WorkflowDelegationSnapshot?> FindDelegationAsync(long companyId, long delegateUserId, string requiredPermission, DateTime occurredAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult<WorkflowDelegationSnapshot?>(null);
        public Task<WorkflowStoreWriteResult> SubmitAsync(long companyId, Guid correlationId, DateTime occurredAtUtc, WorkflowSubmissionMutation mutation, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<WorkflowStoreWriteResult> DecideAsync(long companyId, long workflowId, Guid correlationId, WorkflowDecisionMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
        public Task<WorkflowStoreWriteResult> OverrideAsync(long companyId, long workflowId, Guid correlationId, WorkflowOverrideMutation mutation, byte[] expectedRowVersion, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private sealed class InMemoryFixedAssetsStore : IFixedAssetsStore
    {
        public const string ConcurrencyConflictErrorCode = "FA_CONCURRENCY_CONFLICT";
        public const string CommandIdReuseMismatchErrorCode = "FA_COMMAND_ID_REUSE_MISMATCH";
        public const string PeriodNotFoundErrorCode = "FA_PERIOD_NOT_FOUND";
        public const string PeriodLockedErrorCode = "FA_PERIOD_LOCKED";
        public const string ParentAssetNotFoundErrorCode = "FA_PARENT_ASSET_NOT_FOUND";
        public const string AssetNotActiveErrorCode = "FA_ASSET_NOT_ACTIVE";
        public const string CapitalizationReversalBlockedErrorCode = "FA_CAPITALIZATION_REVERSAL_BLOCKED";
        public const string DepreciationRunAlreadyPostedErrorCode = "FA_DEPRECIATION_RUN_ALREADY_POSTED";
        public const string DepreciationRunNotFoundErrorCode = "FA_DEPRECIATION_RUN_NOT_FOUND";
        public const string DepreciationRunNotPostedErrorCode = "FA_DEPRECIATION_RUN_NOT_POSTED";
        public const string DepreciationReversalLifoViolationErrorCode = "FA_DEPRECIATION_REVERSAL_LIFO_VIOLATION";
        public const string DepreciationReversalBlockedByDisposalErrorCode = "FA_DEPRECIATION_REVERSAL_BLOCKED_BY_DISPOSAL";
        public const string DisposalNotFoundErrorCode = "FA_DISPOSAL_NOT_FOUND";
        public const string DisposalNotPostedErrorCode = "FA_DISPOSAL_NOT_POSTED";
        public const string ReversalFailedErrorCode = "FA_REVERSAL_FAILED";

        private readonly Lock _gate = new();
        private readonly long _companyId;
        private readonly Dictionary<long, FixedAssetGlAccountInfo> _accounts = new();
        private readonly Dictionary<string, FixedAssetCurrencyInfo> _currencies = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<long, AccountingPeriodInfo> _periods = new();
        private readonly Dictionary<long, FixedAssetCategoryRecord> _categories = new();
        private readonly Dictionary<long, FixedAssetRecord> _assets = new();
        private readonly Dictionary<long, FixedAssetDepreciationRunRecord> _runs = new();
        private readonly List<FixedAssetDepreciationLineRecord> _runLines = [];
        private readonly List<FixedAssetTransferRecord> _transfers = [];
        private readonly Dictionary<long, FixedAssetDisposalRecord> _disposals = new();
        private readonly Dictionary<long, FixedAssetImpairmentRecord> _impairments = new();
        private readonly Dictionary<long, PostedJournal> _journals = new();
        private readonly Dictionary<Guid, CommandExecutionRecord> _commands = new();

        private long _nextCategoryId = 1;
        private long _nextAssetId = 1;
        private long _nextRunId = 1;
        private long _nextRunLineId = 1;
        private long _nextTransferId = 1;
        private long _nextDisposalId = 1;
        private long _nextImpairmentId = 1;
        private long _nextJournalId = 1;
        private long _rowVersionCounter = 1;

        public InMemoryFixedAssetsStore(long companyId)
        {
            _companyId = companyId;

            _currencies["JOD"] = new FixedAssetCurrencyInfo("JOD", 3, true);
            _currencies["USD"] = new FixedAssetCurrencyInfo("USD", 2, true);
            _currencies["EUR"] = new FixedAssetCurrencyInfo("EUR", 2, true);

            _accounts[AssetCostGlId] = new FixedAssetGlAccountInfo(AssetCostGlId, "1501", "Fixed Assets Cost", true, true, false, false);
            _accounts[AccumDeprGlId] = new FixedAssetGlAccountInfo(AccumDeprGlId, "1509", "Accumulated Depreciation", true, true, false, false);
            _accounts[DeprExpenseGlId] = new FixedAssetGlAccountInfo(DeprExpenseGlId, "5401", "Depreciation Expense", true, true, false, false);
            _accounts[DisposalGainGlId] = new FixedAssetGlAccountInfo(DisposalGainGlId, "4901", "Gain on Disposal of Fixed Assets", true, true, false, false);
            _accounts[DisposalLossGlId] = new FixedAssetGlAccountInfo(DisposalLossGlId, "5901", "Loss on Disposal of Fixed Assets", true, true, false, false);
            _accounts[ImpairmentLossGlId] = new FixedAssetGlAccountInfo(ImpairmentLossGlId, "5402", "Impairment Loss on Fixed Assets", true, true, false, false);
            _accounts[CashBankGlId] = new FixedAssetGlAccountInfo(CashBankGlId, "1101", "Cash and Bank", true, true, false, false);
            _accounts[ApVendorGlId] = new FixedAssetGlAccountInfo(ApVendorGlId, "2101", "Accounts Payable", true, true, false, false);
            _accounts[ControlApGlId] = new FixedAssetGlAccountInfo(ControlApGlId, "2199", "AP Control", true, true, true, true);

            for (var month = 1; month <= 12; month++)
            {
                var start = new DateOnly(2026, month, 1);
                var end = start.AddMonths(1).AddDays(-1);
                _periods[month] = new AccountingPeriodInfo(month, start, end, true);
            }
        }

        public PostedJournal[] PostedJournals
        {
            get
            {
                lock (_gate)
                {
                    return _journals.Values.OrderBy(j => j.Id).ToArray();
                }
            }
        }

        public FixedAssetDepreciationRunRecord[] DepreciationRuns
        {
            get
            {
                lock (_gate)
                {
                    return _runs.Values.OrderBy(r => r.Id).ToArray();
                }
            }
        }

        public PostedJournal GetJournal(long journalId)
        {
            lock (_gate)
            {
                return _journals[journalId];
            }
        }

        public FixedAssetTransferRecord[] GetTransfersForAsset(long assetId)
        {
            lock (_gate)
            {
                return _transfers
                    .Where(t => t.FixedAssetId == assetId)
                    .OrderBy(t => t.Id)
                    .ToArray();
            }
        }

        public Task<FixedAssetCompanyContext?> GetCompanyContextAsync(long companyId, CancellationToken cancellationToken) =>
            Task.FromResult<FixedAssetCompanyContext?>(
                companyId == _companyId
                    ? new FixedAssetCompanyContext(_companyId, "JOD", CurrencyRules.JordanBaseCurrencyScale)
                    : null);

        public Task<FixedAssetCurrencyInfo?> GetCurrencyAsync(long companyId, string currencyCode, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    companyId == _companyId && _currencies.TryGetValue(currencyCode, out var info)
                        ? info
                        : null);
            }
        }

        private readonly Dictionary<string, decimal> _activeExchangeRates = new(StringComparer.OrdinalIgnoreCase);

        public void SetActiveExchangeRate(string currencyCode, decimal rate)
        {
            lock (_gate)
            {
                _activeExchangeRates[currencyCode.Trim().ToUpperInvariant()] = rate;
            }
        }

        public Task<decimal?> GetActiveExchangeRateAsync(
            long companyId,
            string transactionCurrencyCode,
            string baseCurrencyCode,
            DateOnly effectiveDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    companyId == _companyId && _activeExchangeRates.TryGetValue(transactionCurrencyCode, out var rate)
                        ? (decimal?)rate
                        : null);
            }
        }

        public Task<FixedAssetGlAccountInfo?> GetGlAccountAsync(long companyId, long glAccountId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    companyId == _companyId && _accounts.TryGetValue(glAccountId, out var info)
                        ? info
                        : null);
            }
        }

        public Task<FixedAssetCategoryRecord?> GetCategoryByIdAsync(long companyId, long categoryId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                return Task.FromResult(
                    companyId == _companyId && _categories.TryGetValue(categoryId, out var cat)
                        ? CloneCategory(cat)
                        : null);
            }
        }

        public Task<IReadOnlyList<FixedAssetCategoryRecord>> ListCategoriesAsync(long companyId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<FixedAssetCategoryRecord> result = companyId == _companyId
                    ? _categories.Values.OrderBy(c => c.Code).Select(CloneCategory).ToArray()
                    : [];
                return Task.FromResult(result);
            }
        }

        public Task<FixedAssetCategoryRecord> CreateCategoryAsync(
            FixedAssetCategoryRecord record,
            long userId,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                record.Id = _nextCategoryId++;
                record.RowVersion = NextRowVersion();
                _categories[record.Id] = CloneCategory(record);
                return Task.FromResult(CloneCategory(record));
            }
        }

        public Task<FixedAssetDetailsRow?> GetAssetByIdAsync(long companyId, long assetId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != _companyId || !_assets.TryGetValue(assetId, out var asset))
                {
                    return Task.FromResult<FixedAssetDetailsRow?>(null);
                }

                return Task.FromResult<FixedAssetDetailsRow?>(BuildDetailsRow(asset));
            }
        }

        public Task<IReadOnlyList<FixedAssetDetailsRow>> ListAssetsAsync(long companyId, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                IReadOnlyList<FixedAssetDetailsRow> result = companyId == _companyId
                    ? _assets.Values.OrderBy(a => a.AssetCode).Select(BuildDetailsRow).ToArray()
                    : [];
                return Task.FromResult(result);
            }
        }

        public Task<FixedAssetDetailsRow> CapitalizeAssetAsync(
            long companyId,
            Guid commandId,
            FixedAssetCategoryRecord category,
            string assetCode,
            string name,
            long? parentAssetId,
            string? serialNumber,
            string? location,
            string? custodianName,
            long? branchId,
            long? departmentId,
            long? costCenterId,
            long? projectId,
            long? supplierDocumentLineId,
            DateOnly acquisitionDate,
            DateOnly inServiceDate,
            string currencyCode,
            decimal acquisitionCostTransaction,
            decimal exchangeRate,
            decimal acquisitionCostBase,
            decimal salvageValueBase,
            int usefulLifeMonths,
            DepreciationMethod depreciationMethod,
            decimal? decliningBalanceRatePercent,
            long offsetAccountId,
            string baseCurrencyCode,
            string description,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"CapitalizeFixedAsset|{companyId}|{assetCode}|{category.Id}|{acquisitionDate:yyyy-MM-dd}|{inServiceDate:yyyy-MM-dd}|{currencyCode}|{acquisitionCostTransaction.ToString(CultureInfo.InvariantCulture)}|{exchangeRate.ToString(CultureInfo.InvariantCulture)}|{salvageValueBase.ToString(CultureInfo.InvariantCulture)}|{usefulLifeMonths}|{(byte)depreciationMethod}|{offsetAccountId}|{description}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(BuildDetailsRow(_assets[existing.TargetEntityId]));
                }

                if (parentAssetId.HasValue)
                {
                    var parentExists = _assets.TryGetValue(parentAssetId.Value, out var parent) &&
                                       parent.Status != (byte)FixedAssetStatus.Reversed;
                    if (!parentExists)
                    {
                        throw new FixedAssetDomainException(
                            ParentAssetNotFoundErrorCode,
                            $"Parent fixed asset {parentAssetId.Value} was not found.");
                    }
                }

                RequireOpenPeriodByDate(acquisitionDate);

                var journal = PostJournal(
                    acquisitionDate,
                    "FAC",
                    [
                        new PostedJournalLine(category.AssetCostAccountId, acquisitionCostBase, 0m, description),
                        new PostedJournalLine(offsetAccountId, 0m, acquisitionCostBase, description)
                    ]);

                var initialStatus = acquisitionCostBase == salvageValueBase
                    ? (byte)FixedAssetStatus.FullyDepreciated
                    : (byte)FixedAssetStatus.Active;

                var asset = new FixedAssetRecord
                {
                    Id = _nextAssetId++,
                    CompanyId = companyId,
                    AssetCode = assetCode,
                    Name = name,
                    Description = description,
                    SerialNumber = serialNumber,
                    CategoryId = category.Id,
                    ParentAssetId = parentAssetId,
                    BranchId = branchId,
                    DepartmentId = departmentId,
                    CostCenterId = costCenterId,
                    ProjectId = projectId,
                    Location = location,
                    Custodian = custodianName,
                    AcquisitionDate = acquisitionDate,
                    InServiceDate = inServiceDate,
                    CurrencyCode = currencyCode,
                    ExchangeRate = exchangeRate,
                    AcquisitionCostTransaction = acquisitionCostTransaction,
                    AcquisitionCostBase = acquisitionCostBase,
                    SalvageValueBase = salvageValueBase,
                    AccumulatedDepreciationBase = 0m,
                    NetBookValueBase = acquisitionCostBase,
                    UsefulLifeMonths = usefulLifeMonths,
                    DepreciationMethod = (byte)depreciationMethod,
                    DecliningBalanceRatePercent = decliningBalanceRatePercent,
                    Status = initialStatus,
                    SupplierDocumentLineId = supplierDocumentLineId,
                    AcquisitionJournalEntryId = journal.Id,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    UpdatedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _assets[asset.Id] = asset;
                _commands[commandId] = new CommandExecutionRecord(requestHash, asset.Id);
                return Task.FromResult(BuildDetailsRow(asset));
            }
        }

        public Task<FixedAssetDetailsRow> ReverseCapitalizationAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"ReverseFixedAssetCapitalization|{companyId}|{assetId}|{reversalDate:yyyy-MM-dd}|{reason}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(BuildDetailsRow(_assets[existing.TargetEntityId]));
                }

                if (!_assets.TryGetValue(assetId, out var asset))
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                EnsureRowVersion(asset.RowVersion, expectedRowVersion, "FixedAsset");

                if ((FixedAssetStatus)asset.Status is not (FixedAssetStatus.Active or FixedAssetStatus.FullyDepreciated))
                {
                    throw new FixedAssetDomainException(
                        AssetNotActiveErrorCode,
                        $"Fixed asset '{asset.AssetCode}' cannot have its capitalization reversed from status '{(FixedAssetStatus)asset.Status}'.");
                }

                var hasActiveDepr = _runLines.Any(l =>
                    l.FixedAssetId == assetId &&
                    _runs[l.DepreciationRunId].Status == (byte)DepreciationRunStatus.Posted);
                if (hasActiveDepr)
                {
                    throw new FixedAssetDomainException(
                        CapitalizationReversalBlockedErrorCode,
                        $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while non-reversed depreciation runs exist.");
                }

                var hasActiveDisposal = _disposals.Values.Any(d =>
                    d.FixedAssetId == assetId && d.Status == (byte)FixedAssetDisposalStatus.Posted);
                if (hasActiveDisposal)
                {
                    throw new FixedAssetDomainException(
                        CapitalizationReversalBlockedErrorCode,
                        $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while a non-reversed disposal exists.");
                }

                var hasActiveImpairment = _impairments.Values.Any(i =>
                    i.FixedAssetId == assetId && i.Status == (byte)FixedAssetImpairmentStatus.Posted);
                if (hasActiveImpairment)
                {
                    throw new FixedAssetDomainException(
                        CapitalizationReversalBlockedErrorCode,
                        $"Cannot reverse capitalization of fixed asset '{asset.AssetCode}' while a non-reversed impairment exists.");
                }

                RequireOpenPeriodByDate(reversalDate);

                var reversalJournal = ReverseJournal(asset.AcquisitionJournalEntryId!.Value, reversalDate, reason);
                asset.Status = (byte)FixedAssetStatus.Reversed;
                asset.ReversalJournalEntryId = reversalJournal.Id;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _commands[commandId] = new CommandExecutionRecord(requestHash, asset.Id);
                return Task.FromResult(BuildDetailsRow(asset));
            }
        }

        public Task<FixedAssetDepreciationRunResult> RunPeriodDepreciationAsync(
            long companyId,
            Guid commandId,
            long accountingPeriodId,
            DateOnly runDate,
            string? notes,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"RunFixedAssetPeriodDepreciation|{companyId}|{accountingPeriodId}|{runDate:yyyy-MM-dd}|{notes}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(BuildRunResult(_runs[existing.TargetEntityId]));
                }

                var period = RequireOpenPeriodById(accountingPeriodId, runDate);

                var existingPosted = _runs.Values.FirstOrDefault(r =>
                    r.AccountingPeriodId == accountingPeriodId &&
                    r.Status == (byte)DepreciationRunStatus.Posted);
                if (existingPosted is not null)
                {
                    throw new FixedAssetDomainException(
                        DepreciationRunAlreadyPostedErrorCode,
                        $"A posted depreciation run ('{existingPosted.RunNumber}') already exists for accounting period {accountingPeriodId}.");
                }

                var candidates = _assets.Values
                    .Where(a => a.Status == (byte)FixedAssetStatus.Active && a.InServiceDate <= period.EndDate)
                    .OrderBy(a => a.Id)
                    .ToArray();

                var computed = new List<(FixedAssetRecord Asset, DepreciationCalculationResult Calc)>(candidates.Length);
                foreach (var asset in candidates)
                {
                    var calc = DepreciationCalculationEngine.CalculatePeriodDepreciation(
                        new DepreciationCalculationInput(
                            AssetStatus: (FixedAssetStatus)asset.Status,
                            DepreciationMethod: (DepreciationMethod)asset.DepreciationMethod,
                            InServiceDate: asset.InServiceDate,
                            PeriodStartDate: period.StartDate,
                            PeriodEndDate: period.EndDate,
                            AcquisitionCostBase: asset.AcquisitionCostBase,
                            SalvageValueBase: asset.SalvageValueBase,
                            AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                            UsefulLifeMonths: asset.UsefulLifeMonths,
                            DecliningBalanceRatePercent: asset.DecliningBalanceRatePercent,
                            BaseCurrencyScale: baseCurrencyScale));

                    if (calc.DepreciationAmount > 0m)
                    {
                        computed.Add((asset, calc));
                    }
                }

                if (computed.Count == 0)
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.NoEligibleAssetsForPeriodErrorCode,
                        $"No eligible fixed assets require depreciation for accounting period {accountingPeriodId}.");
                }

                var journalLines = new List<PostedJournalLine>(computed.Count * 2);
                foreach (var (asset, calc) in computed)
                {
                    var cat = _categories[asset.CategoryId];
                    journalLines.Add(new PostedJournalLine(cat.DepreciationExpenseAccountId, calc.DepreciationAmount, 0m, $"Depreciation {asset.AssetCode}"));
                    journalLines.Add(new PostedJournalLine(cat.AccumulatedDepreciationAccountId, 0m, calc.DepreciationAmount, $"Depreciation {asset.AssetCode}"));
                }

                var journal = PostJournal(runDate, "FAD", journalLines);

                var run = new FixedAssetDepreciationRunRecord
                {
                    Id = _nextRunId++,
                    CompanyId = companyId,
                    RunNumber = journal.JournalNo,
                    AccountingPeriodId = accountingPeriodId,
                    RunDate = runDate,
                    Status = (byte)DepreciationRunStatus.Posted,
                    AssetCount = computed.Count,
                    TotalDepreciationBase = computed.Sum(x => x.Calc.DepreciationAmount),
                    JournalEntryId = journal.Id,
                    Notes = notes,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _runs[run.Id] = run;

                foreach (var (asset, calc) in computed)
                {
                    var line = new FixedAssetDepreciationLineRecord
                    {
                        Id = _nextRunLineId++,
                        CompanyId = companyId,
                        DepreciationRunId = run.Id,
                        FixedAssetId = asset.Id,
                        DepreciationAmountBase = calc.DepreciationAmount,
                        AccumulatedDepreciationBeforeBase = asset.AccumulatedDepreciationBase,
                        AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciation,
                        NetBookValueBeforeBase = asset.NetBookValueBase,
                        NetBookValueAfterBase = calc.NewNetBookValue,
                        WasProRata = calc.WasProRata,
                        WasCappedAtSalvage = calc.WasCappedAtSalvage,
                        BecameFullyDepreciated = calc.BecomesFullyDepreciated,
                        CreatedAtUtc = occurredAtUtc
                    };
                    _runLines.Add(line);

                    asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciation;
                    asset.NetBookValueBase = calc.NewNetBookValue;
                    asset.LastDepreciationPeriodId = accountingPeriodId;
                    if (calc.BecomesFullyDepreciated)
                    {
                        asset.Status = (byte)FixedAssetStatus.FullyDepreciated;
                    }
                    asset.UpdatedAtUtc = occurredAtUtc;
                    asset.RowVersion = NextRowVersion();
                }

                _commands[commandId] = new CommandExecutionRecord(requestHash, run.Id);
                return Task.FromResult(BuildRunResult(run));
            }
        }

        public Task<FixedAssetDepreciationRunResult> ReverseDepreciationRunAsync(
            long companyId,
            long depreciationRunId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"ReverseFixedAssetDepreciationRun|{companyId}|{depreciationRunId}|{reversalDate:yyyy-MM-dd}|{reason}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(BuildRunResult(_runs[existing.TargetEntityId]));
                }

                if (!_runs.TryGetValue(depreciationRunId, out var run))
                {
                    throw new FixedAssetDomainException(
                        DepreciationRunNotFoundErrorCode,
                        $"Depreciation run {depreciationRunId} was not found.");
                }

                EnsureRowVersion(run.RowVersion, expectedRowVersion, "FixedAssetDepreciationRun");

                if ((DepreciationRunStatus)run.Status != DepreciationRunStatus.Posted)
                {
                    throw new FixedAssetDomainException(
                        DepreciationRunNotPostedErrorCode,
                        $"Depreciation run '{run.RunNumber}' is not in Posted status.");
                }

                var lines = _runLines.Where(l => l.DepreciationRunId == run.Id).OrderBy(l => l.FixedAssetId).ToArray();
                var assetIds = lines.Select(l => l.FixedAssetId).ToHashSet();
                var runPeriod = _periods[run.AccountingPeriodId];

                var hasLaterPostedRun = _runLines.Any(otherLine =>
                {
                    if (!assetIds.Contains(otherLine.FixedAssetId))
                    {
                        return false;
                    }

                    var otherRun = _runs[otherLine.DepreciationRunId];
                    if (otherRun.Status != (byte)DepreciationRunStatus.Posted || otherRun.Id == run.Id)
                    {
                        return false;
                    }

                    var otherPeriod = _periods[otherRun.AccountingPeriodId];
                    return otherPeriod.StartDate > runPeriod.StartDate ||
                           (otherPeriod.StartDate == runPeriod.StartDate && otherRun.Id > run.Id);
                });
                if (hasLaterPostedRun)
                {
                    throw new FixedAssetDomainException(
                        DepreciationReversalLifoViolationErrorCode,
                        $"Cannot reverse depreciation run '{run.RunNumber}' because a later non-reversed depreciation run exists.");
                }

                var hasActiveDisposal = _disposals.Values.Any(d =>
                    assetIds.Contains(d.FixedAssetId) &&
                    d.Status == (byte)FixedAssetDisposalStatus.Posted);
                if (hasActiveDisposal)
                {
                    throw new FixedAssetDomainException(
                        DepreciationReversalBlockedByDisposalErrorCode,
                        $"Cannot reverse depreciation run '{run.RunNumber}' because an affected asset has an active disposal.");
                }

                RequireOpenPeriodByDate(reversalDate);

                var reversalJournal = ReverseJournal(run.JournalEntryId!.Value, reversalDate, reason);
                run.Status = (byte)DepreciationRunStatus.Reversed;
                run.ReversalJournalEntryId = reversalJournal.Id;
                run.ReversalReason = reason;
                run.ReversedByUserId = userId;
                run.ReversedAtUtc = occurredAtUtc;
                run.RowVersion = NextRowVersion();

                foreach (var line in lines)
                {
                    var asset = _assets[line.FixedAssetId];
                    asset.AccumulatedDepreciationBase -= line.DepreciationAmountBase;
                    asset.NetBookValueBase = asset.AcquisitionCostBase - asset.AccumulatedDepreciationBase;
                    asset.Status = asset.NetBookValueBase == asset.SalvageValueBase
                        ? (byte)FixedAssetStatus.FullyDepreciated
                        : (byte)FixedAssetStatus.Active;
                    asset.UpdatedAtUtc = occurredAtUtc;
                    asset.RowVersion = NextRowVersion();
                }

                _commands[commandId] = new CommandExecutionRecord(requestHash, run.Id);
                return Task.FromResult(BuildRunResult(run));
            }
        }

        public Task<FixedAssetTransferRecord> TransferAssetAsync(
            long companyId,
            long assetId,
            DateOnly transferDate,
            string? toLocation,
            string? toCustodianName,
            long? toBranchId,
            long? toDepartmentId,
            long? toCostCenterId,
            long? toProjectId,
            string notes,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken,
            Guid? commandId = null)
        {
            lock (_gate)
            {
                if (!_assets.TryGetValue(assetId, out var asset))
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                EnsureRowVersion(asset.RowVersion, expectedRowVersion, "FixedAsset");

                FixedAssetMasterRules.EnsureValidTransfer(new FixedAssetTransferRequest(
                    AssetStatus: (FixedAssetStatus)asset.Status,
                    InServiceDate: asset.InServiceDate,
                    TransferDate: transferDate,
                    CurrentBranchId: asset.BranchId.HasValue ? ToDeterministicGuid(asset.BranchId.Value) : null,
                    TargetBranchId: toBranchId.HasValue ? ToDeterministicGuid(toBranchId.Value) : null,
                    CurrentCostCenterId: asset.CostCenterId.HasValue ? ToDeterministicGuid(asset.CostCenterId.Value) : null,
                    TargetCostCenterId: toCostCenterId.HasValue ? ToDeterministicGuid(toCostCenterId.Value) : null,
                    CurrentProjectId: asset.ProjectId.HasValue ? ToDeterministicGuid(asset.ProjectId.Value) : null,
                    TargetProjectId: toProjectId.HasValue ? ToDeterministicGuid(toProjectId.Value) : null,
                    CurrentDepartmentId: asset.DepartmentId.HasValue ? ToDeterministicGuid(asset.DepartmentId.Value) : null,
                    TargetDepartmentId: toDepartmentId.HasValue ? ToDeterministicGuid(toDepartmentId.Value) : null,
                    CurrentLocation: asset.Location,
                    TargetLocation: toLocation,
                    CurrentCustodian: asset.Custodian,
                    TargetCustodian: toCustodianName));

                var transfer = new FixedAssetTransferRecord
                {
                    Id = _nextTransferId++,
                    CompanyId = companyId,
                    FixedAssetId = asset.Id,
                    TransferDate = transferDate,
                    FromBranchId = asset.BranchId,
                    ToBranchId = toBranchId,
                    FromDepartmentId = asset.DepartmentId,
                    ToDepartmentId = toDepartmentId,
                    FromCostCenterId = asset.CostCenterId,
                    ToCostCenterId = toCostCenterId,
                    FromProjectId = asset.ProjectId,
                    ToProjectId = toProjectId,
                    FromLocation = asset.Location,
                    ToLocation = toLocation,
                    FromCustodian = asset.Custodian,
                    ToCustodian = toCustodianName,
                    Reason = notes,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc
                };
                _transfers.Add(transfer);

                asset.BranchId = toBranchId;
                asset.DepartmentId = toDepartmentId;
                asset.CostCenterId = toCostCenterId;
                asset.ProjectId = toProjectId;
                asset.Location = toLocation;
                asset.Custodian = toCustodianName;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                return Task.FromResult(transfer);
            }
        }

        public Task<FixedAssetDisposalRecord> DisposeAssetAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly disposalDate,
            AssetDisposalKind disposalKind,
            decimal proceedsBase,
            long? proceedsAccountId,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"DisposeFixedAsset|{companyId}|{assetId}|{disposalDate:yyyy-MM-dd}|{(byte)disposalKind}|{proceedsBase.ToString(CultureInfo.InvariantCulture)}|{proceedsAccountId}|{reason}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(CloneDisposal(_disposals[existing.TargetEntityId]));
                }

                if (!_assets.TryGetValue(assetId, out var asset))
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                EnsureRowVersion(asset.RowVersion, expectedRowVersion, "FixedAsset");

                var calc = AssetDisposalAndImpairmentCalculator.CalculateDisposal(
                    new AssetDisposalCalculationInput(
                        AssetStatus: (FixedAssetStatus)asset.Status,
                        DisposalKind: disposalKind,
                        InServiceDate: asset.InServiceDate,
                        DisposalDate: disposalDate,
                        AcquisitionCostBase: asset.AcquisitionCostBase,
                        AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                        ProceedsBase: proceedsBase,
                        BaseCurrencyScale: baseCurrencyScale));

                RequireOpenPeriodByDate(disposalDate);

                var cat = _categories[asset.CategoryId];
                var journalLines = calc.Legs.Select(leg =>
                {
                    var accountId = leg.Role switch
                    {
                        AssetDisposalLegRole.ProceedsReceivableOrCash => proceedsAccountId!.Value,
                        AssetDisposalLegRole.AccumulatedDepreciationDerecognition => cat.AccumulatedDepreciationAccountId,
                        AssetDisposalLegRole.DisposalLoss => cat.DisposalLossAccountId,
                        AssetDisposalLegRole.AssetCostDerecognition => cat.AssetCostAccountId,
                        AssetDisposalLegRole.DisposalGain => cat.DisposalGainAccountId,
                        _ => throw new InvalidOperationException($"Unexpected leg role {leg.Role}.")
                    };
                    return new PostedJournalLine(
                        accountId,
                        leg.IsDebit ? leg.AmountBase : 0m,
                        leg.IsDebit ? 0m : leg.AmountBase,
                        $"{leg.Role} - {asset.AssetCode}");
                }).ToArray();

                var journal = PostJournal(disposalDate, "FDS", journalLines);

                var disposal = new FixedAssetDisposalRecord
                {
                    Id = _nextDisposalId++,
                    CompanyId = companyId,
                    DisposalNumber = journal.JournalNo,
                    FixedAssetId = asset.Id,
                    DisposalKind = (byte)disposalKind,
                    DisposalDate = disposalDate,
                    AcquisitionCostBase = calc.AcquisitionCostBase,
                    AccumulatedDepreciationBase = calc.AccumulatedDepreciationBase,
                    NetBookValueBase = calc.NetBookValueBase,
                    ProceedsBase = calc.ProceedsBase,
                    GainOrLossBase = calc.GainOrLossBase,
                    ProceedsAccountId = proceedsAccountId,
                    JournalEntryId = journal.Id,
                    Status = (byte)FixedAssetDisposalStatus.Posted,
                    Notes = reason,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _disposals[disposal.Id] = disposal;

                asset.Status = (byte)FixedAssetStatus.Disposed;
                asset.DisposedDate = disposalDate;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _commands[commandId] = new CommandExecutionRecord(requestHash, disposal.Id);
                return Task.FromResult(CloneDisposal(disposal));
            }
        }

        public Task<FixedAssetDisposalRecord> ReverseDisposalAsync(
            long companyId,
            long disposalId,
            Guid commandId,
            DateOnly reversalDate,
            string reason,
            byte[] expectedRowVersion,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"ReverseFixedAssetDisposal|{companyId}|{disposalId}|{reversalDate:yyyy-MM-dd}|{reason}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(CloneDisposal(_disposals[existing.TargetEntityId]));
                }

                if (!_disposals.TryGetValue(disposalId, out var disposal))
                {
                    throw new FixedAssetDomainException(
                        DisposalNotFoundErrorCode,
                        $"Fixed asset disposal {disposalId} was not found.");
                }

                EnsureRowVersion(disposal.RowVersion, expectedRowVersion, "FixedAssetDisposal");

                if ((FixedAssetDisposalStatus)disposal.Status != FixedAssetDisposalStatus.Posted)
                {
                    throw new FixedAssetDomainException(
                        DisposalNotPostedErrorCode,
                        $"Fixed asset disposal '{disposal.DisposalNumber}' is not in Posted status.");
                }

                var asset = _assets[disposal.FixedAssetId];
                if ((FixedAssetStatus)asset.Status != FixedAssetStatus.Disposed)
                {
                    throw new FixedAssetDomainException(
                        AssetNotActiveErrorCode,
                        $"Fixed asset '{asset.AssetCode}' is not in Disposed status.");
                }

                RequireOpenPeriodByDate(reversalDate);

                var reversalJournal = ReverseJournal(disposal.JournalEntryId!.Value, reversalDate, reason);
                disposal.Status = (byte)FixedAssetDisposalStatus.Reversed;
                disposal.ReversalJournalEntryId = reversalJournal.Id;
                disposal.ReversalReason = reason;
                disposal.ReversedByUserId = userId;
                disposal.ReversedAtUtc = occurredAtUtc;
                disposal.RowVersion = NextRowVersion();

                asset.Status = asset.NetBookValueBase == asset.SalvageValueBase
                    ? (byte)FixedAssetStatus.FullyDepreciated
                    : (byte)FixedAssetStatus.Active;
                asset.DisposedDate = null;
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _commands[commandId] = new CommandExecutionRecord(requestHash, disposal.Id);
                return Task.FromResult(CloneDisposal(disposal));
            }
        }

        public Task<FixedAssetImpairmentRecord> ImpairAssetAsync(
            long companyId,
            long assetId,
            Guid commandId,
            DateOnly impairmentDate,
            decimal impairmentAmountBase,
            string reason,
            byte[] expectedRowVersion,
            byte baseCurrencyScale,
            long userId,
            DateTimeOffset occurredAtUtc,
            string? clientMachine,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                var requestHash = ComputeRequestHash(
                    $"ImpairFixedAsset|{companyId}|{assetId}|{impairmentDate:yyyy-MM-dd}|{impairmentAmountBase.ToString(CultureInfo.InvariantCulture)}|{reason}");

                if (_commands.TryGetValue(commandId, out var existing))
                {
                    EnsureIdempotentMatch(commandId, existing, requestHash);
                    return Task.FromResult(_impairments[existing.TargetEntityId]);
                }

                if (!_assets.TryGetValue(assetId, out var asset))
                {
                    throw new FixedAssetDomainException(
                        FixedAssetsService.AssetNotFoundErrorCode,
                        $"Fixed asset {assetId} was not found.");
                }

                EnsureRowVersion(asset.RowVersion, expectedRowVersion, "FixedAsset");

                if (impairmentDate < asset.InServiceDate)
                {
                    throw new FixedAssetDomainException(
                        AssetDisposalAndImpairmentCalculator.InvalidImpairmentInputErrorCode,
                        "Impairment date must be on or after the asset in-service date.");
                }

                var calc = AssetDisposalAndImpairmentCalculator.CalculateImpairment(
                    new AssetImpairmentCalculationInput(
                        AssetStatus: (FixedAssetStatus)asset.Status,
                        AcquisitionCostBase: asset.AcquisitionCostBase,
                        AccumulatedDepreciationBase: asset.AccumulatedDepreciationBase,
                        SalvageValueBase: asset.SalvageValueBase,
                        ImpairmentAmountBase: impairmentAmountBase,
                        BaseCurrencyScale: baseCurrencyScale));

                RequireOpenPeriodByDate(impairmentDate);

                var cat = _categories[asset.CategoryId];
                var journal = PostJournal(
                    impairmentDate,
                    "FAA",
                    [
                        new PostedJournalLine(cat.ImpairmentLossAccountId, calc.ImpairmentAmountBase, 0m, $"Impairment {asset.AssetCode}"),
                        new PostedJournalLine(cat.AccumulatedDepreciationAccountId, 0m, calc.ImpairmentAmountBase, $"Impairment {asset.AssetCode}")
                    ]);

                var impairment = new FixedAssetImpairmentRecord
                {
                    Id = _nextImpairmentId++,
                    CompanyId = companyId,
                    ImpairmentNumber = journal.JournalNo,
                    FixedAssetId = asset.Id,
                    ImpairmentDate = impairmentDate,
                    ImpairmentAmountBase = calc.ImpairmentAmountBase,
                    AccumulatedDepreciationBeforeBase = calc.PreviousAccumulatedDepreciationBase,
                    AccumulatedDepreciationAfterBase = calc.NewAccumulatedDepreciationBase,
                    NetBookValueBeforeBase = calc.PreviousNetBookValueBase,
                    NetBookValueAfterBase = calc.NewNetBookValueBase,
                    JournalEntryId = journal.Id,
                    Status = (byte)FixedAssetImpairmentStatus.Posted,
                    Reason = reason,
                    CreatedByUserId = userId,
                    CreatedAtUtc = occurredAtUtc,
                    PostedAtUtc = occurredAtUtc,
                    RowVersion = NextRowVersion()
                };
                _impairments[impairment.Id] = impairment;

                asset.AccumulatedDepreciationBase = calc.NewAccumulatedDepreciationBase;
                asset.NetBookValueBase = calc.NewNetBookValueBase;
                if (calc.BecomesFullyDepreciated)
                {
                    asset.Status = (byte)FixedAssetStatus.FullyDepreciated;
                }
                asset.UpdatedAtUtc = occurredAtUtc;
                asset.RowVersion = NextRowVersion();

                _commands[commandId] = new CommandExecutionRecord(requestHash, impairment.Id);
                return Task.FromResult(impairment);
            }
        }

        public Task<FixedAssetRegisterReportData?> LoadRegisterReportDataAsync(
            long companyId,
            DateOnly asOfDate,
            CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                if (companyId != _companyId)
                {
                    return Task.FromResult<FixedAssetRegisterReportData?>(null);
                }

                var rows = _assets.Values
                    .Where(a => a.Status != (byte)FixedAssetStatus.Reversed)
                    .OrderBy(a => a.AssetCode)
                    .Select(a =>
                    {
                        var impTotal = _impairments.Values
                            .Where(i => i.FixedAssetId == a.Id && i.Status == (byte)FixedAssetImpairmentStatus.Posted)
                            .Sum(i => i.ImpairmentAmountBase);
                        return new FixedAssetRegisterRow(CloneAsset(a), _categories[a.CategoryId].Code, impTotal);
                    })
                    .ToArray();

                var costAccountIds = _categories.Values.Select(c => c.AssetCostAccountId).Distinct().ToHashSet();
                var accumDeprAccountIds = _categories.Values.Select(c => c.AccumulatedDepreciationAccountId).Distinct().ToHashSet();

                var eligibleJournals = _journals.Values.Where(j => j.PostingDate <= asOfDate).ToArray();
                var glCostBalance = eligibleJournals
                    .SelectMany(j => j.Lines)
                    .Where(l => costAccountIds.Contains(l.AccountId))
                    .Sum(l => l.Debit - l.Credit);
                var glAccumDeprBalance = eligibleJournals
                    .SelectMany(j => j.Lines)
                    .Where(l => accumDeprAccountIds.Contains(l.AccountId))
                    .Sum(l => l.Credit - l.Debit);

                return Task.FromResult<FixedAssetRegisterReportData?>(
                    new FixedAssetRegisterReportData(
                        new FixedAssetCompanyContext(_companyId, "JOD", CurrencyRules.JordanBaseCurrencyScale),
                        rows,
                        glCostBalance,
                        glAccumDeprBalance));
            }
        }

        private FixedAssetDetailsRow BuildDetailsRow(FixedAssetRecord asset)
        {
            var impTotal = _impairments.Values
                .Where(i => i.FixedAssetId == asset.Id && i.Status == (byte)FixedAssetImpairmentStatus.Posted)
                .Sum(i => i.ImpairmentAmountBase);

            var periodsPosted = _runLines.Count(l =>
                l.FixedAssetId == asset.Id &&
                _runs[l.DepreciationRunId].Status == (byte)DepreciationRunStatus.Posted);

            return new FixedAssetDetailsRow(CloneAsset(asset), impTotal, periodsPosted);
        }

        private FixedAssetDepreciationRunResult BuildRunResult(FixedAssetDepreciationRunRecord run)
        {
            var lines = _runLines
                .Where(l => l.DepreciationRunId == run.Id)
                .OrderBy(l => l.FixedAssetId)
                .Select(l => new FixedAssetDepreciationLineDetail(l, _assets[l.FixedAssetId].AssetCode, _assets[l.FixedAssetId].Name))
                .ToArray();
            return new FixedAssetDepreciationRunResult(CloneRun(run), lines);
        }

        private PostedJournal PostJournal(DateOnly postingDate, string prefix, IReadOnlyList<PostedJournalLine> lines)
        {
            var id = _nextJournalId++;
            var journal = new PostedJournal(id, $"{prefix}-2026-{id:D6}", postingDate, lines);
            if (journal.TotalDebit != journal.TotalCredit)
            {
                throw new InvalidOperationException($"Unbalanced journal {journal.JournalNo}: Dr={journal.TotalDebit}, Cr={journal.TotalCredit}");
            }

            _journals[id] = journal;
            return journal;
        }

        private PostedJournal ReverseJournal(long sourceJournalId, DateOnly reversalDate, string reason)
        {
            if (!_journals.TryGetValue(sourceJournalId, out var source))
            {
                throw new FixedAssetDomainException(ReversalFailedErrorCode, $"Journal {sourceJournalId} was not found.");
            }

            var reversedLines = source.Lines
                .Select(l => new PostedJournalLine(l.AccountId, l.Credit, l.Debit, $"Reversal: {reason}"))
                .ToArray();
            return PostJournal(reversalDate, "REV", reversedLines);
        }

        private void RequireOpenPeriodByDate(DateOnly date)
        {
            var period = _periods.Values.SingleOrDefault(p => p.StartDate <= date && p.EndDate >= date);
            if (period is null)
            {
                throw new FixedAssetDomainException(PeriodNotFoundErrorCode, $"No accounting period for {date:yyyy-MM-dd}.");
            }

            if (!period.IsOpen)
            {
                throw new FixedAssetDomainException(PeriodLockedErrorCode, $"Accounting period for {date:yyyy-MM-dd} is locked.");
            }
        }

        private AccountingPeriodInfo RequireOpenPeriodById(long periodId, DateOnly runDate)
        {
            if (!_periods.TryGetValue(periodId, out var period))
            {
                throw new FixedAssetDomainException(PeriodNotFoundErrorCode, $"Accounting period {periodId} was not found.");
            }

            if (!period.IsOpen || runDate < period.StartDate || runDate > period.EndDate)
            {
                throw new FixedAssetDomainException(PeriodLockedErrorCode, $"Accounting period {periodId} is locked or does not contain {runDate:yyyy-MM-dd}.");
            }

            return period;
        }

        private byte[] NextRowVersion()
        {
            var bytes = new byte[8];
            BinaryPrimitives.WriteInt64BigEndian(bytes, _rowVersionCounter++);
            return bytes;
        }

        private static byte[] ComputeRequestHash(string payload) =>
            SHA256.HashData(Encoding.UTF8.GetBytes(payload));

        private static void EnsureIdempotentMatch(Guid commandId, CommandExecutionRecord existing, byte[] requestHash)
        {
            if (!existing.RequestHash.SequenceEqual(requestHash))
            {
                throw new FixedAssetDomainException(
                    CommandIdReuseMismatchErrorCode,
                    $"CommandId '{commandId}' was already used with different request parameters.");
            }
        }

        private static void EnsureRowVersion(byte[] current, byte[] expected, string entityName)
        {
            if (!current.SequenceEqual(expected))
            {
                throw new FixedAssetDomainException(
                    ConcurrencyConflictErrorCode,
                    $"{entityName} has been modified by another user or process.");
            }
        }

        private static Guid ToDeterministicGuid(long id)
        {
            Span<byte> bytes = stackalloc byte[16];
            BinaryPrimitives.WriteInt64BigEndian(bytes[..8], id);
            return new Guid(bytes);
        }

        private static FixedAssetCategoryRecord CloneCategory(FixedAssetCategoryRecord c) =>
            new()
            {
                Id = c.Id,
                CompanyId = c.CompanyId,
                Code = c.Code,
                Name = c.Name,
                NameAr = c.NameAr,
                Description = c.Description,
                DefaultUsefulLifeMonths = c.DefaultUsefulLifeMonths,
                DefaultDepreciationMethod = c.DefaultDepreciationMethod,
                DefaultDecliningBalanceRatePercent = c.DefaultDecliningBalanceRatePercent,
                AssetCostAccountId = c.AssetCostAccountId,
                AccumulatedDepreciationAccountId = c.AccumulatedDepreciationAccountId,
                DepreciationExpenseAccountId = c.DepreciationExpenseAccountId,
                DisposalGainAccountId = c.DisposalGainAccountId,
                DisposalLossAccountId = c.DisposalLossAccountId,
                ImpairmentLossAccountId = c.ImpairmentLossAccountId,
                IsActive = c.IsActive,
                CreatedAtUtc = c.CreatedAtUtc,
                UpdatedAtUtc = c.UpdatedAtUtc,
                RowVersion = [.. c.RowVersion]
            };

        private static FixedAssetRecord CloneAsset(FixedAssetRecord a) =>
            new()
            {
                Id = a.Id,
                CompanyId = a.CompanyId,
                AssetCode = a.AssetCode,
                Name = a.Name,
                NameAr = a.NameAr,
                Description = a.Description,
                SerialNumber = a.SerialNumber,
                CategoryId = a.CategoryId,
                ParentAssetId = a.ParentAssetId,
                BranchId = a.BranchId,
                DepartmentId = a.DepartmentId,
                CostCenterId = a.CostCenterId,
                ProjectId = a.ProjectId,
                Location = a.Location,
                Custodian = a.Custodian,
                AcquisitionDate = a.AcquisitionDate,
                InServiceDate = a.InServiceDate,
                CurrencyCode = a.CurrencyCode,
                ExchangeRate = a.ExchangeRate,
                AcquisitionCostTransaction = a.AcquisitionCostTransaction,
                AcquisitionCostBase = a.AcquisitionCostBase,
                SalvageValueBase = a.SalvageValueBase,
                AccumulatedDepreciationBase = a.AccumulatedDepreciationBase,
                NetBookValueBase = a.NetBookValueBase,
                UsefulLifeMonths = a.UsefulLifeMonths,
                DepreciationMethod = a.DepreciationMethod,
                DecliningBalanceRatePercent = a.DecliningBalanceRatePercent,
                Status = a.Status,
                SupplierDocumentLineId = a.SupplierDocumentLineId,
                AcquisitionJournalEntryId = a.AcquisitionJournalEntryId,
                ReversalJournalEntryId = a.ReversalJournalEntryId,
                LastDepreciationPeriodId = a.LastDepreciationPeriodId,
                DisposedDate = a.DisposedDate,
                CreatedByUserId = a.CreatedByUserId,
                CreatedAtUtc = a.CreatedAtUtc,
                UpdatedAtUtc = a.UpdatedAtUtc,
                RowVersion = [.. a.RowVersion]
            };

        private static FixedAssetDepreciationRunRecord CloneRun(FixedAssetDepreciationRunRecord r) =>
            new()
            {
                Id = r.Id,
                CompanyId = r.CompanyId,
                RunNumber = r.RunNumber,
                AccountingPeriodId = r.AccountingPeriodId,
                RunDate = r.RunDate,
                Status = r.Status,
                AssetCount = r.AssetCount,
                TotalDepreciationBase = r.TotalDepreciationBase,
                JournalEntryId = r.JournalEntryId,
                ReversalJournalEntryId = r.ReversalJournalEntryId,
                ReversalReason = r.ReversalReason,
                Notes = r.Notes,
                CreatedByUserId = r.CreatedByUserId,
                CreatedAtUtc = r.CreatedAtUtc,
                PostedAtUtc = r.PostedAtUtc,
                ReversedByUserId = r.ReversedByUserId,
                ReversedAtUtc = r.ReversedAtUtc,
                RowVersion = [.. r.RowVersion]
            };

        private static FixedAssetDisposalRecord CloneDisposal(FixedAssetDisposalRecord d) =>
            new()
            {
                Id = d.Id,
                CompanyId = d.CompanyId,
                DisposalNumber = d.DisposalNumber,
                FixedAssetId = d.FixedAssetId,
                DisposalKind = d.DisposalKind,
                DisposalDate = d.DisposalDate,
                AcquisitionCostBase = d.AcquisitionCostBase,
                AccumulatedDepreciationBase = d.AccumulatedDepreciationBase,
                NetBookValueBase = d.NetBookValueBase,
                ProceedsBase = d.ProceedsBase,
                GainOrLossBase = d.GainOrLossBase,
                ProceedsAccountId = d.ProceedsAccountId,
                JournalEntryId = d.JournalEntryId,
                ReversalJournalEntryId = d.ReversalJournalEntryId,
                ReversalReason = d.ReversalReason,
                Status = d.Status,
                Notes = d.Notes,
                CreatedByUserId = d.CreatedByUserId,
                CreatedAtUtc = d.CreatedAtUtc,
                PostedAtUtc = d.PostedAtUtc,
                ReversedByUserId = d.ReversedByUserId,
                ReversedAtUtc = d.ReversedAtUtc,
                RowVersion = [.. d.RowVersion]
            };
    }
}
