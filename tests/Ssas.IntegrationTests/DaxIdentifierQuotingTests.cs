using SsasStudio.Infrastructure.Ssas.Dax;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class DaxIdentifierQuotingTests
{
    [Fact]
    public void QuoteTable_WrapsInSingleQuotes()
    {
        Assert.Equal("'Product'", DaxIdentifierQuoting.QuoteTable("Product"));
    }

    [Fact]
    public void QuoteTable_EscapesEmbeddedSingleQuote_ByDoubling()
    {
        Assert.Equal("'O''Brien''s Table'", DaxIdentifierQuoting.QuoteTable("O'Brien's Table"));
    }

    [Fact]
    public void QuoteBracket_EscapesEmbeddedCloseBracket_ByDoubling()
    {
        Assert.Equal("[Sales ]] Tax]", DaxIdentifierQuoting.QuoteBracket("Sales ] Tax"));
    }

    [Theory]
    [InlineData("EVALUATE")]
    [InlineData("SUMMARIZECOLUMNS")]
    [InlineData("TRUE")]
    [InlineData("BLANK")]
    public void QuoteBracket_TreatsDaxKeywordsAsOrdinaryText(string keywordLikeName)
    {
        Assert.Equal($"[{keywordLikeName}]", DaxIdentifierQuoting.QuoteBracket(keywordLikeName));
    }

    [Fact]
    public void QuoteColumn_ProducesTableThenBracketedColumn()
    {
        Assert.Equal("'Product'[Product Name]", DaxIdentifierQuoting.QuoteColumn("Product", "Product Name"));
    }

    [Fact]
    public void QuoteColumn_EscapesBothTableAndColumnIndependently()
    {
        Assert.Equal("'It''s a Table'[Cost ]] Margin]", DaxIdentifierQuoting.QuoteColumn("It's a Table", "Cost ] Margin"));
    }

    [Fact]
    public void QuoteMeasure_IsUnqualifiedBracket()
    {
        Assert.Equal("[Internet Total Sales]", DaxIdentifierQuoting.QuoteMeasure("Internet Total Sales"));
    }

    [Fact]
    public void QuoteMeasure_EscapesEmbeddedCloseBracket()
    {
        Assert.Equal("[Weird ]] Measure]", DaxIdentifierQuoting.QuoteMeasure("Weird ] Measure"));
    }

    [Fact]
    public void QuoteColumn_HandlesUnicodeNamesUnmodifiedExceptEscaping()
    {
        Assert.Equal("'客户'[名称]", DaxIdentifierQuoting.QuoteColumn("客户", "名称"));
    }

    [Fact]
    public void QuoteColumn_AdversarialInjectionAttempt_StaysInsideOneIdentifier()
    {
        // A name deliberately shaped like "close the identifier, inject a second DAX
        // statement" must round-trip as inert bracket/quote-escaped text, never as
        // syntactically separate DAX.
        var maliciousColumnName = "X] , \"pwned\", [Y";

        var result = DaxIdentifierQuoting.QuoteColumn("Table", maliciousColumnName);

        Assert.Equal("'Table'[X]] , \"pwned\", [Y]", result);
        // The escaped form must contain no un-doubled ']' other than the final closer.
        var innerContent = result[(result.IndexOf('[') + 1)..result.LastIndexOf(']')];
        AssertNoUnescapedCloseBracket(innerContent);
    }

    private static void AssertNoUnescapedCloseBracket(string content)
    {
        var i = 0;
        while (i < content.Length)
        {
            if (content[i] == ']')
            {
                Assert.True(i + 1 < content.Length && content[i + 1] == ']', "Found an un-doubled ']' inside escaped identifier content.");
                i += 2;
            }
            else
            {
                i++;
            }
        }
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void QuoteTable_RejectsNullOrEmpty(string? tableName)
    {
        Assert.ThrowsAny<ArgumentException>(() => DaxIdentifierQuoting.QuoteTable(tableName!));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public void QuoteBracket_RejectsNullOrEmpty(string? name)
    {
        Assert.ThrowsAny<ArgumentException>(() => DaxIdentifierQuoting.QuoteBracket(name!));
    }
}
