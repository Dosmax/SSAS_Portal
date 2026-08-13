using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class ColumnAuthorizationTests
{
    private static ModelMetadata Metadata() => new(
        "test-model",
        "TestCube",
        new List<TableMetadata>
        {
            new(
                "Product",
                true,
                new List<ColumnMetadata>
                {
                    new("Category", "string", true),
                    new("Hidden Column", "string", false)
                },
                new List<MeasureMetadata> { new("Total Sales", true, "decimal", "$#,0.00") },
                Array.Empty<HierarchyMetadata>()),
            new(
                "Hidden Table",
                false,
                new List<ColumnMetadata> { new("Anything", "string", true) },
                Array.Empty<MeasureMetadata>(),
                Array.Empty<HierarchyMetadata>())
        },
        DateTimeOffset.UtcNow);

    [Fact]
    public void Resolve_VisibleColumn_ReturnsTableColumnAndDataType()
    {
        var resolved = ColumnAuthorization.Resolve(Metadata(), "column::Product::Category");

        Assert.NotNull(resolved);
        Assert.Equal("Product", resolved!.TableName);
        Assert.Equal("Category", resolved.ColumnName);
        Assert.Equal("string", resolved.DataType);
    }

    [Fact]
    public void Resolve_HiddenColumn_ReturnsNull()
    {
        Assert.Null(ColumnAuthorization.Resolve(Metadata(), "column::Product::Hidden Column"));
    }

    [Fact]
    public void Resolve_ColumnOnHiddenTable_ReturnsNull()
    {
        Assert.Null(ColumnAuthorization.Resolve(Metadata(), "column::Hidden Table::Anything"));
    }

    [Fact]
    public void Resolve_UnknownColumn_ReturnsNull()
    {
        Assert.Null(ColumnAuthorization.Resolve(Metadata(), "column::Product::DoesNotExist"));
    }

    [Fact]
    public void Resolve_MeasureObjectId_ReturnsNull_MeasuresAreNotFilterable()
    {
        Assert.Null(ColumnAuthorization.Resolve(Metadata(), "measure::Product::Total Sales"));
    }

    [Fact]
    public void Resolve_MalformedObjectId_ReturnsNull()
    {
        Assert.Null(ColumnAuthorization.Resolve(Metadata(), "not-a-valid-object-id"));
    }

    // --- TASK-0023: a level is browsed by its own identity ---------------------------
    //
    // Model authors hide a level's underlying column precisely because the hierarchy is the
    // intended way in. Browsing used to require that column's own identifier, which both
    // failed on those levels and forced the browser to know the physical name. The level
    // carries the authorization now, and the column is resolved here.

    private static ModelMetadata MetadataWithHierarchies() => new(
        "test-model",
        "TestCube",
        new List<TableMetadata>
        {
            new(
                "Fiscal Period",
                true,
                new List<ColumnMetadata>
                {
                    new("Fiscal Year Name", "string", true),
                    // Hidden, and the target of a visible hierarchy level -- the shape that
                    // covers 19 of 86 levels on the corporate model.
                    new("Period", "int64", false)
                },
                Array.Empty<MeasureMetadata>(),
                new List<HierarchyMetadata>
                {
                    new(
                        "All FYs",
                        true,
                        new List<LevelMetadata> { new("Period", true, 0, "Period", "int64") }),
                    new(
                        "Hidden Hierarchy",
                        false,
                        new List<LevelMetadata> { new("Period", true, 0, "Period", "int64") })
                }),
            new(
                "Hidden Table",
                false,
                new List<ColumnMetadata> { new("Period", "int64", true) },
                Array.Empty<MeasureMetadata>(),
                new List<HierarchyMetadata>
                {
                    new("Any", true, new List<LevelMetadata> { new("Period", true, 0, "Period", "int64") })
                })
        },
        DateTimeOffset.UtcNow);

    [Fact]
    public void Resolve_LevelOverAHiddenColumn_ResolvesToThatColumn()
    {
        var resolved = ColumnAuthorization.Resolve(MetadataWithHierarchies(), "level::Fiscal Period::All FYs::Period");

        Assert.NotNull(resolved);
        Assert.Equal("Fiscal Period", resolved!.TableName);
        Assert.Equal("Period", resolved.ColumnName);
        Assert.Equal("int64", resolved.DataType);
    }

    [Fact]
    public void Resolve_HiddenColumnByItsOwnIdentifier_StillReturnsNull()
    {
        // The level widened nothing: naming the physical column directly is still refused,
        // which is what stops the level path being used to reach an arbitrary hidden column.
        var resolved = ColumnAuthorization.Resolve(MetadataWithHierarchies(), "column::Fiscal Period::Period");

        Assert.Null(resolved);
    }

    [Fact]
    public void Resolve_LevelInAHiddenHierarchy_ReturnsNull()
    {
        var resolved = ColumnAuthorization.Resolve(MetadataWithHierarchies(), "level::Fiscal Period::Hidden Hierarchy::Period");

        Assert.Null(resolved);
    }

    [Fact]
    public void Resolve_LevelInAHiddenTable_ReturnsNull()
    {
        var resolved = ColumnAuthorization.Resolve(MetadataWithHierarchies(), "level::Hidden Table::Any::Period");

        Assert.Null(resolved);
    }

    [Fact]
    public void Resolve_UnknownHierarchyOrLevel_ReturnsNull()
    {
        var metadata = MetadataWithHierarchies();

        // Unknown and unauthorized collapse into one answer, same as the column path -- no
        // existence oracle for hierarchies either.
        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::Fiscal Period::No Such Hierarchy::Period"));
        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::Fiscal Period::All FYs::No Such Level"));
    }

    [Fact]
    public void Resolve_MalformedLevelIdentifier_ReturnsNull()
    {
        var metadata = MetadataWithHierarchies();

        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::Fiscal Period::All FYs"));
        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::Fiscal Period::All FYs::Period::Extra"));
        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::::All FYs::Period"));
        Assert.Null(ColumnAuthorization.Resolve(metadata, "level::Fiscal Period::All FYs::"));
    }

    [Fact]
    public void Resolve_SameLevelNameInTwoHierarchies_ResolvesEachToItsOwnColumn()
    {
        // The hierarchy segment is load-bearing: one table can carry two hierarchies whose
        // levels share a name and resolve to different columns.
        var metadata = new ModelMetadata(
            "test-model",
            "TestCube",
            new List<TableMetadata>
            {
                new(
                    "Date",
                    true,
                    new List<ColumnMetadata>
                    {
                        new("CalendarYear", "int64", false),
                        new("FiscalYear", "int64", false)
                    },
                    Array.Empty<MeasureMetadata>(),
                    new List<HierarchyMetadata>
                    {
                        new("Calendar", true, new List<LevelMetadata> { new("Year", true, 0, "CalendarYear", "int64") }),
                        new("Fiscal", true, new List<LevelMetadata> { new("Year", true, 0, "FiscalYear", "int64") })
                    })
            },
            DateTimeOffset.UtcNow);

        Assert.Equal("CalendarYear", ColumnAuthorization.Resolve(metadata, "level::Date::Calendar::Year")!.ColumnName);
        Assert.Equal("FiscalYear", ColumnAuthorization.Resolve(metadata, "level::Date::Fiscal::Year")!.ColumnName);
    }
}
