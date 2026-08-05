using System.Text;
using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Export;

/// <summary>
/// Turns a <see cref="QueryResult"/> into RFC 4180 CSV bytes, via
/// <see cref="CrosstabExportGrid"/> so the exact same subtotal/grand-total/rolled-up-field/
/// display-value rendering <see cref="XlsxExportGenerator"/> uses applies here too (AC-13).
/// UTF-8 with a BOM: Excel -- a primary consumer of this CSV -- only reliably detects
/// UTF-8 encoding for non-ASCII characters (accented captions, currency symbols) when a
/// byte-order mark is present.
/// </summary>
public sealed class CsvExportGenerator : ICsvExportGenerator
{
    private static readonly char[] QuoteTriggers = { ',', '"', '\r', '\n' };

    // OWASP CSV Injection / CWE-1236: a field whose first character is one of these is
    // interpreted by Excel (and other spreadsheet software) as the start of a formula or a
    // DDE command when the CSV is opened -- RFC 4180 quoting alone does NOT prevent this,
    // since CSV has no real string type (unlike XLSX inline strings, which XlsxExportGenerator
    // uses and are therefore not affected by this class of bug). Every field written to the
    // export is business data sourced from SSAS (dimension member captions, formatted
    // measure values via AxisMember.DisplayValues/CellValue.Display -- see
    // CrosstabExportGrid.Build), never an app-controlled constant, so any of them can
    // legitimately start with '=', '+', '-', '@', tab, or CR (e.g. a negative-formatted
    // measure value like "-1,234.00", or a caption someone entered starting with '+').
    private static readonly char[] FormulaTriggerChars = { '=', '+', '-', '@', '\t', '\r' };

    public byte[] Generate(QueryResult result)
    {
        var grid = CrosstabExportGrid.Build(result);
        var builder = new StringBuilder();

        foreach (var row in grid.AllRows())
        {
            AppendRow(builder, row);
        }

        // UTF8Encoding.GetBytes never prepends a BOM on its own (the "emit identifier"
        // flag only affects GetPreamble, used by higher-level writers) -- the preamble
        // must be concatenated explicitly.
        var encoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: true);
        var preamble = encoding.GetPreamble();
        var contentBytes = encoding.GetBytes(builder.ToString());

        var bytes = new byte[preamble.Length + contentBytes.Length];
        Buffer.BlockCopy(preamble, 0, bytes, 0, preamble.Length);
        Buffer.BlockCopy(contentBytes, 0, bytes, preamble.Length, contentBytes.Length);
        return bytes;
    }

    private static void AppendRow(StringBuilder builder, IReadOnlyList<string> fields)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (i > 0)
            {
                builder.Append(',');
            }

            builder.Append(EscapeField(fields[i]));
        }

        // RFC 4180 line ending.
        builder.Append("\r\n");
    }

    // RFC 4180 quoting: a field containing a comma, double quote, or line break must be
    // wrapped in double quotes, with any embedded double quote doubled. Formula/DDE
    // neutralization (OWASP-recommended leading single quote) is applied first, so it
    // participates in the RFC 4180 quoting decision like any other field content -- e.g. a
    // neutralized value that also contains a comma still ends up correctly double-quoted.
    internal static string EscapeField(string value)
    {
        var content = value;
        if (content.Length > 0 && Array.IndexOf(FormulaTriggerChars, content[0]) >= 0)
        {
            content = "'" + content;
        }

        if (content.IndexOfAny(QuoteTriggers) < 0)
        {
            return content;
        }

        return "\"" + content.Replace("\"", "\"\"") + "\"";
    }
}
