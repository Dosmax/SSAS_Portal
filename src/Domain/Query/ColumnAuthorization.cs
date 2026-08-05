namespace SsasStudio.Domain.Query;

/// <summary>
/// Resolves a single "column::Table::Column" object ID against the caller's own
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
}
