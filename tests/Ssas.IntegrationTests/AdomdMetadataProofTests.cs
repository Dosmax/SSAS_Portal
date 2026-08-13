using Microsoft.Extensions.Logging.Abstractions;
using SsasStudio.Domain.Metadata;
using SsasStudio.Infrastructure.Ssas.Metadata;

namespace SsasStudio.Ssas.IntegrationTests;

// Requires a reachable local SSAS instance hosting "Adventure Works Internet Sales"
// (see docs/tasks/TASK-0001, "Context already gathered"). Proves acceptance criterion
// "ASP.NET Core proof opens ADOMD.NET connection to a controlled non-production model"
// under the process identity only; the per-user delegation path is exercised by
// RlsOlsTwoIdentityProofTests once a second identity/environment is available.
[Trait("Category", "RequiresSsas")]
public sealed class AdomdMetadataProofTests
{
    [Fact]
    public async Task GetMetadataAsync_ReturnsAtLeastOneVisibleTable()
    {
        var service = new AdomdSsasMetadataService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdSsasMetadataService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var metadata = await service.GetMetadataAsync(context, CancellationToken.None);

        Assert.False(string.IsNullOrWhiteSpace(metadata.CubeName));
        Assert.NotEmpty(metadata.Tables);
        Assert.Contains(metadata.Tables, t => t.IsVisible);

        // Regression: MDSCHEMA_DIMENSIONS returns one row per dimension per cube/
        // perspective context, not one row per dimension. AdomdSsasMetadataService must
        // deduplicate by name; a naive projection duplicated every table exposed through
        // more than one context (all but one table in Adventure Works Internet Sales).
        var duplicateNames = metadata.Tables
            .GroupBy(t => t.Name, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToList();
        Assert.True(duplicateNames.Count == 0, $"Duplicate table names: {string.Join(", ", duplicateNames)}");

        // Same root cause applies to MDSCHEMA_HIERARCHIES (columns) and MDSCHEMA_MEASURES
        // (measures): each returns one row per item per cube/perspective context too.
        foreach (var table in metadata.Tables)
        {
            var duplicateColumns = table.Columns
                .GroupBy(c => c.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.True(duplicateColumns.Count == 0, $"Duplicate columns in '{table.Name}': {string.Join(", ", duplicateColumns)}");

            var duplicateMeasures = table.Measures
                .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.True(duplicateMeasures.Count == 0, $"Duplicate measures in '{table.Name}': {string.Join(", ", duplicateMeasures)}");
        }
    }

    // TASK-0003 regression: AdomdSsasMetadataService now sources columns/measures from
    // TMSCHEMA_COLUMNS/TMSCHEMA_MEASURES (Tabular Object Model DMVs) via
    // TabularDataTypeMapper instead of hard-coding every column's DataType to "string".
    // This asserts (a) every reported DataType is one of the fixed vocabulary values, and
    // (b) the mapping is not a no-op: at least one known-numeric column/measure in
    // Adventure Works Internet Sales resolves to a non-"string" type.
    [Fact]
    public async Task GetMetadataAsync_ColumnAndMeasureDataTypes_UseFixedVocabulary_AndAreNotAllString()
    {
        var service = new AdomdSsasMetadataService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdSsasMetadataService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var metadata = await service.GetMetadataAsync(context, CancellationToken.None);

        var vocabulary = new HashSet<string>(StringComparer.Ordinal)
        {
            "string", "int64", "double", "decimal", "datetime", "boolean"
        };

        var allColumns = metadata.Tables.SelectMany(t => t.Columns).ToList();
        var allMeasures = metadata.Tables.SelectMany(t => t.Measures).ToList();

        Assert.NotEmpty(allColumns);
        Assert.NotEmpty(allMeasures);

        Assert.All(allColumns, c => Assert.Contains(c.DataType, vocabulary));
        Assert.All(allMeasures, m => Assert.Contains(m.DataType, vocabulary));

        // Cross-check known-numeric objects so a lazy "always string" (or "always the
        // first switch arm") implementation would fail this test. "Internet Sales" holds
        // several currency (decimal) and count (int64) measures; "Date" has an Int64
        // "Calendar Year" column.
        var internetSalesTable = metadata.Tables.Single(t => t.Name == "Internet Sales");
        Assert.Contains(internetSalesTable.Measures, m => m.Name == "Internet Total Sales" && m.DataType == "decimal");
        Assert.Contains(internetSalesTable.Measures, m => m.Name == "Internet Total Units" && m.DataType == "int64");
        Assert.Contains(internetSalesTable.Measures.Where(m => m.DataType == "decimal"), m => m.FormatString != null);

        var dateTable = metadata.Tables.Single(t => t.Name == "Date");
        Assert.Contains(dateTable.Columns, c => c.Name == "Calendar Year" && c.DataType == "int64");
        Assert.Contains(dateTable.Columns, c => c.Name == "Date" && c.DataType == "datetime");

        // A previous hard-coded implementation always returned "string" for every column;
        // this is the concrete regression guard for that bug.
        Assert.Contains(allColumns, c => c.DataType != "string");
    }

    // TASK-0017: TMSCHEMA_HIERARCHIES/TMSCHEMA_LEVELS round-trip proof against the real
    // local instance. Empirically confirmed (architect discovery, see docs/tasks/
    // TASK-0017): Adventure Works Internet Sales' "Date" table has both a "Calendar" and a
    // "Fiscal" natural hierarchy, each with a level literally named "Year" resolving to a
    // DIFFERENT underlying column ("Calendar Year" vs "Fiscal Year") -- the concrete proof
    // that the level object ID scheme (level::Table::Hierarchy::Level, 4 segments) is
    // necessary, not cosmetic: a 3-segment "level::Date::Year" ID would be ambiguous.
    [Fact]
    public async Task GetMetadataAsync_HierarchiesAndLevels_ResolveToDistinctUnderlyingColumns()
    {
        var service = new AdomdSsasMetadataService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdSsasMetadataService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        var metadata = await service.GetMetadataAsync(context, CancellationToken.None);

        var dateTable = metadata.Tables.Single(t => t.Name == "Date");
        Assert.NotEmpty(dateTable.Hierarchies);

        var calendarHierarchy = dateTable.Hierarchies.Single(h => h.Name == "Calendar");
        var fiscalHierarchy = dateTable.Hierarchies.Single(h => h.Name == "Fiscal");
        Assert.True(calendarHierarchy.IsVisible);
        Assert.True(fiscalHierarchy.IsVisible);

        var calendarYear = calendarHierarchy.Levels.Single(l => l.Name == "Year");
        var fiscalYear = fiscalHierarchy.Levels.Single(l => l.Name == "Year");

        Assert.Equal("Calendar Year", calendarYear.ColumnName);
        Assert.Equal("Fiscal Year", fiscalYear.ColumnName);
        Assert.NotEqual(calendarYear.ColumnName, fiscalYear.ColumnName);

        // DataType is copied straight from the resolved column. VISIBILITY IS NOT, since
        // TASK-0023: a level follows its hierarchy's flag alone, so a level over a hidden
        // column stays visible. Adventure Works has no hierarchy level over a hidden column,
        // so this fixture cannot demonstrate the divergence -- asserting equality here would
        // pass by coincidence and read as though the old fold were still in force. The
        // divergence is proven offline instead, in ColumnAuthorizationTests and
        // MetadataResponseMapperTests, and against the corporate model in the task file.
        var calendarYearColumn = dateTable.Columns.Single(c => c.Name == "Calendar Year");
        Assert.Equal(calendarYearColumn.DataType, calendarYear.DataType);
        Assert.Equal(calendarHierarchy.IsVisible, calendarYear.IsVisible);

        // Same duplication-per-cube/perspective-context root cause as tables/columns/
        // measures (see the matching regression comment above): every hierarchy and level
        // name within one table must be unique after AdomdSsasMetadataService's own
        // dedup/resolution, not just "mostly" unique.
        foreach (var table in metadata.Tables)
        {
            var duplicateHierarchies = table.Hierarchies
                .GroupBy(h => h.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToList();
            Assert.True(duplicateHierarchies.Count == 0, $"Duplicate hierarchies in '{table.Name}': {string.Join(", ", duplicateHierarchies)}");

            foreach (var hierarchy in table.Hierarchies)
            {
                var duplicateLevels = hierarchy.Levels
                    .GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
                    .Where(g => g.Count() > 1)
                    .Select(g => g.Key)
                    .ToList();
                Assert.True(duplicateLevels.Count == 0, $"Duplicate levels in '{table.Name}.{hierarchy.Name}': {string.Join(", ", duplicateLevels)}");
            }
        }
    }

    [Fact]
    public async Task GetMetadataAsync_HonorsCancellation()
    {
        var service = new AdomdSsasMetadataService(
            new FakeCallerIdentityAccessor(),
            NullLogger<AdomdSsasMetadataService>.Instance);

        var context = LocalSsasFixture.BuildContext(Guid.NewGuid().ToString("n"));

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => service.GetMetadataAsync(context, cts.Token));
    }
}
