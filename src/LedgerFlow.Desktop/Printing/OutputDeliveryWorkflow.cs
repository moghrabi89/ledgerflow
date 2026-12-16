using System.Net.Http;
using System.Windows.Documents;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Services;

namespace LedgerFlow.Desktop.Printing;

public sealed record PendingOutputAudit(
    Guid DeliveryId,
    PrintAuditIdentity Target,
    OutputDeliveryAuditRequest Request);

public sealed record OutputAuditConfirmation(
    OutputDeliveryAuditResponse? Audit,
    PendingOutputAudit? Pending)
{
    public bool Confirmed => Audit is not null;

    public bool Required => Audit is not null || Pending is not null;

    public static OutputAuditConfirmation NotRequired { get; } =
        new(null, null);
}

public sealed record AuditedPrinterSubmissionResult(
    PrinterSubmissionResult Printer,
    OutputAuditConfirmation Audit);

public sealed record AuditedPdfExportResult(
    PdfExportResult Pdf,
    OutputAuditConfirmation Audit);

public sealed class OutputDeliveryWorkflow(
    PhysicalPrinterService printer,
    IFixedDocumentPdfExporter pdfExporter,
    IOutputDeliveryAuditApiClient auditClient)
{
    public async Task<AuditedPrinterSubmissionResult> PrintAsync(
        FixedDocument document,
        PrintLayoutDocument layout,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);

        ValidateAuditableLayout(layout);
        var deliveryId = Guid.NewGuid();
        var printerResult = printer.Print(document, layout);
        if (printerResult.Status != PrinterSubmissionStatus.Submitted ||
            layout.AuditIdentity is null)
        {
            return new AuditedPrinterSubmissionResult(
                printerResult,
                OutputAuditConfirmation.NotRequired);
        }

        var pending = new PendingOutputAudit(
            deliveryId,
            layout.AuditIdentity,
            new OutputDeliveryAuditRequest(
                "Print",
                layout.TraceIdentity!,
                layout.ApplicationVersion,
                null,
                Environment.MachineName));

        return new AuditedPrinterSubmissionResult(
            printerResult,
            await ConfirmAsync(pending, cancellationToken));
    }

    public async Task<AuditedPdfExportResult> ExportPdfAsync(
        FixedDocument document,
        PrintLayoutDocument layout,
        string outputPath,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);

        ValidateAuditableLayout(layout);
        if (document.Pages.Count == 0)
        {
            throw new ArgumentException(
                "PDF export requires at least one FixedDocument page.",
                nameof(document));
        }

        var deliveryId = Guid.NewGuid();
        var pdf = await StaThreadRunner.RunAsync(
            () =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                var exportDocument = FixedDocumentRenderer.Render(layout);
                return pdfExporter.Export(
                    exportDocument,
                    layout,
                    outputPath,
                    cancellationToken: cancellationToken);
            },
            cancellationToken);
        if (layout.AuditIdentity is null)
        {
            return new AuditedPdfExportResult(
                pdf,
                OutputAuditConfirmation.NotRequired);
        }

        var pending = new PendingOutputAudit(
            deliveryId,
            layout.AuditIdentity,
            new OutputDeliveryAuditRequest(
                "PdfExport",
                layout.TraceIdentity!,
                layout.ApplicationVersion,
                pdf.ArtifactSha256,
                Environment.MachineName));

        return new AuditedPdfExportResult(
            pdf,
            await ConfirmAsync(pending, cancellationToken));
    }

    public Task<OutputDeliveryAuditResponse> RetryAuditAsync(
        PendingOutputAudit pending,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        return auditClient.RecordAsync(
            pending.Target,
            pending.DeliveryId,
            pending.Request,
            cancellationToken);
    }

    private async Task<OutputAuditConfirmation> ConfirmAsync(
        PendingOutputAudit pending,
        CancellationToken cancellationToken)
    {
        try
        {
            var audit = await RetryAuditAsync(pending, cancellationToken);
            return new OutputAuditConfirmation(audit, null);
        }
        catch (HttpRequestException)
        {
            return new OutputAuditConfirmation(null, pending);
        }
        catch (OutputDeliveryAuditApiException)
        {
            return new OutputAuditConfirmation(null, pending);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new OutputAuditConfirmation(null, pending);
        }
    }

    private static void ValidateAuditableLayout(PrintLayoutDocument layout)
    {
        if (layout.AuditIdentity is null)
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(layout.TraceIdentity))
        {
            throw new InvalidOperationException(
                "Auditable accounting output requires a TraceIdentity.");
        }

        if (layout.AuditIdentity.EntityId <= 0 ||
            string.IsNullOrWhiteSpace(layout.AuditIdentity.EntityType) ||
            string.IsNullOrWhiteSpace(layout.AuditIdentity.DocumentNo))
        {
            throw new InvalidOperationException(
                "Auditable accounting output has an invalid stored document identity.");
        }
    }
}
