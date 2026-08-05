using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class MemberSearchDaxBuilderTests
{
    [Fact]
    public void Build_NoSearchText_TopNOverFilteredValues_NoContainsString()
    {
        var dax = MemberSearchDaxBuilder.Build("Product Category", "Product Category Name", "string", null, 51);

        Assert.StartsWith("EVALUATE\nTOPN(\n    51,", dax);
        Assert.Contains("VALUES('Product Category'[Product Category Name])", dax);
        Assert.Contains("NOT ISBLANK('Product Category'[Product Category Name])", dax);
        Assert.DoesNotContain("CONTAINSSTRING", dax);
    }

    [Fact]
    public void Build_StringColumnWithSearchText_AddsContainsStringWithSerializedLiteral()
    {
        var dax = MemberSearchDaxBuilder.Build("Product", "Name", "string", "road", 11);

        Assert.Contains("CONTAINSSTRING('Product'[Name], \"road\")", dax);
    }

    [Fact]
    public void Build_SearchTextWithEmbeddedQuote_DoublesQuoteViaDaxLiteralSerializer_NeverConcatenatedRaw()
    {
        var dax = MemberSearchDaxBuilder.Build("Product", "Name", "string", "O'Brien\" rig", 11);

        // The literal must be produced by DaxLiteralSerializer's doubling rule, not a raw
        // interpolation: an embedded double quote must be escaped by doubling.
        Assert.Contains("CONTAINSSTRING('Product'[Name], \"O'Brien\"\" rig\")", dax);
    }

    [Fact]
    public void Build_NonStringColumn_IgnoresSearchTextServerSide_NoContainsString()
    {
        var dax = MemberSearchDaxBuilder.Build("Date", "Calendar Year", "int64", "2020", 11);

        Assert.DoesNotContain("CONTAINSSTRING", dax);
        Assert.Contains("VALUES('Date'[Calendar Year])", dax);
    }

    [Fact]
    public void Build_ColumnNameWithBracket_EscapedByDoubling()
    {
        var dax = MemberSearchDaxBuilder.Build("Table", "Weird ] Name", "string", null, 5);

        Assert.Contains("'Table'[Weird ]] Name]", dax);
    }
}
