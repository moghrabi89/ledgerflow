using System.IO;
using System.Runtime.ExceptionServices;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Documents;
using LedgerFlow.Contracts;
using LedgerFlow.Desktop.Printing;
using LedgerFlow.Desktop.Services;
using LedgerFlow.Desktop.Views;

namespace LedgerFlow.Api.IntegrationTests;

public sealed class OutputDeliveryTests
{
    [Fact]
    public void PhysicalPrinterServiceReturnsStableStatusesWithoutThrowingPrinterFailures()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout("Voucher:10:RV-2026-000001");
                var document = FixedDocumentRenderer.Render(layout);

                var cancelledDialog = new FakePrintDialog { ShowResult = false };
                var cancelled = new PhysicalPrinterService(cancelledDialog)
                    .Print(document, layout);
                Assert.Equal(PrinterSubmissionStatus.Cancelled, cancelled.Status);
                Assert.Equal(0, cancelledDialog.PrintCalls);

                var successDialog = new FakePrintDialog { ShowResult = true };
                var submitted = new PhysicalPrinterService(successDialog)
                    .Print(document, layout);
                Assert.Equal(PrinterSubmissionStatus.Submitted, submitted.Status);
                Assert.Equal(1, successDialog.PrintCalls);
                Assert.Same(document.DocumentPaginator, successDialog.Paginator);
                Assert.Contains("Voucher10RV-2026-000001", submitted.JobName, StringComparison.Ordinal);

                var failureDialog = new FakePrintDialog
                {
                    ShowResult = true,
                    Failure = new IOException("Printer offline")
                };
                var failed = new PhysicalPrinterService(failureDialog)
                    .Print(document, layout);
                Assert.Equal(PrinterSubmissionStatus.Failed, failed.Status);
                Assert.Equal("PRINT_IO_FAILURE", failed.ErrorCode);
                Assert.Equal("Voucher:10:RV-2026-000001", layout.TraceIdentity);
            });
    }

    [Fact]
    public void PdfExporterWritesValidTraceablePdfFromTheExactFixedDocument()
    {
        RunOnSta(
            () =>
            {
                var rows = Enumerable.Range(1, 80)
                    .Select(index => (IReadOnlyList<string>)
                    [
                        index.ToString(System.Globalization.CultureInfo.InvariantCulture),
                        index == 80 ? "سطر عربي محفوظ داخل ملف PDF" : $"Account {index}",
                        $"{index}.000 JOD"
                    ])
                    .ToArray();
                var layout = CreateLayout(
                    "Voucher:10:RV-2026-000001",
                    [
                        new PrintTableBlock(
                            [
                                new PrintTableColumn("Line"),
                                new PrintTableColumn("Description", 2d),
                                new PrintTableColumn("Amount")
                            ],
                            rows)
                    ]);
                var host = new PrintPreviewHost();
                host.Load(layout);
                var expectedPages = host.Document?.Pages.Count ?? 0;
                Assert.True(expectedPages > 1);

                var directory = Path.Combine(
                    Path.GetTempPath(),
                    $"ledgerflow-pdf-{Guid.NewGuid():N}");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "receipt.pdf");

                try
                {
                    var result = host.ExportPdf(
                        new FixedDocumentPdfExporter(),
                        path);

                    Assert.Equal(expectedPages, result.PageCount);
                    Assert.Equal(layout.TraceIdentity, result.TraceIdentity);
                    Assert.Equal(Path.GetFullPath(path), result.FullPath);
                    Assert.Equal(64, result.ArtifactSha256.Length);
                    Assert.True(File.Exists(path));

                    var bytes = File.ReadAllBytes(path);
                    Assert.True(bytes.Length > 500);
                    Assert.StartsWith(
                        "%PDF-1.4",
                        Encoding.ASCII.GetString(bytes, 0, 8),
                        StringComparison.Ordinal);
                    var ascii = Encoding.ASCII.GetString(bytes);
                    Assert.Contains(
                        $"/Count {expectedPages}",
                        ascii,
                        StringComparison.Ordinal);
                    Assert.Contains("%%EOF", ascii, StringComparison.Ordinal);
                    Assert.Contains(
                        Utf16Hex(layout.TraceIdentity!),
                        ascii,
                        StringComparison.Ordinal);
                    AssertPdfCrossReferencesAreConsistent(bytes);
                }
                finally
                {
                    Directory.Delete(directory, recursive: true);
                }
            });
    }

    [Fact]
    public void AuditedPrintWorkflowRetriesAuditWithoutSubmittingASecondPrintJob()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout("Voucher:10:RV-2026-000001");
                var document = FixedDocumentRenderer.Render(layout);
                var dialog = new FakePrintDialog { ShowResult = true };
                var auditClient = new FakeOutputAuditClient
                {
                    FailuresRemaining = 1
                };
                var workflow = new OutputDeliveryWorkflow(
                    new PhysicalPrinterService(dialog),
                    new FixedDocumentPdfExporter(),
                    auditClient);

                var result = workflow.PrintAsync(
                        document,
                        layout,
                        TestContext.Current.CancellationToken)
                    .GetAwaiter()
                    .GetResult();

                Assert.Equal(PrinterSubmissionStatus.Submitted, result.Printer.Status);
                Assert.Equal(1, dialog.PrintCalls);
                Assert.True(result.Audit.Required);
                Assert.False(result.Audit.Confirmed);
                var pending = Assert.IsType<PendingOutputAudit>(result.Audit.Pending);
                Assert.Single(auditClient.DeliveryIds);
                Assert.Equal(pending.DeliveryId, auditClient.DeliveryIds[0]);

                var retry = workflow.RetryAuditAsync(
                        pending,
                        TestContext.Current.CancellationToken)
                    .GetAwaiter()
                    .GetResult();

                Assert.Equal(pending.DeliveryId, retry.DeliveryId);
                Assert.Equal(1, dialog.PrintCalls);
                Assert.Equal(2, auditClient.DeliveryIds.Count);
                Assert.All(
                    auditClient.DeliveryIds,
                    deliveryId => Assert.Equal(pending.DeliveryId, deliveryId));
            });
    }

    [Fact]
    public void CancelledPrintDoesNotCreateAnOutputAuditRequest()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout("Voucher:10:RV-2026-000001");
                var document = FixedDocumentRenderer.Render(layout);
                var dialog = new FakePrintDialog { ShowResult = false };
                var auditClient = new FakeOutputAuditClient();
                var workflow = new OutputDeliveryWorkflow(
                    new PhysicalPrinterService(dialog),
                    new FixedDocumentPdfExporter(),
                    auditClient);

                var result = workflow.PrintAsync(
                        document,
                        layout,
                        TestContext.Current.CancellationToken)
                    .GetAwaiter()
                    .GetResult();

                Assert.Equal(PrinterSubmissionStatus.Cancelled, result.Printer.Status);
                Assert.False(result.Audit.Required);
                Assert.Empty(auditClient.DeliveryIds);
                Assert.Equal(0, dialog.PrintCalls);
            });
    }

    [Fact]
    public void AuditedPdfWorkflowSendsTheActualArtifactSha256()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout("Voucher:10:RV-2026-000001");
                var document = FixedDocumentRenderer.Render(layout);
                var auditClient = new FakeOutputAuditClient();
                var workflow = new OutputDeliveryWorkflow(
                    new PhysicalPrinterService(
                        new FakePrintDialog { ShowResult = false }),
                    new FixedDocumentPdfExporter(),
                    auditClient);
                var directory = Path.Combine(
                    Path.GetTempPath(),
                    $"ledgerflow-audited-pdf-{Guid.NewGuid():N}");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "audited.pdf");

                try
                {
                    var result = workflow.ExportPdfAsync(
                            document,
                            layout,
                            path,
                            TestContext.Current.CancellationToken)
                        .GetAwaiter()
                        .GetResult();

                    Assert.True(result.Audit.Confirmed);
                    Assert.NotNull(result.Audit.Audit);
                    var request = Assert.Single(auditClient.Requests);
                    Assert.Equal("PdfExport", request.OutputKind);
                    Assert.Equal(result.Pdf.ArtifactSha256, request.ArtifactSha256);
                    Assert.Equal(64, result.Pdf.ArtifactSha256.Length);

                    using var stream = File.OpenRead(path);
                    var actualHash = Convert.ToHexString(SHA256.HashData(stream));
                    Assert.Equal(actualHash, result.Pdf.ArtifactSha256);
                }
                finally
                {
                    Directory.Delete(directory, recursive: true);
                }
            });
    }

    [Fact]
    public void PdfExporterFailurePreservesExistingDestinationAndRemovesTemporaryFile()
    {
        RunOnSta(
            () =>
            {
                var directory = Path.Combine(
                    Path.GetTempPath(),
                    $"ledgerflow-pdf-failure-{Guid.NewGuid():N}");
                Directory.CreateDirectory(directory);
                var path = Path.Combine(directory, "existing.pdf");
                File.WriteAllText(path, "ORIGINAL", Encoding.UTF8);

                try
                {
                    var document = new FixedDocument();
                    var page = new System.Windows.Documents.FixedPage
                    {
                        Width = 0d,
                        Height = 100d
                    };
                    document.Pages.Add(new PageContent { Child = page });

                    var exporter = new FixedDocumentPdfExporter();
                    Assert.Throws<InvalidOperationException>(
                        () => exporter.Export(
                            document,
                            CreateLayout("Voucher:10:RV-2026-000001"),
                            path,
                            cancellationToken: TestContext.Current.CancellationToken));

                    Assert.Equal(
                        "ORIGINAL",
                        File.ReadAllText(path, Encoding.UTF8));
                    Assert.Empty(
                        Directory.GetFiles(
                            directory,
                            $".{Path.GetFileName(path)}.*.tmp"));
                }
                finally
                {
                    Directory.Delete(directory, recursive: true);
                }
            });
    }

    [Fact]
    public void PdfExporterRejectsNonPdfExtension()
    {
        RunOnSta(
            () =>
            {
                var layout = CreateLayout("Report:TrialBalance:2026-12-07");
                var document = FixedDocumentRenderer.Render(layout);

                Assert.Throws<ArgumentException>(
                    () => new FixedDocumentPdfExporter().Export(
                        document,
                        layout,
                        Path.Combine(Path.GetTempPath(), "output.txt"),
                        cancellationToken: TestContext.Current.CancellationToken));
            });
    }

    private static PrintLayoutDocument CreateLayout(
        string traceIdentity,
        IReadOnlyList<PrintLayoutBlock>? blocks = null) =>
        new(
            "LedgerFlow Test Company",
            "شركة ليدجرفلو التجريبية",
            "Receipt Voucher",
            "RV-2026-000001",
            new DateTime(2026, 12, 7, 9, 30, 0, DateTimeKind.Utc),
            "Validation User",
            "0.1.0",
            false,
            PrintPageProfiles.A4Portrait,
            blocks ??
            [
                new PrintParagraphBlock("Printer/PDF workflow validation")
            ],
            traceIdentity,
            new PrintAuditIdentity("Voucher", 10, "RV-2026-000001"));

    private static void AssertPdfCrossReferencesAreConsistent(byte[] bytes)
    {
        var text = Encoding.ASCII.GetString(bytes);
        var startMarker = "\nstartxref\n";
        var markerIndex = text.LastIndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(markerIndex > 0);

        var offsetStart = markerIndex + startMarker.Length;
        var offsetEnd = text.IndexOf('\n', offsetStart);
        Assert.True(offsetEnd > offsetStart);
        var xrefOffset = long.Parse(
            text[offsetStart..offsetEnd],
            System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(xrefOffset, 1, bytes.LongLength - 1);

        var xrefText = Encoding.ASCII.GetString(
            bytes,
            checked((int)xrefOffset),
            Math.Min(512, bytes.Length - checked((int)xrefOffset)));
        Assert.StartsWith("xref\n0 ", xrefText, StringComparison.Ordinal);

        var headerEnd = xrefText.IndexOf('\n', "xref\n".Length);
        var countLine = xrefText["xref\n".Length..headerEnd];
        var objectCount = int.Parse(
            countLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)[1],
            System.Globalization.CultureInfo.InvariantCulture);

        var lines = xrefText[(headerEnd + 1)..]
            .Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length >= objectCount);

        for (var index = 1; index < objectCount; index++)
        {
            var entry = lines[index];
            var objectOffset = int.Parse(
                entry[..10],
                System.Globalization.CultureInfo.InvariantCulture);
            var expected = $"{index} 0 obj";
            Assert.Equal(
                expected,
                Encoding.ASCII.GetString(
                    bytes,
                    objectOffset,
                    expected.Length));
        }
    }

    private static string Utf16Hex(string value)
    {
        var payload = Encoding.BigEndianUnicode.GetBytes(value);
        var bytes = new byte[payload.Length + 2];
        bytes[0] = 0xFE;
        bytes[1] = 0xFF;
        Buffer.BlockCopy(payload, 0, bytes, 2, payload.Length);
        return Convert.ToHexString(bytes);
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

    private sealed class FakeOutputAuditClient : IOutputDeliveryAuditApiClient
    {
        public int FailuresRemaining { get; set; }

        public List<Guid> DeliveryIds { get; } = [];

        public List<OutputDeliveryAuditRequest> Requests { get; } = [];

        public void SetAccessToken(string accessToken)
        {
        }

        public Task<OutputDeliveryAuditResponse> RecordAsync(
            PrintAuditIdentity target,
            Guid deliveryId,
            OutputDeliveryAuditRequest request,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DeliveryIds.Add(deliveryId);
            Requests.Add(request);

            if (FailuresRemaining > 0)
            {
                FailuresRemaining--;
                throw new HttpRequestException("Synthetic audit transport failure.");
            }

            return Task.FromResult(
                new OutputDeliveryAuditResponse(
                    DeliveryIds.Count,
                    request.OutputKind == "Print"
                        ? "DOCUMENT_PRINT_SUBMITTED"
                        : "DOCUMENT_PDF_EXPORTED",
                    false,
                    deliveryId,
                    target.EntityType,
                    target.EntityId,
                    target.DocumentNo,
                    new DateTime(2026, 12, 7, 10, 0, 0, DateTimeKind.Utc),
                    request.TraceIdentity));
        }
    }

    private sealed class FakePrintDialog : IPrintDialogAdapter
    {
        public bool? ShowResult { get; init; }

        public Exception? Failure { get; init; }

        public int PrintCalls { get; private set; }

        public DocumentPaginator? Paginator { get; private set; }

        public bool? ShowDialog() => ShowResult;

        public void PrintDocument(
            DocumentPaginator paginator,
            string description)
        {
            PrintCalls++;
            Paginator = paginator;
            if (Failure is not null)
            {
                throw Failure;
            }
        }
    }
}
