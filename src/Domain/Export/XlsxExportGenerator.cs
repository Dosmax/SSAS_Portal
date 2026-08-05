using System.Globalization;
using System.IO.Compression;
using System.Text;
using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Export;

/// <summary>
/// Hand-written minimal OOXML .xlsx writer -- deliberately NOT a new NuGet dependency.
///
/// TASK-0015 dependency evaluation (docs/project/TECH_STACK.md discipline, same process
/// as TASK-0014's Microsoft.EntityFrameworkCore.Design rejection -- see
/// SsasStudio.Infrastructure.Sql.csproj): ClosedXML 0.105.1 was added to an isolated
/// scratch console project and checked with `dotnet list package --vulnerable
/// --include-transitive`, which reported ZERO vulnerable transitive packages (unlike
/// TASK-0014's EF Core Design finding). It was still rejected here, on dependency-surface
/// grounds rather than a vulnerability: ClosedXML's own dependency graph
/// (DocumentFormat.OpenXml, DocumentFormat.OpenXml.Framework, System.IO.Packaging,
/// ExcelNumberFormat, ClosedXML.Parser, SixLabors.Fonts for font-metrics layout, RBush for
/// spatial/geometry indexing) exists to support cell styling, formulas, and rich layout --
/// none of which this feature needs. This export writes already-formatted display text
/// (QueryResult's own CellValue.Display / caption strings) into plain worksheet cells; the
/// dependency would add an ongoing vulnerability-monitoring surface with no corresponding
/// feature benefit. Consistent with this project's existing dependency-avoidance
/// precedent (ADR-012/013, native drag-and-drop and windowed lists instead of dnd-kit/
/// TanStack Query), this writes a well-formed single-sheet workbook directly via
/// <see cref="System.IO.Compression.ZipArchive"/>: <c>[Content_Types].xml</c>,
/// <c>_rels/.rels</c>, <c>xl/workbook.xml</c>, <c>xl/_rels/workbook.xml.rels</c>,
/// <c>xl/styles.xml</c> (a single default cell format -- Excel expects at least one, even
/// though no cell here uses non-default styling), and <c>xl/worksheets/sheet1.xml</c>.
///
/// Every cell is written as an inline string (<c>t="inlineStr"</c>) carrying the exact same
/// already-formatted text <see cref="CsvExportGenerator"/> writes (via the shared
/// <see cref="CrosstabExportGrid"/>), so both formats reflect an identical crosstab
/// (AC-13) -- there is no separate numeric-cell/number-format code path to keep in sync.
/// </summary>
public sealed class XlsxExportGenerator : IXlsxExportGenerator
{
    private const string ContentTypesXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
        "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
        "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
        "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
        "<Override PartName=\"/xl/worksheets/sheet1.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>" +
        "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>" +
        "</Types>";

    private const string RootRelsXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/>" +
        "</Relationships>";

    private const string WorkbookXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">" +
        "<sheets><sheet name=\"Export\" sheetId=\"1\" r:id=\"rId1\"/></sheets>" +
        "</workbook>";

    private const string WorkbookRelsXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet1.xml\"/>" +
        "<Relationship Id=\"rId2\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>" +
        "</Relationships>";

    private const string StylesXml =
        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
        "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
        "<fonts count=\"1\"><font><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
        "<fills count=\"1\"><fill><patternFill patternType=\"none\"/></fill></fills>" +
        "<borders count=\"1\"><border><left/><right/><top/><bottom/><diagonal/></border></borders>" +
        "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
        "<cellXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/></cellXfs>" +
        "</styleSheet>";

    public byte[] Generate(QueryResult result)
    {
        var grid = CrosstabExportGrid.Build(result);

        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            WriteEntry(archive, "[Content_Types].xml", ContentTypesXml);
            WriteEntry(archive, "_rels/.rels", RootRelsXml);
            WriteEntry(archive, "xl/workbook.xml", WorkbookXml);
            WriteEntry(archive, "xl/_rels/workbook.xml.rels", WorkbookRelsXml);
            WriteEntry(archive, "xl/styles.xml", StylesXml);
            WriteEntry(archive, "xl/worksheets/sheet1.xml", BuildSheetXml(grid));
        }

        return stream.ToArray();
    }

    private static void WriteEntry(ZipArchive archive, string entryName, string content)
    {
        var entry = archive.CreateEntry(entryName, CompressionLevel.Fastest);
        using var entryStream = entry.Open();
        using var writer = new StreamWriter(entryStream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
        writer.Write(content);
    }

    private static string BuildSheetXml(CrosstabExportGrid.Grid grid)
    {
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>");
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");

        var rowNumber = 1;
        foreach (var row in grid.AllRows())
        {
            sb.Append("<row r=\"").Append(rowNumber.ToString(CultureInfo.InvariantCulture)).Append("\">");
            for (var i = 0; i < row.Count; i++)
            {
                var cellRef = ColumnLetters(i + 1) + rowNumber.ToString(CultureInfo.InvariantCulture);
                sb.Append("<c r=\"").Append(cellRef).Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">")
                  .Append(XmlEscape(row[i]))
                  .Append("</t></is></c>");
            }

            sb.Append("</row>");
            rowNumber++;
        }

        sb.Append("</sheetData></worksheet>");
        return sb.ToString();
    }

    // 1-based Excel column naming (1 -> A, 26 -> Z, 27 -> AA, ...).
    internal static string ColumnLetters(int columnNumber)
    {
        var letters = new StringBuilder();
        while (columnNumber > 0)
        {
            var remainder = (columnNumber - 1) % 26;
            letters.Insert(0, (char)('A' + remainder));
            columnNumber = (columnNumber - 1) / 26;
        }

        return letters.ToString();
    }

    // XML 1.0 well-formedness: escape the five predefined entities, and strip control
    // characters that are not valid in XML 1.0 text content (anything below 0x20 except
    // tab/CR/LF) so arbitrary formatted display text can never produce a malformed .xlsx.
    internal static string XmlEscape(string value)
    {
        var sb = new StringBuilder(value.Length);
        foreach (var ch in value)
        {
            switch (ch)
            {
                case '&':
                    sb.Append("&amp;");
                    break;
                case '<':
                    sb.Append("&lt;");
                    break;
                case '>':
                    sb.Append("&gt;");
                    break;
                case '"':
                    sb.Append("&quot;");
                    break;
                case '\'':
                    sb.Append("&apos;");
                    break;
                default:
                    if (ch is '\t' or '\n' or '\r' || ch >= 0x20)
                    {
                        sb.Append(ch);
                    }

                    break;
            }
        }

        return sb.ToString();
    }
}
