using SsasStudio.Domain.Export;
using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

// CrosstabExportGrid.Build is a public static utility shared by CsvExportGenerator and
// XlsxExportGenerator, with no guard of its own against a zero-measure QueryResult (the
// live API path can never reach it that way -- AnalysisValidator rejects zero-measure
// analyses before a QueryResult with 0 measures can exist -- but a reused caller of this
// public utility could). Fix 3: header rows and data rows must never disagree on column
// count, even when Measures is empty.
public sealed class CrosstabExportGridTests
{
    [Fact]
    public void Build_WithZeroMeasures_DataRowColumnCountMatchesHeaderRowColumnCount()
    {
        var result = QueryResult.WithoutRequestContext(
            "known-connection",
            "fingerprint",
            TimeSpan.Zero,
            new List<AxisFieldDescriptor> { new("column::Product::Category", "Category", "string") },
            Array.Empty<AxisFieldDescriptor>(),
            Array.Empty<MeasureDescriptor>(),
            new List<AxisMember>
            {
                new(new string?[] { "Bikes" }, new string?[] { "Bikes" }, false, false, new[] { false }),
            },
            // Two column-axis members, each with no measures underneath -- exercises the
            // "columnsPerMember = Math.Max(measures.Count, 1) = 1 column per member" header
            // reservation against the data-row loop that must now match it.
            new List<AxisMember>
            {
                new(new string?[] { "North" }, new string?[] { "North" }, false, false, new[] { false }),
                new(new string?[] { "South" }, new string?[] { "South" }, false, false, new[] { false }),
            },
            new List<IReadOnlyList<IReadOnlyList<CellValue>>>
            {
                new List<IReadOnlyList<CellValue>> { Array.Empty<CellValue>(), Array.Empty<CellValue>() },
            },
            Array.Empty<string>(),
            false,
            false);

        var grid = CrosstabExportGrid.Build(result);

        var headerColumnCount = grid.HeaderRows[^1].Count;
        foreach (var dataRow in grid.DataRows)
        {
            Assert.Equal(headerColumnCount, dataRow.Count);
        }

        // 1 row field + 2 column-axis members * 1 (Math.Max(0, 1)) reserved column each.
        Assert.Equal(3, headerColumnCount);
    }
}
