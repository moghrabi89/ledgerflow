using LedgerFlow.Domain.Currencies;
using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Domain.Tests.Treasury;

public sealed class TreasuryAccountAndTransferRulesTests
{
    private static readonly CurrencyDefinition Jod = new("JOD", 3);
    private static readonly CurrencyDefinition Usd = new("USD", 2);
    private static readonly CurrencyDefinition Eur = new("EUR", 2);

    [Fact]
    public void ValidBankAccountCashboxAndPettyCashSetupsPassValidation()
    {
        var bank = ValidBankSetup();
        var cashbox = new TreasuryAccountSetup(
            "CASH-MAIN",
            "Main Cashbox",
            TreasuryAccountKind.Cashbox,
            "JOD",
            3,
            GlAccountIsActive: true,
            GlAccountIsPosting: true,
            GlAccountIsControl: false,
            GlAccountRequiresParty: false,
            IsBankAccount: false,
            IsCashAccount: true);
        var pettyCash = new TreasuryAccountSetup(
            "PC-HQ",
            "HQ Petty Cash",
            TreasuryAccountKind.PettyCashFund,
            "JOD",
            3,
            GlAccountIsActive: true,
            GlAccountIsPosting: true,
            GlAccountIsControl: false,
            GlAccountRequiresParty: false,
            IsBankAccount: false,
            IsCashAccount: true,
            ImprestLimit: 500.000m);

        Assert.Empty(TreasuryAccountRules.ValidateSetup(bank));
        Assert.Empty(TreasuryAccountRules.ValidateSetup(cashbox));
        Assert.Empty(TreasuryAccountRules.ValidateSetup(pettyCash));
    }

    [Fact]
    public void BankAccountSetupRejectsInvalidGlFlagsMissingBankFieldsAndNegativeLimits()
    {
        var invalid = new TreasuryAccountSetup(
            "BANK-01",
            "Operating Bank",
            TreasuryAccountKind.BankAccount,
            "us",
            2,
            GlAccountIsActive: false,
            GlAccountIsPosting: false,
            GlAccountIsControl: true,
            GlAccountRequiresParty: true,
            IsBankAccount: false,
            IsCashAccount: false,
            BankName: " ",
            AccountNumberOrIban: null,
            OverdraftLimit: -10m,
            ImprestLimit: -5m);

        var errors = TreasuryAccountRules.ValidateSetup(invalid);

        Assert.Contains(errors, e => e.Contains("uppercase ASCII", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("active", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("posting", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("control", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("party", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("bank account", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Bank name", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("IBAN", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Overdraft limit must be non-negative", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Imprest limit must be non-negative", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<TreasuryDomainException>(() => TreasuryAccountRules.EnsureValidSetup(invalid));
        Assert.Equal(TreasuryAccountRules.InvalidAccountSetupErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void CashboxAndPettyCashRequireCashAccountFlagAndRejectOverdraftLimit()
    {
        var cashbox = new TreasuryAccountSetup(
            "CASH-01",
            "Branch Cashbox",
            TreasuryAccountKind.Cashbox,
            "JOD",
            3,
            GlAccountIsActive: true,
            GlAccountIsPosting: true,
            GlAccountIsControl: false,
            GlAccountRequiresParty: false,
            IsBankAccount: true,
            IsCashAccount: false,
            OverdraftLimit: 100.000m);

        var errors = TreasuryAccountRules.ValidateSetup(cashbox);

        Assert.Contains(errors, e => e.Contains("cash account", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("Overdraft limit is only applicable", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PettyCashReplenishmentEnforcesImprestCeiling()
    {
        Assert.Empty(TreasuryAccountRules.ValidatePettyCashReplenishment(
            currentBalance: 120.500m,
            replenishmentAmount: 379.500m,
            imprestLimit: 500.000m,
            currencyScale: 3));

        var exceedsCeiling = Assert.Throws<TreasuryDomainException>(() =>
            TreasuryAccountRules.EnsureValidPettyCashReplenishment(
                currentBalance: 120.500m,
                replenishmentAmount: 379.501m,
                imprestLimit: 500.000m,
                currencyScale: 3));

        Assert.Equal(TreasuryAccountRules.InvalidPettyCashReplenishmentErrorCode, exceedsCeiling.ErrorCode);
        Assert.Contains("imprest ceiling", exceedsCeiling.Message, StringComparison.OrdinalIgnoreCase);

        var directExceeds = TreasuryAccountRules.ValidatePettyCashReplenishment(
            currentBalance: 0m,
            replenishmentAmount: 500.001m,
            imprestLimit: 500.000m,
            currencyScale: 3);

        Assert.Contains(directExceeds, e => e.Contains("imprest ceiling", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void SameCurrencyBaseTransferReturnsSymmetricBalancedLegs()
    {
        var sourceId = Guid.NewGuid();
        var destinationId = Guid.NewGuid();
        var date = new DateOnly(2026, 12, 15);

        var result = TreasuryTransferRules.EnsureValidTransfer(new TreasuryTransferRequest(
            sourceId,
            destinationId,
            date,
            1_250.500m,
            Jod,
            Jod,
            Jod));

        Assert.True(result.IsBalanced);
        Assert.False(result.IsCrossCurrency);
        Assert.Equal(1_250.500m, result.SourceAmount.Amount);
        Assert.Equal(1_250.500m, result.DestinationAmount.Amount);
        Assert.Equal(1_250.500m, result.DebitAmountBase);
        Assert.Equal(1_250.500m, result.CreditAmountBase);
        Assert.Equal("JOD", result.BaseCurrencyCode);
    }

    [Fact]
    public void CrossCurrencyTransferUsesToEvenConversionAndMaintainsBalancedBaseLegs()
    {
        var sourceId = Guid.NewGuid();
        var destinationId = Guid.NewGuid();
        var date = new DateOnly(2026, 12, 15);
        var usdToJod = new ExchangeRateQuote("USD", "JOD", 0.7095m, date, "CBJ-DAILY", "CBJ-2026-12-15");

        var result = TreasuryTransferRules.EnsureValidTransfer(new TreasuryTransferRequest(
            sourceId,
            destinationId,
            date,
            1.00m,
            Usd,
            Jod,
            Jod,
            SourceToBaseQuote: usdToJod));

        Assert.True(result.IsCrossCurrency);
        Assert.True(result.IsBalanced);
        Assert.Equal(new CurrencyAmount("USD", 1.00m), result.SourceAmount);
        Assert.Equal(new CurrencyAmount("JOD", 0.710m), result.DestinationAmount);
        Assert.Equal(0.710m, result.DebitAmountBase);
        Assert.Equal(0.710m, result.CreditAmountBase);
    }

    [Fact]
    public void CrossCurrencyForeignToForeignTransferBalancesInBaseCurrency()
    {
        var date = new DateOnly(2026, 12, 15);
        var usdToJod = new ExchangeRateQuote("USD", "JOD", 0.709m, date, "CBJ-DAILY", "CBJ-1");
        var eurToJod = new ExchangeRateQuote("EUR", "JOD", 0.780m, date, "CBJ-DAILY", "CBJ-2");

        var result = TreasuryTransferRules.EnsureValidTransfer(new TreasuryTransferRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            date,
            1_000.00m,
            Usd,
            Eur,
            Jod,
            SourceToBaseQuote: usdToJod,
            DestinationToBaseQuote: eurToJod));

        Assert.True(result.IsCrossCurrency);
        Assert.True(result.IsBalanced);
        Assert.Equal(709.000m, result.DebitAmountBase);
        Assert.Equal(709.000m, result.CreditAmountBase);
        Assert.Equal(908.97m, result.DestinationAmount.Amount);
    }

    [Fact]
    public void TransferRejectsSameSourceAndDestinationNonPositiveAmountAndExcessScale()
    {
        var sameId = Guid.NewGuid();
        var evaluation = TreasuryTransferRules.Evaluate(new TreasuryTransferRequest(
            sameId,
            sameId,
            new DateOnly(2026, 12, 15),
            0m,
            Usd,
            Jod,
            Jod));

        Assert.False(evaluation.IsValid);
        Assert.Contains(evaluation.Errors, e => e.Contains("distinct", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(evaluation.Errors, e => e.Contains("greater than zero", StringComparison.OrdinalIgnoreCase));

        var scaleEval = TreasuryTransferRules.Evaluate(new TreasuryTransferRequest(
            Guid.NewGuid(),
            Guid.NewGuid(),
            new DateOnly(2026, 12, 15),
            10.123m,
            Usd,
            Jod,
            Jod,
            new ExchangeRateQuote("USD", "JOD", 0.709m, new DateOnly(2026, 12, 15), "CBJ", null)));

        Assert.False(scaleEval.IsValid);
        Assert.Contains(scaleEval.Errors, e => e.Contains("2 decimal places", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void TransferStatusTransitionsEnforceDraftToPostedToReversedAndTerminalReversed()
    {
        Assert.True(TreasuryTransferRules.CanTransition(TreasuryTransferStatus.Draft, TreasuryTransferStatus.Posted));
        Assert.True(TreasuryTransferRules.CanTransition(TreasuryTransferStatus.Posted, TreasuryTransferStatus.Reversed));
        Assert.False(TreasuryTransferRules.CanTransition(TreasuryTransferStatus.Draft, TreasuryTransferStatus.Reversed));
        Assert.False(TreasuryTransferRules.CanTransition(TreasuryTransferStatus.Reversed, TreasuryTransferStatus.Posted));

        var ex = Assert.Throws<TreasuryDomainException>(() =>
            TreasuryTransferRules.EnsureValidTransition(TreasuryTransferStatus.Reversed, TreasuryTransferStatus.Draft));
        Assert.Equal(TreasuryTransferRules.InvalidTransferTransitionErrorCode, ex.ErrorCode);
    }

    private static TreasuryAccountSetup ValidBankSetup() =>
        new(
            "BANK-JOD-01",
            "Arab Bank JOD Operating",
            TreasuryAccountKind.BankAccount,
            "JOD",
            3,
            GlAccountIsActive: true,
            GlAccountIsPosting: true,
            GlAccountIsControl: false,
            GlAccountRequiresParty: false,
            IsBankAccount: true,
            IsCashAccount: false,
            BankName: "Arab Bank",
            AccountNumberOrIban: "JO94CBJO0010000000000131000302",
            OverdraftLimit: 25_000.000m);
}
