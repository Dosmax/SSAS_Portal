using System.Globalization;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// Converts one raw ADOMD member value into the same typed "key" text format
/// <c>TypedValueFormat.IsWellFormed</c> and <c>DaxLiteralSerializer.Serialize</c> expect
/// back from the browser as a submitted filter value (docs/architecture/DAX_COMPILER.md
/// "Filters": member captions are never trusted as unique keys — <see cref="ToKey"/> is
/// the round-trippable key; <see cref="ToCaption"/> is presentation-only). Distinct from
/// <see cref="MeasureFormatter"/>, which formats using a measure's own model
/// <c>FormatString</c>; member values have no such format string, so captions use each
/// data type's plain default rendering.
/// </summary>
public static class MemberKeyFormatter
{
    public static string ToKey(object raw, string dataType) => dataType switch
    {
        "string" => raw.ToString() ?? string.Empty,
        "int64" => Convert.ToInt64(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        "double" => Convert.ToDouble(raw, CultureInfo.InvariantCulture).ToString("R", CultureInfo.InvariantCulture),
        "decimal" => Convert.ToDecimal(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
        // Lowercase "true"/"false" to match DaxLiteralSerializer.SerializeBoolean's accepted
        // tokens exactly (it intentionally does not accept "True"/"False").
        "boolean" => Convert.ToBoolean(raw, CultureInfo.InvariantCulture) ? "true" : "false",
        // Round-trip ("o") format, which DaxLiteralSerializer.SerializeDateTime's
        // DateTimeStyles.RoundtripKind parse always accepts.
        "datetime" => Convert.ToDateTime(raw, CultureInfo.InvariantCulture).ToString("o", CultureInfo.InvariantCulture),
        _ => raw.ToString() ?? string.Empty
    };

    public static string ToCaption(object raw, string dataType) => MeasureFormatter.Format(raw, dataType, null);
}
