using LedgerFlow.Domain.Treasury;

namespace LedgerFlow.Domain.Tests.Treasury;

public sealed class ChequeAndPdcLifecycleTests
{
    [Fact]
    public void RegistrationValidatesPositiveAmountDateOrderAndPostDatedFlag()
    {
        var currentCheque = new ChequeRegistrationRequest(
            "CHQ-1001",
            ChequeDirection.Issued,
            "JOD",
            3,
            450.000m,
            new DateOnly(2026, 12, 10),
            new DateOnly(2026, 12, 10));

        var pdcCheque = new ChequeRegistrationRequest(
            "CHQ-1002",
            ChequeDirection.Received,
            "JOD",
            3,
            1_200.000m,
            new DateOnly(2026, 12, 10),
            new DateOnly(2027, 1, 15));

        Assert.False(currentCheque.IsPostDated);
        Assert.True(pdcCheque.IsPostDated);
        Assert.Empty(ChequeLifecycleRules.ValidateRegistration(currentCheque));
        Assert.Empty(ChequeLifecycleRules.ValidateRegistration(pdcCheque));
    }

    [Fact]
    public void RegistrationRejectsNonPositiveAmountAndIssueDateAfterMaturityDate()
    {
        var invalid = new ChequeRegistrationRequest(
            " ",
            ChequeDirection.Received,
            "JOD",
            3,
            0m,
            new DateOnly(2026, 12, 20),
            new DateOnly(2026, 12, 10));

        var errors = ChequeLifecycleRules.ValidateRegistration(invalid);

        Assert.Contains(errors, e => e.Contains("Cheque number", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("greater than zero", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(errors, e => e.Contains("issue date must be on or before", StringComparison.OrdinalIgnoreCase));

        var ex = Assert.Throws<TreasuryDomainException>(() =>
            ChequeLifecycleRules.EnsureValidRegistration(invalid));
        Assert.Equal(ChequeLifecycleRules.InvalidChequeErrorCode, ex.ErrorCode);
    }

    [Fact]
    public void IssuedChequeTransitionsFollowStrictLifecycleAndBlockDeposit()
    {
        var maturity = new DateOnly(2026, 12, 31);

        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Issued, ChequeStatus.Registered, ChequeStatus.Cleared));
        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Issued, ChequeStatus.Registered, ChequeStatus.Bounced));
        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Issued, ChequeStatus.Registered, ChequeStatus.Cancelled));
        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Issued, ChequeStatus.Registered, ChequeStatus.Replaced));
        Assert.False(ChequeLifecycleRules.CanTransition(ChequeDirection.Issued, ChequeStatus.Registered, ChequeStatus.Deposited));

        ChequeLifecycleRules.EnsureValidTransition(
            ChequeDirection.Issued,
            ChequeStatus.Registered,
            ChequeStatus.Cleared,
            maturity,
            actionDate: maturity);
    }

    [Fact]
    public void ReceivedChequeRequiresDepositBeforeClearingOrBouncing()
    {
        var maturity = new DateOnly(2026, 12, 31);

        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Received, ChequeStatus.Registered, ChequeStatus.Deposited));
        Assert.False(ChequeLifecycleRules.CanTransition(ChequeDirection.Received, ChequeStatus.Registered, ChequeStatus.Cleared));
        Assert.False(ChequeLifecycleRules.CanTransition(ChequeDirection.Received, ChequeStatus.Registered, ChequeStatus.Bounced));
        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Received, ChequeStatus.Deposited, ChequeStatus.Cleared));
        Assert.True(ChequeLifecycleRules.CanTransition(ChequeDirection.Received, ChequeStatus.Deposited, ChequeStatus.Bounced));

        var skipDeposit = Assert.Throws<TreasuryDomainException>(() =>
            ChequeLifecycleRules.EnsureValidTransition(
                ChequeDirection.Received,
                ChequeStatus.Registered,
                ChequeStatus.Cleared,
                maturity,
                actionDate: maturity));

        Assert.Equal(ChequeLifecycleRules.InvalidTransitionErrorCode, skipDeposit.ErrorCode);

        ChequeLifecycleRules.EnsureValidTransition(
            ChequeDirection.Received,
            ChequeStatus.Deposited,
            ChequeStatus.Cleared,
            maturity,
            actionDate: maturity.AddDays(1));
    }

    [Fact]
    public void PostDatedChequeBlocksClearingBeforeMaturityDate()
    {
        var maturity = new DateOnly(2027, 1, 15);
        var earlyDate = new DateOnly(2027, 1, 14);

        var ex = Assert.Throws<TreasuryDomainException>(() =>
            ChequeLifecycleRules.EnsureValidTransition(
                ChequeDirection.Received,
                ChequeStatus.Deposited,
                ChequeStatus.Cleared,
                maturity,
                actionDate: earlyDate));

        Assert.Equal(ChequeLifecycleRules.EarlyClearingBlockedErrorCode, ex.ErrorCode);
        Assert.Contains("before its maturity date", ex.Message, StringComparison.OrdinalIgnoreCase);

        var missingDateEx = Assert.Throws<TreasuryDomainException>(() =>
            ChequeLifecycleRules.EnsureValidTransition(
                ChequeDirection.Issued,
                ChequeStatus.Registered,
                ChequeStatus.Cleared,
                maturity,
                actionDate: null));

        Assert.Equal(ChequeLifecycleRules.EarlyClearingBlockedErrorCode, missingDateEx.ErrorCode);
    }

    [Theory]
    [InlineData(ChequeStatus.Cleared)]
    [InlineData(ChequeStatus.Bounced)]
    [InlineData(ChequeStatus.Cancelled)]
    [InlineData(ChequeStatus.Replaced)]
    public void TerminalChequeStatesAreImmutable(ChequeStatus terminalStatus)
    {
        Assert.True(ChequeLifecycleRules.IsTerminal(terminalStatus));

        foreach (var direction in Enum.GetValues<ChequeDirection>())
        {
            foreach (var target in Enum.GetValues<ChequeStatus>())
            {
                Assert.False(ChequeLifecycleRules.CanTransition(direction, terminalStatus, target));

                var ex = Assert.Throws<TreasuryDomainException>(() =>
                    ChequeLifecycleRules.EnsureValidTransition(
                        direction,
                        terminalStatus,
                        target,
                        new DateOnly(2026, 12, 31),
                        new DateOnly(2027, 1, 1)));

                Assert.Equal(ChequeLifecycleRules.TerminalStateImmutableErrorCode, ex.ErrorCode);
            }
        }
    }
}
