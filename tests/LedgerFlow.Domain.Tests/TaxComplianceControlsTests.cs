using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxComplianceControlsTests
{
    private static readonly TaxPeriodDefinition November = new(1, new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30), TaxPeriodStatus.Filed);
    private static readonly TaxPeriodDefinition December = new(2, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), TaxPeriodStatus.Open);

    [Fact]
    public void NewTaxPeriodsMustBeOrderedBoundedAndNonOverlapping()
    {
        Assert.Empty(TaxPeriodRules.ValidateNew(new DateOnly(2027, 1, 1), new DateOnly(2027, 1, 31), [November, December]));
        Assert.Empty(TaxPeriodRules.ValidateNew(new DateOnly(2027, 1, 1), new DateOnly(2027, 12, 31), []));
        Assert.Empty(TaxPeriodRules.ValidateNew(new DateOnly(2027, 1, 1), new DateOnly(2028, 1, 1), []));
        Assert.Empty(TaxPeriodRules.ValidateNew(new DateOnly(2028, 1, 1), new DateOnly(2028, 12, 31), []));

        Assert.Contains("required", Assert.Single(TaxPeriodRules.ValidateNew(default, new DateOnly(2027, 1, 31), [])), StringComparison.Ordinal);
        Assert.Contains("precede", Assert.Single(TaxPeriodRules.ValidateNew(new DateOnly(2027, 1, 2), new DateOnly(2027, 1, 1), [])), StringComparison.Ordinal);
        Assert.Contains("366 days", Assert.Single(TaxPeriodRules.ValidateNew(new DateOnly(2027, 1, 1), new DateOnly(2028, 1, 2), [])), StringComparison.Ordinal);
        Assert.Contains("overlap", Assert.Single(TaxPeriodRules.ValidateNew(new DateOnly(2026, 12, 31), new DateOnly(2027, 1, 30), [December])), StringComparison.Ordinal);
        Assert.Contains("overlap", Assert.Single(TaxPeriodRules.ValidateNew(new DateOnly(2026, 10, 1), new DateOnly(2026, 11, 1), [November])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(TaxPeriodStatus.Open, TaxPeriodStatus.Closed, true)]
    [InlineData(TaxPeriodStatus.Closed, TaxPeriodStatus.Open, true)]
    [InlineData(TaxPeriodStatus.Closed, TaxPeriodStatus.Filed, true)]
    [InlineData(TaxPeriodStatus.Open, TaxPeriodStatus.Filed, false)]
    [InlineData(TaxPeriodStatus.Filed, TaxPeriodStatus.Open, false)]
    [InlineData(TaxPeriodStatus.Filed, TaxPeriodStatus.Closed, false)]
    [InlineData(TaxPeriodStatus.Open, TaxPeriodStatus.Open, false)]
    public void TaxPeriodTransitionsFollowTheFilingLifecycle(TaxPeriodStatus current, TaxPeriodStatus target, bool allowed) =>
        Assert.Equal(allowed, TaxPeriodRules.CanTransition(current, target));

    [Fact]
    public void PostingResolvesOnlyToExactlyOneOpenTaxPeriod()
    {
        var open = TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 12, 1), [November, December]);
        Assert.Equal(TaxPeriodResolutionStatus.Open, open.Status);
        Assert.Equal(December, open.Period);

        Assert.Equal(TaxPeriodResolutionStatus.Open, TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 12, 31), [December]).Status);
        Assert.Equal(TaxPeriodResolutionStatus.Locked, TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 11, 30), [November, December]).Status);
        Assert.Equal(TaxPeriodResolutionStatus.Locked, TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 12, 5), [December with { Status = TaxPeriodStatus.Closed }]).Status);
        Assert.Equal(TaxPeriodResolutionStatus.NotDefined, TaxPeriodRules.ResolveForPosting(new DateOnly(2027, 1, 1), [November, December]).Status);
        Assert.Equal(TaxPeriodResolutionStatus.NotDefined, TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 12, 1), []).Status);
        Assert.Equal(
            TaxPeriodResolutionStatus.Ambiguous,
            TaxPeriodRules.ResolveForPosting(new DateOnly(2026, 12, 10), [December, December with { Id = 3, StartDate = new DateOnly(2026, 12, 10) }]).Status);
    }

    [Fact]
    public void ActivationRequiresReferencesAndAFreshBoundedAuthorityWindow()
    {
        var valid = Activation();
        Assert.Empty(TaxActivationRules.Validate(valid));
        Assert.Empty(TaxActivationRules.Validate(valid with { ReviewValidUntil = valid.AuthorityVerifiedOn.AddDays(TaxActivationRules.MaximumAuthorityValidityDays) }));

        Assert.Single(TaxActivationRules.Validate(valid with { AuthorityReference = " " }));
        Assert.Single(TaxActivationRules.Validate(valid with { ProfessionalReviewReference = new string('P', TaxActivationRules.MaximumReferenceLength + 1) }));
        Assert.Contains("precede", Assert.Single(TaxActivationRules.Validate(valid with { ReviewValidUntil = valid.AuthorityVerifiedOn.AddDays(-1) })), StringComparison.Ordinal);
        Assert.Contains("renewed", Assert.Single(TaxActivationRules.Validate(valid with { ReviewValidUntil = valid.AuthorityVerifiedOn.AddDays(TaxActivationRules.MaximumAuthorityValidityDays + 1) })), StringComparison.Ordinal);
        Assert.Contains("required", Assert.Single(TaxActivationRules.Validate(valid with { AuthorityVerifiedOn = default })), StringComparison.Ordinal);
    }

    [Fact]
    public void ActivationGateFailsClosedOutsideTheVerifiedWindow()
    {
        var activation = Activation();

        Assert.Equal(TaxActivationGateStatus.NotConfigured, TaxActivationRules.Evaluate(null, new DateOnly(2026, 6, 1)));
        Assert.Equal(TaxActivationGateStatus.Inactive, TaxActivationRules.Evaluate(activation with { IsActive = false }, new DateOnly(2026, 6, 1)));
        Assert.Equal(TaxActivationGateStatus.AuthorityNotYetVerified, TaxActivationRules.Evaluate(activation, new DateOnly(2025, 12, 31)));
        Assert.Equal(TaxActivationGateStatus.Allowed, TaxActivationRules.Evaluate(activation, new DateOnly(2026, 1, 1)));
        Assert.Equal(TaxActivationGateStatus.Allowed, TaxActivationRules.Evaluate(activation, new DateOnly(2026, 12, 31)));
        Assert.Equal(TaxActivationGateStatus.AuthorityExpired, TaxActivationRules.Evaluate(activation, new DateOnly(2027, 1, 1)));
    }

    private static TaxActivationDefinition Activation() =>
        new(
            true,
            "ISTD-SYNTHETIC-2026",
            new DateOnly(2026, 1, 1),
            "PR-TAX-SYNTHETIC",
            new DateOnly(2026, 12, 31));
}
