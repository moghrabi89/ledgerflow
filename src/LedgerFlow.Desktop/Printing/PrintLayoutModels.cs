using System.Windows;

namespace LedgerFlow.Desktop.Printing;

public enum PrintParagraphRole
{
    Body,
    SectionHeading,
    Emphasis
}

public sealed record PrintPageProfile(
    string Name,
    double PageWidth,
    double PageHeight,
    Thickness Margin);

public static class PrintPageProfiles
{
    private const double DipsPerMillimetre = 96d / 25.4d;

    public static PrintPageProfile A4Portrait { get; } =
        new(
            "A4 Portrait",
            Millimetres(210),
            Millimetres(297),
            new Thickness(Millimetres(12)));

    public static PrintPageProfile A4Landscape { get; } =
        new(
            "A4 Landscape",
            Millimetres(297),
            Millimetres(210),
            new Thickness(Millimetres(12)));

    private static double Millimetres(double value) => value * DipsPerMillimetre;
}

public sealed record PrintAuditIdentity(
    string EntityType,
    long EntityId,
    string DocumentNo);

public sealed record PrintLayoutDocument(
    string CompanyNameEn,
    string? CompanyNameAr,
    string Title,
    string? Subtitle,
    DateTime GeneratedAtUtc,
    string GeneratedBy,
    string ApplicationVersion,
    bool IsReprint,
    PrintPageProfile PageProfile,
    IReadOnlyList<PrintLayoutBlock> Blocks,
    string? TraceIdentity = null,
    PrintAuditIdentity? AuditIdentity = null,
    string CultureName = "en-US",
    FlowDirection ContentFlowDirection = FlowDirection.LeftToRight,
    string? CompanyHeader = null,
    string? CompanyLogoAssetName = null,
    string? CompanyIdentityLine = null);

public abstract record PrintLayoutBlock;

public sealed record PrintParagraphBlock(
    string Text,
    PrintParagraphRole Role = PrintParagraphRole.Body) : PrintLayoutBlock;

public sealed record PrintKeyValueItem(
    string Label,
    string Value);

public sealed record PrintKeyValueBlock(
    IReadOnlyList<PrintKeyValueItem> Items) : PrintLayoutBlock;

public sealed record PrintTableColumn(
    string Header,
    double WidthWeight = 1d,
    TextAlignment Alignment = TextAlignment.Left);

public sealed record PrintTableBlock(
    IReadOnlyList<PrintTableColumn> Columns,
    IReadOnlyList<IReadOnlyList<string>> Rows) : PrintLayoutBlock;
