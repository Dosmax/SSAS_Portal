using System.Text;
using SsasStudio.Domain.Export;

namespace SsasStudio.Api.IntegrationTests;

public sealed class CsvExportGeneratorTests
{
    private readonly CsvExportGenerator _generator = new();

    [Fact]
    public void Generate_ProducesHeaderAndDataRows_WithGrandTotalLabel()
    {
        var text = GenerateText(ExportTestFixtures.SimpleCrosstab());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Category,Total Sales", lines[0]);
        Assert.Equal("Bikes,\"$1,000.00\"", lines[1]);
        Assert.Equal("Accessories,$500.00", lines[2]);
        Assert.Equal("Grand Total,\"$1,500.00\"", lines[3]);
    }

    [Fact]
    public void Generate_UsesTotalLabelForAPartialSubtotal_NotGrandTotal()
    {
        var text = GenerateText(ExportTestFixtures.PartialSubtotalCrosstab());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Category,Subcategory,Total Sales", lines[0]);
        Assert.Equal("Bikes,Total,750", lines[1]);
    }

    [Fact]
    public void Generate_EmitsAUtf8Bom()
    {
        var bytes = _generator.Generate(ExportTestFixtures.SimpleCrosstab());

        Assert.True(bytes.Length >= 3);
        Assert.Equal(0xEF, bytes[0]);
        Assert.Equal(0xBB, bytes[1]);
        Assert.Equal(0xBF, bytes[2]);
    }

    [Fact]
    public void Generate_EscapesCommasInDisplayValues_Rfc4180()
    {
        var text = GenerateText(ExportTestFixtures.SimpleCrosstab(categoryA: "Bikes, Mountain"));

        Assert.Contains("\"Bikes, Mountain\"", text);
    }

    [Fact]
    public void Generate_EscapesEmbeddedQuotesAndNewlinesInDisplayValues_Rfc4180()
    {
        var text = GenerateText(ExportTestFixtures.SimpleCrosstab(categoryB: "Say \"hi\"\nnext line"));

        // Embedded double quotes are doubled and the whole field is wrapped in quotes; an
        // embedded newline is preserved raw inside the quoted field (both required by RFC
        // 4180), which this test proves without depending on line-ending normalization.
        Assert.Contains("\"Say \"\"hi\"\"", text);
        Assert.Contains("next line\"", text);
    }

    [Fact]
    public void Generate_AppendsWarningsAsTrailingNotesAfterABlankSeparatorRow()
    {
        var warning = "Row axis truncated to 250 members (configured limit).";
        var text = GenerateText(ExportTestFixtures.SimpleCrosstab(warnings: new[] { warning }));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        // header + 3 data rows + 1 note line (the blank separator row collapses away under
        // RemoveEmptyEntries, proving it really is an empty line, not stray content).
        Assert.Equal(5, lines.Length);
        Assert.Equal(warning, lines[^1]);
    }

    [Fact]
    public void Generate_NoWarnings_EmitsNoTrailingNotesSection()
    {
        var text = GenerateText(ExportTestFixtures.SimpleCrosstab());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(4, lines.Length);
    }

    // Real 2-field COLUMN axis (Country > City) with a per-country subtotal AND a grand
    // total, plus 2 measures -- proves the nested-column-header flattening (a flat label
    // repeated per column-axis member per measure column, "Total"/"Grand Total" boundary
    // labeling on the COLUMN side) produces headers and data rows whose column counts
    // match exactly, with every column uniquely identifiable from the 3-row header stack.
    [Fact]
    public void Generate_FlattensATwoFieldColumnAxis_WithSubtotalAndGrandTotal_HeadersAndDataAlign()
    {
        var text = GenerateText(ExportTestFixtures.ColumnAxisWithSubtotalsAndGrandTotal());
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(5, lines.Length);

        // Header row 1: Country, repeated per measure column (2) per column-axis member (6).
        Assert.Equal(
            ",USA,USA,USA,USA,USA,USA,Canada,Canada,Canada,Canada,Grand Total,Grand Total",
            lines[0]);

        // Header row 2: City, with "Total" for the per-country subtotal boundary (city
        // rolled up, country not) and "Grand Total" for the fully-rolled-up member.
        Assert.Equal(
            ",Chicago,Chicago,NYC,NYC,Total,Total,Toronto,Toronto,Total,Total,Grand Total,Grand Total",
            lines[1]);

        // Header row 3: row-field caption, then measure captions repeated per column-axis member.
        Assert.Equal(
            "Product,Total Sales,Units,Total Sales,Units,Total Sales,Units,Total Sales,Units,Total Sales,Units,Total Sales,Units",
            lines[2]);

        // Data rows: leading row-field label, then one cell per measure per column-axis
        // member, in the exact same column order as the header rows above -- each column
        // is unambiguous (Country + City + measure caption) and lines up 1:1.
        Assert.Equal(
            "Bikes,$100.00,10,$200.00,20,$300.00,30,$50.00,5,$50.00,5,$350.00,35",
            lines[3]);
        Assert.Equal(
            "Helmets,$40.00,4,$60.00,6,$100.00,10,$20.00,2,$20.00,2,$120.00,12",
            lines[4]);

        // Column counts never diverge between the header stack and any data row.
        var headerColumnCount = lines[2].Split(',').Length;
        foreach (var dataLine in lines.Skip(3))
        {
            Assert.Equal(headerColumnCount, dataLine.Split(',').Length);
        }
    }

    // CWE-1236 / OWASP CSV Injection (AC-13 release blocker): a caption or a formatted
    // measure display value is authorized SSAS business data, not an app-controlled
    // constant (see CrosstabExportGrid.Build), so any of it can legitimately start with a
    // formula/DDE trigger character. RFC 4180 quoting alone does not stop Excel from
    // evaluating such a field as a formula, so EscapeField must prepend a neutralizing
    // leading apostrophe BEFORE applying RFC 4180 quoting -- these assert the exact,
    // fully-escaped field (not just "a prefix exists somewhere"), proving the neutralizing
    // prefix and RFC 4180 quoting compose correctly together.
    [Theory]
    [InlineData("=1+1", "'=1+1")]
    [InlineData("+SUM(A1)", "'+SUM(A1)")]
    [InlineData("@cmd|'/C calc'!A1", "'@cmd|'/C calc'!A1")]
    [InlineData("\tfoo", "'\tfoo")]
    public void Generate_NeutralizesFormulaTriggerCharacters_InCaptionsAndValues_WhenNoRfc4180QuotingIsOtherwiseNeeded(
        string raw, string expectedEscapedField)
    {
        var text = GenerateText(SingleCellCrosstab(caption: raw, measureDisplay: raw));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        // One data row: the row's own caption field, then the single measure's display
        // value field, both built from the same raw trigger-character string.
        Assert.Equal($"{expectedEscapedField},{expectedEscapedField}", lines[1]);
    }

    [Fact]
    public void Generate_NeutralizesALeadingMinusSign_OnARealisticNegativeFormattedMeasureValue()
    {
        // "-1,234.00" is exactly the shape a real negative-formatted currency/number
        // measure produces (thousands separator + 2 decimals) -- the comma also means this
        // simultaneously exercises the interaction between the neutralizing prefix and RFC
        // 4180 comma-triggered quoting: the prefix must be applied first, and the already-
        // prefixed content is what gets quoted.
        var text = GenerateText(SingleCellCrosstab(caption: "Q1", measureDisplay: "-1,234.00"));
        var lines = text.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("Q1,\"'-1,234.00\"", lines[1]);
    }

    [Fact]
    public void Generate_NeutralizesALeadingCarriageReturn_AndStillAppliesRfc4180QuotingForIt()
    {
        // A leading CR is simultaneously a formula/DDE trigger character AND an RFC 4180
        // quote trigger (line break) -- asserted against the full decoded text rather than
        // by splitting on "\r\n", since the embedded lone \r here is not itself a "\r\n"
        // line terminator and must be preserved raw, inside the quotes, exactly as RFC 4180
        // requires for an embedded line break.
        var text = GenerateText(SingleCellCrosstab(caption: "Q1", measureDisplay: "\rfoo"));
        var expected = "Category,Total Sales\r\nQ1,\"'\rfoo\"\r\n";

        Assert.Equal(expected, text);
    }

    // One row axis member (no subtotal/grand total), one column axis member, one measure --
    // isolates a single caption field and a single measure display field so the exact
    // escaped CSV output for each is unambiguous.
    private static SsasStudio.Domain.Query.QueryResult SingleCellCrosstab(string caption, string measureDisplay) =>
        SsasStudio.Domain.Query.QueryResult.WithoutRequestContext(
            "known-connection",
            "fingerprint",
            TimeSpan.Zero,
            new List<SsasStudio.Domain.Query.AxisFieldDescriptor> { new("column::Product::Category", "Category", "string") },
            Array.Empty<SsasStudio.Domain.Query.AxisFieldDescriptor>(),
            new List<SsasStudio.Domain.Query.MeasureDescriptor> { new("measure::Product::Total Sales", "Total Sales", "decimal", null) },
            new List<SsasStudio.Domain.Query.AxisMember>
            {
                new(new string?[] { caption }, new string?[] { caption }, false, false, new[] { false }),
            },
            new List<SsasStudio.Domain.Query.AxisMember>
            {
                new(Array.Empty<string?>(), Array.Empty<string?>(), false, false, Array.Empty<bool>()),
            },
            new List<IReadOnlyList<IReadOnlyList<SsasStudio.Domain.Query.CellValue>>>
            {
                new List<IReadOnlyList<SsasStudio.Domain.Query.CellValue>>
                {
                    new List<SsasStudio.Domain.Query.CellValue> { new(0m, measureDisplay, false) },
                },
            },
            Array.Empty<string>(),
            false,
            false);

    private string GenerateText(SsasStudio.Domain.Query.QueryResult result)
    {
        var bytes = _generator.Generate(result);
        var decoded = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetString(bytes);
        var byteOrderMark = (char)0xFEFF;
        return decoded.TrimStart(byteOrderMark);
    }
}
