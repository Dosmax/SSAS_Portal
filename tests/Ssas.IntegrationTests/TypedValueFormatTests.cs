using SsasStudio.Domain.Query;

namespace SsasStudio.Ssas.IntegrationTests;

// Security-reviewer finding (TASK-0003): TypedValueFormat.cs's own doc comment claims its
// accepted-format rules are "covered by adversarial unit tests" mirroring
// DaxLiteralSerializer's — that wasn't true before this file existed (only the int64 case
// was indirectly exercised via AnalysisValidatorTests). This file makes the claim true by
// mirroring DaxLiteralSerializerTests.cs's adversarial cases for every fixed vocabulary
// data type, so a future drift between the two acceptance rules is caught here rather than
// surfacing as an inconsistent 400 vs. 500 at the DaxLiteralSerializer boundary.
public sealed class TypedValueFormatTests
{
    [Fact]
    public void IsWellFormed_String_AlwaysTrue()
    {
        Assert.True(TypedValueFormat.IsWellFormed("string", ""));
        Assert.True(TypedValueFormat.IsWellFormed("string", "anything at all, even \" or ] or '"));
    }

    [Theory]
    [InlineData("42")]
    [InlineData("-7")]
    [InlineData("0")]
    public void IsWellFormed_Int64_AcceptsCleanIntegers(string raw)
    {
        Assert.True(TypedValueFormat.IsWellFormed("int64", raw));
    }

    [Theory]
    [InlineData("not-a-number")]
    [InlineData("1.5")]
    [InlineData("1,000")]
    [InlineData("")]
    [InlineData("9223372036854775808")] // long.MaxValue + 1
    public void IsWellFormed_Int64_RejectsMalformedInput(string raw)
    {
        Assert.False(TypedValueFormat.IsWellFormed("int64", raw));
    }

    [Fact]
    public void IsWellFormed_Double_AcceptsInvariantCultureDecimalPoint()
    {
        Assert.True(TypedValueFormat.IsWellFormed("double", "1234.5"));
    }

    [Theory]
    [InlineData("NaN")]
    [InlineData("Infinity")]
    [InlineData("-Infinity")]
    [InlineData("abc")]
    public void IsWellFormed_Double_RejectsNonFiniteOrMalformedInput(string raw)
    {
        Assert.False(TypedValueFormat.IsWellFormed("double", raw));
    }

    [Fact]
    public void IsWellFormed_Decimal_AcceptsInvariantCultureDecimalPoint()
    {
        Assert.True(TypedValueFormat.IsWellFormed("decimal", "19.99"));
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("")]
    [InlineData("1,000.00")]
    public void IsWellFormed_Decimal_RejectsMalformedInput(string raw)
    {
        Assert.False(TypedValueFormat.IsWellFormed("decimal", raw));
    }

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    public void IsWellFormed_Boolean_AcceptsExactLowercaseTokens(string raw)
    {
        Assert.True(TypedValueFormat.IsWellFormed("boolean", raw));
    }

    [Theory]
    [InlineData("True")]
    [InlineData("TRUE")]
    [InlineData("1")]
    [InlineData("yes")]
    [InlineData("")]
    public void IsWellFormed_Boolean_RejectsAnythingOtherThanExactLowercaseTokens(string raw)
    {
        Assert.False(TypedValueFormat.IsWellFormed("boolean", raw));
    }

    [Fact]
    public void IsWellFormed_DateTime_AcceptsIsoDateOnly()
    {
        Assert.True(TypedValueFormat.IsWellFormed("datetime", "2024-01-15"));
    }

    [Fact]
    public void IsWellFormed_DateTime_AcceptsIsoDateWithTimeComponent()
    {
        Assert.True(TypedValueFormat.IsWellFormed("datetime", "2024-01-15T13:30:00"));
    }

    [Theory]
    [InlineData("not-a-date")]
    [InlineData("2024-13-40")]
    [InlineData("")]
    public void IsWellFormed_DateTime_RejectsMalformedInput(string raw)
    {
        Assert.False(TypedValueFormat.IsWellFormed("datetime", raw));
    }

    [Fact]
    public void IsWellFormed_UnsupportedDataType_ReturnsFalse()
    {
        Assert.False(TypedValueFormat.IsWellFormed("unknown-type", "x"));
    }
}
