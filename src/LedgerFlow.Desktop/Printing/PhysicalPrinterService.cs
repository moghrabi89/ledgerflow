using System.ComponentModel;
using System.IO;
using System.Printing;
using System.Windows.Controls;
using System.Windows.Documents;

namespace LedgerFlow.Desktop.Printing;

public enum PrinterSubmissionStatus
{
    Submitted = 0,
    Cancelled = 1,
    Failed = 2
}

public sealed record PrinterSubmissionResult(
    PrinterSubmissionStatus Status,
    string JobName,
    string? ErrorCode);

public interface IPrintDialogAdapter
{
    bool? ShowDialog();

    void PrintDocument(
        DocumentPaginator paginator,
        string description);
}

public sealed class WpfPrintDialogAdapter : IPrintDialogAdapter
{
    private readonly PrintDialog _dialog = new();

    public bool? ShowDialog() => _dialog.ShowDialog();

    public void PrintDocument(
        DocumentPaginator paginator,
        string description)
    {
        ArgumentNullException.ThrowIfNull(paginator);
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        _dialog.PrintDocument(paginator, description);
    }
}

public sealed class PhysicalPrinterService(IPrintDialogAdapter dialog)
{
    public PrinterSubmissionResult Print(
        FixedDocument document,
        PrintLayoutDocument layout)
    {
        ArgumentNullException.ThrowIfNull(document);
        ArgumentNullException.ThrowIfNull(layout);

        var jobName = BuildJobName(layout);

        try
        {
            if (dialog.ShowDialog() != true)
            {
                return new PrinterSubmissionResult(
                    PrinterSubmissionStatus.Cancelled,
                    jobName,
                    null);
            }

            dialog.PrintDocument(document.DocumentPaginator, jobName);
            return new PrinterSubmissionResult(
                PrinterSubmissionStatus.Submitted,
                jobName,
                null);
        }
        catch (PrintSystemException)
        {
            return Failed(jobName, "PRINT_SYSTEM_FAILURE");
        }
        catch (Win32Exception)
        {
            return Failed(jobName, "PRINT_WIN32_FAILURE");
        }
        catch (IOException)
        {
            return Failed(jobName, "PRINT_IO_FAILURE");
        }
        catch (InvalidOperationException)
        {
            return Failed(jobName, "PRINT_INVALID_OPERATION");
        }
    }

    internal static string BuildJobName(PrintLayoutDocument layout)
    {
        ArgumentNullException.ThrowIfNull(layout);

        var identity = string.IsNullOrWhiteSpace(layout.TraceIdentity)
            ? string.IsNullOrWhiteSpace(layout.Subtitle)
                ? layout.Title
                : $"{layout.Title} {layout.Subtitle}"
            : layout.TraceIdentity;

        var sanitized = new string(
            identity
                .Where(character =>
                    !char.IsControl(character) &&
                    character is not '\\' and not '/' and not ':' and not '*' and not '?' and not '"' and not '<' and not '>' and not '|')
                .ToArray())
            .Trim();

        if (sanitized.Length == 0)
        {
            sanitized = "LedgerFlow Output";
        }

        const int maximumJobNameLength = 120;
        if (sanitized.Length > maximumJobNameLength)
        {
            sanitized = sanitized[..maximumJobNameLength];
        }

        return $"LedgerFlow — {sanitized}";
    }

    private static PrinterSubmissionResult Failed(
        string jobName,
        string errorCode) =>
        new(
            PrinterSubmissionStatus.Failed,
            jobName,
            errorCode);
}
