using System.Globalization;
using SsasStudio.Domain.Query;

namespace SsasStudio.Infrastructure.Ssas.Query;

/// <summary>
/// Pivots the flat <see cref="RawQueryResult"/> rowset (one row per distinct rows×columns
/// combination, per <c>SUMMARIZECOLUMNS</c>) into the crosstab shape described in
/// docs/architecture/API_CONTRACTS.md "Query response": distinct row/column axis members,
/// typed cell values plus display text, and total flags. Looks columns up in the reader
/// output strictly by <see cref="QueryPlanColumn.ReaderName"/> (never by ordinal position),
/// per <see cref="Naming"/>.
///
/// Subtotal-level presentation (docs/architecture/DAX_COMPILER.md "Totals/subtotals" and
/// "Suppression"). Since TASK-0030 the compiler requests one of three shapes, decided by
/// <see cref="AxisRollup.ModeFor"/> and re-read here from the same helper so the two cannot
/// disagree about what a flag column means:
///
/// - <c>None</c>: no rollup, no flag columns.
/// - <c>PerLevel</c> (subtotals on): one rollup and one flag per field. This class filters
///   nothing extra; every granularity SSAS returned is shown.
/// - <c>Grouped</c> (grand total on, subtotals off): the axis is rolled up as ONE group, so
///   SSAS returns detail rows plus a single grand total and no intermediate granularity is
///   requested at all. The wire format carries ONE flag for the whole axis, which this class
///   expands into the per-field <c>rolledUpFields</c> signal downstream consumers read --
///   the only place it adds information rather than filtering, and it adds structure, never
///   a number.
///
/// It used to be true that the compiler always requested the full rollup and this class
/// purely filtered it. That cost SSAS N+1 granularities for a result that showed two.
///
/// No total or subtotal number is ever computed here — every value comes straight from the
/// reader.
/// </summary>
public sealed class SsasQueryResultTransformer : IQueryResultTransformer
{
    // Separates value fields within an axis key. Chosen to be exceedingly unlikely to
    // appear in real member text; even if it did, the worst case is two genuinely
    // distinct member combinations being treated as the same axis entry (a display
    // nuance, not a security or correctness issue, since cell values are still looked up
    // by this same combined key on both the write and read side).
    private const char KeyFieldSeparator = '\u0001';

    // Separates the value segment of an axis key from its total-flag segment, so a
    // genuine detail row can never collide with a subtotal/grand-total row that happens
    // to carry the same (null-masked) values.
    private const char KeyFlagSeparator = '\u0002';

    // Stands in for a genuinely null member value inside a composed key, so a real NULL
    // and the literal text of another member can never produce the same key. Written as an
    // escape rather than typed literally: the raw control character it replaces made this
    // file read as BINARY to grep, git diff and every review tool, which is how it sat here
    // unread. Same character, same behaviour -- only now it is visible.
    private const string NullValueSentinel = "\0";

    // FieldIsRolledUp is positional, one entry per axis field (same order/length as
    // Values): true exactly where SSAS rolled that field up to a subtotal/grand-total
    // level for this entry (ROLLUPADDISSUBTOTAL's own per-level ISSUBTOTAL flag column),
    // independent of whether that field's Values entry happens to be null. This is the
    // explicit signal threaded to AxisMember so a genuinely-null detail-level dimension
    // value is never confused with a subtotal-rollup placeholder (both produce a null
    // Values entry, but only the former sets FieldIsRolledUp), per docs/architecture/
    // DAX_COMPILER.md "Totals/subtotals" and QueryResult.cs's AxisMember doc comment.
    private sealed record AxisEntry(string Key, string?[] Values, bool[] FieldIsRolledUp, bool IsSubtotal, bool IsGrandTotal);

    public QueryResult Transform(QueryPlan plan, RawQueryResult rawResult, QueryLimits limits)
    {
        var columnOrdinal = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < rawResult.ColumnNames.Count; i++)
        {
            columnOrdinal[rawResult.ColumnNames[i]] = i;
        }

        var rowGroupBy = plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.RowGroupBy).OrderBy(c => c.AxisFieldIndex).ToList();
        var columnGroupBy = plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.ColumnGroupBy).OrderBy(c => c.AxisFieldIndex).ToList();
        var measureColumns = plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.Measure).OrderBy(c => c.AxisFieldIndex).ToList();
        // TASK-0030: the flags mean different things in the two rollup shapes, so the mode is
        // read once here from the same helper the compiler used to emit them.
        var rowRollupMode = AxisRollup.ModeFor(
            plan.OutputColumns.Count(c => c.Role == QueryPlanColumnRole.RowGroupBy),
            plan.Totals.Rows,
            plan.Totals.Subtotals);
        var columnRollupMode = AxisRollup.ModeFor(
            plan.OutputColumns.Count(c => c.Role == QueryPlanColumnRole.ColumnGroupBy),
            plan.Totals.Columns,
            plan.Totals.Subtotals);

        var rowTotalFlags = plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.RowTotalFlag).OrderBy(c => c.AxisFieldIndex).ToList();
        var columnTotalFlags = plan.OutputColumns.Where(c => c.Role == QueryPlanColumnRole.ColumnTotalFlag).OrderBy(c => c.AxisFieldIndex).ToList();

        var rowEntries = new List<AxisEntry>();
        var rowIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var columnEntries = new List<AxisEntry>();
        var columnIndexByKey = new Dictionary<string, int>(StringComparer.Ordinal);
        var cellsByKey = new Dictionary<(string RowKey, string ColumnKey), CellValue[]>();

        foreach (var row in rawResult.Rows)
        {
            var rowEntry = BuildAxisEntry(row, columnOrdinal, rowGroupBy, rowTotalFlags, rowRollupMode);
            var columnEntry = BuildAxisEntry(row, columnOrdinal, columnGroupBy, columnTotalFlags, columnRollupMode);

            if (!rowIndexByKey.ContainsKey(rowEntry.Key))
            {
                rowIndexByKey[rowEntry.Key] = rowEntries.Count;
                rowEntries.Add(rowEntry);
            }

            if (!columnIndexByKey.ContainsKey(columnEntry.Key))
            {
                columnIndexByKey[columnEntry.Key] = columnEntries.Count;
                columnEntries.Add(columnEntry);
            }

            var cellValues = new CellValue[measureColumns.Count];
            for (var m = 0; m < measureColumns.Count; m++)
            {
                var measureColumn = measureColumns[m];
                var raw = row[columnOrdinal[measureColumn.ReaderName]];
                cellValues[m] = new CellValue(raw, MeasureFormatter.Format(raw, measureColumn.DataType, measureColumn.FormatString), raw is null);
            }

            cellsByKey[(rowEntry.Key, columnEntry.Key)] = cellValues;
        }

        var warnings = new List<string>();

        if (rawResult.TruncatedBySourceRowLimit)
        {
            warnings.Add($"Source rows were truncated at the configured limit ({limits.MaxSourceRows}); the result may be incomplete.");
        }

        var keptRows = FilterSubtotalLevel(rowEntries, plan.Totals.Rows, plan.Totals.Subtotals);
        var keptColumns = FilterSubtotalLevel(columnEntries, plan.Totals.Columns, plan.Totals.Subtotals);

        var (suppressedRows, suppressedColumns, rowsWereSuppressed, columnsWereSuppressed) =
            ApplySuppression(keptRows, keptColumns, cellsByKey, measureColumns, plan.Suppression);
        keptRows = suppressedRows;
        keptColumns = suppressedColumns;

        if (rowsWereSuppressed)
        {
            warnings.Add("Some rows were hidden by the active blank/zero row suppression settings.");
        }

        if (columnsWereSuppressed)
        {
            warnings.Add("Some columns were hidden by the active blank/zero column suppression settings.");
        }

        var truncatedByRowLimit = false;
        if (keptRows.Count > limits.MaxVisibleAxisItems)
        {
            keptRows = keptRows.Take(limits.MaxVisibleAxisItems).ToList();
            truncatedByRowLimit = true;
            warnings.Add($"Row axis truncated to {limits.MaxVisibleAxisItems} members (configured limit).");
        }

        var truncatedByColumnLimit = false;
        if (keptColumns.Count > limits.MaxVisibleAxisItems)
        {
            keptColumns = keptColumns.Take(limits.MaxVisibleAxisItems).ToList();
            truncatedByColumnLimit = true;
            warnings.Add($"Column axis truncated to {limits.MaxVisibleAxisItems} members (configured limit).");
        }

        var truncatedByCellLimit = false;
        while (keptRows.Count > 1 && (long)keptRows.Count * keptColumns.Count * Math.Max(1, measureColumns.Count) > limits.MaxRenderedCells)
        {
            keptRows.RemoveAt(keptRows.Count - 1);
            truncatedByCellLimit = true;
        }

        // Row-trimming alone bottoms out at a single row; if the limit is still exceeded
        // (e.g. a very wide column axis), trim columns too so the rendered-cell count
        // never silently exceeds the configured limit.
        while (keptColumns.Count > 1 && (long)keptRows.Count * keptColumns.Count * Math.Max(1, measureColumns.Count) > limits.MaxRenderedCells)
        {
            keptColumns.RemoveAt(keptColumns.Count - 1);
            truncatedByCellLimit = true;
        }

        if (truncatedByCellLimit)
        {
            warnings.Add($"Result truncated to stay within the configured rendered-cell limit ({limits.MaxRenderedCells}).");
        }

        var cells = new List<IReadOnlyList<IReadOnlyList<CellValue>>>(keptRows.Count);
        foreach (var rowEntry in keptRows)
        {
            var rowCells = new List<IReadOnlyList<CellValue>>(keptColumns.Count);
            foreach (var columnEntry in keptColumns)
            {
                rowCells.Add(
                    cellsByKey.TryGetValue((rowEntry.Key, columnEntry.Key), out var found)
                        ? found
                        : BlankCells(measureColumns));
            }

            cells.Add(rowCells);
        }

        var rowFields = rowGroupBy.Select(c => new AxisFieldDescriptor(c.ObjectId!, c.Caption!, c.DataType)).ToList();
        var columnFields = columnGroupBy.Select(c => new AxisFieldDescriptor(c.ObjectId!, c.Caption!, c.DataType)).ToList();
        var measures = measureColumns.Select(c => new MeasureDescriptor(c.ObjectId!, c.Caption!, c.DataType, c.FormatString)).ToList();

        var rowAxis = keptRows.Select(ToAxisMember).ToList();
        var columnAxis = keptColumns.Select(ToAxisMember).ToList();

        return QueryResult.WithoutRequestContext(
            plan.ModelId,
            plan.Fingerprint,
            rawResult.Elapsed,
            rowFields,
            columnFields,
            measures,
            rowAxis,
            columnAxis,
            cells,
            warnings,
            truncatedByRowLimit || truncatedByColumnLimit,
            truncatedByCellLimit);
    }

    private static AxisMember ToAxisMember(AxisEntry entry) =>
        new(entry.Values, entry.Values, entry.IsSubtotal, entry.IsGrandTotal, entry.FieldIsRolledUp);

    private static CellValue[] BlankCells(IReadOnlyList<QueryPlanColumn> measureColumns) =>
        Enumerable.Repeat(new CellValue(null, string.Empty, true), measureColumns.Count).ToArray();

    /// <summary>
    /// Accumulates, per axis-entry key, whether every cell seen so far is blank (
    /// <see cref="AllBlank"/>) and whether every non-blank cell seen so far is a genuine
    /// numeric zero (<see cref="AllNonBlankAreZero"/>). Both start true (the identity for
    /// "no data seen yet counts as blank", matching <see cref="BlankCells"/>'s default for
    /// a missing rows x columns combination elsewhere in this class) and only ever narrow
    /// as real cells are folded in.
    /// </summary>
    private sealed class SuppressionAggregate
    {
        public bool AllBlank = true;
        public bool AllNonBlankAreZero = true;
    }

    /// <summary>
    /// Applies docs/architecture/DAX_COMPILER.md "Suppression": hides detail (non-total)
    /// row/column axis members that are entirely blank (<see cref="SuppressionFlags.BlankRows"/>/
    /// <see cref="SuppressionFlags.BlankColumns"/>) or entirely zero-or-blank with at least
    /// one genuine zero (<see cref="SuppressionFlags.ZeroRows"/>/<see cref="SuppressionFlags.ZeroColumns"/>),
    /// evaluated across every member of the OTHER axis and every measure -- a member is
    /// only suppressed when none of its cells carry any real, non-zero data. Subtotal and
    /// grand-total entries are never suppressed (SSAS already computed them; hiding them
    /// would corrupt total semantics, per the DAX_COMPILER.md contract). Row and column
    /// suppression are each evaluated against the OTHER axis's full kept set independently
    /// (not cascaded), so suppressing rows can never change which columns are considered
    /// for suppression, and vice versa.
    ///
    /// Cost: a single pass over <paramref name="cellsByKey"/> -- the actually-populated
    /// cells, bounded by <see cref="QueryLimits.MaxSourceRows"/> -- rather than the full
    /// row-count x column-count cross product. A sparse, wide crosstab (many distinct row
    /// and column members, few actually-populated cells) previously drove the old
    /// per-entry double loop into an unbounded O(rows x columns) cost; this version's cost
    /// tracks the number of real fact combinations instead.
    /// </summary>
    private static (List<AxisEntry> Rows, List<AxisEntry> Columns, bool RowsSuppressed, bool ColumnsSuppressed) ApplySuppression(
        List<AxisEntry> rows,
        List<AxisEntry> columns,
        Dictionary<(string RowKey, string ColumnKey), CellValue[]> cellsByKey,
        IReadOnlyList<QueryPlanColumn> measureColumns,
        SuppressionFlags suppression)
    {
        var needRowSuppression = suppression.BlankRows || suppression.ZeroRows;
        var needColumnSuppression = suppression.BlankColumns || suppression.ZeroColumns;

        var keptRows = rows;
        var keptColumns = columns;
        var rowsSuppressed = false;
        var columnsSuppressed = false;

        if (!needRowSuppression && !needColumnSuppression)
        {
            return (keptRows, keptColumns, rowsSuppressed, columnsSuppressed);
        }

        // The ORIGINAL other-axis full kept set for each direction -- membership tests
        // below, not the (possibly already-narrowed) result of the other direction's own
        // suppression -- preserving "independent per axis, not cascaded".
        var columnKeySet = needRowSuppression ? new HashSet<string>(columns.Select(c => c.Key), StringComparer.Ordinal) : null;
        var rowKeySet = needColumnSuppression ? new HashSet<string>(rows.Select(r => r.Key), StringComparer.Ordinal) : null;

        var rowStats = needRowSuppression ? new Dictionary<string, SuppressionAggregate>(StringComparer.Ordinal) : null;
        var columnStats = needColumnSuppression ? new Dictionary<string, SuppressionAggregate>(StringComparer.Ordinal) : null;

        foreach (var pair in cellsByKey)
        {
            var (rowKey, columnKey) = pair.Key;
            var cells = pair.Value;

            if (needRowSuppression && columnKeySet!.Contains(columnKey))
            {
                AccumulateSuppressionStats(rowStats!, rowKey, cells, measureColumns);
            }

            if (needColumnSuppression && rowKeySet!.Contains(rowKey))
            {
                AccumulateSuppressionStats(columnStats!, columnKey, cells, measureColumns);
            }
        }

        if (needRowSuppression)
        {
            keptRows = new List<AxisEntry>(rows.Count);
            foreach (var row in rows)
            {
                if (!row.IsSubtotal && !row.IsGrandTotal &&
                    IsSuppressedByStats(rowStats!, row.Key, suppression.BlankRows, suppression.ZeroRows))
                {
                    rowsSuppressed = true;
                    continue;
                }

                keptRows.Add(row);
            }
        }

        if (needColumnSuppression)
        {
            keptColumns = new List<AxisEntry>(columns.Count);
            foreach (var column in columns)
            {
                if (!column.IsSubtotal && !column.IsGrandTotal &&
                    IsSuppressedByStats(columnStats!, column.Key, suppression.BlankColumns, suppression.ZeroColumns))
                {
                    columnsSuppressed = true;
                    continue;
                }

                keptColumns.Add(column);
            }
        }

        return (keptRows, keptColumns, rowsSuppressed, columnsSuppressed);
    }

    private static void AccumulateSuppressionStats(
        Dictionary<string, SuppressionAggregate> stats,
        string key,
        CellValue[] cells,
        IReadOnlyList<QueryPlanColumn> measureColumns)
    {
        if (!stats.TryGetValue(key, out var aggregate))
        {
            aggregate = new SuppressionAggregate();
            stats[key] = aggregate;
        }

        for (var m = 0; m < cells.Length; m++)
        {
            var cell = cells[m];
            if (cell.IsBlank)
            {
                continue;
            }

            aggregate.AllBlank = false;
            if (!IsZeroValue(cell, measureColumns[m].DataType))
            {
                aggregate.AllNonBlankAreZero = false;
            }
        }
    }

    /// <summary>
    /// True when <paramref name="key"/>'s accumulated stats qualify as blank (per
    /// <paramref name="blankFlag"/>) or as zero-or-blank with at least one genuine zero
    /// (per <paramref name="zeroFlag"/>). A key with no entry in <paramref name="stats"/>
    /// (no populated cell paired with any currently-kept other-axis member) counts as
    /// entirely blank, matching the prior per-entry loop's "missing combination counts as
    /// blank" behavior.
    /// </summary>
    private static bool IsSuppressedByStats(Dictionary<string, SuppressionAggregate> stats, string key, bool blankFlag, bool zeroFlag)
    {
        if (!stats.TryGetValue(key, out var aggregate))
        {
            return blankFlag;
        }

        if (blankFlag && aggregate.AllBlank)
        {
            return true;
        }

        if (zeroFlag && !aggregate.AllBlank && aggregate.AllNonBlankAreZero)
        {
            return true;
        }

        return false;
    }

    private static bool IsZeroValue(CellValue cell, string dataType)
    {
        if (cell.Raw is null)
        {
            return false;
        }

        return dataType switch
        {
            "int64" => Convert.ToInt64(cell.Raw, CultureInfo.InvariantCulture) == 0,
            "double" => Convert.ToDouble(cell.Raw, CultureInfo.InvariantCulture) == 0,
            "decimal" => Convert.ToDecimal(cell.Raw, CultureInfo.InvariantCulture) == 0,
            _ => false
        };
    }

    private static List<AxisEntry> FilterSubtotalLevel(List<AxisEntry> entries, bool totalsRequested, bool subtotalsRequested)
    {
        if (!totalsRequested || subtotalsRequested)
        {
            return entries;
        }

        return entries.Where(e => !e.IsSubtotal || e.IsGrandTotal).ToList();
    }

    private static AxisEntry BuildAxisEntry(
        IReadOnlyList<object?> row,
        Dictionary<string, int> columnOrdinal,
        IReadOnlyList<QueryPlanColumn> groupByColumns,
        IReadOnlyList<QueryPlanColumn> totalFlagColumns,
        AxisRollupMode rollupMode)
    {
        var values = new string?[groupByColumns.Count];
        for (var i = 0; i < groupByColumns.Count; i++)
        {
            values[i] = ValueToDisplayText(row[columnOrdinal[groupByColumns[i].ReaderName]], groupByColumns[i].DataType);
        }

        // Sized to groupByColumns.Count (== values.Length), not totalFlagColumns.Count:
        // totalFlagColumns is only populated at all when totals were requested for this
        // axis (SsasDaxCompiler.AppendAxis), in which case its count always matches
        // groupByColumns.Count 1:1 by the same field order/index; when totals were not
        // requested, totalFlagColumns is empty and every field defaults to "not rolled
        // up" (false), which is always correct since no rollup can occur without a
        // ROLLUPADDISSUBTOTAL request in the first place.
        // Placed by the FIELD each flag describes (QueryPlanColumn.AxisFieldIndex), not by its
        // position in the flag list. The two agree for a per-level rollup and diverge for
        // PerLevelWithoutGrandTotal, where field 0 is not rolled up and carries no flag --
        // reading positionally there would shift every flag one field inwards.
        var flags = new bool[groupByColumns.Count];
        foreach (var flagColumn in totalFlagColumns)
        {
            var fieldIndex = flagColumn.AxisFieldIndex ?? -1;
            if (fieldIndex >= 0 && fieldIndex < flags.Length)
            {
                flags[fieldIndex] = row[columnOrdinal[flagColumn.ReaderName]] is true;
            }
        }

        bool isSubtotal;
        bool isGrandTotal;

        if (rollupMode == AxisRollupMode.Grouped)
        {
            // TASK-0030. One flag covers the WHOLE axis here, so "every field rolled up" is
            // "that one flag is true" -- reading it as All() over an array sized to the field
            // count would find the other N-1 entries still false and classify the grand total
            // as an intermediate subtotal. FilterSubtotalLevel would then drop the only total
            // row there is, silently, and the result would look exactly like a query with no
            // totals at all. That is precisely what the first measurement of this shape did.
            isGrandTotal = totalFlagColumns.Count > 0 && flags[0];
            isSubtotal = isGrandTotal;

            // The row IS rolled up in every field, whatever the flag array's shape suggests:
            // downstream code reads these per-field flags to decide indentation and drill
            // affordances, so they must describe the row, not the wire format.
            if (isGrandTotal)
            {
                Array.Fill(flags, true);
            }
        }
        else if (rollupMode == AxisRollupMode.PerLevelWithoutGrandTotal)
        {
            // No grand total exists to find: field 0 is never rolled up, so no row can have
            // every field rolled up. Saying so explicitly beats letting All() work it out --
            // if the plan ever changed, a silent "false" would be indistinguishable from a
            // missing row.
            isSubtotal = flags.Any(f => f);
            isGrandTotal = false;
        }
        else
        {
            isSubtotal = flags.Any(f => f);
            isGrandTotal = flags.Length > 0 && flags.All(f => f);
        }

        var key = string.Join(KeyFieldSeparator, values.Select(v => v ?? NullValueSentinel))
            + KeyFlagSeparator
            + string.Join(',', flags);

        return new AxisEntry(key, values, flags, isSubtotal, isGrandTotal);
    }

    private static string? ValueToDisplayText(object? raw, string dataType)
    {
        if (raw is null)
        {
            return null;
        }

        return dataType switch
        {
            "int64" => Convert.ToInt64(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            "double" => Convert.ToDouble(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            "decimal" => Convert.ToDecimal(raw, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture),
            "boolean" => Convert.ToBoolean(raw, CultureInfo.InvariantCulture) ? "True" : "False",
            "datetime" => Convert.ToDateTime(raw, CultureInfo.InvariantCulture).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            _ => raw.ToString()
        };
    }
}
