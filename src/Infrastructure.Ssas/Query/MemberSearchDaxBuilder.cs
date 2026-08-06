using SsasStudio.Infrastructure.Ssas.Dax;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// Builds the DAX text for one bounded member-search page. Pure and independently
/// testable without ADOMD, mirroring <c>SsasDaxCompiler</c>'s separation of DAX-text
/// building from execution. The only two caller-influenced inputs
/// (<paramref name="searchText"/>, <paramref name="topN"/> via the public
/// <see cref="Build"/> signature) reach DAX text exclusively through the same centralized
/// utilities as every other DAX-assembly point in this project:
/// <see cref="DaxIdentifierQuoting"/> for the column reference and
/// <see cref="DaxLiteralSerializer"/> for the search literal. There is no other string
/// concatenation of caller-influenced text anywhere in this class.
/// </summary>
public static class MemberSearchDaxBuilder
{
    /// <summary>
    /// <paramref name="tableName"/>/<paramref name="columnName"/>/<paramref name="dataType"/>
    /// must already come from an authorized <c>ColumnAuthorization.ResolvedColumn</c> (never
    /// directly from a request). <paramref name="searchText"/> is arbitrary caller text,
    /// serialized as a DAX string literal before use. <c>CONTAINSSTRING</c> requires a text
    /// expression: a <c>"string"</c> column is used as-is; <c>"int64"</c>/<c>"double"</c>/
    /// <c>"decimal"</c>/<c>"datetime"</c> are wrapped in DAX's own <c>FORMAT(&lt;value&gt;,
    /// "General Number"/"General Date")</c> first, so e.g. searching "52" against a numeric
    /// Product Id column matches members whose displayed text contains "52" -- the same
    /// substring semantics as a string column, not an exact/prefix match. <c>"boolean"</c>
    /// (and any future/unrecognized data type) remains a documented, scoped exception: only
    /// two members ever exist ("True"/"False"), searchable text adds no real value there, and
    /// there is no single DAX-standard boolean-to-text format worth adding a untested shape
    /// for. Search text is simply ignored for boolean columns, returning a bounded,
    /// unfiltered page -- not a security gap (the value still round-trips through the same
    /// typed validator/serializer as every other filter value). <paramref name="topN"/> is
    /// the exact row count requested from SSAS (the caller passes <c>take + 1</c> to detect
    /// <c>HasMore</c> without a second round trip).
    /// </summary>
    public static string Build(string tableName, string columnName, string dataType, string? searchText, int topN)
    {
        var columnRef = DaxIdentifierQuoting.QuoteColumn(tableName, columnName);
        var predicate = $"NOT ISBLANK({columnRef})";

        if (!string.IsNullOrEmpty(searchText))
        {
            var textExpression = dataType switch
            {
                "string" => columnRef,
                "int64" or "double" or "decimal" => $"FORMAT({columnRef}, \"General Number\")",
                "datetime" => $"FORMAT({columnRef}, \"General Date\")",
                _ => null,
            };

            if (textExpression is not null)
            {
                var literal = DaxLiteralSerializer.Serialize("string", searchText);
                predicate += $" && CONTAINSSTRING({textExpression}, {literal})";
            }
        }

        return
            "EVALUATE\n" +
            $"TOPN(\n    {topN},\n    FILTER(\n        VALUES({columnRef}),\n        {predicate}\n    ),\n    {columnRef}, 1\n)";
    }
}
