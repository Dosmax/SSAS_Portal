namespace SsasStudio.Domain.Query;

/// <summary>
/// Resolves a single "column::Table::Column" or "level::Table::Hierarchy::Level" object ID
/// against the caller's own
/// authorized <see cref="Metadata.ModelMetadata"/> snapshot, for the member-search
/// endpoint (<c>POST /models/{modelId}/members/search</c>). Deliberately independent of
/// <see cref="AnalysisValidator"/> (which resolves a whole <c>AnalysisDefinition</c> graph,
/// not a single filterable column) rather than sharing code with it, mirroring the same
/// intentional duplication already used for <see cref="TypedValueFormat"/> vs.
/// <c>DaxLiteralSerializer</c> (ADR-002 boundary discipline): both independently enforce
/// "hidden/unknown objects are never resolved", so a bug in one cannot silently widen what
/// the other authorizes. Reuses the already-tested <see cref="AnalysisObjectId"/> parser.
/// </summary>
public static class ColumnAuthorization
{
    public sealed record ResolvedColumn(string TableName, string ColumnName, string DataType);

    /// <summary>
    /// Returns the resolved column, or null when <paramref name="objectId"/> does not
    /// parse, is not a column, or does not match a currently visible table/column in
    /// <paramref name="metadata"/> (hidden and truly-unknown objects are collapsed into the
    /// same null result, avoiding an existence-enumeration side channel, same as
    /// <see cref="AnalysisValidator"/>'s <c>UnknownObject</c> handling).
    /// </summary>
    public static ResolvedColumn? Resolve(Metadata.ModelMetadata metadata, string objectId)
    {
        if (AnalysisObjectId.TryParseLevel(objectId, out var levelTable, out var hierarchyName, out var levelName))
        {
            return ResolveLevel(metadata, levelTable, hierarchyName, levelName);
        }

        if (!AnalysisObjectId.TryParse(objectId, out var kind, out var tableName, out var columnName)
            || kind != AnalysisObjectKind.Column)
        {
            return null;
        }

        foreach (var table in metadata.Tables)
        {
            if (!table.IsVisible || !string.Equals(table.Name, tableName, System.StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var column in table.Columns)
            {
                if (column.IsVisible && string.Equals(column.Name, columnName, System.StringComparison.Ordinal))
                {
                    return new ResolvedColumn(table.Name, column.Name, column.DataType);
                }
            }
        }

        return null;
    }

    /// <summary>
    /// TASK-0023. A level is browsed by ITS OWN semantic identity; the underlying column is
    /// resolved here, server-side, and never travels. That is what lets member browsing work
    /// on a level whose column is hidden -- the common case, since model authors hide those
    /// columns precisely because the hierarchy is the intended way in.
    ///
    /// The column's own <c>IsVisible</c> is deliberately NOT required, and that is not a
    /// widening: authorization is carried by the level, which is reachable only through a
    /// visible table and a visible hierarchy, and the caller never names the column. What
    /// this closes is the reverse -- the browser no longer needs the hidden column's name to
    /// browse a level, so that name can leave the payload entirely.
    ///
    /// OLS is untouched. An OLS-restricted column is absent from the caller's snapshot, so
    /// its level was already dropped during the metadata read and cannot be resolved here.
    /// </summary>
    private static ResolvedColumn? ResolveLevel(
        Metadata.ModelMetadata metadata,
        string tableName,
        string hierarchyName,
        string levelName)
    {
        foreach (var table in metadata.Tables)
        {
            if (!table.IsVisible || !string.Equals(table.Name, tableName, System.StringComparison.Ordinal))
            {
                continue;
            }

            foreach (var hierarchy in table.Hierarchies)
            {
                if (!hierarchy.IsVisible || !string.Equals(hierarchy.Name, hierarchyName, System.StringComparison.Ordinal))
                {
                    continue;
                }

                foreach (var level in hierarchy.Levels)
                {
                    if (!level.IsVisible || !string.Equals(level.Name, levelName, System.StringComparison.Ordinal))
                    {
                        continue;
                    }

                    // The level's own resolved column name and data type, copied at metadata
                    // read time from the authorized snapshot -- not re-derived here.
                    return new ResolvedColumn(table.Name, level.ColumnName, level.DataType);
                }
            }
        }

        return null;
    }
}
