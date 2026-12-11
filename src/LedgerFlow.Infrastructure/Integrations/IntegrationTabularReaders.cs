using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using LedgerFlow.Application.Integrations;

namespace LedgerFlow.Infrastructure.Integrations;

public sealed class CsvIntegrationTabularReader : IIntegrationTabularReader
{
    private static readonly UTF8Encoding StrictUtf8 = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: true);

    public bool CanRead(IntegrationTabularReadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var extension = Path.GetExtension(request.FileName);
        return string.Equals(
                extension,
                ".csv",
                StringComparison.OrdinalIgnoreCase) ||
            IsContentType(request.ContentType, "text/csv") ||
            IsContentType(request.ContentType, "application/csv");
    }

    public IntegrationTabularReadResult Read(
        ReadOnlyMemory<byte> content,
        IntegrationTabularReadRequest request,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(limits);

        if (content.Length == 0)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.EmptyDocument);
        }

        if (content.Length > limits.MaxDocumentBytes)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.DocumentTooLarge);
        }

        string text;
        try
        {
            text = StrictUtf8.GetString(content.Span);
        }
        catch (DecoderFallbackException)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.InvalidEncoding);
        }

        if (text.Length > 0 && text[0] == '\uFEFF')
        {
            text = text[1..];
        }

        var parsed = Parse(
            text,
            limits,
            cancellationToken);
        if (parsed.FailureCode is not null)
        {
            return IntegrationTabularReadResult.Failure(
                parsed.FailureCode);
        }

        var rows = parsed.Rows
            ?? throw new InvalidOperationException(
                "Successful CSV parse did not include rows.");

        if (rows.Count == 0)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.EmptyDocument);
        }

        var header = rows[0].Values;
        if (header.Count == 0)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.HeaderMissing);
        }

        return IntegrationTabularReadResult.Success(
            new IntegrationTabularDocument(
                header,
                rows.Skip(1).ToArray()));
    }

    private static CsvParseResult Parse(
        string text,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken)
    {
        var rows = new List<IntegrationTabularRow>();
        var currentRow = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var recordNumber = 1;
        var hasAnyInputForRecord = false;

        for (var index = 0; index < text.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();

            var character = text[index];
            if (inQuotes)
            {
                if (character == '"')
                {
                    if (index + 1 < text.Length && text[index + 1] == '"')
                    {
                        field.Append('"');
                        index++;
                    }
                    else
                    {
                        inQuotes = false;
                    }
                }
                else
                {
                    field.Append(character);
                }

                if (field.Length > limits.MaxCellCharacters)
                {
                    return CsvParseResult.Failure(
                        IntegrationImportFailureCodes.CellTooLarge);
                }

                continue;
            }

            if (character == '"')
            {
                if (field.Length != 0)
                {
                    return CsvParseResult.Failure(
                        IntegrationImportFailureCodes.MalformedCsv);
                }

                inQuotes = true;
                hasAnyInputForRecord = true;
                continue;
            }

            if (character == ',')
            {
                if (!TryAddField(
                        currentRow,
                        field,
                        limits,
                        out var failureCode))
                {
                    return CsvParseResult.Failure(failureCode);
                }

                hasAnyInputForRecord = true;
                continue;
            }

            if (character == '\r' || character == '\n')
            {
                if (character == '\r' &&
                    index + 1 < text.Length &&
                    text[index + 1] == '\n')
                {
                    index++;
                }

                if (!TryAddField(
                        currentRow,
                        field,
                        limits,
                        out var failureCode))
                {
                    return CsvParseResult.Failure(failureCode);
                }

                if (hasAnyInputForRecord ||
                    currentRow.Any(value => value.Length > 0))
                {
                    rows.Add(
                        new IntegrationTabularRow(
                            recordNumber,
                            currentRow.ToArray()));
                    if (rows.Count > limits.MaxRows + 1)
                    {
                        return CsvParseResult.Failure(
                            IntegrationImportFailureCodes.TooManyRows);
                    }
                }

                recordNumber++;
                currentRow = [];
                hasAnyInputForRecord = false;
                continue;
            }

            field.Append(character);
            hasAnyInputForRecord = true;
            if (field.Length > limits.MaxCellCharacters)
            {
                return CsvParseResult.Failure(
                    IntegrationImportFailureCodes.CellTooLarge);
            }
        }

        if (inQuotes)
        {
            return CsvParseResult.Failure(
                IntegrationImportFailureCodes.MalformedCsv);
        }

        if (field.Length > 0 ||
            currentRow.Count > 0 ||
            hasAnyInputForRecord)
        {
            if (!TryAddField(
                    currentRow,
                    field,
                    limits,
                    out var failureCode))
            {
                return CsvParseResult.Failure(failureCode);
            }

            if (hasAnyInputForRecord ||
                currentRow.Any(value => value.Length > 0))
            {
                rows.Add(
                    new IntegrationTabularRow(
                        recordNumber,
                        currentRow.ToArray()));
            }
        }

        return CsvParseResult.Success(rows);
    }

    private static bool TryAddField(
        List<string> row,
        StringBuilder field,
        IntegrationImportReadLimits limits,
        out string failureCode)
    {
        if (row.Count >= limits.MaxColumns)
        {
            failureCode = IntegrationImportFailureCodes.TooManyColumns;
            return false;
        }

        if (field.Length > limits.MaxCellCharacters)
        {
            failureCode = IntegrationImportFailureCodes.CellTooLarge;
            return false;
        }

        row.Add(field.ToString());
        field.Clear();
        failureCode = string.Empty;
        return true;
    }

    private static bool IsContentType(
        string? contentType,
        string expected)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var separator = contentType.IndexOf(';');
        var mediaType = separator >= 0
            ? contentType[..separator].Trim()
            : contentType.Trim();

        return string.Equals(
            mediaType,
            expected,
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed record CsvParseResult(
        IReadOnlyList<IntegrationTabularRow>? Rows,
        string? FailureCode)
    {
        public static CsvParseResult Success(
            IReadOnlyList<IntegrationTabularRow> rows) =>
            new(rows, null);

        public static CsvParseResult Failure(string failureCode) =>
            new(null, failureCode);
    }
}

public sealed class XlsxIntegrationTabularReader : IIntegrationTabularReader
{
    private const string SpreadsheetNamespace =
        "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string OfficeRelationshipNamespace =
        "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelationshipNamespace =
        "http://schemas.openxmlformats.org/package/2006/relationships";

    public bool CanRead(IntegrationTabularReadRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        var extension = Path.GetExtension(request.FileName);
        return string.Equals(
                extension,
                ".xlsx",
                StringComparison.OrdinalIgnoreCase) ||
            IsContentType(
                request.ContentType,
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
    }

    public IntegrationTabularReadResult Read(
        ReadOnlyMemory<byte> content,
        IntegrationTabularReadRequest request,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(limits);

        if (content.Length == 0)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.EmptyDocument);
        }

        if (content.Length > limits.MaxDocumentBytes)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.DocumentTooLarge);
        }

        try
        {
            using var memory = new MemoryStream(
                content.ToArray(),
                writable: false);
            using var archive = new ZipArchive(
                memory,
                ZipArchiveMode.Read,
                leaveOpen: false);

            if (archive.Entries.Count > limits.MaxArchiveEntries)
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.ArchiveTooLarge);
            }

            var budget = new ExpandedReadBudget(limits.MaxExpandedBytes);
            var workbookEntry = archive.GetEntry("xl/workbook.xml");
            var relationshipsEntry = archive.GetEntry(
                "xl/_rels/workbook.xml.rels");
            if (workbookEntry is null || relationshipsEntry is null)
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.ArchiveInvalid);
            }

            var workbook = ReadXml(
                workbookEntry,
                budget,
                cancellationToken);
            var relationships = ReadXml(
                relationshipsEntry,
                budget,
                cancellationToken);

            var sheet = ResolveSheet(
                workbook,
                request.WorksheetName);
            if (sheet.FailureCode is not null)
            {
                return IntegrationTabularReadResult.Failure(
                    sheet.FailureCode);
            }

            var relationshipId = sheet.RelationshipId
                ?? throw new InvalidOperationException(
                    "Successful XLSX sheet resolution did not include a relationship ID.");

            XNamespace relNs = PackageRelationshipNamespace;
            var relationship = relationships
                .Descendants(relNs + "Relationship")
                .SingleOrDefault(
                    element => string.Equals(
                        (string?)element.Attribute("Id"),
                        relationshipId,
                        StringComparison.Ordinal));

            var target = (string?)relationship?.Attribute("Target");
            if (string.IsNullOrWhiteSpace(target))
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.ArchiveInvalid);
            }

            var worksheetPath = NormalizeWorksheetPath(target);
            if (worksheetPath is null)
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.ArchiveInvalid);
            }

            var worksheetEntry = archive.GetEntry(worksheetPath);
            if (worksheetEntry is null)
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.WorksheetMissing);
            }

            var sharedStrings = ReadSharedStrings(
                archive,
                budget,
                limits,
                cancellationToken);
            if (sharedStrings.FailureCode is not null)
            {
                return IntegrationTabularReadResult.Failure(
                    sharedStrings.FailureCode);
            }

            var worksheet = ReadXml(
                worksheetEntry,
                budget,
                cancellationToken);
            return ReadWorksheet(
                worksheet,
                sharedStrings.Values ?? Array.Empty<string>(),
                limits,
                cancellationToken);
        }
        catch (InvalidDataException)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.ArchiveInvalid);
        }
        catch (XmlException)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.ArchiveInvalid);
        }
        catch (IOException)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.ArchiveInvalid);
        }
    }

    private static XlsxSheetResolution ResolveSheet(
        XDocument workbook,
        string? requestedWorksheetName)
    {
        XNamespace ns = SpreadsheetNamespace;
        XNamespace relationshipNs = OfficeRelationshipNamespace;

        var visibleSheets = workbook
            .Descendants(ns + "sheet")
            .Where(
                sheet =>
                {
                    var state = (string?)sheet.Attribute("state");
                    return !string.Equals(
                            state,
                            "hidden",
                            StringComparison.OrdinalIgnoreCase) &&
                        !string.Equals(
                            state,
                            "veryHidden",
                            StringComparison.OrdinalIgnoreCase);
                })
            .ToArray();

        XElement? selected;
        if (!string.IsNullOrWhiteSpace(requestedWorksheetName))
        {
            selected = visibleSheets.SingleOrDefault(
                sheet => string.Equals(
                    (string?)sheet.Attribute("name"),
                    requestedWorksheetName,
                    StringComparison.OrdinalIgnoreCase));

            if (selected is null)
            {
                return XlsxSheetResolution.Failure(
                    IntegrationImportFailureCodes.WorksheetMissing);
            }
        }
        else
        {
            if (visibleSheets.Length == 0)
            {
                return XlsxSheetResolution.Failure(
                    IntegrationImportFailureCodes.WorksheetMissing);
            }

            if (visibleSheets.Length > 1)
            {
                return XlsxSheetResolution.Failure(
                    IntegrationImportFailureCodes.WorksheetAmbiguous);
            }

            selected = visibleSheets[0];
        }

        var relationshipId = (string?)selected.Attribute(
            relationshipNs + "id");
        if (string.IsNullOrWhiteSpace(relationshipId))
        {
            return XlsxSheetResolution.Failure(
                IntegrationImportFailureCodes.ArchiveInvalid);
        }

        return XlsxSheetResolution.Success(relationshipId);
    }

    private static XlsxSharedStringResult ReadSharedStrings(
        ZipArchive archive,
        ExpandedReadBudget budget,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken)
    {
        var entry = archive.GetEntry("xl/sharedStrings.xml");
        if (entry is null)
        {
            return XlsxSharedStringResult.Success(
                Array.Empty<string>());
        }

        var document = ReadXml(
            entry,
            budget,
            cancellationToken);
        XNamespace ns = SpreadsheetNamespace;
        var values = new List<string>();

        foreach (var item in document.Descendants(ns + "si"))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var value = string.Concat(
                item.Descendants(ns + "t")
                    .Select(element => element.Value));
            if (value.Length > limits.MaxCellCharacters)
            {
                return XlsxSharedStringResult.Failure(
                    IntegrationImportFailureCodes.CellTooLarge);
            }

            values.Add(value);
        }

        return XlsxSharedStringResult.Success(values);
    }

    private static IntegrationTabularReadResult ReadWorksheet(
        XDocument worksheet,
        IReadOnlyList<string> sharedStrings,
        IntegrationImportReadLimits limits,
        CancellationToken cancellationToken)
    {
        XNamespace ns = SpreadsheetNamespace;
        var rows = new List<IntegrationTabularRow>();

        foreach (var rowElement in worksheet.Descendants(ns + "row"))
        {
            cancellationToken.ThrowIfCancellationRequested();

            var rowNumber = ParsePositiveInt(
                (string?)rowElement.Attribute("r"),
                rows.Count + 1);
            var values = new SortedDictionary<int, string>();
            var fallbackColumn = 0;

            foreach (var cell in rowElement.Elements(ns + "c"))
            {
                if (cell.Element(ns + "f") is not null)
                {
                    return IntegrationTabularReadResult.Failure(
                        IntegrationImportFailureCodes.FormulaNotAllowed);
                }

                var reference = (string?)cell.Attribute("r");
                var column = reference is null
                    ? fallbackColumn
                    : ParseColumnIndex(reference);

                if (column < 0 || column >= limits.MaxColumns)
                {
                    return IntegrationTabularReadResult.Failure(
                        IntegrationImportFailureCodes.TooManyColumns);
                }

                var valueResult = ReadCellValue(
                    cell,
                    sharedStrings,
                    limits);
                if (valueResult.FailureCode is not null)
                {
                    return IntegrationTabularReadResult.Failure(
                        valueResult.FailureCode);
                }

                values[column] = valueResult.Value ?? string.Empty;
                fallbackColumn = column + 1;
            }

            if (values.Count == 0)
            {
                continue;
            }

            var maxColumn = values.Keys.Max();
            var rowValues = new string[maxColumn + 1];
            foreach (var pair in values)
            {
                rowValues[pair.Key] = pair.Value;
            }

            rows.Add(
                new IntegrationTabularRow(
                    rowNumber,
                    rowValues));
            if (rows.Count > limits.MaxRows + 1)
            {
                return IntegrationTabularReadResult.Failure(
                    IntegrationImportFailureCodes.TooManyRows);
            }
        }

        if (rows.Count == 0)
        {
            return IntegrationTabularReadResult.Failure(
                IntegrationImportFailureCodes.EmptyDocument);
        }

        return IntegrationTabularReadResult.Success(
            new IntegrationTabularDocument(
                rows[0].Values,
                rows.Skip(1).ToArray()));
    }

    private static XlsxCellValueResult ReadCellValue(
        XElement cell,
        IReadOnlyList<string> sharedStrings,
        IntegrationImportReadLimits limits)
    {
        XNamespace ns = SpreadsheetNamespace;
        var type = (string?)cell.Attribute("t");
        string value;

        if (string.Equals(
                type,
                "inlineStr",
                StringComparison.Ordinal))
        {
            value = string.Concat(
                cell.Descendants(ns + "t")
                    .Select(element => element.Value));
        }
        else
        {
            var raw = cell.Element(ns + "v")?.Value ?? string.Empty;
            if (string.Equals(
                    type,
                    "s",
                    StringComparison.Ordinal))
            {
                if (!int.TryParse(
                        raw,
                        NumberStyles.None,
                        CultureInfo.InvariantCulture,
                        out var sharedStringIndex) ||
                    sharedStringIndex < 0 ||
                    sharedStringIndex >= sharedStrings.Count)
                {
                    return XlsxCellValueResult.Failure(
                        IntegrationImportFailureCodes.ArchiveInvalid);
                }

                value = sharedStrings[sharedStringIndex];
            }
            else if (string.Equals(
                         type,
                         "b",
                         StringComparison.Ordinal))
            {
                value = string.Equals(
                        raw,
                        "1",
                        StringComparison.Ordinal)
                    ? "TRUE"
                    : "FALSE";
            }
            else if (string.Equals(
                         type,
                         "e",
                         StringComparison.Ordinal))
            {
                return XlsxCellValueResult.Failure(
                    IntegrationImportFailureCodes.ArchiveInvalid);
            }
            else
            {
                value = raw;
            }
        }

        if (value.Length > limits.MaxCellCharacters)
        {
            return XlsxCellValueResult.Failure(
                IntegrationImportFailureCodes.CellTooLarge);
        }

        return XlsxCellValueResult.Success(value);
    }

    private static XDocument ReadXml(
        ZipArchiveEntry entry,
        ExpandedReadBudget budget,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        budget.Consume(entry.Length);

        using var stream = entry.Open();
        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            CloseInput = false,
            MaxCharactersInDocument = budget.Maximum
        };
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(
            reader,
            LoadOptions.None);
    }

    private static string? NormalizeWorksheetPath(string target)
    {
        var normalized = target.Replace('\\', '/').Trim();
        if (normalized.StartsWith('/'))
        {
            normalized = normalized[1..];
        }
        else if (!normalized.StartsWith(
                     "xl/",
                     StringComparison.OrdinalIgnoreCase))
        {
            normalized = string.Concat("xl/", normalized);
        }

        var segments = normalized.Split(
            '/',
            StringSplitOptions.RemoveEmptyEntries);
        if (segments.Any(segment => string.Equals(
                segment,
                "..",
                StringComparison.Ordinal)))
        {
            return null;
        }

        return string.Join("/", segments);
    }

    private static int ParseColumnIndex(string reference)
    {
        var index = 0;
        var sawLetter = false;

        foreach (var character in reference)
        {
            if (!char.IsAsciiLetter(character))
            {
                break;
            }

            sawLetter = true;
            var upper = char.ToUpperInvariant(character);
            index = checked(index * 26 + (upper - 'A' + 1));
        }

        return sawLetter
            ? index - 1
            : -1;
    }

    private static int ParsePositiveInt(
        string? value,
        int fallback)
    {
        if (int.TryParse(
                value,
                NumberStyles.None,
                CultureInfo.InvariantCulture,
                out var parsed) &&
            parsed > 0)
        {
            return parsed;
        }

        return fallback;
    }

    private static bool IsContentType(
        string? contentType,
        string expected)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        var separator = contentType.IndexOf(';');
        var mediaType = separator >= 0
            ? contentType[..separator].Trim()
            : contentType.Trim();

        return string.Equals(
            mediaType,
            expected,
            StringComparison.OrdinalIgnoreCase);
    }

    private sealed class ExpandedReadBudget(long maximum)
    {
        private long consumed;

        public long Maximum { get; } = maximum;

        public void Consume(long value)
        {
            if (value < 0 ||
                value > Maximum ||
                consumed > Maximum - value)
            {
                throw new InvalidDataException(
                    "Expanded XLSX content exceeds the configured import limit.");
            }

            consumed += value;
        }
    }

    private sealed record XlsxSheetResolution(
        string? RelationshipId,
        string? FailureCode)
    {
        public static XlsxSheetResolution Success(
            string relationshipId) =>
            new(relationshipId, null);

        public static XlsxSheetResolution Failure(
            string failureCode) =>
            new(null, failureCode);
    }

    private sealed record XlsxSharedStringResult(
        IReadOnlyList<string>? Values,
        string? FailureCode)
    {
        public static XlsxSharedStringResult Success(
            IReadOnlyList<string> values) =>
            new(values, null);

        public static XlsxSharedStringResult Failure(
            string failureCode) =>
            new(null, failureCode);
    }

    private sealed record XlsxCellValueResult(
        string? Value,
        string? FailureCode)
    {
        public static XlsxCellValueResult Success(
            string value) =>
            new(value, null);

        public static XlsxCellValueResult Failure(
            string failureCode) =>
            new(null, failureCode);
    }
}
