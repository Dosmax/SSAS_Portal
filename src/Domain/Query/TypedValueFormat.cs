using System.Globalization;

namespace SsasStudio.Domain.Query;

/// <summary>
/// Domain-level (adapter-neutral, per ADR-002) check for whether a raw filter value
/// string is well-formed for one of the fixed data-type vocabulary values. Used by
/// <see cref="AnalysisValidator"/> to reject malformed typed filter values before a
/// <see cref="ValidatedAnalysis"/> is ever built, so the DAX-specific literal serializer
/// in the SSAS adapter layer (Infrastructure.Ssas.Dax.DaxLiteralSerializer) never sees an
/// unparseable value for a validated analysis. Intentionally duplicates
/// DaxLiteralSerializer's acceptance rules (same culture-invariant number/date styles,
/// same boolean tokens) rather than depending on it directly: Domain must stay adapter-
/// neutral (ADR-002), and the literal serializer is an SSAS/DAX-specific adapter concern.
/// Any change to one side's accepted formats must be mirrored on the other; both are
/// covered by adversarial unit tests.
/// </summary>
public static class TypedValueFormat
{
    public static bool IsWellFormed(string dataType, string rawValue) => dataType switch
    {
        "string" => true,
        "int64" => long.TryParse(rawValue, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        "double" => double.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && !double.IsNaN(d) && !double.IsInfinity(d),
        "decimal" => decimal.TryParse(rawValue, NumberStyles.Float, CultureInfo.InvariantCulture, out _),
        "boolean" => rawValue is "true" or "false",
        "datetime" => DateTime.TryParse(rawValue, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind | DateTimeStyles.AllowWhiteSpaces, out _),
        _ => false
    };
}
