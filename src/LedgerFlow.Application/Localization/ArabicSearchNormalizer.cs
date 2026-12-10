using System.Globalization;
using System.Text;

namespace LedgerFlow.Application.Localization;

public static class ArabicSearchNormalizer
{
    public static string? NormalizeOptional(string? value)
    {
        var normalized = value is null ? null : Normalize(value);
        return string.IsNullOrWhiteSpace(normalized) ? null : normalized;
    }

    public static bool ContainsArabic(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Any(character =>
            character is >= '\u0600' and <= '\u06FF' or
            >= '\u0750' and <= '\u077F' or
            >= '\u08A0' and <= '\u08FF');
    }

    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var character in decomposed)
        {
            var category = CharUnicodeInfo.GetUnicodeCategory(character);
            if (category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark
                or UnicodeCategory.EnclosingMark)
            {
                continue;
            }

            switch (character)
            {
                case '\u0640':
                    continue;
                case '\u0622':
                case '\u0623':
                case '\u0625':
                case '\u0671':
                    builder.Append('\u0627');
                    break;
                case '\u0649':
                case '\u06CC':
                    builder.Append('\u064A');
                    break;
                case '\u0624':
                    builder.Append('\u0648');
                    break;
                case '\u0626':
                    builder.Append('\u064A');
                    break;
                case '\u06A9':
                    builder.Append('\u0643');
                    break;
                default:
                    builder.Append(character);
                    break;
            }
        }

        return builder.ToString().Normalize(NormalizationForm.FormC);
    }
}
