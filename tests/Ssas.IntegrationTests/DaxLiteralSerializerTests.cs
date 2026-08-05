using SsasStudio.Infrastructure.Ssas.Dax;

namespace SsasStudio.Ssas.IntegrationTests;

public sealed class DaxLiteralSerializerTests
{
    [Fact]
    public void Serialize_String_WrapsInDoubleQuotes()
    {
        Assert.Equal("\"Bikes\"", DaxLiteralSerializer.Serialize("string", "Bikes"));
    }

    [Fact]
    public void Serialize_String_EscapesEmbeddedDoubleQuote_ByDoubling()
    {
        Assert.Equal("\"He said \"\"hi\"\"\"", DaxLiteralSerializer.Serialize("string", "He said \"hi\""));
    }

    [Fact]
    public void Serialize_String_AdversarialInjectionAttempt_StaysInsideOneStringLiteral()
    {
        // Attempts to close the string and append a second DAX statement/expression must
        // be neutralized entirely by quote-doubling, never executed as separate DAX.
        var malicious = "\", 1)) // EVALUATE ROW(\"pwned";

        var serialized = DaxLiteralSerializer.Serialize("string", malicious);

        Assert.StartsWith("\"", serialized);
        Assert.EndsWith("\"", serialized);
        AssertNoUnescapedDoubleQuote(serialized[1..^1]);
    }

    [Fact]
    public void Serialize_String_HandlesUnicodeAndBrackets()
    {
        var value = "客户[Name] ' O'Brien";
        Assert.Equal("\"客户[Name] ' O'Brien\"", DaxLiteralSerializer.Serialize("string", value));
    }

    [Fact]
    public void Serialize_String_DaxKeyword_TreatedAsOrdinaryText()
    {
        Assert.Equal("\"EVALUATE\"", DaxLiteralSerializer.Serialize("string", "EVALUATE"));
    }

    [Fact]
    public void Serialize_String_EmptyValue_ProducesEmptyStringLiteral()
    {
        Assert.Equal("\"\"", DaxLiteralSerializer.Serialize("string", ""));
    }

    [Theory]
    [InlineData("42", "42")]
    [InlineData("-7", "-7")]
    [InlineData("0", "0")]
    public void Serialize_Int64_RoundTripsCleanIntegers(string raw, string expected)
    {
        Assert.Equal(expected, DaxLiteralSerializer.Serialize("int64", raw));
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("1.5")]
    [InlineData("1,000")]
    [InlineData("")]
    [InlineData("9223372036854775808")] // long.MaxValue + 1
    public void Serialize_Int64_RejectsMalformedInput(string raw)
    {
        Assert.Throws<DaxLiteralFormatException>(() => DaxLiteralSerializer.Serialize("int64", raw));
    }

    [Fact]
    public void Serialize_Double_UsesInvariantCultureDecimalPoint()
    {
        Assert.Equal("1234.5", DaxLiteralSerializer.Serialize("double", "1234.5"));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("abc")]
    public void Serialize_Double_RejectsNonFiniteOrMalformedInput(string raw)
    {
        Assert.Throws<DaxLiteralFormatException>(() => DaxLiteralSerializer.Serialize("double", raw));
    }

    [Fact]
    public void Serialize_Decimal_UsesInvariantCultureDecimalPoint()
    {
        Assert.Equal("19.99", DaxLiteralSerializer.Serialize("decimal", "19.99"));
    }

    [Theory]
    [InlineData("true", "TRUE()")]
    [InlineData("false", "FALSE()")]
    public void Serialize_Boolean_UsesDaxBooleanFunctions(string raw, string expected)
    {
        Assert.Equal(expected, DaxLiteralSerializer.Serialize("boolean", raw));
    }

    [Theory]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("1")]
    [InlineData("yes")]
    public void Serialize_Boolean_RejectsAnythingOtherThanExactLowercaseTokens(string raw)
    {
        Assert.Throws<DaxLiteralFormatException>(() => DaxLiteralSerializer.Serialize("boolean", raw));
    }

    [Fact]
    public void Serialize_DateTime_DateOnly_UsesDateFunctionOnly()
    {
        Assert.Equal("DATE(2024,1,15)", DaxLiteralSerializer.Serialize("datetime", "2024-01-15"));
    }

    [Fact]
    public void Serialize_DateTime_WithTimeComponent_CombinesDateAndTime()
    {
        Assert.Equal("DATE(2024,1,15) + TIME(13,30,0)", DaxLiteralSerializer.Serialize("datetime", "2024-01-15T13:30:00"));
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("2024-13-40")]
    [InlineData("")]
    public void Serialize_DateTime_RejectsMalformedInput(string raw)
    {
        Assert.Throws<DaxLiteralFormatException>(() => DaxLiteralSerializer.Serialize("datetime", raw));
    }

    [Fact]
    public void Serialize_UnsupportedDataType_Throws()
    {
        Assert.Throws<DaxLiteralFormatException>(() => DaxLiteralSerializer.Serialize("unknown-type", "x"));
    }

    private static void AssertNoUnescapedDoubleQuote(string content)
    {
        var i = 0;
        while (i < content.Length)
        {
            if (content[i] == '"')
            {
                Assert.True(i + 1 < content.Length && content[i + 1] == '"', "Found an un-doubled '\"' inside escaped string literal content.");
                i += 2;
            }
            else
            {
                i++;
            }
        }
    }
}
