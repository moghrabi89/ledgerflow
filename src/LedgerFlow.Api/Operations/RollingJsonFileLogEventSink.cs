using System.Buffers;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Serilog.Core;
using Serilog.Events;

namespace LedgerFlow.Api.Operations;

public sealed class RollingJsonFileLogEventSink : ILogEventSink, IDisposable
{
    private readonly string _directoryPath;
    private readonly Lock _gate = new();
    private DateOnly _currentDate;
    private StreamWriter? _writer;
    private bool _disposed;

    public RollingJsonFileLogEventSink(string directoryPath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directoryPath);
        _directoryPath = Path.GetFullPath(directoryPath);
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

        var fileName = $"ledgerflow-{eventDate.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.jsonl";
        var filePath = Path.Combine(_directoryPath, fileName);
        var stream = new FileStream(
            filePath,
            FileMode.Append,
            FileAccess.Write,
            FileShare.ReadWrite);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        _currentDate = eventDate;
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
            writer.WriteString("message", logEvent.RenderMessage(CultureInfo.InvariantCulture));

            if (logEvent.Properties.TryGetValue("CorrelationId", out var correlationIdProperty))
            {
                writer.WriteString("correlationId", FormatScalarOrText(correlationIdProperty));
            }
            else
            {
                writer.WriteNull("correlationId");
            }

            if (logEvent.Exception is not null)
            {
                writer.WriteString("exception", logEvent.Exception.ToString());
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

                writer.WriteString(key, FormatScalarOrText(value));
            }

            writer.WriteEndObject();
            writer.WriteEndObject();
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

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
