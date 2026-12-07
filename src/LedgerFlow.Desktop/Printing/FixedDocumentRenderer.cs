using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace LedgerFlow.Desktop.Printing;

public static class FixedDocumentRenderer
{
    private const double HeaderHeight = 78d;
    private const double FooterHeight = 34d;
    private const double BlockGap = 8d;
    private const double TableCellPadding = 4d;

    public static FixedDocument Render(PrintLayoutDocument layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        Validate(layout);

        var document = new FixedDocument();
        var pages = new List<PageState>();
        var current = CreatePage(layout, pages.Count + 1);
        pages.Add(current);

        foreach (var block in layout.Blocks)
        {
            switch (block)
            {
                case PrintParagraphBlock paragraph:
                    AddParagraph(layout, pages, ref current, paragraph);
                    break;
                case PrintKeyValueBlock keyValues:
                    AddKeyValues(layout, pages, ref current, keyValues);
                    break;
                case PrintTableBlock table:
                    AddTable(layout, pages, ref current, table);
                    break;
                default:
                    throw new InvalidOperationException(
                        $"Unsupported print layout block: {block.GetType().FullName}.");
            }
        }

        AddFooters(layout, pages);

        foreach (var page in pages)
        {
            var pageContent = new PageContent
            {
                Child = page.Page
            };
            document.Pages.Add(pageContent);
        }

        document.DocumentPaginator.PageSize =
            new Size(layout.PageProfile.PageWidth, layout.PageProfile.PageHeight);
        return document;
    }

    private static void Validate(PrintLayoutDocument layout)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(layout.CompanyNameEn);
        ArgumentException.ThrowIfNullOrWhiteSpace(layout.Title);
        ArgumentException.ThrowIfNullOrWhiteSpace(layout.GeneratedBy);
        ArgumentException.ThrowIfNullOrWhiteSpace(layout.ApplicationVersion);
        ArgumentNullException.ThrowIfNull(layout.PageProfile);
        ArgumentNullException.ThrowIfNull(layout.Blocks);

        var profile = layout.PageProfile;
        if (profile.PageWidth <= 0d ||
            profile.PageHeight <= 0d ||
            profile.Margin.Left < 0d ||
            profile.Margin.Top < 0d ||
            profile.Margin.Right < 0d ||
            profile.Margin.Bottom < 0d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(layout),
                "Print page dimensions and margins must be positive and non-negative.");
        }

        if (ContentWidth(profile) <= 0d || ContentHeight(profile) <= 0d)
        {
            throw new ArgumentException(
                "Print page margins leave no usable content area.",
                nameof(layout));
        }
    }

    private static PageState CreatePage(
        PrintLayoutDocument layout,
        int pageNumber)
    {
        var profile = layout.PageProfile;
        var bodyWidth = ContentWidth(profile);
        var bodyHeight = ContentHeight(profile);

        var page = new FixedPage
        {
            Width = profile.PageWidth,
            Height = profile.PageHeight,
            Background = Brushes.White
        };

        var header = CreateHeader(layout, bodyWidth);
        header.Measure(new Size(bodyWidth, double.PositiveInfinity));
        if (header.DesiredSize.Height > HeaderHeight)
        {
            throw new InvalidOperationException(
                "Print header content exceeds the reserved header area.");
        }

        FixedPage.SetLeft(header, profile.Margin.Left);
        FixedPage.SetTop(header, profile.Margin.Top);
        page.Children.Add(header);

        var body = new StackPanel
        {
            Width = bodyWidth,
            Height = bodyHeight
        };
        FixedPage.SetLeft(body, profile.Margin.Left);
        FixedPage.SetTop(body, profile.Margin.Top + HeaderHeight);
        page.Children.Add(body);

        return new PageState(
            pageNumber,
            page,
            body,
            bodyWidth,
            bodyHeight,
            bodyHeight);
    }

    private static Grid CreateHeader(
        PrintLayoutDocument layout,
        double width)
    {
        var panel = new Grid
        {
            Width = width,
            Height = HeaderHeight
        };
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        panel.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var company = CreateText(
            layout.CompanyNameEn,
            11.5d,
            FontWeights.SemiBold,
            TextAlignment.Left);
        panel.Children.Add(company);

        if (!string.IsNullOrWhiteSpace(layout.CompanyNameAr))
        {
            var companyAr = CreateText(
                layout.CompanyNameAr,
                10.5d,
                FontWeights.Normal,
                TextAlignment.Right);
            companyAr.FlowDirection = FlowDirection.RightToLeft;
            Grid.SetRow(companyAr, 1);
            panel.Children.Add(companyAr);
        }

        var titleText = string.IsNullOrWhiteSpace(layout.Subtitle)
            ? layout.Title
            : $"{layout.Title} — {layout.Subtitle}";
        var title = CreateText(
            titleText,
            15d,
            FontWeights.Bold,
            TextAlignment.Center);
        Grid.SetRow(title, 2);
        panel.Children.Add(title);

        return panel;
    }

    private static void AddParagraph(
        PrintLayoutDocument layout,
        List<PageState> pages,
        ref PageState current,
        PrintParagraphBlock paragraph)
    {
        var remainingText = paragraph.Text ?? string.Empty;
        if (remainingText.Length == 0)
        {
            var empty = CreateParagraph(string.Empty, paragraph.Role);
            var emptyHeight = MeasureHeight(empty, current.BodyWidth);
            if (emptyHeight > current.RemainingHeight)
            {
                current = AddPage(layout, pages);
                emptyHeight = MeasureHeight(empty, current.BodyWidth);
            }

            Append(current, empty, emptyHeight);
            return;
        }

        while (remainingText.Length > 0)
        {
            var element = CreateParagraph(remainingText, paragraph.Role);
            var required = MeasureHeight(element, current.BodyWidth);

            if (required <= current.RemainingHeight)
            {
                Append(current, element, required);
                return;
            }

            if (current.RemainingHeight < MinimumLineHeight(paragraph.Role))
            {
                current = AddPage(layout, pages);
                continue;
            }

            var split = SplitTextToFit(
                remainingText,
                current.BodyWidth,
                current.RemainingHeight,
                text => CreateParagraph(text, paragraph.Role));

            if (split.Head.Length == 0)
            {
                current = AddPage(layout, pages);
                continue;
            }

            var head = CreateParagraph(split.Head, paragraph.Role);
            var headHeight = MeasureHeight(head, current.BodyWidth);
            Append(current, head, headHeight);
            remainingText = split.Tail;

            if (remainingText.Length > 0)
            {
                current = AddPage(layout, pages);
            }
        }
    }

    private static void AddKeyValues(
        PrintLayoutDocument layout,
        List<PageState> pages,
        ref PageState current,
        PrintKeyValueBlock keyValues)
    {
        ArgumentNullException.ThrowIfNull(keyValues.Items);

        foreach (var item in keyValues.Items)
        {
            ArgumentNullException.ThrowIfNull(item);
            AddParagraph(
                layout,
                pages,
                ref current,
                new PrintParagraphBlock(
                    $"{item.Label}: {item.Value}",
                    PrintParagraphRole.Body));
        }
    }

    private static void AddTable(
        PrintLayoutDocument layout,
        List<PageState> pages,
        ref PageState current,
        PrintTableBlock table)
    {
        ValidateTable(table);

        var header = CreateTableRow(table.Columns, table.Columns.Select(column => column.Header).ToArray(), true, current.BodyWidth);
        var headerHeight = MeasureHeight(header, current.BodyWidth);

        if (headerHeight > current.RemainingHeight)
        {
            current = AddPage(layout, pages);
        }

        header = CreateTableRow(table.Columns, table.Columns.Select(column => column.Header).ToArray(), true, current.BodyWidth);
        headerHeight = MeasureHeight(header, current.BodyWidth);
        if (headerHeight > current.RemainingHeight)
        {
            throw new InvalidOperationException(
                "Print table headers exceed the usable page height.");
        }

        Append(current, header, headerHeight);

        foreach (var sourceRow in table.Rows)
        {
            string[] remaining = sourceRow.Select(value => value ?? string.Empty).ToArray();
            var firstSegment = true;

            while (firstSegment || remaining.Any(value => value.Length > 0))
            {
                firstSegment = false;
                var row = CreateTableRow(table.Columns, remaining, false, current.BodyWidth);
                var rowHeight = MeasureHeight(row, current.BodyWidth);
                if (rowHeight <= current.RemainingHeight)
                {
                    Append(current, row, rowHeight);
                    break;
                }

                current = AddPage(layout, pages);
                var repeatedHeader = CreateTableRow(
                    table.Columns,
                    table.Columns.Select(column => column.Header).ToArray(),
                    true,
                    current.BodyWidth);
                var repeatedHeaderHeight = MeasureHeight(repeatedHeader, current.BodyWidth);
                if (repeatedHeaderHeight > current.RemainingHeight)
                {
                    throw new InvalidOperationException(
                        "Print table headers exceed the usable page height.");
                }

                Append(current, repeatedHeader, repeatedHeaderHeight);

                row = CreateTableRow(table.Columns, remaining, false, current.BodyWidth);
                rowHeight = MeasureHeight(row, current.BodyWidth);
                if (rowHeight <= current.RemainingHeight)
                {
                    Append(current, row, rowHeight);
                    break;
                }

                var split = SplitTableRowToFit(
                    table.Columns,
                    remaining,
                    current.BodyWidth,
                    current.RemainingHeight);

                if (split.Head.All(value => value.Length == 0))
                {
                    throw new InvalidOperationException(
                        "A print table row cannot be paginated without truncating its content.");
                }

                var head = CreateTableRow(table.Columns, split.Head, false, current.BodyWidth);
                var headHeight = MeasureHeight(head, current.BodyWidth);
                Append(current, head, headHeight);
                remaining = split.Tail;
            }
        }
    }

    private static PageState AddPage(
        PrintLayoutDocument layout,
        List<PageState> pages)
    {
        var page = CreatePage(layout, pages.Count + 1);
        pages.Add(page);
        return page;
    }

    private static void Append(
        PageState page,
        FrameworkElement element,
        double height)
    {
        page.Body.Children.Add(element);
        page.RemainingHeight = Math.Max(0d, page.RemainingHeight - height);
    }

    private static TextBlock CreateParagraph(
        string text,
        PrintParagraphRole role)
    {
        var fontSize = role switch
        {
            PrintParagraphRole.SectionHeading => 10.5d,
            PrintParagraphRole.Emphasis => 10d,
            _ => 9d
        };
        var weight = role switch
        {
            PrintParagraphRole.SectionHeading => FontWeights.Bold,
            PrintParagraphRole.Emphasis => FontWeights.SemiBold,
            _ => FontWeights.Normal
        };

        var block = CreateText(text, fontSize, weight, TextAlignment.Left);
        block.Margin = new Thickness(0d, 0d, 0d, BlockGap);
        block.FlowDirection = ResolveFlowDirection(text);
        return block;
    }

    private static TextBlock CreateText(
        string text,
        double fontSize,
        FontWeight fontWeight,
        TextAlignment alignment)
    {
        return new TextBlock
        {
            Text = text,
            FontSize = fontSize,
            FontWeight = fontWeight,
            TextAlignment = alignment,
            TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.None,
            LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
            LineHeight = Math.Ceiling(fontSize * 1.35d)
        };
    }

    private static Grid CreateTableRow(
        IReadOnlyList<PrintTableColumn> columns,
        string[] cells,
        bool isHeader,
        double width)
    {
        var grid = new Grid
        {
            Width = width,
            Background = isHeader ? Brushes.Gainsboro : Brushes.Transparent,
            Margin = new Thickness(0d, 0d, 0d, 1d)
        };

        foreach (var column in columns)
        {
            grid.ColumnDefinitions.Add(
                new ColumnDefinition
                {
                    Width = new GridLength(column.WidthWeight, GridUnitType.Star)
                });
        }

        for (var index = 0; index < cells.Length; index++)
        {
            var text = CreateText(
                cells[index],
                isHeader ? 8.8d : 8.5d,
                isHeader ? FontWeights.SemiBold : FontWeights.Normal,
                columns[index].Alignment);
            text.FlowDirection = ResolveFlowDirection(cells[index]);

            var border = new Border
            {
                Padding = new Thickness(TableCellPadding),
                BorderBrush = Brushes.LightGray,
                BorderThickness = new Thickness(0.5d),
                Child = text
            };
            Grid.SetColumn(border, index);
            grid.Children.Add(border);
        }

        return grid;
    }

    private static TableRowSplit SplitTableRowToFit(
        IReadOnlyList<PrintTableColumn> columns,
        string[] cells,
        double width,
        double availableHeight)
    {
        var totalWeight = columns.Sum(column => column.WidthWeight);
        var textHeight = Math.Max(
            1d,
            availableHeight - (TableCellPadding * 2d) - 2d);

        var head = new string[cells.Length];
        var tail = new string[cells.Length];

        for (var index = 0; index < cells.Length; index++)
        {
            var columnWidth = width * (columns[index].WidthWeight / totalWeight);
            var textWidth = Math.Max(
                1d,
                columnWidth - (TableCellPadding * 2d) - 2d);

            var split = SplitTextToFit(
                cells[index],
                textWidth,
                textHeight,
                text => CreateText(
                    text,
                    8.5d,
                    FontWeights.Normal,
                    columns[index].Alignment));

            head[index] = split.Head;
            tail[index] = split.Tail;
        }

        return new TableRowSplit(head, tail);
    }

    private static TextSplit SplitTextToFit(
        string text,
        double width,
        double availableHeight,
        Func<string, FrameworkElement> factory)
    {
        if (string.IsNullOrEmpty(text))
        {
            return new TextSplit(string.Empty, string.Empty);
        }

        var low = 1;
        var high = text.Length;
        var best = 0;

        while (low <= high)
        {
            var middle = low + ((high - low) / 2);
            var candidate = text[..middle];
            var element = factory(candidate);
            var height = MeasureHeight(element, width);

            if (height <= availableHeight)
            {
                best = middle;
                low = middle + 1;
            }
            else
            {
                high = middle - 1;
            }
        }

        if (best == 0)
        {
            return new TextSplit(string.Empty, text);
        }

        if (best < text.Length)
        {
            var whitespace = text.LastIndexOfAny(
                [' ', '\t', '\r', '\n'],
                best - 1,
                best);
            if (whitespace > 0 && whitespace >= best / 2)
            {
                best = whitespace + 1;
            }
        }

        return new TextSplit(
            text[..best],
            text[best..]);
    }

    private static double MeasureHeight(
        FrameworkElement element,
        double width)
    {
        element.Width = width;
        element.Measure(new Size(width, double.PositiveInfinity));
        return Math.Ceiling(element.DesiredSize.Height);
    }

    private static void AddFooters(
        PrintLayoutDocument layout,
        IReadOnlyList<PageState> pages)
    {
        for (var index = 0; index < pages.Count; index++)
        {
            var page = pages[index];
            var footer = new Grid
            {
                Width = page.BodyWidth,
                Height = FooterHeight
            };
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1d, GridUnitType.Star) });
            footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var leftParts = new List<string>
            {
                $"Generated {layout.GeneratedAtUtc:yyyy-MM-dd HH:mm:ss} UTC",
                $"By {layout.GeneratedBy}",
                $"v{layout.ApplicationVersion}"
            };
            if (layout.IsReprint)
            {
                leftParts.Add("REPRINT");
            }

            var left = CreateText(
                string.Join(" | ", leftParts),
                8d,
                layout.IsReprint ? FontWeights.SemiBold : FontWeights.Normal,
                TextAlignment.Left);
            footer.Children.Add(left);

            var pageNumber = CreateText(
                $"Page {index + 1} of {pages.Count}",
                8d,
                FontWeights.Normal,
                TextAlignment.Right);
            Grid.SetColumn(pageNumber, 1);
            footer.Children.Add(pageNumber);

            footer.Measure(new Size(page.BodyWidth, double.PositiveInfinity));
            if (footer.DesiredSize.Height > FooterHeight)
            {
                throw new InvalidOperationException(
                    "Print footer content exceeds the reserved footer area.");
            }

            FixedPage.SetLeft(footer, layout.PageProfile.Margin.Left);
            FixedPage.SetTop(
                footer,
                layout.PageProfile.PageHeight -
                layout.PageProfile.Margin.Bottom -
                FooterHeight);
            page.Page.Children.Add(footer);
        }
    }

    private static FlowDirection ResolveFlowDirection(string text)
    {
        foreach (var character in text)
        {
            if (IsArabic(character))
            {
                return FlowDirection.RightToLeft;
            }

            if (char.IsLetterOrDigit(character))
            {
                return FlowDirection.LeftToRight;
            }
        }

        return FlowDirection.LeftToRight;
    }

    private static bool IsArabic(char character) =>
        character is >= '\u0600' and <= '\u06FF' or
        >= '\u0750' and <= '\u077F' or
        >= '\u08A0' and <= '\u08FF' or
        >= '\uFB50' and <= '\uFDFF' or
        >= '\uFE70' and <= '\uFEFF';

    private static void ValidateTable(PrintTableBlock table)
    {
        ArgumentNullException.ThrowIfNull(table.Columns);
        ArgumentNullException.ThrowIfNull(table.Rows);

        if (table.Columns.Count == 0)
        {
            throw new ArgumentException(
                "Print tables must contain at least one column.",
                nameof(table));
        }

        if (table.Columns.Any(column =>
                column is null ||
                string.IsNullOrWhiteSpace(column.Header) ||
                column.WidthWeight <= 0d))
        {
            throw new ArgumentException(
                "Print table columns require headers and positive width weights.",
                nameof(table));
        }

        foreach (var row in table.Rows)
        {
            if (row is null || row.Count != table.Columns.Count)
            {
                throw new InvalidOperationException(
                    "Print table rows must contain exactly one value for each column; content is never silently dropped.");
            }
        }
    }

    private static double ContentWidth(PrintPageProfile profile) =>
        profile.PageWidth -
        profile.Margin.Left -
        profile.Margin.Right;

    private static double ContentHeight(PrintPageProfile profile) =>
        profile.PageHeight -
        profile.Margin.Top -
        profile.Margin.Bottom -
        HeaderHeight -
        FooterHeight;

    private static double MinimumLineHeight(PrintParagraphRole role) =>
        role == PrintParagraphRole.SectionHeading ? 16d : 14d;

    private sealed class PageState(
        int pageNumber,
        FixedPage page,
        StackPanel body,
        double bodyWidth,
        double bodyHeight,
        double remainingHeight)
    {
        public int PageNumber { get; } = pageNumber;

        public FixedPage Page { get; } = page;

        public StackPanel Body { get; } = body;

        public double BodyWidth { get; } = bodyWidth;

        public double BodyHeight { get; } = bodyHeight;

        public double RemainingHeight { get; set; } = remainingHeight;
    }

    private sealed record TextSplit(
        string Head,
        string Tail);

    private sealed record TableRowSplit(
        string[] Head,
        string[] Tail);
}
