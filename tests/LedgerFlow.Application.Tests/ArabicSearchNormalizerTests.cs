using LedgerFlow.Application.Localization;

namespace LedgerFlow.Application.Tests;

public sealed class ArabicSearchNormalizerTests
{
    [Theory]
    [InlineData("  إِدَارَة الـمَشْرُوع  ", "ادارة المشروع")]
    [InlineData("آفاق", "افاق")]
    [InlineData("مستشفى", "مستشفي")]
    [InlineData("مسؤول", "مسوول")]
    [InlineData("بيئة", "بيية")]
    [InlineData("ک ی", "ك ي")]
    public void ArabicVariantsDiacriticsAndTatweelNormalizeDeterministically(
        string value,
        string expected)
    {
        Assert.Equal(expected, ArabicSearchNormalizer.Normalize(value));
    }

    [Theory]
    [InlineData("الاصول", true)]
    [InlineData("شَرِيك", true)]
    [InlineData("Bank-001", false)]
    public void ArabicDetectionSelectsOnlyArabicSearchPath(string value, bool expected)
    {
        Assert.Equal(expected, ArabicSearchNormalizer.ContainsArabic(value));
    }

    [Fact]
    public void NonArabicTextIsTrimmedWithoutChangingBusinessContent()
    {
        Assert.Equal(
            "Bank-001",
            ArabicSearchNormalizer.Normalize("  Bank-001  "));
    }

    [Fact]
    public void EmptyOptionalSearchNormalizesToNull()
    {
        Assert.Null(ArabicSearchNormalizer.NormalizeOptional("   "));
    }
}
