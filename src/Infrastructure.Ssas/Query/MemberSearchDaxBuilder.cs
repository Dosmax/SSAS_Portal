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
    /// serialized as a DAX string literal before use. Search filtering (<c>CONTAINSSTRING</c>)
    /// is applied only when <paramref name="dataType"/> is <c>"string"</c>: <c>CONTAINSSTRING</c>
    /// requires a text expression, and wrapping every other data type in a text conversion
    /// would be a new, separately-untested DAX shape per type; non-string columns simply
    /// return a bounded, unfiltered (search-text-ignored) page instead — a documented, scoped
    /// simplification, not a security gap (the value still round-trips through the same typed
    /// validator/serializer as every other filter value). <paramref name="topN"/> is the exact
    /// row count requested from SSAS (the caller passes <c>take + 1</c> to detect
    /// <c>HasMore</c> without a second round trip).
    /// </summary>
    public static string Build(string tableName, string columnName, string dataType, string? searchText, int topN)
    {
        var columnRef = DaxIdentifierQuoting.QuoteColumn(tableName, columnName);
        var predicate = $"NOT ISBLANK({columnRef})";

        if (!string.IsNullOrEmpty(searchText) && dataType == "string")
        {
            var literal = DaxLiteralSerializer.Serialize("string", searchText);
            predicate += $" && CONTAINSSTRING({columnRef}, {literal})";
        }

        return
            "EVALUATE\n" +
            $"TOPN(\n    {topN},\n    FILTER(\n        VALUES({columnRef}),\n        {predicate}\n    ),\n    {columnRef}, 1\n)";
    }
}
