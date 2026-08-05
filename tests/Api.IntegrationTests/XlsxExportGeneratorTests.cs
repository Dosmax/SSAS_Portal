using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using SsasStudio.Domain.Export;

namespace SsasStudio.Api.IntegrationTests;

public sealed class XlsxExportGeneratorTests
{
    private static readonly XNamespace SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private readonly XlsxExportGenerator _generator = new();

    [Fact]
    public void Generate_ProducesAWellFormedZipWithTheExpectedOoxmlParts()
    {
        var bytes = _generator.Generate(ExportTestFixtures.SimpleCrosstab());

        using var archive = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read);
        var entryNames = archive.Entries.Select(e => e.FullName).ToHashSet(StringComparer.Ordinal);

        Assert.Contains("[Content_Types].xml", entryNames);
        Assert.Contains("_rels/.rels", entryNames);
        Assert.Contains("xl/workbook.xml", entryNames);
        Assert.Contains("xl/_rels/workbook.xml.rels", entryNames);
        Assert.Contains("xl/styles.xml", entryNames);
        Assert.Contains("xl/worksheets/sheet1.xml", entryNames);

        // Every part must itself be well-formed XML -- XDocument.Load throws otherwise.
        foreach (var entry in archive.Entries)
        {
            using var entryStream = entry.Open();
            XDocument.Load(entryStream);
        }
    }

    [Fact]
    public void Generate_SheetContainsTheSameCellsAsTheCsvExport_WithGrandTotalLabel()
    {
        var rows = ReadRowsAsPipeJoinedText(ExportTestFixtures.SimpleCrosstab());

        Assert.Equal("Category|Total Sales", rows[0]);
        Assert.Equal("Bikes|$1,000.00", rows[1]);
        Assert.Equal("Accessories|$500.00", rows[2]);
        Assert.Equal("Grand Total|$1,500.00", rows[3]);
    }

    [Fact]
    public void Generate_UsesTotalLabelForAPartialSubtotal_NotGrandTotal()
    {
        var rows = ReadRowsAsPipeJoinedText(ExportTestFixtures.PartialSubtotalCrosstab());

        Assert.Equal("Category|Subcategory|Total Sales", rows[0]);
        Assert.Equal("Bikes|Total|750", rows[1]);
    }

    [Fact]
    public void Generate_XmlEscapesSpecialCharacters_AndRoundTripsThroughARealXmlParser()
    {
        var result = ExportTestFixtures.SimpleCrosstab(categoryA: "A & B <tag> \"quoted\"");
        var bytes = _generator.Generate(result);
        var sheetXml = ReadEntryText(bytes, "xl/worksheets/sheet1.xml");

        // Parsed with a real XML parser (not substring matching): proves the escaping is
        // actually well-formed, not merely "looks escaped", and that the exact original
        // text is recovered.
        var doc = XDocument.Parse(sheetXml);
        var firstDataRowText = doc.Descendants(SpreadsheetNs + "row").ElementAt(1)
            .Descendants(SpreadsheetNs + "t").First().Value;

        Assert.Equal("A & B <tag> \"quoted\"", firstDataRowText);
    }

    [Fact]
    public void Generate_AppendsWarningsAsANoteRowAfterABlankSeparatorRow()
    {
        var warning = "Result truncated to stay within the configured rendered-cell limit (100000).";
        var result = ExportTestFixtures.SimpleCrosstab(warnings: new[] { warning });
        var bytes = _generator.Generate(result);
        var sheetXml = ReadEntryText(bytes, "xl/worksheets/sheet1.xml");
        var rows = XDocument.Parse(sheetXml).Descendants(SpreadsheetNs + "row").ToList();

        // header(1) + data(3) + blank separator(1) + note(1) = 6 rows.
        Assert.Equal(6, rows.Count);
        Assert.Empty(rows[4].Descendants(SpreadsheetNs + "c"));

        var noteText = rows[5].Descendants(SpreadsheetNs + "t").Single().Value;
        Assert.Equal(warning, noteText);
    }

    [Fact]
    public void Generate_UsesExcelColumnNamingBeyondZ_ForWideCrosstabs()
    {
        // 30 measures (well beyond the 26 single-letter columns) proves the AA/AB-style
        // column-letter rollover is exercised, not just A..Z.
        var measures = Enumerable.Range(1, 30).Select(i => new SsasStudio.Domain.Query.MeasureDescriptor($"measure::M{i}", $"M{i}", "decimal", null)).ToList();
        var cellValues = measures.Select(_ => new SsasStudio.Domain.Query.CellValue(1, "1", false)).ToList();

        var result = SsasStudio.Domain.Query.QueryResult.WithoutRequestContext(
            "known-connection",
            "fp",
            TimeSpan.Zero,
            Array.Empty<SsasStudio.Domain.Query.AxisFieldDescriptor>(),
            Array.Empty<SsasStudio.Domain.Query.AxisFieldDescriptor>(),
            measures,
            new List<SsasStudio.Domain.Query.AxisMember>
            {
                new(Array.Empty<string?>(), Array.Empty<string?>(), false, false, Array.Empty<bool>()),
            },
            new List<SsasStudio.Domain.Query.AxisMember>
            {
                new(Array.Empty<string?>(), Array.Empty<string?>(), false, false, Array.Empty<bool>()),
            },
            new List<IReadOnlyList<IReadOnlyList<SsasStudio.Domain.Query.CellValue>>> { new List<IReadOnlyList<SsasStudio.Domain.Query.CellValue>> { cellValues } },
            Array.Empty<string>(),
            false,
            false);

        var bytes = _generator.Generate(result);
        var sheetXml = ReadEntryText(bytes, "xl/worksheets/sheet1.xml");
        var doc = XDocument.Parse(sheetXml);
        var lastCellRef = doc.Descendants(SpreadsheetNs + "row").First().Descendants(SpreadsheetNs + "c").Last().Attribute("r")!.Value;

        // Column 30 -> "AD" (26 -> Z, 27 -> AA, 28 -> AB, 29 -> AC, 30 -> AD).
        Assert.Equal("AD1", lastCellRef);
    }

    // Same fixture/assertions as CsvExportGeneratorTests's equivalent test (both consume
    // the same CrosstabExportGrid), proving the nested-column-header flattening -- a real
    // 2-field COLUMN axis (Country > City) with a per-country subtotal AND a grand total,
    // plus 2 measures -- produces identical, correctly-aligned header/data rows in the
    // XLSX sheet too, not just CSV.
    [Fact]
    public void Generate_FlattensATwoFieldColumnAxis_WithSubtotalAndGrandTotal_HeadersAndDataAlign()
    {
        var rows = ReadRowsAsPipeJoinedText(ExportTestFixtures.ColumnAxisWithSubtotalsAndGrandTotal());

        Assert.Equal(5, rows.Count);

        Assert.Equal(
            "|USA|USA|USA|USA|USA|USA|Canada|Canada|Canada|Canada|Grand Total|Grand Total",
            rows[0]);
        Assert.Equal(
            "|Chicago|Chicago|NYC|NYC|Total|Total|Toronto|Toronto|Total|Total|Grand Total|Grand Total",
            rows[1]);
        Assert.Equal(
            "Product|Total Sales|Units|Total Sales|Units|Total Sales|Units|Total Sales|Units|Total Sales|Units|Total Sales|Units",
            rows[2]);
        Assert.Equal(
            "Bikes|$100.00|10|$200.00|20|$300.00|30|$50.00|5|$50.00|5|$350.00|35",
            rows[3]);
        Assert.Equal(
            "Helmets|$40.00|4|$60.00|6|$100.00|10|$20.00|2|$20.00|2|$120.00|12",
            rows[4]);

        var headerColumnCount = rows[2].Split('|').Length;
        foreach (var dataRow in rows.Skip(3))
        {
            Assert.Equal(headerColumnCount, dataRow.Split('|').Length);
        }
    }

    private List<string> ReadRowsAsPipeJoinedText(SsasStudio.Domain.Query.QueryResult result)
    {
        var bytes = _generator.Generate(result);
        var sheetXml = ReadEntryText(bytes, "xl/worksheets/sheet1.xml");
        var doc = XDocument.Parse(sheetXml);

        return doc.Descendants(SpreadsheetNs + "row")
            .Select(row => string.Join(
                "|",
                row.Descendants(SpreadsheetNs + "c").Select(c => c.Descendants(SpreadsheetNs + "t").FirstOrDefault()?.Value ?? string.Empty)))
            .ToList();
    }

    private static string ReadEntryText(byte[] xlsxBytes, string entryName)
    {
        using var archive = new ZipArchive(new MemoryStream(xlsxBytes), ZipArchiveMode.Read);
        var entry = archive.GetEntry(entryName) ?? throw new InvalidOperationException($"Missing entry {entryName}.");
        using var stream = entry.Open();
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
