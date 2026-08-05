using SsasStudio.Infrastructure.Ssas.Metadata;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class TabularDataTypeMapperTests
{
    [Theory]
    [InlineData(2, "string")]
    [InlineData(6, "int64")]
    [InlineData(8, "double")]
    [InlineData(9, "datetime")]
    [InlineData(10, "decimal")]
    [InlineData(11, "boolean")]
    public void Map_KnownCodes_ReturnFixedVocabulary(int code, string expected)
    {
        Assert.Equal(expected, TabularDataTypeMapper.Map(code));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)] // Automatic must go through ResolveEffective, not Map directly.
    [InlineData(17)] // Binary
    [InlineData(19)] // Variant
    [InlineData(999)]
    public void Map_UnmappedCodes_Throw(int code)
    {
        var ex = Assert.Throws<UnmappedTabularDataTypeException>(() => TabularDataTypeMapper.Map(code));
        Assert.Equal(code, ex.TomDataType);
    }

    [Fact]
    public void ResolveEffective_UsesExplicitCode_WhenNotAutomatic()
    {
        Assert.Equal("int64", TabularDataTypeMapper.ResolveEffective(explicitDataType: 6, inferredDataType: 2));
    }

    [Fact]
    public void ResolveEffective_FallsBackToInferredCode_WhenExplicitIsAutomatic()
    {
        Assert.Equal("string", TabularDataTypeMapper.ResolveEffective(explicitDataType: TabularDataTypeMapper.Automatic, inferredDataType: 2));
    }

    [Fact]
    public void ResolveEffective_ThrowsWhenInferredFallbackIsAlsoUnmapped()
    {
        Assert.Throws<UnmappedTabularDataTypeException>(() => TabularDataTypeMapper.ResolveEffective(TabularDataTypeMapper.Automatic, inferredDataType: 19));
    }
}
