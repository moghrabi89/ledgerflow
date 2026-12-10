using System.Globalization;
using System.Windows;

namespace LedgerFlow.Desktop.Services;

public sealed class LocalizationService
{
    private static readonly string[] SupportedCultureNameValues = ["en-US", "ar-JO"];

    public const string DefaultCultureName = "en-US";

    public LocalizationService(string initialCultureName)
    {
        CurrentCultureName = NormalizeCultureName(initialCultureName);
    }

    public event EventHandler? CultureChanged;

    public string CurrentCultureName { get; private set; }

    public FlowDirection FlowDirection => GetFlowDirection(CurrentCultureName);

    public string ResourceDictionaryPath => GetResourceDictionaryPath(CurrentCultureName);

    public static IReadOnlyList<string> SupportedCultureNames { get; } =
        Array.AsReadOnly(SupportedCultureNameValues);

    public void SetCulture(string cultureName)
    {
        var normalized = NormalizeCultureName(cultureName);
        if (string.Equals(CurrentCultureName, normalized, StringComparison.Ordinal))
        {
            return;
        }

        CurrentCultureName = normalized;
        CultureChanged?.Invoke(this, EventArgs.Empty);
    }

    public static bool IsSupportedCulture(string? cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            return false;
        }

        return SupportedCultureNameValues.Any(
            supported => string.Equals(supported, cultureName, StringComparison.OrdinalIgnoreCase));
    }

    public static string GetResourceDictionaryPath(string cultureName)
    {
        var normalized = NormalizeCultureName(cultureName);
        return $"/LedgerFlow.Desktop;component/Resources/Strings.{normalized}.xaml";
    }

    public static FlowDirection GetFlowDirection(string cultureName)
    {
        var normalized = NormalizeCultureName(cultureName);
        return CultureInfo.GetCultureInfo(normalized).TextInfo.IsRightToLeft
            ? FlowDirection.RightToLeft
            : FlowDirection.LeftToRight;
    }

    private static string NormalizeCultureName(string cultureName)
    {
        if (string.IsNullOrWhiteSpace(cultureName))
        {
            throw new ArgumentException("A UI culture is required.", nameof(cultureName));
        }

        foreach (var supported in SupportedCultureNameValues)
        {
            if (string.Equals(supported, cultureName, StringComparison.OrdinalIgnoreCase))
            {
                return supported;
            }
        }

        throw new ArgumentException(
            $"Unsupported UI culture '{cultureName}'.",
            nameof(cultureName));
    }
}
