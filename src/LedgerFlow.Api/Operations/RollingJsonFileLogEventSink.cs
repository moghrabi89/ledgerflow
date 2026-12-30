using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using LedgerFlow.Domain.Compliance;
using LedgerFlow.Domain.Operations;
using Serilog.Core;
using Serilog.Events;

namespace LedgerFlow.Api.Operations;

public sealed class RollingJsonFileLogEventSink : ILogEventSink, IDisposable
{
    public const int DefaultRetentionDays = 30;
    private const string FilePrefix = "ledgerflow-";
    private const string FileExtension = ".jsonl";

    private readonly string _directoryPath;
    private readonly int _retentionDays;
    private readonly Lock _gate = new();
    private DateOnly _currentDate;
    private StreamWriter? _writer;
    private bool _disposed;

    public RollingJsonFileLogEventSink(string directoryPath, int retentionDays = DefaultRetentionDays)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        ArgumentOutOfRangeException.ThrowIfLessThan(retentionDays, 1);
        _directoryPath = Path.GetFullPath(directoryPath);
        _retentionDays = retentionDays;
        Directory.CreateDirectory(_directoryPath);
    }

    public void Emit(LogEvent logEvent)
    {
        ArgumentNullException.ThrowIfNull(logEvent);

        var line = SerializeEvent(logEvent);
        var eventDate = DateOnly.FromDateTime(logEvent.Timestamp.UtcDateTime);

        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            EnsureWriter(eventDate);
            _writer!.WriteLine(line);
            _writer.Flush();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void EnsureWriter(DateOnly eventDate)
    {
        if (_writer is not null && _currentDate == eventDate)
        {
            return;
        }

        _writer?.Dispose();
        Directory.CreateDirectory(_directoryPath);
        PruneExpiredLogFiles(eventDate);

        var fileName = $"{FilePrefix}{eventDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}{FileExtension}";
        var filePath = Path.Combine(_directoryPath, fileName);
        var stream = new FileStream(
            filePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _currentDate = eventDate;
    }

    private void PruneExpiredLogFiles(DateOnly referenceDate)
    {
        var cutoffDate = referenceDate.AddDays(-_retentionDays);

        try
        {
            foreach (var filePath in Directory.EnumerateFiles(_directoryPath, $"{FilePrefix}*{FileExtension}"))
            {
                var fileName = Path.GetFileName(filePath);
                if (!TryParseLogFileDate(fileName, out var fileDate) || fileDate >= cutoffDate)
                {
                    continue;
                }

                try
                {
                    File.Delete(filePath);
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }

    private static bool TryParseLogFileDate(string fileName, out DateOnly fileDate)
    {
        fileDate = default;
        if (!fileName.StartsWith(FilePrefix, StringComparison.OrdinalIgnoreCase) ||
            !fileName.EndsWith(FileExtension, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var dateSegmentLength = fileName.Length - FilePrefix.Length - FileExtension.Length;
        if (dateSegmentLength != 8)
        {
            return false;
        }

        var dateSegment = fileName.AsSpan(FilePrefix.Length, dateSegmentLength);
        return DateOnly.TryParseExact(
            dateSegment,
            "yyyyMMdd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out fileDate);
    }

    private static string SerializeEvent(LogEvent logEvent)
    {
        var buffer = new ArrayBufferWriter<byte>(512);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            writer.WriteStartObject();
            writer.WriteString(
                "timestamp",
                logEvent.Timestamp.UtcDateTime.ToString("O", CultureInfo.InvariantCulture));
            writer.WriteString("level", logEvent.Level.ToString());
            writer.WriteString("message", SanitizeText(logEvent.RenderMessage(CultureInfo.InvariantCulture)));

            if (logEvent.Properties.TryGetValue("CorrelationId", out var correlationIdProperty))
            {
                writer.WriteString("correlationId", SanitizeText(FormatScalarOrText(correlationIdProperty)));
            }
            else
            {
                writer.WriteNull("correlationId");
            }

            if (logEvent.Exception is not null)
            {
                writer.WriteString("exception", SanitizeText(logEvent.Exception.ToString()));
            }
            else
            {
                writer.WriteNull("exception");
            }

            writer.WriteStartObject("properties");
            foreach (var (key, value) in logEvent.Properties)
            {
                if (string.Equals(key, "CorrelationId", StringComparison.Ordinal))
                {
                    continue;
                }

                var propertyValue = ComplianceRules.IsSensitiveKey(key)
                    ? ComplianceRules.RedactedPlaceholder
                    : SanitizeText(FormatScalarOrText(value));
                writer.WriteString(key, propertyValue);
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static string SanitizeText(string text) =>
        string.IsNullOrWhiteSpace(text)
            ? string.Empty
            : OperationsRules.SanitizeDiagnosticsText(text) ?? string.Empty;

    private static string FormatScalarOrText(LogEventPropertyValue value)
    {
        if (value is ScalarValue scalar)
        {
            return scalar.Value switch
            {
                null => string.Empty,
                string text => text,
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => scalar.Value.ToString() ?? string.Empty
            };
        }

        return value.ToString(null, CultureInfo.InvariantCulture);
    }
}
