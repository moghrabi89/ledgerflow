using System.IO.Compression;
using System.Text;
using LedgerFlow.Application.Integrations;
using LedgerFlow.Infrastructure.Integrations;

namespace LedgerFlow.Infrastructure.IntegrationTests;

public sealed class IntegrationTabularReaderTests
{
    [Fact]
    public void CsvReaderHandlesQuotedCommasNewlinesAndEscapedQuotes()
    {
        var csv = string.Join(
            "\r\n",
            "External Id,Description,Amount",
            "INV-1,\"hello, world\",10.500",
            "INV-2,\"line one",
            "line two with \"\"quotes\"\"\",20.000");
        var reader = new CsvIntegrationTabularReader();

        var result = reader.Read(
            Encoding.UTF8.GetBytes(csv),
            new IntegrationTabularReadRequest(
                "sample.csv",
                "text/csv; charset=utf-8",
                null),
            IntegrationImportReadLimits.SafeDefault,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        var document = Assert.IsType<IntegrationTabularDocument>(
            result.Document);
        Assert.Equal(3, document.Headers.Count);
        Assert.Equal(2, document.Rows.Count);
        Assert.Equal(
            "hello, world",
            document.Rows[0].Values[1]);
        Assert.Equal(
            "line one\nline two with \"quotes\"",
            document.Rows[1].Values[1]
                .Replace("\r\n", "\n", StringComparison.Ordinal));
    }

    [Fact]
    public void CsvReaderRejectsMalformedQuoting()
    {
        var reader = new CsvIntegrationTabularReader();

        var result = reader.Read(
            Encoding.UTF8.GetBytes(
                "External Id,Amount\r\nINV-1,\"10.000"),
            new IntegrationTabularReadRequest(
                "bad.csv",
                "text/csv",
                null),
            IntegrationImportReadLimits.SafeDefault,
            TestContext.Current.CancellationToken);

        Assert.False(result.Succeeded);
        Assert.Equal(
            IntegrationImportFailureCodes.MalformedCsv,
            result.FailureCode);
    }

    [Fact]
    public void XlsxReaderReadsSingleVisibleWorksheetWithoutThirdPartyPackage()
    {
        var content = CreateWorkbook(
            includeFormula: false,
            secondVisibleSheet: false);
        var reader = new XlsxIntegrationTabularReader();

        var result = reader.Read(
            content,
            new IntegrationTabularReadRequest(
                "sample.xlsx",
                "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
                null),
            IntegrationImportReadLimits.SafeDefault,
            TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        var document = Assert.IsType<IntegrationTabularDocument>(
            result.Document);
        Assert.Equal(
            ["External Id", "Amount"],
            document.Headers);
        Assert.Single(document.Rows);
        Assert.Equal("INV-55", document.Rows[0].Values[0]);
        Assert.Equal("12.500", document.Rows[0].Values[1]);
    }

    [Fact]
    public void XlsxReaderRejectsAmbiguousWorksheetAndFormulaCells()
    {
        var reader = new XlsxIntegrationTabularReader();

        var ambiguous = reader.Read(
            CreateWorkbook(
                includeFormula: false,
                secondVisibleSheet: true),
            new IntegrationTabularReadRequest(
                "multi.xlsx",
                null,
                null),
            IntegrationImportReadLimits.SafeDefault,
            TestContext.Current.CancellationToken);
        Assert.Equal(
            IntegrationImportFailureCodes.WorksheetAmbiguous,
            ambiguous.FailureCode);

        var formula = reader.Read(
            CreateWorkbook(
                includeFormula: true,
                secondVisibleSheet: false),
            new IntegrationTabularReadRequest(
                "formula.xlsx",
                null,
                "Data"),
            IntegrationImportReadLimits.SafeDefault,
            TestContext.Current.CancellationToken);
        Assert.Equal(
            IntegrationImportFailureCodes.FormulaNotAllowed,
            formula.FailureCode);
    }

    private static byte[] CreateWorkbook(
        bool includeFormula,
        bool secondVisibleSheet)
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(
                   memory,
                   ZipArchiveMode.Create,
                   leaveOpen: true))
        {
            WriteEntry(
                archive,
                "xl/workbook.xml",
                string.Concat(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
                    "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" ",
                    "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">",
                    "<sheets>",
                    "<sheet name=\"Data\" sheetId=\"1\" r:id=\"rId1\"/>",
                    secondVisibleSheet
                        ? "<sheet name=\"Other\" sheetId=\"2\" r:id=\"rId2\"/>"
                        : string.Empty,
                    "</sheets></workbook>"));

            WriteEntry(
                archive,
                "xl/_rels/workbook.xml.rels",
                string.Concat(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">",
                    "<Relationship Id=\"rId1\" ",
                    "Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" ",
                    "Target=\"worksheets/sheet1.xml\"/>",
                    secondVisibleSheet
                        ? "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet2.xml\"/>"
                        : string.Empty,
                    "</Relationships>"));

            WriteEntry(
                archive,
                "xl/sharedStrings.xml",
                string.Concat(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
                    "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" count=\"3\" uniqueCount=\"3\">",
                    "<si><t>External Id</t></si>",
                    "<si><t>Amount</t></si>",
                    "<si><t>INV-55</t></si>",
                    "</sst>"));

            var amountCell = includeFormula
                ? "<c r=\"B2\"><f>10+2.5</f><v>12.500</v></c>"
                : "<c r=\"B2\"><v>12.500</v></c>";
            WriteEntry(
                archive,
                "xl/worksheets/sheet1.xml",
                string.Concat(
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?>",
                    "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>",
                    "<row r=\"1\"><c r=\"A1\" t=\"s\"><v>0</v></c><c r=\"B1\" t=\"s\"><v>1</v></c></row>",
                    "<row r=\"2\"><c r=\"A2\" t=\"s\"><v>2</v></c>",
                    amountCell,
                    "</row>",
                    "</sheetData></worksheet>"));

            if (secondVisibleSheet)
            {
                WriteEntry(
                    archive,
                    "xl/worksheets/sheet2.xml",
                    "<?xml version=\"1.0\" encoding=\"UTF-8\"?><worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData/></worksheet>");
            }
        }

        return memory.ToArray();
    }

    private static void WriteEntry(
        ZipArchive archive,
        string path,
        string content)
    {
        var entry = archive.CreateEntry(path);
        using var stream = entry.Open();
        using var writer = new StreamWriter(
            stream,
            new UTF8Encoding(
                encoderShouldEmitUTF8Identifier: false),
            leaveOpen: false);
        writer.Write(content);
    }
}
