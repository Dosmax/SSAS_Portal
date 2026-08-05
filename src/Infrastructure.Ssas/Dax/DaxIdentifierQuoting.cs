namespace SsasStudio.Infrastructure.Ssas.Dax;

/// <summary>
/// The ONE utility that turns a table/column/measure name into DAX identifier syntax.
/// Per docs/architecture/DAX_COMPILER.md "Safety and reliability" ("No user-provided
/// identifier/expression concatenation") and docs/architecture/SECURITY.md ("Quote
/// identifiers and serialize literals centrally"), no other code path in this project
/// may concatenate a table/column/measure name into DAX text; everything must go through
/// here. This is what prevents the injection pattern found in the sibling reference
/// project's MembersController.cs (raw <c>$"..."</c> interpolation of names/values
/// straight into DAX).
///
/// Every name handled here originates only from an authorized metadata snapshot (never
/// directly from request/user text) by the time it reaches this class, but the escaping
/// below is unconditional regardless of where a name came from — defense in depth, not a
/// trust decision.
/// </summary>
public static class DaxIdentifierQuoting
{
    /// <summary>
    /// Quotes a table name as a DAX table reference, e.g. <c>Product</c> becomes
    /// <c>'Product'</c> and <c>O'Brien's Table</c> becomes <c>'O''Brien''s Table'</c>.
    /// Table names are always single-quoted, even when quoting is not strictly required
    /// by DAX grammar, so the output is uniform and trivially safe to reason about. A
    /// literal single quote inside the name is escaped by doubling, matching DAX's own
    /// escaping rule for quoted identifiers.
    /// </summary>
    public static string QuoteTable(string tableName)
    {
        ArgumentException.ThrowIfNullOrEmpty(tableName);
        return "'" + tableName.Replace("'", "''") + "'";
    }

    /// <summary>
    /// Quotes a bracketed column/attribute name segment on its own, e.g. for use after a
    /// quoted table: <c>[Column Name]</c>. A literal <c>]</c> inside the name is escaped
    /// by doubling, matching DAX's own escaping rule for bracketed identifiers.
    /// </summary>
    public static string QuoteBracket(string name)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        return "[" + name.Replace("]", "]]") + "]";
    }

    /// <summary>Builds a fully qualified column reference: <c>'Table'[Column]</c>.</summary>
    public static string QuoteColumn(string tableName, string columnName) =>
        QuoteTable(tableName) + QuoteBracket(columnName);

    /// <summary>
    /// Builds a measure reference. Model measures are referenced unqualified in DAX
    /// (<c>[Measure Name]</c>); they are model-global and uniquely named, so no table
    /// qualifier is used or needed.
    /// </summary>
    public static string QuoteMeasure(string measureName) => QuoteBracket(measureName);
}
