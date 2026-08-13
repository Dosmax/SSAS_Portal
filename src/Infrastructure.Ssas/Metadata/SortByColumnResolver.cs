using SsasStudio.Domain.Metadata;

namespace SsasStudio.Infrastructure.Ssas.Metadata;

/// <summary>
/// Resolves the model-defined Sort By Column relation (TASK-0021) as a second pass over an
/// already-read <c>TMSCHEMA_COLUMNS</c> rowset. It has to run after every column is read,
/// because <c>SortByColumnID</c> names a column that may appear later in the rowset.
///
/// Extracted from <see cref="AdomdSsasMetadataService"/> so the fail-closed behavior can be
/// proven offline, without a live SSAS instance: the security property this carries is that
/// three very different causes must produce the same outcome, and that is exactly the kind
/// of claim that has to be tested rather than assumed.
///
/// Fails closed in every ambiguous case -- a target that is absent, in another table, or
/// self-referencing simply leaves the column without a sort relation, and ordering falls
/// back to the deterministic behavior from TASK-0018. Absence is also what makes OLS safe
/// here without a special case: a target the caller may not see never entered
/// <c>byId</c> at all, so it is indistinguishable from a model that declares no sort column.
///
/// Same-table is enforced rather than assumed. The corporate model has no cross-table
/// relation today (measured: 0 of 40), but a cross-table target would mean the ordering key
/// depends on a column outside the axis field's own table, which the compiler does not
/// express.
/// </summary>
public static class SortByColumnResolver
{
    /// <param name="sortTargets">
    /// One entry per column that declares a <c>SortByColumnID</c>, in rowset order.
    /// </param>
    /// <param name="columnsByTableId">
    /// The per-table column lists built during the read; entries are replaced in place when
    /// a relation resolves.
    /// </param>
    /// <param name="byId">
    /// Every read column by its <c>TMSCHEMA_COLUMNS.ID</c>, used both to look the target up
    /// and to keep the two views of the same column consistent.
    /// </param>
    public static void Resolve(
        IReadOnlyList<(int ColumnId, int TableId, int SortById)> sortTargets,
        Dictionary<int, List<ColumnMetadata>> columnsByTableId,
        Dictionary<int, (int TableId, ColumnMetadata Column)> byId)
    {
        foreach (var (columnId, tableId, sortById) in sortTargets)
        {
            if (sortById == columnId)
            {
                // A column that sorts by itself carries no extra ordering information, and
                // projecting it would add a redundant key to every query on that field.
                continue;
            }

            if (!byId.TryGetValue(sortById, out var target) || target.TableId != tableId)
            {
                continue;
            }

            if (!byId.TryGetValue(columnId, out var source))
            {
                continue;
            }

            // Reference identity, not record equality: two columns in one table can be equal
            // by value only if they share a name, which Tabular forbids -- but relying on
            // that is a silent dependency on someone else's invariant, and matching the wrong
            // element would move a sort relation onto a different column.
            var index = columnsByTableId.TryGetValue(tableId, out var list)
                ? IndexOfSame(list, source.Column)
                : -1;

            if (index < 0)
            {
                // Loud, not silent. The two views are built from the same instances by the
                // caller, so a miss means that contract broke. Skipping quietly would leave
                // byId resolved and the table list stale, and the model's ordering would then
                // apply or not depending on which path reached the column -- the kind of
                // divergence that reads as an SSAS quirk rather than as a bug here.
                throw new InvalidOperationException(
                    $"Sort By Column resolution found no matching column instance in table {tableId}; " +
                    "the per-table list and the by-ID map must share the same ColumnMetadata instances.");
            }

            // Both views updated together, after the only step that can fail, so a broken
            // instance contract cannot leave one of them half-resolved.
            var resolved = source.Column with { SortByColumnName = target.Column.Name };
            list![index] = resolved;
            byId[columnId] = (tableId, resolved);
        }
    }

    private static int IndexOfSame(List<ColumnMetadata> list, ColumnMetadata column)
    {
        for (var i = 0; i < list.Count; i++)
        {
            if (ReferenceEquals(list[i], column))
            {
                return i;
            }
        }

        return -1;
    }
}
