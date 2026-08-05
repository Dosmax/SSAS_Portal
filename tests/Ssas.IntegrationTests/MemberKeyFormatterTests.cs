using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Ssas.IntegrationTests;

// Proves the round trip this endpoint depends on: every key MemberKeyFormatter.ToKey
// produces must be accepted by TypedValueFormat.IsWellFormed for the same data type (the
// same check AnalysisValidator runs on a submitted filter value before compilation).
public sealed class MemberKeyFormatterTests
{
    [Theory]
    [InlineData("string", "Road Bikes")]
    [InlineData("int64", 42L)]
    [InlineData("double", 42.5)]
    [InlineData("boolean", true)]
    public void ToKey_RoundTripsThroughTypedValueFormat(string dataType, object raw)
    {
        var key = MemberKeyFormatter.ToKey(raw, dataType);

        Assert.True(TypedValueFormat.IsWellFormed(dataType, key));
    }

    [Fact]
    public void ToKey_Datetime_RoundTripsThroughTypedValueFormat()
    {
        var key = MemberKeyFormatter.ToKey(new DateTime(2024, 3, 15, 13, 30, 0), "datetime");

        Assert.True(TypedValueFormat.IsWellFormed("datetime", key));
    }

    [Fact]
    public void ToKey_Boolean_UsesLowercaseTokens_MatchingDaxLiteralSerializer()
    {
        Assert.Equal("true", MemberKeyFormatter.ToKey(true, "boolean"));
        Assert.Equal("false", MemberKeyFormatter.ToKey(false, "boolean"));
    }

    [Fact]
    public void ToCaption_String_ReturnsRawText()
    {
        Assert.Equal("Road Bikes", MemberKeyFormatter.ToCaption("Road Bikes", "string"));
    }

    [Fact]
    public void ToCaption_Decimal_UsesDefaultNumericFormatting()
    {
        Assert.Equal("42.50", MemberKeyFormatter.ToCaption(42.5m, "decimal"));
    }
}
