using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using LedgerFlow.Desktop.Printing;

namespace LedgerFlow.Desktop.Views;

public partial class PrintPreviewHost : UserControl
{
    private PrintLayoutDocument? _layout;
    public static readonly DependencyProperty DocumentProperty =
        DependencyProperty.Register(
            nameof(Document),
            typeof(FixedDocument),
            typeof(PrintPreviewHost),
            new PropertyMetadata(null, OnDocumentChanged));

    public PrintPreviewHost()
    {
        InitializeComponent();
        CommandBindings.Add(
            new CommandBinding(
                ApplicationCommands.Print,
                BlockDirectPrint_Executed,
                BlockDirectPrint_CanExecute));
    }

    public FixedDocument? Document
    {
        get => (FixedDocument?)GetValue(DocumentProperty);
        set => SetValue(DocumentProperty, value);
    }

    public FixedDocument? DisplayedDocument =>
        PreviewViewer.Document as FixedDocument;

    public void Load(PrintLayoutDocument layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        _layout = layout;
        Document = FixedDocumentRenderer.Render(layout);
    }

    public PrinterSubmissionResult Print(PhysicalPrinterService printer)
    {
        ArgumentNullException.ThrowIfNull(printer);
        var document = Document
            ?? throw new InvalidOperationException("Load a print layout before printing.");
        var layout = _layout
            ?? throw new InvalidOperationException("Load a print layout before printing.");

        return printer.Print(document, layout);
    }

    public PdfExportResult ExportPdf(
        IFixedDocumentPdfExporter exporter,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        var document = Document
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");
        var layout = _layout
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");

        return exporter.Export(
            document,
            layout,
            outputPath,
            cancellationToken: cancellationToken);
    }

    public Task<PdfExportResult> ExportPdfAsync(
        IFixedDocumentPdfExporter exporter,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(exporter);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        var document = Document
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");
        var layout = _layout
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");
        if (document.Pages.Count == 0)
        {
            throw new InvalidOperationException(
                "PDF export requires at least one FixedDocument page.");
        }

        return StaThreadRunner.RunAsync(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var exportDocument = FixedDocumentRenderer.Render(layout);
                return exporter.Export(
                    exportDocument,
                    layout,
                    outputPath,
                    cancellationToken: cancellationToken);
            },
            cancellationToken);
    }

    public Task<AuditedPrinterSubmissionResult> PrintAndAuditAsync(
        OutputDeliveryWorkflow workflow,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var document = Document
            ?? throw new InvalidOperationException("Load a print layout before printing.");
        var layout = _layout
            ?? throw new InvalidOperationException("Load a print layout before printing.");

        return workflow.PrintAsync(document, layout, cancellationToken);
    }

    public Task<AuditedPdfExportResult> ExportPdfAndAuditAsync(
        OutputDeliveryWorkflow workflow,
        string outputPath,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workflow);
        var document = Document
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");
        var layout = _layout
            ?? throw new InvalidOperationException("Load a print layout before PDF export.");

        return workflow.ExportPdfAsync(
            document,
            layout,
            outputPath,
            cancellationToken);
    }

    private static void BlockDirectPrint_CanExecute(
        object sender,
        CanExecuteRoutedEventArgs args)
    {
        args.CanExecute = false;
        args.Handled = true;
    }

    private static void BlockDirectPrint_Executed(
        object sender,
        ExecutedRoutedEventArgs args) =>
        args.Handled = true;

    private static void OnDocumentChanged(
        DependencyObject dependencyObject,
        DependencyPropertyChangedEventArgs args)
    {
        var host = (PrintPreviewHost)dependencyObject;
        host.PreviewViewer.Document = args.NewValue as FixedDocument;
    }
}
