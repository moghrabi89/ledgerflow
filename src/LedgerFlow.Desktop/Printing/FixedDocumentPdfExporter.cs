using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace LedgerFlow.Desktop.Printing;

public sealed record PdfExportResult(
    string FullPath,
    int PageCount,
    string TraceIdentity,
    string ArtifactSha256);

public interface IFixedDocumentPdfExporter
{
    PdfExportResult Export(
        FixedDocument document,
        PrintLayoutDocument layout,
        string outputPath,
        double dpi = 144d,
        CancellationToken cancellationToken = default);
}

public sealed class FixedDocumentPdfExporter : IFixedDocumentPdfExporter
{
    private const double DipsPerInch = 96d;
    private const double PointsPerInch = 72d;
    private const double DefaultDpi = 144d;

    public PdfExportResult Export(
        FixedDocument document,
        PrintLayoutDocument layout,
        string outputPath,
        double dpi = DefaultDpi,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(outputPath);
        cancellationToken.ThrowIfCancellationRequested();

        if (!string.Equals(
                Path.GetExtension(outputPath),
                ".pdf",
                StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException(
                "PDF export requires a .pdf file extension.",
                nameof(outputPath));
        }

        if (dpi is < 72d or > 300d)
        {
            throw new ArgumentOutOfRangeException(
                nameof(dpi),
                dpi,
                "PDF rasterization DPI must be between 72 and 300.");
        }

        if (document.Pages.Count == 0)
        {
            throw new ArgumentException(
                "PDF export requires at least one FixedDocument page.",
                nameof(document));
        }

        var fullPath = Path.GetFullPath(outputPath);
        var directory = Path.GetDirectoryName(fullPath);
        if (string.IsNullOrWhiteSpace(directory) || !Directory.Exists(directory))
        {
            throw new DirectoryNotFoundException(
                "The PDF export directory does not exist.");
        }

        var traceIdentity = ResolveTraceIdentity(layout);
        var temporaryPath = Path.Combine(
            directory,
            $".{Path.GetFileName(fullPath)}.{Guid.NewGuid():N}.tmp");

        try
        {
            using (var stream = new FileStream(
                       temporaryPath,
                       FileMode.CreateNew,
                       FileAccess.Write,
                       FileShare.None))
            {
                PdfRasterWriter.Write(
                    stream,
                    document,
                    layout,
                    traceIdentity,
                    dpi,
                    cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }

            cancellationToken.ThrowIfCancellationRequested();
            string artifactSha256;
            using (var hashStream = File.OpenRead(temporaryPath))
            {
                artifactSha256 = Convert.ToHexString(SHA256.HashData(hashStream));
            }

            File.Move(temporaryPath, fullPath, overwrite: true);
            return new PdfExportResult(
                fullPath,
                document.Pages.Count,
                traceIdentity,
                artifactSha256);
        }
        catch
        {
            TryDelete(temporaryPath);
            throw;
        }
    }

    internal static string ResolveTraceIdentity(PrintLayoutDocument layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        if (!string.IsNullOrWhiteSpace(layout.TraceIdentity))
        {
            return layout.TraceIdentity;
        }

        var subtitle = string.IsNullOrWhiteSpace(layout.Subtitle)
            ? "NoSubtitle"
            : layout.Subtitle;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"{layout.Title}:{subtitle}:{layout.GeneratedAtUtc.ToUniversalTime():O}");
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static class PdfRasterWriter
    {
        public static void Write(
            Stream stream,
            FixedDocument document,
            PrintLayoutDocument layout,
            string traceIdentity,
            double dpi,
            CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(stream);
            ArgumentNullException.ThrowIfNull(document);
            ArgumentNullException.ThrowIfNull(layout);
            ArgumentException.ThrowIfNullOrWhiteSpace(traceIdentity);
            cancellationToken.ThrowIfCancellationRequested();

            var pageCount = document.Pages.Count;
            var infoObject = 3 + (pageCount * 3);
            var objectCount = infoObject;
            var offsets = new long[objectCount + 1];

            WriteAscii(stream, "%PDF-1.4\n%");
            stream.Write([0xE2, 0xE3, 0xCF, 0xD3]);
            WriteAscii(stream, "\n");

            WriteObject(
                stream,
                offsets,
                1,
                "<< /Type /Catalog /Pages 2 0 R >>");

            var kids = string.Join(
                " ",
                Enumerable.Range(0, pageCount)
                    .Select(index => $"{3 + (index * 3)} 0 R"));
            WriteObject(
                stream,
                offsets,
                2,
                $"<< /Type /Pages /Count {pageCount.ToString(CultureInfo.InvariantCulture)} /Kids [{kids}] >>");

            for (var index = 0; index < pageCount; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();

                var pageObject = 3 + (index * 3);
                var imageObject = pageObject + 1;
                var contentObject = pageObject + 2;

                var fixedPage = document.Pages[index].Child
                    ?? throw new InvalidOperationException(
                        $"FixedDocument page {index + 1} has no FixedPage visual.");
                var raster = RenderPage(fixedPage, dpi, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();
                var imageName = $"Im{index + 1}";

                var mediaBox = string.Create(
                    CultureInfo.InvariantCulture,
                    $"0 0 {raster.WidthPoints:0.###} {raster.HeightPoints:0.###}");
                WriteObject(
                    stream,
                    offsets,
                    pageObject,
                    $"<< /Type /Page /Parent 2 0 R /MediaBox [{mediaBox}] /Resources << /XObject << /{imageName} {imageObject} 0 R >> >> /Contents {contentObject} 0 R >>");

                offsets[imageObject] = stream.Position;
                WriteAscii(
                    stream,
                    $"{imageObject} 0 obj\n<< /Type /XObject /Subtype /Image /Width {raster.PixelWidth.ToString(CultureInfo.InvariantCulture)} /Height {raster.PixelHeight.ToString(CultureInfo.InvariantCulture)} /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {raster.CompressedRgb.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
                stream.Write(raster.CompressedRgb);
                WriteAscii(stream, "\nendstream\nendobj\n");

                var content = string.Create(
                    CultureInfo.InvariantCulture,
                    $"q\n{raster.WidthPoints:0.###} 0 0 {raster.HeightPoints:0.###} 0 0 cm\n/{imageName} Do\nQ\n");
                var contentBytes = Encoding.ASCII.GetBytes(content);
                offsets[contentObject] = stream.Position;
                WriteAscii(
                    stream,
                    $"{contentObject} 0 obj\n<< /Length {contentBytes.Length.ToString(CultureInfo.InvariantCulture)} >>\nstream\n");
                stream.Write(contentBytes);
                WriteAscii(stream, "endstream\nendobj\n");
            }

            var creationDate = layout.GeneratedAtUtc
                .ToUniversalTime()
                .ToString("'D:'yyyyMMddHHmmss'Z'", CultureInfo.InvariantCulture);
            var subject = string.IsNullOrWhiteSpace(layout.Subtitle)
                ? layout.Title
                : layout.Subtitle;

            WriteObject(
                stream,
                offsets,
                infoObject,
                $"<< /Title {PdfString(layout.Title)} /Subject {PdfString(subject)} /Author {PdfString(layout.CompanyNameEn)} /Creator {PdfString($"LedgerFlow {layout.ApplicationVersion}")} /Producer {PdfString("LedgerFlow WPF Raster PDF Exporter")} /Keywords {PdfString(traceIdentity)} /LedgerFlowTrace {PdfString(traceIdentity)} /CreationDate ({creationDate}) >>");

            var xrefOffset = stream.Position;
            WriteAscii(
                stream,
                $"xref\n0 {(objectCount + 1).ToString(CultureInfo.InvariantCulture)}\n");
            WriteAscii(stream, "0000000000 65535 f \n");

            for (var objectNumber = 1; objectNumber <= objectCount; objectNumber++)
            {
                WriteAscii(
                    stream,
                    $"{offsets[objectNumber].ToString("D10", CultureInfo.InvariantCulture)} 00000 n \n");
            }

            WriteAscii(
                stream,
                $"trailer\n<< /Size {(objectCount + 1).ToString(CultureInfo.InvariantCulture)} /Root 1 0 R /Info {infoObject} 0 R >>\nstartxref\n{xrefOffset.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
        }

        private static RasterPage RenderPage(
            FixedPage page,
            double dpi,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var width = page.Width;
            var height = page.Height;
            if (!double.IsFinite(width) ||
                !double.IsFinite(height) ||
                width <= 0d ||
                height <= 0d)
            {
                throw new InvalidOperationException(
                    "FixedDocument page dimensions must be finite and positive.");
            }

            page.Measure(new Size(width, height));
            page.Arrange(new Rect(0d, 0d, width, height));
            page.UpdateLayout();
            cancellationToken.ThrowIfCancellationRequested();

            var pixelWidth = checked((int)Math.Ceiling(width * dpi / DipsPerInch));
            var pixelHeight = checked((int)Math.Ceiling(height * dpi / DipsPerInch));
            var bitmap = new RenderTargetBitmap(
                pixelWidth,
                pixelHeight,
                dpi,
                dpi,
                PixelFormats.Pbgra32);
            bitmap.Render(page);

            var stride = checked(pixelWidth * 4);
            var pixels = new byte[checked(stride * pixelHeight)];
            bitmap.CopyPixels(pixels, stride, 0);
            cancellationToken.ThrowIfCancellationRequested();

            var rgb = new byte[checked(pixelWidth * pixelHeight * 3)];
            var target = 0;
            for (var source = 0; source < pixels.Length; source += 4)
            {
                rgb[target++] = pixels[source + 2];
                rgb[target++] = pixels[source + 1];
                rgb[target++] = pixels[source];
            }

            return new RasterPage(
                pixelWidth,
                pixelHeight,
                width * PointsPerInch / DipsPerInch,
                height * PointsPerInch / DipsPerInch,
                Compress(rgb));
        }

        private static byte[] Compress(byte[] rgb)
        {
            using var buffer = new MemoryStream();
            using (var compressor = new ZLibStream(
                       buffer,
                       CompressionLevel.Optimal,
                       leaveOpen: true))
            {
                compressor.Write(rgb);
            }

            return buffer.ToArray();
        }

        private static void WriteObject(
            Stream stream,
            long[] offsets,
            int objectNumber,
            string body)
        {
            offsets[objectNumber] = stream.Position;
            WriteAscii(
                stream,
                $"{objectNumber.ToString(CultureInfo.InvariantCulture)} 0 obj\n{body}\nendobj\n");
        }

        private static string PdfString(string value)
        {
            var textBytes = Encoding.BigEndianUnicode.GetBytes(value);
            var bytes = new byte[textBytes.Length + 2];
            bytes[0] = 0xFE;
            bytes[1] = 0xFF;
            Buffer.BlockCopy(textBytes, 0, bytes, 2, textBytes.Length);
            return $"<{Convert.ToHexString(bytes)}>";
        }

        private static void WriteAscii(
            Stream stream,
            string value)
        {
            var bytes = Encoding.ASCII.GetBytes(value);
            stream.Write(bytes);
        }

        private sealed record RasterPage(
            int PixelWidth,
            int PixelHeight,
            double WidthPoints,
            double HeightPoints,
            byte[] CompressedRgb);
    }
}
