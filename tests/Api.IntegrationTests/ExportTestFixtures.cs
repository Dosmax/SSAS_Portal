using SsasStudio.Domain.Query;

namespace SsasStudio.Api.IntegrationTests;

// Pure Domain-layer fixtures/tests for the CSV/XLSX export generators (TASK-0015, AC-13).
// No dedicated Domain unit-test project exists yet in this repo (the existing precedent --
// SsasDaxCompilerTests, AnalysisValidatorTests, TypedValueFormatTests -- groups pure
// compiler-adjacent unit tests under tests/Ssas.IntegrationTests, alongside its live-SSAS
// proof tests). These live in tests/Api.IntegrationTests instead, since it already
// references SsasStudio.Domain transitively (via SsasStudio.Api) and is part of the
// `test_unit` validation command, which -- unlike tests/Ssas.IntegrationTests's
// `test_integration` -- never requires a reachable SSAS instance.
public static class ExportTestFixtures
{
    // One row field (Category), no column fields, one measure -- three row axis members:
    // two detail rows plus a grand total row (FieldIsRolledUp[0] = true).
    public static QueryResult SimpleCrosstab(
        string categoryA = "Bikes",
        string categoryB = "Accessories",
        IReadOnlyList<string>? warnings = null) => QueryResult.WithoutRequestContext(
        "known-connection",
        "fingerprint",
        TimeSpan.FromMilliseconds(5),
        new List<AxisFieldDescriptor> { new("column::Product::Category", "Category", "string") },
        Array.Empty<AxisFieldDescriptor>(),
        new List<MeasureDescriptor> { new("measure::Product::Total Sales", "Total Sales", "decimal", "$#,0.00") },
        new List<AxisMember>
        {
            new(new string?[] { categoryA }, new string?[] { categoryA }, false, false, new[] { false }),
            new(new string?[] { categoryB }, new string?[] { categoryB }, false, false, new[] { false }),
            new(new string?[] { null }, new string?[] { null }, true, true, new[] { true }),
        },
        new List<AxisMember> { new(Array.Empty<string?>(), Array.Empty<string?>(), false, false, Array.Empty<bool>()) },
        new List<IReadOnlyList<IReadOnlyList<CellValue>>>
        {
            new List<IReadOnlyList<CellValue>> { new List<CellValue> { new(1000m, "$1,000.00", false) } },
            new List<IReadOnlyList<CellValue>> { new List<CellValue> { new(500m, "$500.00", false) } },
            new List<IReadOnlyList<CellValue>> { new List<CellValue> { new(1500m, "$1,500.00", false) } },
        },
        warnings ?? Array.Empty<string>(),
        false,
        false);

    // Two row fields (Category, Subcategory), one row axis member where only the SECOND
    // field is rolled up (a partial subtotal, not a grand total) -- proves "Total" is used
    // instead of "Grand Total" for a non-grand subtotal boundary.
    public static QueryResult PartialSubtotalCrosstab() => QueryResult.WithoutRequestContext(
        "known-connection",
        "fingerprint",
        TimeSpan.Zero,
        new List<AxisFieldDescriptor>
        {
            new("column::Product::Category", "Category", "string"),
            new("column::Product::Subcategory", "Subcategory", "string"),
        },
        Array.Empty<AxisFieldDescriptor>(),
        new List<MeasureDescriptor> { new("measure::Product::Total Sales", "Total Sales", "decimal", null) },
        new List<AxisMember>
        {
            new(new string?[] { "Bikes", null }, new string?[] { "Bikes", null }, true, false, new[] { false, true }),
        },
        new List<AxisMember> { new(Array.Empty<string?>(), Array.Empty<string?>(), false, false, Array.Empty<bool>()) },
        new List<IReadOnlyList<IReadOnlyList<CellValue>>>
        {
            new List<IReadOnlyList<CellValue>> { new List<CellValue> { new(750m, "750", false) } },
        },
        Array.Empty<string>(),
        false,
        false);

    // Two-field COLUMN axis (Country, City) with a column-axis subtotal (per-country
    // "Total") and a grand total, plus 2 measures -- exercises the nested-column-header
    // flattening (repeated flat labels per column-axis member, subtotal/grand-total
    // labeling via AxisMember.FieldIsRolledUp on the COLUMN side) that CrosstabExportGrid
    // exists specifically to handle, which every other fixture's single synthetic
    // column-axis member never reaches. One row field (Product) with two detail row
    // members (no row-axis subtotal) keeps the row side simple so the column-axis
    // flattening is isolated as the thing under test.
    public static QueryResult ColumnAxisWithSubtotalsAndGrandTotal() => QueryResult.WithoutRequestContext(
        "known-connection",
        "fingerprint",
        TimeSpan.Zero,
        new List<AxisFieldDescriptor> { new("column::Product::Product", "Product", "string") },
        new List<AxisFieldDescriptor>
        {
            new("column::Geography::Country", "Country", "string"),
            new("column::Geography::City", "City", "string"),
        },
        new List<MeasureDescriptor>
        {
            new("measure::Sales::Total Sales", "Total Sales", "decimal", "$#,0.00"),
            new("measure::Sales::Units", "Units", "int", null),
        },
        new List<AxisMember>
        {
            new(new string?[] { "Bikes" }, new string?[] { "Bikes" }, false, false, new[] { false }),
            new(new string?[] { "Helmets" }, new string?[] { "Helmets" }, false, false, new[] { false }),
        },
        new List<AxisMember>
        {
            new(new string?[] { "USA", "Chicago" }, new string?[] { "USA", "Chicago" }, false, false, new[] { false, false }),
            new(new string?[] { "USA", "NYC" }, new string?[] { "USA", "NYC" }, false, false, new[] { false, false }),
            new(new string?[] { "USA", null }, new string?[] { "USA", null }, true, false, new[] { false, true }),
            new(new string?[] { "Canada", "Toronto" }, new string?[] { "Canada", "Toronto" }, false, false, new[] { false, false }),
            new(new string?[] { "Canada", null }, new string?[] { "Canada", null }, true, false, new[] { false, true }),
            new(new string?[] { null, null }, new string?[] { null, null }, true, true, new[] { true, true }),
        },
        new List<IReadOnlyList<IReadOnlyList<CellValue>>>
        {
            // Bikes: USA/Chicago, USA/NYC, USA/Total, Canada/Toronto, Canada/Total, Grand Total.
            new List<IReadOnlyList<CellValue>>
            {
                new List<CellValue> { new(100m, "$100.00", false), new(10, "10", false) },
                new List<CellValue> { new(200m, "$200.00", false), new(20, "20", false) },
                new List<CellValue> { new(300m, "$300.00", false), new(30, "30", false) },
                new List<CellValue> { new(50m, "$50.00", false), new(5, "5", false) },
                new List<CellValue> { new(50m, "$50.00", false), new(5, "5", false) },
                new List<CellValue> { new(350m, "$350.00", false), new(35, "35", false) },
            },
            // Helmets: same column order.
            new List<IReadOnlyList<CellValue>>
            {
                new List<CellValue> { new(40m, "$40.00", false), new(4, "4", false) },
                new List<CellValue> { new(60m, "$60.00", false), new(6, "6", false) },
                new List<CellValue> { new(100m, "$100.00", false), new(10, "10", false) },
                new List<CellValue> { new(20m, "$20.00", false), new(2, "2", false) },
                new List<CellValue> { new(20m, "$20.00", false), new(2, "2", false) },
                new List<CellValue> { new(120m, "$120.00", false), new(12, "12", false) },
            },
        },
        Array.Empty<string>(),
        false,
        false);
}
