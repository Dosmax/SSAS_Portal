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
}
