using System.Globalization;

namespace LedgerFlow.Domain.Taxes;

public enum TaxFlowDirection : byte
{
    Output = 1,
    Input = 2
}

public enum TaxTreatment : byte
{
    Standard = 1,
    ZeroRated = 2,
    Exempt = 3,
    OutOfScope = 4,
    Special = 5
}

public enum TaxSupplyLocation : byte
{
    Domestic = 1,
    Import = 2,
    Export = 3
}

public enum TaxPricingBasis : byte
{
    Exclusive = 1,
    Inclusive = 2
}

public enum TaxRuleVersionStatus : byte
{
    Draft = 1,
    Active = 2,
    Withdrawn = 3
}

public enum TaxAdjustmentKind : byte
{
    Original = 1,
    Credit = 2,
    Debit = 3
}

public sealed record TaxCodeDefinition(
    string Code,
    TaxFlowDirection Direction,
    TaxTreatment Treatment,
    TaxSupplyLocation SupplyLocation);

public sealed record TaxRateVersion(
    string TaxCode,
    int Version,
    DateOnly EffectiveFrom,
    DateOnly? EffectiveTo,
    decimal RatePercent,
    decimal RecoverablePercent,
    TaxRuleVersionStatus Status,
    string Source,
    string? SourceReference);

public sealed record TaxRateResolution(
    TaxRateVersion? Version,
    IReadOnlyList<string> Errors)
{
    public bool IsResolved => Version is not null && Errors.Count == 0;
}

public static class TaxRules
{
    public const int MaximumTaxCodeLength = 20;
    public const int RatePercentScale = 4;
    public const decimal PercentBase = 100m;
    public const int MaximumSourceLength = 100;
    public const int MaximumSourceReferenceLength = 200;

    public static string NormalizeTaxCode(string code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new ArgumentException("Tax code is required.", nameof(code));
        }

        return code.Trim().ToUpperInvariant();
    }

    public static bool IsCanonicalTaxCode(string? code) =>
        code is { Length: > 0 and <= MaximumTaxCodeLength } &&
        code.All(static character =>
            character is >= 'A' and <= 'Z' or >= '0' and <= '9' or '-' or '_');

    public static bool IsReportable(TaxTreatment treatment) =>
        treatment != TaxTreatment.OutOfScope;

    public static bool IsZeroRateTreatment(TaxTreatment treatment) =>
        treatment is TaxTreatment.ZeroRated or TaxTreatment.Exempt or TaxTreatment.OutOfScope;

    public static bool BearsTax(TaxTreatment treatment) =>
        treatment is TaxTreatment.Standard or TaxTreatment.Special;

    public static IReadOnlyList<string> Validate(TaxCodeDefinition code)
    {
        ArgumentNullException.ThrowIfNull(code);

        var errors = new List<string>();

        if (!IsCanonicalTaxCode(code.Code))
        {
            errors.Add(
                $"Tax code must contain 1 to {MaximumTaxCodeLength} uppercase ASCII letters, digits, hyphens or underscores.");
        }

        if (!Enum.IsDefined(code.Direction))
        {
            errors.Add("Tax flow direction is not supported.");
        }

        if (!Enum.IsDefined(code.Treatment))
        {
            errors.Add("Tax treatment is not supported.");
        }

        if (!Enum.IsDefined(code.SupplyLocation))
        {
            errors.Add("Tax supply location is not supported.");
        }

        return errors;
    }

    public static IReadOnlyList<string> Validate(
        TaxRateVersion version,
        TaxCodeDefinition code)
    {
        ArgumentNullException.ThrowIfNull(version);
        ArgumentNullException.ThrowIfNull(code);

        var errors = new List<string>();

        if (!string.Equals(version.TaxCode, code.Code, StringComparison.Ordinal))
        {
            errors.Add("Tax rate version must belong to the evaluated tax code.");
        }

        if (version.Version <= 0)
        {
            errors.Add("Tax rate version number must be greater than zero.");
        }

        if (version.EffectiveFrom == default)
        {
            errors.Add("Tax rate effective-from date is required.");
        }

        if (version.EffectiveTo is { } effectiveTo &&
            effectiveTo < version.EffectiveFrom)
        {
            errors.Add("Tax rate effective-to date must not precede its effective-from date.");
        }

        ValidatePercent(version.RatePercent, "Tax rate", errors);
        ValidatePercent(version.RecoverablePercent, "Recoverable percentage", errors);

        if (code.Treatment == TaxTreatment.Standard && version.RatePercent == 0m)
        {
            errors.Add("Standard tax treatment requires a rate greater than zero.");
        }

        if (IsZeroRateTreatment(code.Treatment) && version.RatePercent != 0m)
        {
            errors.Add("Zero-rated, exempt and out-of-scope tax treatments require a zero rate.");
        }

        if (code.Direction == TaxFlowDirection.Output && version.RecoverablePercent != 0m)
        {
            errors.Add("Output tax cannot carry a recoverable percentage.");
        }

        if (!Enum.IsDefined(version.Status))
        {
            errors.Add("Tax rate version status is not supported.");
        }

        if (string.IsNullOrWhiteSpace(version.Source))
        {
            errors.Add("Tax rate source/provenance is required.");
        }
        else if (version.Source.Trim().Length > MaximumSourceLength)
        {
            errors.Add($"Tax rate source/provenance must not exceed {MaximumSourceLength} characters.");
        }

        if (version.SourceReference?.Trim().Length > MaximumSourceReferenceLength)
        {
            errors.Add($"Tax rate source reference must not exceed {MaximumSourceReferenceLength} characters.");
        }

        return errors;
    }

    public static IReadOnlyList<string> ValidateHistory(
        TaxCodeDefinition code,
        IReadOnlyList<TaxRateVersion> versions)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(versions);

        var errors = new List<string>();
        errors.AddRange(Validate(code));

        foreach (var version in versions)
        {
            errors.AddRange(
                Validate(version, code)
                    .Select(error => $"Version {version.Version}: {error}"));
        }

        var duplicateVersions = versions
            .GroupBy(version => version.Version)
            .Where(group => group.Count() > 1)
            .Select(group => group.Key)
            .Order()
            .ToArray();
        foreach (var duplicate in duplicateVersions)
        {
            errors.Add($"Tax rate version {duplicate} is declared more than once.");
        }

        var active = versions
            .Where(version => version.Status == TaxRuleVersionStatus.Active)
            .OrderBy(version => version.EffectiveFrom)
            .ThenBy(version => version.Version)
            .ToArray();

        for (var index = 1; index < active.Length; index++)
        {
            var previous = active[index - 1];
            var current = active[index];

            if (previous.EffectiveTo is null || previous.EffectiveTo.Value >= current.EffectiveFrom)
            {
                errors.Add(
                    $"Active tax rate versions {previous.Version} and {current.Version} have overlapping effective intervals.");
            }

            if (current.Version <= previous.Version)
            {
                errors.Add(
                    $"Active tax rate version {current.Version} must be numbered after earlier-effective version {previous.Version}.");
            }
        }

        return errors;
    }

    public static TaxRateResolution Resolve(
        TaxCodeDefinition code,
        IReadOnlyList<TaxRateVersion> versions,
        DateOnly taxPointDate)
    {
        ArgumentNullException.ThrowIfNull(code);
        ArgumentNullException.ThrowIfNull(versions);

        var errors = ValidateHistory(code, versions).ToList();

        if (taxPointDate == default)
        {
            errors.Add("Tax point date is required.");
        }

        if (errors.Count > 0)
        {
            return new TaxRateResolution(null, errors);
        }

        var effective = versions
            .Where(version => version.Status == TaxRuleVersionStatus.Active)
            .Where(version => IsEffectiveOn(version, taxPointDate))
            .ToArray();

        if (effective.Length == 0)
        {
            return new TaxRateResolution(
                null,
                [
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"No active tax rate version for {code.Code} is effective on {taxPointDate:yyyy-MM-dd}.")
                ]);
        }

        return new TaxRateResolution(effective[0], []);
    }

    public static bool IsEffectiveOn(TaxRateVersion version, DateOnly taxPointDate)
    {
        ArgumentNullException.ThrowIfNull(version);

        return version.EffectiveFrom <= taxPointDate &&
            (version.EffectiveTo is null || taxPointDate <= version.EffectiveTo.Value);
    }

    private static void ValidatePercent(decimal value, string label, List<string> errors)
    {
        if (value < 0m || value > PercentBase)
        {
            errors.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{label} must be between 0 and {PercentBase} percent."));
        }
        else if (decimal.Round(value, RatePercentScale) != value)
        {
            errors.Add($"{label} must not exceed {RatePercentScale} decimal places.");
        }
    }
}
