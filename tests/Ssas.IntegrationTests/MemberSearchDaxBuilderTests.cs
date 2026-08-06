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

    // Numeric/datetime columns now search too (real gap: a user searching a numeric
    // "Product Id" column's member values via the Model Explorer's own search box saw the
    // text box accept input but the list never actually narrow -- silently indistinguishable
    // from a broken search from the user's perspective, even though it was the documented,
    // scoped v1 behavior). FORMAT(...) makes the value into text CONTAINSSTRING can search,
    // same substring semantics as a string column.
    [Theory]
    [InlineData("int64", "General Number")]
    [InlineData("double", "General Number")]
    [InlineData("decimal", "General Number")]
    [InlineData("datetime", "General Date")]
    public void Build_NumericOrDateColumnWithSearchText_WrapsInFormatBeforeContainsString(string dataType, string formatName)
    {
        var dax = MemberSearchDaxBuilder.Build("Date", "Calendar Year", dataType, "2020", 11);

        Assert.Contains($"CONTAINSSTRING(FORMAT('Date'[Calendar Year], \"{formatName}\"), \"2020\")", dax);
    }

    [Fact]
    public void Build_BooleanColumn_IgnoresSearchTextServerSide_NoContainsString()
    {
        var dax = MemberSearchDaxBuilder.Build("Customer", "Owns House", "boolean", "true", 11);

        Assert.DoesNotContain("CONTAINSSTRING", dax);
        Assert.Contains("VALUES('Customer'[Owns House])", dax);
    }

    [Fact]
    public void Build_NoSearchText_NumericColumn_NoContainsStringRegardlessOfType()
    {
        var dax = MemberSearchDaxBuilder.Build("Date", "Calendar Year", "int64", null, 11);

        Assert.DoesNotContain("CONTAINSSTRING", dax);
    }

    [Fact]
    public void Build_ColumnNameWithBracket_EscapedByDoubling()
    {
        var dax = MemberSearchDaxBuilder.Build("Table", "Weird ] Name", "string", null, 5);

        Assert.Contains("'Table'[Weird ]] Name]", dax);
    }
}
