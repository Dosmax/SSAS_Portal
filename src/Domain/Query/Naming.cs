namespace SsasStudio.Domain.Query;

/// <summary>
/// The single, shared source of truth for the deterministic technical names used to
/// connect compiled DAX text to the ADOMD reader's own output column names
/// (<see cref="QueryPlanColumn.ReaderName"/>). Both <c>IDaxCompiler</c> (which emits DAX
/// referencing these names) and <c>IQueryResultTransformer</c> (which looks columns up
/// by these names) must use exactly this class, so the two can never drift apart.
///
/// Group-by column reader names were verified empirically against a real local SSAS
/// Tabular instance (TASK-0003): SUMMARIZECOLUMNS exposes a group-by column as
/// <c>TableName[ColumnName]</c> (table name unquoted, column name bracketed), while a
/// SUMMARIZECOLUMNS named expression (measure, ROLLUPADDISSUBTOTAL total-flag alias, or a
/// sort-key alias) is exposed as <c>[alias]</c>.
/// </summary>
public static class Naming
{
    public static string GroupByReaderName(string tableName, string columnName) => $"{tableName}[{columnName}]";

    public static string AliasReaderName(string alias) => $"[{alias}]";

    public static string MeasureAlias(int index) => $"m{index}";

    public static string RowTotalFlagAlias(int index) => $"__rowTotal{index}";

    public static string ColumnTotalFlagAlias(int index) => $"__colTotal{index}";

    /// <summary>
    /// Alias for a synthesized measure-based sort/Top-Bottom-N ranking column
    /// (docs/architecture/DAX_COMPILER.md "Sorting and Top/Bottom"): a named
    /// <c>SUMMARIZECOLUMNS</c> expression that evaluates the ranking measure aggregated
    /// across the OTHER axis (via <c>CALCULATE(..., ALL(...))</c>), present only so the
    /// outer query's <c>ORDER BY</c> can reference it by alias. Never surfaced to the
    /// browser as a data cell — <see cref="QueryPlanColumnRole.SortKey"/> columns are
    /// deliberately excluded from <c>IQueryResultTransformer</c>'s cell/axis assembly.
    /// </summary>
    public static string SortKeyAlias(int index) => $"__sortKey{index}";
}
