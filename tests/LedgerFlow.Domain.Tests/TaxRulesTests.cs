using LedgerFlow.Domain.Taxes;

namespace LedgerFlow.Domain.Tests;

public sealed class TaxRulesTests
{
    private static readonly TaxCodeDefinition StandardOutput = new(
        "OUT-STD",
        TaxFlowDirection.Output,
        TaxTreatment.Standard,
        TaxSupplyLocation.Domestic);

    private static readonly TaxCodeDefinition ExemptOutput = new(
        "OUT-EXM",
        TaxFlowDirection.Output,
        TaxTreatment.Exempt,
        TaxSupplyLocation.Domestic);

    [Fact]
    public void TaxCodeMustBeCanonicalAndUseSupportedClassifications()
    {
        Assert.Empty(TaxRules.Validate(StandardOutput));

        var errors = TaxRules.Validate(new TaxCodeDefinition(
            "out std",
            (TaxFlowDirection)9,
            (TaxTreatment)9,
            (TaxSupplyLocation)9));

        Assert.Contains(errors, error => error.Contains("uppercase ASCII", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("direction", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("treatment", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("supply location", StringComparison.Ordinal));
    }

    [Fact]
    public void TaxCodeNormalizationIsExplicitAndInvariant()
    {
        Assert.Equal("OUT-STD", TaxRules.NormalizeTaxCode(" out-std "));
        Assert.Throws<ArgumentException>(() => TaxRules.NormalizeTaxCode(" "));
        Assert.False(TaxRules.IsCanonicalTaxCode(new string('A', TaxRules.MaximumTaxCodeLength + 1)));
        Assert.True(TaxRules.IsCanonicalTaxCode("IN_IMP-01"));
    }

    [Fact]
    public void RateVersionRequiresIdentityIntervalPercentBoundsAndProvenance()
    {
        var version = new TaxRateVersion(
            "OTHER",
            0,
            default,
            null,
            100.00001m,
            -1m,
            (TaxRuleVersionStatus)9,
            " ",
            new string('R', TaxRules.MaximumSourceReferenceLength + 1));

        var errors = TaxRules.Validate(version, StandardOutput);

        Assert.Contains(errors, error => error.Contains("evaluated tax code", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("version number", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("effective-from", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Tax rate must be between", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Recoverable percentage must be between", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("status", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("provenance", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("source reference", StringComparison.Ordinal));
    }

    [Fact]
    public void RatePercentIsGovernedToFourDecimalPlaces()
    {
        Assert.Empty(TaxRules.Validate(Version(1, 2026, 1, 1, null, 12.3456m), StandardOutput));

        var errors = TaxRules.Validate(Version(1, 2026, 1, 1, null, 12.34567m), StandardOutput);

        Assert.Contains(errors, error => error.Contains("4 decimal places", StringComparison.Ordinal));
    }

    [Fact]
    public void EffectiveToCannotPrecedeEffectiveFrom()
    {
        var version = Version(1, 2026, 6, 1, new DateOnly(2026, 5, 31), 10m);

        Assert.Contains(
            TaxRules.Validate(version, StandardOutput),
            error => error.Contains("must not precede", StringComparison.Ordinal));
    }

    [Fact]
    public void TreatmentControlsWhetherRateMayBeZero()
    {
        Assert.Contains(
            TaxRules.Validate(Version(1, 2026, 1, 1, null, 0m), StandardOutput),
            error => error.Contains("greater than zero", StringComparison.Ordinal));

        Assert.Contains(
            TaxRules.Validate(Version(1, 2026, 1, 1, null, 5m, code: "OUT-EXM"), ExemptOutput),
            error => error.Contains("require a zero rate", StringComparison.Ordinal));

        Assert.Empty(TaxRules.Validate(Version(1, 2026, 1, 1, null, 0m, code: "OUT-EXM"), ExemptOutput));
    }

    [Fact]
    public void OutputTaxCannotBeRecoverable()
    {
        var errors = TaxRules.Validate(
            Version(1, 2026, 1, 1, null, 10m, recoverable: 50m),
            StandardOutput);

        Assert.Contains(errors, error => error.Contains("Output tax cannot carry", StringComparison.Ordinal));
    }

    [Fact]
    public void OutOfScopeIsNotReportableAndOnlyStandardOrSpecialBearTax()
    {
        Assert.False(TaxRules.IsReportable(TaxTreatment.OutOfScope));
        Assert.True(TaxRules.IsReportable(TaxTreatment.Exempt));
        Assert.True(TaxRules.IsReportable(TaxTreatment.ZeroRated));
        Assert.True(TaxRules.BearsTax(TaxTreatment.Standard));
        Assert.True(TaxRules.BearsTax(TaxTreatment.Special));
        Assert.False(TaxRules.BearsTax(TaxTreatment.ZeroRated));
        Assert.False(TaxRules.BearsTax(TaxTreatment.Exempt));
    }

    [Fact]
    public void ResolutionSelectsVersionAtInclusiveEffectiveBoundaries()
    {
        var versions = new[]
        {
            Version(1, 2026, 1, 1, new DateOnly(2026, 6, 30), 10m),
            Version(2, 2026, 7, 1, null, 16m)
        };

        Assert.Equal(1, Resolve(versions, new DateOnly(2026, 1, 1)).Version!.Version);
        Assert.Equal(1, Resolve(versions, new DateOnly(2026, 6, 30)).Version!.Version);
        Assert.Equal(2, Resolve(versions, new DateOnly(2026, 7, 1)).Version!.Version);
        Assert.Equal(2, Resolve(versions, new DateOnly(2030, 1, 1)).Version!.Version);
    }

    [Fact]
    public void ResolutionFailsClosedBeforeFirstEffectiveDateAndInsideGaps()
    {
        var versions = new[]
        {
            Version(1, 2026, 1, 1, new DateOnly(2026, 3, 31), 10m),
            Version(2, 2026, 5, 1, null, 16m)
        };

        var beforeStart = Resolve(versions, new DateOnly(2025, 12, 31));
        var insideGap = Resolve(versions, new DateOnly(2026, 4, 15));

        Assert.False(beforeStart.IsResolved);
        Assert.False(insideGap.IsResolved);
        Assert.Contains(insideGap.Errors, error => error.Contains("2026-04-15", StringComparison.Ordinal));
    }

    [Fact]
    public void DraftAndWithdrawnVersionsAreNeverResolved()
    {
        var versions = new[]
        {
            Version(1, 2026, 1, 1, null, 10m),
            Version(2, 2026, 8, 1, null, 20m, status: TaxRuleVersionStatus.Draft),
            Version(3, 2026, 9, 1, null, 30m, status: TaxRuleVersionStatus.Withdrawn)
        };

        var resolution = Resolve(versions, new DateOnly(2026, 10, 1));

        Assert.True(resolution.IsResolved);
        Assert.Equal(1, resolution.Version!.Version);
        Assert.Equal(10m, resolution.Version!.RatePercent);
    }

    [Fact]
    public void ActiveVersionsMustNotOverlapEvenOnASingleDay()
    {
        var versions = new[]
        {
            Version(1, 2026, 1, 1, new DateOnly(2026, 6, 30), 10m),
            Version(2, 2026, 6, 30, null, 16m)
        };

        var errors = TaxRules.ValidateHistory(StandardOutput, versions);

        Assert.Contains(errors, error => error.Contains("overlapping", StringComparison.Ordinal));
        Assert.False(Resolve(versions, new DateOnly(2026, 7, 1)).IsResolved);
    }

    [Fact]
    public void OpenEndedActiveVersionCannotPrecedeAnotherActiveVersion()
    {
        var versions = new[]
        {
            Version(1, 2026, 1, 1, null, 10m),
            Version(2, 2026, 7, 1, null, 16m)
        };

        Assert.Contains(
            TaxRules.ValidateHistory(StandardOutput, versions),
            error => error.Contains("overlapping", StringComparison.Ordinal));
    }

    [Fact]
    public void VersionNumbersAreUniqueAndFollowEffectiveOrder()
    {
        var duplicate = new[]
        {
            Version(1, 2026, 1, 1, new DateOnly(2026, 6, 30), 10m),
            Version(1, 2026, 7, 1, null, 16m)
        };
        var reversed = new[]
        {
            Version(2, 2026, 1, 1, new DateOnly(2026, 6, 30), 10m),
            Version(1, 2026, 7, 1, null, 16m)
        };

        Assert.Contains(
            TaxRules.ValidateHistory(StandardOutput, duplicate),
            error => error.Contains("more than once", StringComparison.Ordinal));
        Assert.Contains(
            TaxRules.ValidateHistory(StandardOutput, reversed),
            error => error.Contains("numbered after", StringComparison.Ordinal));
    }

    internal static TaxRateVersion Version(
        int version,
        int year,
        int month,
        int day,
        DateOnly? effectiveTo,
        decimal rate,
        decimal recoverable = 0m,
        TaxRuleVersionStatus status = TaxRuleVersionStatus.Active,
        string code = "OUT-STD") =>
        new(
            code,
            version,
            new DateOnly(year, month, day),
            effectiveTo,
            rate,
            recoverable,
            status,
            "Synthetic test authority",
            "TEST-ONLY");

    private static TaxRateResolution Resolve(
        IReadOnlyList<TaxRateVersion> versions,
        DateOnly date) =>
        TaxRules.Resolve(StandardOutput, versions, date);
}
