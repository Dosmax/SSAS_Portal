using System.Globalization;

namespace SsasStudio.Infrastructure.Ssas.Dax;

/// <summary>
/// The ONE utility that turns a typed filter value into a DAX literal expression, keyed
/// by the target column's own declared (authorized-metadata) data type. Per
/// docs/architecture/DAX_COMPILER.md "Filters" ("String escaping is centralized") and
/// "Safety and reliability" ("No user-provided identifier/expression concatenation"),
/// this is the only place a value that ultimately came from a browser request may be
/// turned into DAX text. It never trusts the caller's own claimed value "type" — the
/// caller (the validator) must have already cross-checked that against the column's real
/// <c>ColumnMetadata.DataType</c> before calling here; this class only knows the fixed
/// vocabulary string it is told to serialize against and throws
/// <see cref="DaxLiteralFormatException"/> for anything that does not cleanly parse as
/// that type, rather than best-effort coercing or silently emitting partially-escaped
/// text.
/// </summary>
public static class DaxLiteralSerializer
{
    /// <summary>
    /// Serializes <paramref name="rawValue"/> as a DAX literal for the given fixed
    /// vocabulary <paramref name="dataType"/> ("string", "int64", "double", "decimal",
    /// "datetime", "boolean"). Throws <see cref="DaxLiteralFormatException"/> for an
    /// unsupported/unparseable combination.
    /// </summary>
    public static string Serialize(string dataType, string rawValue)
    {
        ArgumentNullException.ThrowIfNull(rawValue);

        return dataType switch
        {
            "string" => SerializeString(rawValue),
            "int64" => SerializeInt64(rawValue),
            "double" => SerializeDouble(rawValue),
            "decimal" => SerializeDecimal(rawValue),
            "boolean" => SerializeBoolean(rawValue),
            "datetime" => SerializeDateTime(rawValue),
            _ => throw new DaxLiteralFormatException($"Unsupported data type '{dataType}' for literal serialization.")
        };
    }

    /// <summary>
    /// Double-quoted DAX string literal. Every embedded double quote is escaped by
    /// doubling (DAX's own escaping rule for string literals), so no value can ever
    /// terminate the string early and inject additional DAX. There is no other
    /// character this method treats as special: brackets, DAX keywords, and Unicode text
    /// all pass through as ordinary string content once inside the quotes.
    /// </summary>
    private static string SerializeString(string rawValue) => "\"" + rawValue.Replace("\"", "\"\"") + "\"";

    private static string SerializeInt64(string rawValue)
    {
        if (!long.TryParse(rawValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            throw new DaxLiteralFormatException($"'{rawValue}' is not a valid int64 literal.");
        }

        return value.ToString(CultureInfo.InvariantCulture);
    }

    private static string SerializeDouble(string rawValue)
    {
        if (!double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || double.IsNaN(value) || double.IsInfinity(value))
        {
            throw new DaxLiteralFormatException($"'{rawValue}' is not a valid double literal.");
        }

        return value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static string SerializeDecimal(string rawValue)
    {
        if (!decimal.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var value))
        {
            throw new DaxLiteralFormatException($"'{rawValue}' is not a valid decimal literal.");
        }

        return value.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Only the exact lowercase tokens "true"/"false" are accepted (case-insensitive is
    /// intentionally NOT supported to avoid ambiguity with locale-specific words); DAX's
    /// boolean literal functions <c>TRUE()</c>/<c>FALSE()</c> are used rather than the
    /// bareword keywords, which are equally valid but read unambiguously as literals.
    /// </summary>
    private static string SerializeBoolean(string rawValue) => rawValue switch
    {
        "true" => "TRUE()",
        "false" => "FALSE()",
        _ => throw new DaxLiteralFormatException($"'{rawValue}' is not a valid boolean literal (expected \"true\" or \"false\").")
    };

    /// <summary>
    /// Accepts a round-trippable ("o") or ISO-8601 date/date-time string and renders it as
    /// <c>DATE(y,m,d)</c> optionally combined with <c>TIME(h,mi,s)</c> — pure numeric
    /// function-call syntax built entirely from integers, with no string/quote handling
    /// at all, so there is no date-literal quoting or regional-format ambiguity to get
    /// wrong or exploit.
    /// </summary>
    private static string SerializeDateTime(string rawValue)
    {
        if (!DateTime.TryParse(
                rawValue,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces,
                out var value))
        {
            throw new DaxLiteralFormatException($"'{rawValue}' is not a valid datetime literal.");
        }

        var datePart = FormattableString.Invariant($"DATE({value.Year},{value.Month},{value.Day})");
        if (value.TimeOfDay == TimeSpan.Zero)
        {
            return datePart;
        }

        var timePart = FormattableString.Invariant($"TIME({value.Hour},{value.Minute},{value.Second})");
        return $"{datePart} + {timePart}";
    }
}

/// <summary>
/// Thrown by <see cref="DaxLiteralSerializer"/> when a value cannot be safely serialized
/// as the requested data type. The validator surfaces this as a stable INVALID_ANALYSIS
/// failure rather than letting it reach DAX text at all; the compiler never catches this
/// exception (a validated analysis must never produce it — if it does, that's a bug).
/// </summary>
public sealed class DaxLiteralFormatException : Exception
{
    public DaxLiteralFormatException(string message) : base(message)
    {
    }
}
