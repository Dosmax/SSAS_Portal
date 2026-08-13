using SsasStudio.Api.Contracts.Metadata;
using SsasStudio.Domain.Metadata;

namespace SsasStudio.Api.IntegrationTests;

/// <summary>
/// TASK-0023 slice B. The public contract's promise is that everything received is usable:
/// hidden objects are absent rather than flagged. That promise is only as good as this
/// mapper, so it is asserted here directly rather than inferred from one endpoint's body.
/// </summary>
public sealed class MetadataResponseMapperTests
{
    private const string HiddenColumn = "Category Sort Order";

    private static ModelMetadata Metadata() => new(
        "model-1",
        "TestCube",
        new List<TableMetadata>
        {
            new(
                "Product",
                true,
                new List<ColumnMetadata>
                {
                    new("Category", "string", true, SortByColumnName: HiddenColumn),
                    new(HiddenColumn, "int64", false)
                },
                new List<MeasureMetadata>
                {
                    new("Total Sales", true, "decimal", "$#,0.00"),
                    new("Internal Cost", false, "decimal", null)
                },
                new List<HierarchyMetadata>
                {
                    new(
                        "Category Hierarchy",
                        true,
                        new List<LevelMetadata>
                        {
                            new("Category", true, 0, "Category", "string"),
                            // Defensive: the reader cannot currently produce a hidden level
                            // inside a visible hierarchy -- since TASK-0023 a level follows
                            // its hierarchy's flag, and an OLS-restricted column removes the
                            // level entirely rather than hiding it. This asserts the mapper's
                            // own filter holds anyway, so a future reader change cannot leak
                            // through it unnoticed.
                            new("Sort Order", false, 1, HiddenColumn, "int64")
                        }),
                    new(
                        "Hidden Hierarchy",
                        false,
                        new List<LevelMetadata> { new("Category", true, 0, "Category", "string") })
                }),
            new(
                "Hidden Table",
                false,
                new List<ColumnMetadata> { new("Anything", "string", true) },
                Array.Empty<MeasureMetadata>(),
                Array.Empty<HierarchyMetadata>())
        },
        DateTimeOffset.UtcNow);

    [Fact]
    public void ToResponse_OmitsHiddenTablesColumnsMeasuresHierarchiesAndLevels()
    {
        var response = MetadataResponseMapper.ToResponse(Metadata());

        var table = Assert.Single(response.Tables);
        Assert.Equal("Product", table.Name);

        Assert.Equal(new[] { "Category" }, table.Columns.Select(c => c.Name).ToArray());
        Assert.Equal(new[] { "Total Sales" }, table.Measures.Select(m => m.Name).ToArray());

        var hierarchy = Assert.Single(table.Hierarchies);
        Assert.Equal("Category Hierarchy", hierarchy.Name);
        Assert.Equal(new[] { "Category" }, hierarchy.Levels.Select(l => l.Name).ToArray());
    }

    [Fact]
    public void ToResponse_OmitsATableLeftWithNothingVisible()
    {
        var metadata = new ModelMetadata(
            "model-1",
            "TestCube",
            new List<TableMetadata>
            {
                // Visible table, but every child hidden: its name is the only thing it would
                // contribute, and the caller can act on none of it.
                new(
                    "Internal Staging",
                    true,
                    new List<ColumnMetadata> { new("Key", "int64", false) },
                    new List<MeasureMetadata> { new("Internal Cost", false, "decimal", null) },
                    new List<HierarchyMetadata>
                    {
                        new("Hidden Hierarchy", false, new List<LevelMetadata> { new("Key", true, 0, "Key", "int64") })
                    }),
                new(
                    "Product",
                    true,
                    new List<ColumnMetadata> { new("Category", "string", true) },
                    Array.Empty<MeasureMetadata>(),
                    Array.Empty<HierarchyMetadata>())
            },
            DateTimeOffset.UtcNow);

        var response = MetadataResponseMapper.ToResponse(metadata);

        Assert.Equal(new[] { "Product" }, response.Tables.Select(t => t.Name).ToArray());
    }

    [Fact]
    public void ToResponse_NeverNamesAHiddenColumn_NotEvenThroughALevelOrASortRelation()
    {
        var response = MetadataResponseMapper.ToResponse(Metadata());

        // Serialized and searched as text: the point is that the name is nowhere, whatever
        // property a regression might route it through.
        var json = System.Text.Json.JsonSerializer.Serialize(response);

        Assert.DoesNotContain(HiddenColumn, json, StringComparison.Ordinal);
        Assert.DoesNotContain("sortByColumnName", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("columnName", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void ToResponse_GivesALevelTheSamePhysicalKeyAsItsUnderlyingColumn()
    {
        var response = MetadataResponseMapper.ToResponse(Metadata());
        var table = response.Tables.Single();

        var column = table.Columns.Single(c => c.Name == "Category");
        var level = table.Hierarchies.Single().Levels.Single();

        // This equality IS the duplicate guard: without it a Level and its own Column could
        // both be placed on one axis.
        Assert.Equal(column.PhysicalKey, level.PhysicalKey);
    }

    [Fact]
    public void ToResponse_GivesDifferentColumnsDifferentPhysicalKeys()
    {
        var metadata = new ModelMetadata(
            "model-1",
            "TestCube",
            new List<TableMetadata>
            {
                new(
                    "Date",
                    true,
                    new List<ColumnMetadata> { new("CalendarYear", "int64", true), new("FiscalYear", "int64", true) },
                    Array.Empty<MeasureMetadata>(),
                    Array.Empty<HierarchyMetadata>()),
                // Same column name on another table: the key must separate them, or the guard
                // would refuse two genuinely different fields.
                new(
                    "Order Date",
                    true,
                    new List<ColumnMetadata> { new("CalendarYear", "int64", true) },
                    Array.Empty<MeasureMetadata>(),
                    Array.Empty<HierarchyMetadata>())
            },
            DateTimeOffset.UtcNow);

        var response = MetadataResponseMapper.ToResponse(metadata);
        var keys = response.Tables.SelectMany(t => t.Columns).Select(c => c.PhysicalKey).ToArray();

        Assert.Equal(3, keys.Length);
        Assert.Equal(3, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void PhysicalKey_DoesNotContainTheNamesItStandsFor()
    {
        // A key that embedded the name would defeat the whole point of removing it.
        var key = PhysicalKeyProtector.Compute("Fiscal Period", "CurrentPeriod");

        Assert.DoesNotContain("Fiscal", key, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Period", key, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Current", key, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PhysicalKey_SeparatesTheTableFromTheColumn()
    {
        // Concatenation without a separator would make ("AB","C") and ("A","BC") one field.
        Assert.NotEqual(
            PhysicalKeyProtector.Compute("AB", "C"),
            PhysicalKeyProtector.Compute("A", "BC"));
    }

    [Fact]
    public void PhysicalKey_IsStableWithinTheProcess()
    {
        // Two metadata fetches in one session must agree, or the guard would stop matching
        // a level to its column halfway through a user's work.
        Assert.Equal(
            PhysicalKeyProtector.Compute("Product", "Category"),
            PhysicalKeyProtector.Compute("Product", "Category"));
    }
}
