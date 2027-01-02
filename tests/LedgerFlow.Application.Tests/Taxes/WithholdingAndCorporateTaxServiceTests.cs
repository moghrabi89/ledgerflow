using LedgerFlow.Application.Security;
using LedgerFlow.Application.Taxes;
using LedgerFlow.Domain.Entities;
using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Application.Tests.Taxes;

public sealed class WithholdingAndCorporateTaxServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static WithholdingAndCorporateTaxActor FullTaxActor(long companyId = 1, long userId = 10) =>
        new(
            userId,
            companyId,
            new HashSet<string>(
                [
                    PermissionKeys.TaxReportsView,
                    PermissionKeys.TaxPeriodsManage,
                    PermissionKeys.TaxDocumentsPost,
                    PermissionKeys.TaxDocumentsReverse
                ],
                StringComparer.Ordinal),
            "TEST-WORKSTATION");

    [Fact]
    public async Task WithholdingLifecycleCreateRulePostReverseAndRemitSucceeds()
    {
        var store = new InMemoryWithholdingAndCorporateTaxStore { IsPrTaxActive = true };
        var service = new WithholdingAndCorporateTaxService(store, new FixedTimeProvider(FixedNow));
        var actor = FullTaxActor();

        var rule = await service.CreateWithholdingRuleAsync(
            actor,
            new CreateWithholdingTaxRuleCommand(
                "WHT-SVC-5",
                "Local Services WHT",
                "ضريبة اقتطاع خدمات محلية",
                5m,
                new DateOnly(2026, 1, 1),
                null,
                "JO-ISTD-TAX-LAWS-2026",
                2105),
            TestContext.Current.CancellationToken);

        Assert.Equal("WHT-SVC-5", rule.Code);
        Assert.Equal(5m, rule.RatePercent);
        Assert.True(rule.IsActive);

        var rules = await service.ListWithholdingRulesAsync(actor, activeOnly: true, TestContext.Current.CancellationToken);
        Assert.Single(rules);

        var posted = await service.PostWithholdingTransactionAsync(
            actor,
            new PostWithholdingTaxTransactionCommand(
                Guid.NewGuid(),
                rule.Id,
                SupplierPartyId: 501,
                SupplierDocumentId: null,
                TransactionDate: new DateOnly(2026, 6, 15),
                GrossAmount: 1000.000m,
                ExpenseOrPayableAccountId: 2001,
                Notes: "Consulting invoice WHT"),
            TestContext.Current.CancellationToken);

        Assert.Equal(50.000m, posted.WithheldAmount);
        Assert.Equal(950.000m, posted.NetPayableAmount);
        Assert.Equal(WithholdingTaxTransactionStatus.Posted, posted.Status);
        Assert.True(posted.JournalEntryId > 0);

        var remitted = await service.MarkWithholdingRemittedAsync(
            actor,
            new MarkWithholdingTaxRemittedCommand(posted.Id, "ISTD-WHT-2026-06-001"),
            TestContext.Current.CancellationToken);

        Assert.Equal(WithholdingTaxTransactionStatus.Remitted, remitted.Status);
        Assert.Equal("ISTD-WHT-2026-06-001", remitted.RemittanceReference);
        Assert.NotNull(remitted.RemittedAtUtc);

        // Cannot reverse an already remitted transaction
        var reverseRemittedEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.ReverseWithholdingTransactionAsync(
                actor,
                new ReverseWithholdingTaxTransactionCommand(
                    remitted.Id,
                    Guid.NewGuid(),
                    new DateOnly(2026, 6, 20),
                    "Attempted reversal after remittance"),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode, reverseRemittedEx.ErrorCode);

        // Second WHT transaction -> reverse
        var second = await service.PostWithholdingTransactionAsync(
            actor,
            new PostWithholdingTaxTransactionCommand(
                Guid.NewGuid(),
                rule.Id,
                SupplierPartyId: 501,
                SupplierDocumentId: null,
                TransactionDate: new DateOnly(2026, 7, 1),
                GrossAmount: 400.000m,
                ExpenseOrPayableAccountId: 2001,
                Notes: null),
            TestContext.Current.CancellationToken);

        var reversed = await service.ReverseWithholdingTransactionAsync(
            actor,
            new ReverseWithholdingTaxTransactionCommand(
                second.Id,
                Guid.NewGuid(),
                new DateOnly(2026, 7, 2),
                "Duplicate supplier entry"),
            TestContext.Current.CancellationToken);

        Assert.Equal(WithholdingTaxTransactionStatus.Reversed, reversed.Status);
        Assert.NotNull(reversed.ReversalJournalEntryId);
        Assert.NotEqual(reversed.JournalEntryId, reversed.ReversalJournalEntryId);

        var transactions = await service.ListWithholdingTransactionsAsync(actor, 501, TestContext.Current.CancellationToken);
        Assert.Equal(2, transactions.Count);
    }

    [Fact]
    public async Task CorporateIncomeTaxLifecycleProfitableYearLossYearAndFilingSucceeds()
    {
        var store = new InMemoryWithholdingAndCorporateTaxStore { IsPrTaxActive = true };
        var service = new WithholdingAndCorporateTaxService(store, new FixedTimeProvider(FixedNow));
        var actor = FullTaxActor();

        var rule = await service.CreateCorporateTaxRuleAsync(
            actor,
            new CreateCorporateTaxRuleCommand(
                "CIT-GEN-2026",
                "General Trading & Services",
                20m,
                1m,
                5,
                new DateOnly(2026, 1, 1),
                null,
                "JO-ISTD-TAX-LAWS-2026",
                TaxExpenseAccountId: 5900,
                TaxPayableAccountId: 2150),
            TestContext.Current.CancellationToken);

        Assert.Equal("CIT-GEN-2026", rule.Code);
        Assert.Equal(20m, rule.TaxRatePercent);
        Assert.Equal(1m, rule.NationalContributionRatePercent);

        var rules = await service.ListCorporateTaxRulesAsync(actor, activeOnly: true, TestContext.Current.CancellationToken);
        Assert.Single(rules);

        // Profitable year: 100,000 + 10,000 - 5,000 - 5,000 = 100,000 taxable -> 20,000 CIT + 1,000 NC = 21,000 total; minus 4,000 advance - 1,000 WHT = 16,000 net payable
        var profitable = await service.CreateAndPostCorporateTaxProvisionAsync(
            actor,
            new CreateAndPostCorporateTaxProvisionCommand(
                Guid.NewGuid(),
                FiscalYearId: 2026,
                CorporateTaxRuleId: rule.Id,
                AssessmentDate: new DateOnly(2026, 12, 31),
                AccountingProfitBeforeTax: 100_000.000m,
                NonDeductibleExpenses: 10_000.000m,
                TaxExemptIncome: 5_000.000m,
                PriorLossCarryforwardApplied: 5_000.000m,
                AdvanceTaxPayments: 4_000.000m,
                WithholdingTaxCredits: 1_000.000m,
                Notes: "FY 2026 provision"),
            TestContext.Current.CancellationToken);

        Assert.Equal(100_000.000m, profitable.TaxableIncome);
        Assert.Equal(20_000.000m, profitable.CorporateTaxAmount);
        Assert.Equal(1_000.000m, profitable.NationalContributionAmount);
        Assert.Equal(21_000.000m, profitable.TotalTaxProvision);
        Assert.Equal(16_000.000m, profitable.NetTaxPayable);
        Assert.NotNull(profitable.JournalEntryId);
        Assert.Equal(CorporateTaxProvisionStatus.Posted, profitable.Status);

        var filed = await service.MarkCorporateTaxFiledAsync(
            actor,
            new MarkCorporateTaxProvisionFiledCommand(profitable.Id, "ISTD-CIT-2026-9981"),
            TestContext.Current.CancellationToken);

        Assert.Equal(CorporateTaxProvisionStatus.Filed, filed.Status);
        Assert.Equal("ISTD-CIT-2026-9981", filed.FilingReference);
        Assert.NotNull(filed.FiledAtUtc);

        // Duplicate active CIT provision for FY 2026 is rejected
        var duplicateFyEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.CreateAndPostCorporateTaxProvisionAsync(
                actor,
                new CreateAndPostCorporateTaxProvisionCommand(
                    Guid.NewGuid(),
                    FiscalYearId: 2026,
                    CorporateTaxRuleId: rule.Id,
                    AssessmentDate: new DateOnly(2026, 12, 31),
                    AccountingProfitBeforeTax: 50_000.000m,
                    NonDeductibleExpenses: 0m,
                    TaxExemptIncome: 0m,
                    PriorLossCarryforwardApplied: 0m,
                    AdvanceTaxPayments: 0m,
                    WithholdingTaxCredits: 0m,
                    Notes: "Duplicate FY 2026 provision"),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.CorporateTaxProvisionDuplicateFiscalYearErrorCode, duplicateFyEx.ErrorCode);

        // Posted CIT provision for FY 2028 can be reversed and then re-created for the same FY
        var fy2028 = await service.CreateAndPostCorporateTaxProvisionAsync(
            actor,
            new CreateAndPostCorporateTaxProvisionCommand(
                Guid.NewGuid(),
                FiscalYearId: 2028,
                CorporateTaxRuleId: rule.Id,
                AssessmentDate: new DateOnly(2028, 12, 31),
                AccountingProfitBeforeTax: 50_000.000m,
                NonDeductibleExpenses: 0m,
                TaxExemptIncome: 0m,
                PriorLossCarryforwardApplied: 0m,
                AdvanceTaxPayments: 0m,
                WithholdingTaxCredits: 0m,
                Notes: "FY 2028 initial"),
            TestContext.Current.CancellationToken);

        var reversedFy2028 = await service.ReverseCorporateTaxProvisionAsync(
            actor,
            new ReverseCorporateTaxProvisionCommand(
                fy2028.Id,
                Guid.NewGuid(),
                new DateOnly(2028, 12, 31),
                "Correction before filing"),
            TestContext.Current.CancellationToken);
        Assert.Equal(CorporateTaxProvisionStatus.Reversed, reversedFy2028.Status);
        Assert.NotNull(reversedFy2028.ReversalJournalEntryId);

        var recreatedFy2028 = await service.CreateAndPostCorporateTaxProvisionAsync(
            actor,
            new CreateAndPostCorporateTaxProvisionCommand(
                Guid.NewGuid(),
                FiscalYearId: 2028,
                CorporateTaxRuleId: rule.Id,
                AssessmentDate: new DateOnly(2028, 12, 31),
                AccountingProfitBeforeTax: 60_000.000m,
                NonDeductibleExpenses: 0m,
                TaxExemptIncome: 0m,
                PriorLossCarryforwardApplied: 0m,
                AdvanceTaxPayments: 0m,
                WithholdingTaxCredits: 0m,
                Notes: "FY 2028 corrected"),
            TestContext.Current.CancellationToken);
        Assert.Equal(CorporateTaxProvisionStatus.Posted, recreatedFy2028.Status);

        // Loss year: -50,000 profit -> 0 taxable, 0 total provision, no journal posted, refundable overpayment -2,500
        var lossYear = await service.CreateAndPostCorporateTaxProvisionAsync(
            actor,
            new CreateAndPostCorporateTaxProvisionCommand(
                Guid.NewGuid(),
                FiscalYearId: 2027,
                CorporateTaxRuleId: rule.Id,
                AssessmentDate: new DateOnly(2027, 12, 31),
                AccountingProfitBeforeTax: -50_000.000m,
                NonDeductibleExpenses: 2_000.000m,
                TaxExemptIncome: 0m,
                PriorLossCarryforwardApplied: 0m,
                AdvanceTaxPayments: 2_000.000m,
                WithholdingTaxCredits: 500.000m,
                Notes: "FY 2027 loss year"),
            TestContext.Current.CancellationToken);

        Assert.Equal(0m, lossYear.TaxableIncome);
        Assert.Equal(0m, lossYear.CorporateTaxAmount);
        Assert.Equal(0m, lossYear.NationalContributionAmount);
        Assert.Equal(0m, lossYear.TotalTaxProvision);
        Assert.Equal(-2_500.000m, lossYear.NetTaxPayable);
        Assert.Null(lossYear.JournalEntryId);
        Assert.Equal(CorporateTaxProvisionStatus.Posted, lossYear.Status);

        var provisions = await service.ListCorporateTaxProvisionsAsync(actor, null, TestContext.Current.CancellationToken);
        Assert.Equal(4, provisions.Count);
    }

    [Fact]
    public async Task PrTaxGateBlocksPostingWhenInactive()
    {
        var store = new InMemoryWithholdingAndCorporateTaxStore { IsPrTaxActive = false };
        var service = new WithholdingAndCorporateTaxService(store, new FixedTimeProvider(FixedNow));
        var actor = FullTaxActor();

        var whtRule = await service.CreateWithholdingRuleAsync(
            actor,
            new CreateWithholdingTaxRuleCommand(
                "WHT-5",
                "Services WHT",
                "اقتطاع خدمات",
                5m,
                new DateOnly(2026, 1, 1),
                null,
                "JO-ISTD-TAX-LAWS",
                2105),
            TestContext.Current.CancellationToken);

        var whtEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.PostWithholdingTransactionAsync(
                actor,
                new PostWithholdingTaxTransactionCommand(
                    Guid.NewGuid(),
                    whtRule.Id,
                    501,
                    null,
                    new DateOnly(2026, 6, 1),
                    1000m,
                    2001,
                    null),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.TaxActivationRequiredErrorCode, whtEx.ErrorCode);

        var citRule = await service.CreateCorporateTaxRuleAsync(
            actor,
            new CreateCorporateTaxRuleCommand(
                "CIT-20",
                "Services",
                20m,
                1m,
                5,
                new DateOnly(2026, 1, 1),
                null,
                "JO-ISTD-TAX-LAWS",
                5900,
                2150),
            TestContext.Current.CancellationToken);

        var citEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.CreateAndPostCorporateTaxProvisionAsync(
                actor,
                new CreateAndPostCorporateTaxProvisionCommand(
                    Guid.NewGuid(),
                    2026,
                    citRule.Id,
                    new DateOnly(2026, 12, 31),
                    50_000m,
                    0m,
                    0m,
                    0m,
                    0m,
                    0m,
                    null),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.TaxActivationRequiredErrorCode, citEx.ErrorCode);
    }

    [Fact]
    public async Task ValidationAndPermissionsFailClosedOnInvalidInputsOrMissingPermission()
    {
        var store = new InMemoryWithholdingAndCorporateTaxStore { IsPrTaxActive = true };
        var service = new WithholdingAndCorporateTaxService(store, new FixedTimeProvider(FixedNow));
        var readOnlyActor = new WithholdingAndCorporateTaxActor(
            10,
            1,
            new HashSet<string>([PermissionKeys.TaxReportsView], StringComparer.Ordinal));

        var permEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.CreateWithholdingRuleAsync(
                readOnlyActor,
                new CreateWithholdingTaxRuleCommand(
                    "WHT-5",
                    "Services",
                    "خدمات",
                    5m,
                    new DateOnly(2026, 1, 1),
                    null,
                    "JO-ISTD-TAX-LAWS",
                    2105),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.PermissionDeniedErrorCode, permEx.ErrorCode);

        var actor = FullTaxActor();

        var invalidRateEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.CreateWithholdingRuleAsync(
                actor,
                new CreateWithholdingTaxRuleCommand(
                    "WHT-BAD",
                    "Zero Rate",
                    "صفر",
                    0m,
                    new DateOnly(2026, 1, 1),
                    null,
                    "JO-ISTD-TAX-LAWS",
                    2105),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.ValidationFailedErrorCode, invalidRateEx.ErrorCode);

        var duplicateAccountsEx = await Assert.ThrowsAsync<WithholdingAndCorporateTaxDomainException>(() =>
            service.CreateCorporateTaxRuleAsync(
                actor,
                new CreateCorporateTaxRuleCommand(
                    "CIT-DUP",
                    "Services",
                    20m,
                    1m,
                    5,
                    new DateOnly(2026, 1, 1),
                    null,
                    "JO-ISTD-TAX-LAWS",
                    TaxExpenseAccountId: 5900,
                    TaxPayableAccountId: 5900),
                TestContext.Current.CancellationToken));
        Assert.Equal(WithholdingAndCorporateTaxService.DuplicateAccountErrorCode, duplicateAccountsEx.ErrorCode);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }

    private sealed class InMemoryWithholdingAndCorporateTaxStore : IWithholdingAndCorporateTaxStore
    {
        private readonly List<WithholdingTaxRule> _whtRules = [];
        private readonly List<WithholdingTaxTransaction> _whtTransactions = [];
        private readonly List<CorporateTaxRule> _citRules = [];
        private readonly List<CorporateTaxProvision> _citProvisions = [];
        private long _nextId = 1;
        private long _nextJournalId = 1000;

        public bool IsPrTaxActive { get; set; }

        public Task<IReadOnlyList<WithholdingTaxRule>> ListWithholdingRulesAsync(
            long companyId,
            bool? activeOnly,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WithholdingTaxRule>>(
                _whtRules
                    .Where(x => x.CompanyId == companyId && (activeOnly != true || x.IsActive))
                    .ToArray());

        public Task<WithholdingTaxRule> CreateWithholdingRuleAsync(
            CreateWithholdingTaxRuleStoreRequest request,
            CancellationToken cancellationToken)
        {
            var rule = new WithholdingTaxRule
            {
                Id = _nextId++,
                CompanyId = request.CompanyId,
                Code = request.Code,
                NameEn = request.NameEn,
                NameAr = request.NameAr,
                RatePercent = request.RatePercent,
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                AuthorityReference = request.AuthorityReference,
                TaxLiabilityAccountId = request.TaxLiabilityAccountId,
                IsActive = true,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = request.OccurredAtUtc,
                RowVersion = [0, 0, 0, 1]
            };
            _whtRules.Add(rule);
            return Task.FromResult(rule);
        }

        public Task<IReadOnlyList<WithholdingTaxTransaction>> ListWithholdingTransactionsAsync(
            long companyId,
            long? supplierPartyId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<WithholdingTaxTransaction>>(
                _whtTransactions
                    .Where(x => x.CompanyId == companyId && (!supplierPartyId.HasValue || x.SupplierPartyId == supplierPartyId.Value))
                    .ToArray());

        public Task<WithholdingTaxTransaction> PostWithholdingTransactionAsync(
            PostWithholdingTaxTransactionStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var rule = _whtRules.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.WithholdingTaxRuleId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.WithholdingRuleNotFoundErrorCode,
                    "WHT rule not found.");
            var calc = WithholdingAndCorporateTaxEngine.CalculateWithholding(request.GrossAmount, rule.RatePercent, 3);
            var id = _nextId++;
            var tx = new WithholdingTaxTransaction
            {
                Id = id,
                CompanyId = request.CompanyId,
                TransactionNo = $"WHT-{id:000000}",
                WithholdingTaxRuleId = rule.Id,
                SupplierPartyId = request.SupplierPartyId,
                SupplierDocumentId = request.SupplierDocumentId,
                TransactionDate = request.TransactionDate,
                GrossAmount = calc.GrossAmount,
                RatePercent = calc.RatePercent,
                WithheldAmount = calc.WithheldAmount,
                NetPayableAmount = calc.NetPayableAmount,
                ExpenseOrPayableAccountId = request.ExpenseOrPayableAccountId,
                TaxLiabilityAccountId = rule.TaxLiabilityAccountId,
                JournalEntryId = _nextJournalId++,
                Status = (byte)WithholdingTaxTransactionStatus.Posted,
                CommandId = request.CommandId,
                Notes = request.Notes,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = request.OccurredAtUtc,
                RowVersion = [0, 0, 0, 1]
            };
            _whtTransactions.Add(tx);
            return Task.FromResult(tx);
        }

        public Task<WithholdingTaxTransaction> ReverseWithholdingTransactionAsync(
            ReverseWithholdingTaxTransactionStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var tx = _whtTransactions.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.TransactionId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.WithholdingTransactionNotFoundErrorCode,
                    "WHT transaction not found.");
            if (tx.Status != (byte)WithholdingTaxTransactionStatus.Posted)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode,
                    "Cannot reverse non-posted WHT transaction.");
            }

            tx.Status = (byte)WithholdingTaxTransactionStatus.Reversed;
            tx.ReversalJournalEntryId = _nextJournalId++;
            tx.ReversedByUserId = request.UserId;
            tx.ReversedAtUtc = request.OccurredAtUtc;
            return Task.FromResult(tx);
        }

        public Task<WithholdingTaxTransaction> MarkWithholdingRemittedAsync(
            MarkWithholdingTaxRemittedStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var tx = _whtTransactions.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.TransactionId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.WithholdingTransactionNotFoundErrorCode,
                    "WHT transaction not found.");
            if (tx.Status != (byte)WithholdingTaxTransactionStatus.Posted)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.WithholdingTransactionInvalidStateErrorCode,
                    "Cannot remit non-posted WHT transaction.");
            }

            tx.Status = (byte)WithholdingTaxTransactionStatus.Remitted;
            tx.RemittanceReference = request.RemittanceReference;
            tx.RemittedAtUtc = request.RemittedAtUtc;
            return Task.FromResult(tx);
        }

        public Task<IReadOnlyList<CorporateTaxRule>> ListCorporateTaxRulesAsync(
            long companyId,
            bool? activeOnly,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CorporateTaxRule>>(
                _citRules
                    .Where(x => x.CompanyId == companyId && (activeOnly != true || x.IsActive))
                    .ToArray());

        public Task<CorporateTaxRule> CreateCorporateTaxRuleAsync(
            CreateCorporateTaxRuleStoreRequest request,
            CancellationToken cancellationToken)
        {
            var rule = new CorporateTaxRule
            {
                Id = _nextId++,
                CompanyId = request.CompanyId,
                Code = request.Code,
                SectorName = request.SectorName,
                TaxRatePercent = request.TaxRatePercent,
                NationalContributionRatePercent = request.NationalContributionRatePercent,
                LossCarryforwardLimitYears = request.LossCarryforwardLimitYears,
                EffectiveFrom = request.EffectiveFrom,
                EffectiveTo = request.EffectiveTo,
                AuthorityReference = request.AuthorityReference,
                TaxExpenseAccountId = request.TaxExpenseAccountId,
                TaxPayableAccountId = request.TaxPayableAccountId,
                IsActive = true,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = request.OccurredAtUtc,
                RowVersion = [0, 0, 0, 1]
            };
            _citRules.Add(rule);
            return Task.FromResult(rule);
        }

        public Task<IReadOnlyList<CorporateTaxProvision>> ListCorporateTaxProvisionsAsync(
            long companyId,
            long? fiscalYearId,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<CorporateTaxProvision>>(
                _citProvisions
                    .Where(x => x.CompanyId == companyId && (!fiscalYearId.HasValue || x.FiscalYearId == fiscalYearId.Value))
                    .ToArray());

        public Task<CorporateTaxProvision> CreateAndPostCorporateTaxProvisionAsync(
            CreateAndPostCorporateTaxProvisionStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var rule = _citRules.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.CorporateTaxRuleId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxRuleNotFoundErrorCode,
                    "CIT rule not found.");
            var activeExists = _citProvisions.Any(x =>
                    x.CompanyId == request.CompanyId &&
                    x.FiscalYearId == request.FiscalYearId &&
                    x.Status is (byte)CorporateTaxProvisionStatus.Draft or (byte)CorporateTaxProvisionStatus.Posted or (byte)CorporateTaxProvisionStatus.Filed);
            if (activeExists)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionDuplicateFiscalYearErrorCode,
                    "An active CIT provision already exists for this fiscal year.");
            }

            var calc = WithholdingAndCorporateTaxEngine.CalculateCorporateTax(
                new CorporateTaxAssessmentRequest(
                    request.AccountingProfitBeforeTax,
                    request.NonDeductibleExpenses,
                    request.TaxExemptIncome,
                    request.PriorLossCarryforwardApplied,
                    request.AdvanceTaxPayments,
                    request.WithholdingTaxCredits,
                    rule.TaxRatePercent,
                    rule.NationalContributionRatePercent,
                    3));
            var id = _nextId++;
            var provision = new CorporateTaxProvision
            {
                Id = id,
                CompanyId = request.CompanyId,
                ProvisionNo = $"CIT-{id:000000}",
                FiscalYearId = request.FiscalYearId,
                CorporateTaxRuleId = rule.Id,
                AssessmentDate = request.AssessmentDate,
                AccountingProfitBeforeTax = request.AccountingProfitBeforeTax,
                NonDeductibleExpenses = request.NonDeductibleExpenses,
                TaxExemptIncome = request.TaxExemptIncome,
                PriorLossCarryforwardApplied = request.PriorLossCarryforwardApplied,
                TaxableIncome = calc.TaxableIncome,
                CorporateTaxAmount = calc.CorporateTaxAmount,
                NationalContributionAmount = calc.NationalContributionAmount,
                TotalTaxProvision = calc.TotalTaxProvision,
                AdvanceTaxPayments = request.AdvanceTaxPayments,
                WithholdingTaxCredits = request.WithholdingTaxCredits,
                NetTaxPayable = calc.NetTaxPayable,
                JournalEntryId = calc.TotalTaxProvision > 0m ? _nextJournalId++ : null,
                Status = (byte)CorporateTaxProvisionStatus.Posted,
                CommandId = request.CommandId,
                Notes = request.Notes,
                CreatedByUserId = request.UserId,
                CreatedAtUtc = request.OccurredAtUtc,
                PostedByUserId = request.UserId,
                PostedAtUtc = request.OccurredAtUtc,
                RowVersion = [0, 0, 0, 1]
            };
            _citProvisions.Add(provision);
            return Task.FromResult(provision);
        }

        public Task<CorporateTaxProvision> MarkCorporateTaxFiledAsync(
            MarkCorporateTaxProvisionFiledStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var provision = _citProvisions.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.ProvisionId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionNotFoundErrorCode,
                    "CIT provision not found.");
            if (provision.Status != (byte)CorporateTaxProvisionStatus.Posted)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode,
                    "Cannot file non-posted CIT provision.");
            }

            provision.Status = (byte)CorporateTaxProvisionStatus.Filed;
            provision.FilingReference = request.FilingReference;
            provision.FiledAtUtc = request.FiledAtUtc;
            return Task.FromResult(provision);
        }

        public Task<CorporateTaxProvision> ReverseCorporateTaxProvisionAsync(
            ReverseCorporateTaxProvisionStoreRequest request,
            CancellationToken cancellationToken)
        {
            RequirePrTax();
            var provision = _citProvisions.SingleOrDefault(x => x.CompanyId == request.CompanyId && x.Id == request.ProvisionId)
                ?? throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionNotFoundErrorCode,
                    "CIT provision not found.");
            if (provision.Status != (byte)CorporateTaxProvisionStatus.Posted)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.CorporateTaxProvisionInvalidStateErrorCode,
                    "Cannot reverse non-posted CIT provision.");
            }

            provision.Status = (byte)CorporateTaxProvisionStatus.Reversed;
            if (provision.JournalEntryId.HasValue)
            {
                provision.ReversalJournalEntryId = _nextJournalId++;
            }

            provision.ReversedByUserId = request.UserId;
            provision.ReversedAtUtc = request.OccurredAtUtc;
            return Task.FromResult(provision);
        }

        private void RequirePrTax()
        {
            if (!IsPrTaxActive)
            {
                throw new WithholdingAndCorporateTaxDomainException(
                    WithholdingAndCorporateTaxService.TaxActivationRequiredErrorCode,
                    "PR-TAX activation is required.");
            }
        }
    }
}
