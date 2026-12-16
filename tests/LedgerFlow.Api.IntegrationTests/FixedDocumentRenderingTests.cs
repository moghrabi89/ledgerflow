using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class FixedDocumentRenderingTests
{
    [Fact]
    public void RendererCreatesDeterministicMultiPageA4OutputWithoutDroppingBilingualText()
    {
        RunOnSta(
            () =>
            {
                var rows = Enumerable
                    .Range(1, 90)
                    .Select(
                        index => (IReadOnlyList<string>)
                        [
                            index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                            index == 90 ? "وصف عربي محفوظ بالكامل" : $"Account {index}",
                            index == 90 ? "123.456 JOD" : $"{index}.000 JOD",
                            $"Reference {index}"
                        ])
                    .ToArray();

                var longMixedText = string.Join(
                    " ",
                    Enumerable.Repeat(
                        "English narrative نص عربي مختلط محفوظ بدون اقتطاع مرئي.",
                        180));

                var layout = CreateLayout(
                    PrintPageProfiles.A4Portrait,
                    [
                        new PrintParagraphBlock(
                            "Deterministic output foundation",
                            PrintParagraphRole.SectionHeading),
                        new PrintParagraphBlock(longMixedText),
                        new PrintTableBlock(
                            [
                                new PrintTableColumn("Line", 0.6d, TextAlignment.Right),
                                new PrintTableColumn("Description", 2.2d),
                                new PrintTableColumn("Amount", 1.2d, TextAlignment.Right),
                                new PrintTableColumn("Reference", 1.4d)
                            ],
                            rows)
                    ]);

                var document = FixedDocumentRenderer.Render(layout);

                Assert.True(document.Pages.Count > 1);

                var expectedWidth = PrintPageProfiles.A4Portrait.PageWidth;
                var expectedHeight = PrintPageProfiles.A4Portrait.PageHeight;
                var allText = new List<TextBlock>();

                for (var index = 0; index < document.Pages.Count; index++)
                {
                    var page = document.Pages[index].Child;
                    Assert.NotNull(page);
                    Assert.Equal(expectedWidth, page.Width, 6);
                    Assert.Equal(expectedHeight, page.Height, 6);

                    var textBlocks = Descendants<TextBlock>(page).ToArray();
                    allText.AddRange(textBlocks);
                    Assert.Contains(
                        textBlocks,
                        block => block.Text == $"Page {index + 1} of {document.Pages.Count}");
                }

                Assert.Contains(allText, block => block.Text == "LedgerFlow Test Company");
                Assert.Contains(allText, block => block.Text == "شركة ليدجرفلو التجريبية");
                Assert.Contains(allText, block => block.Text.Contains("وصف عربي محفوظ بالكامل", StringComparison.Ordinal));
                Assert.Contains(allText, block => block.Text == "123.456 JOD");
                Assert.Contains(
                    allText,
                    block => block.Text.Contains("نص عربي مختلط", StringComparison.Ordinal));

                Assert.All(
                    allText,
                    block =>
                    {
                        Assert.Equal(TextTrimming.None, block.TextTrimming);
                        Assert.Equal(TextWrapping.Wrap, block.TextWrapping);
                    });
            });
    }

    [Fact]
    public void RendererUsesLandscapeProfileAndPreviewHostDisplaysTheFixedDocument()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout(
                    PrintPageProfiles.A4Landscape,
                    [
                        new PrintKeyValueBlock(
                            [
                                new PrintKeyValueItem("Amount", "000123.456 JOD"),
                                new PrintKeyValueItem("Reference", "REF-EXACT")
                            ])
                    ]);

                var host = new PrintPreviewHost();
                host.Load(layout);

                Assert.NotNull(host.Document);
                Assert.Same(host.Document, host.DisplayedDocument);

                var page = Assert.Single(host.Document.Pages).Child;
                Assert.NotNull(page);
                Assert.True(page.Width > page.Height);
                Assert.Equal(PrintPageProfiles.A4Landscape.PageWidth, page.Width, 6);
                Assert.Equal(PrintPageProfiles.A4Landscape.PageHeight, page.Height, 6);
                var text = Descendants<TextBlock>(page)
                    .Select(block => block.Text)
                    .ToArray();

                Assert.Contains("Amount: 000123.456 JOD", text);
                Assert.Contains("Reference: REF-EXACT", text);
            });
    }

    [Fact]
    public void RendererRejectsMalformedTableRowsInsteadOfSilentlyDroppingCells()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout(
                    PrintPageProfiles.A4Portrait,
                    [
                        new PrintTableBlock(
                            [
                                new PrintTableColumn("Debit"),
                                new PrintTableColumn("Credit")
                            ],
                            [
                                (IReadOnlyList<string>)["100.000 JOD"]
                            ])
                    ]);

                var exception = Assert.Throws<InvalidOperationException>(
                    () => FixedDocumentRenderer.Render(layout));

                Assert.Contains(
                    "exactly one value for each column",
                    exception.Message,
                    StringComparison.Ordinal);
            });
    }

    private static PrintLayoutDocument CreateLayout(
        PrintPageProfile pageProfile,
        IReadOnlyList<PrintLayoutBlock> blocks) =>
        new(
            "LedgerFlow Test Company",
            "شركة ليدجرفلو التجريبية",
            "Output Preview",
            "Synthetic rendering evidence",
            new DateTime(2026, 12, 7, 8, 45, 0, DateTimeKind.Utc),
            "Validation User",
            "0.1.0",
            false,
            pageProfile,
            blocks);

    private static IEnumerable<T> Descendants<T>(DependencyObject root)
        where T : DependencyObject
    {
        var childCount = VisualTreeHelper.GetChildrenCount(root);
        for (var index = 0; index < childCount; index++)
        {
            var child = VisualTreeHelper.GetChild(root, index);
            if (child is T match)
            {
                yield return match;
            }

            foreach (var descendant in Descendants<T>(child))
            {
                yield return descendant;
            }
        }
    }

    private static void RunOnSta(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(
            () =>
            {
                try
                {
                    action();
                }
                catch (Exception exception)
                {
                    failure = exception;
                }
            });

        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();

        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
