using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Query;

namespace SsasStudio.Infrastructure.Ssas.Dax;

/// <summary>
/// Compiles an already-IAnalysisValidator-approved ValidatedAnalysis into a baseline
/// EVALUATE SUMMARIZECOLUMNS(...) QueryPlan, per docs/architecture/DAX_COMPILER.md
/// "Baseline shape". This is the only place DAX text is assembled; every table/column/
/// measure name goes through DaxIdentifierQuoting and every filter literal goes through
/// DaxLiteralSerializer -- there is no string concatenation of a raw name or value
/// anywhere else in this class.
/// </summary>
/// <summary>
/// Sorting and Top/Bottom N design (docs/architecture/DAX_COMPILER.md "Sorting and
/// Top/Bottom"), architect decision summary:
/// - Label sort: ORDER BY the same 'Table'[Column] reference already used in the
///   group-by list.
/// - Measure sort: ONE key per axis level, not one per member (TASK-0022). Level i's key
///   is a named SUMMARIZECOLUMNS expression ("__sortKeyN") computed as
///   CALCULATE(measure, ALL(the OTHER axis's columns AND this axis's DEEPER levels),
///   ...any Context Filter that also targets one of those removed columns). Removing the
///   other axis keeps one key per target-axis member regardless of how the opposite axis
///   splits it; removing the deeper levels makes the key the ancestor's total, constant
///   across a branch, so a branch travels with its root instead of scattering by its
///   rows' individual values. Re-applying an overlapping Context Filter is required
///   because ALL() would otherwise clear it and compute the key over unfiltered data.
///   Every key is wrapped in IF(ISBLANK(measure), BLANK(), ...): SUMMARIZECOLUMNS drops a
///   row only when EVERY extension column is blank, so an unguarded ancestor key would
///   resurrect rows the unsorted query drops, making a sort change WHICH rows exist.
/// - Structural ordering (TASK-0018): each level's ROLLUPADDISSUBTOTAL IsSubtotal flag is
///   emitted DESC immediately BEFORE that level's own key, so a rollup precedes the rows
///   it summarizes in both directions -- a rollup's own value column is BLANK, which
///   sorts last under DESC, so a flag placed after the value would invert the structure.
/// - Every explicit sort for an axis contributes, in the caller's order; duplicate keys
///   are dropped because a repeat can never break a tie its first occurrence did not.
/// </summary>
public sealed class SsasDaxCompiler : IDaxCompiler
{
    public QueryPlan Compile(ValidatedAnalysis analysis, ModelMetadata metadata, QueryLimits limits)
    {
        var outputColumns = new List<QueryPlanColumn>();
        var args = new List<string>();

        AppendAxis(analysis.Rows, RowRollupMode(analysis), isRow: true, args, outputColumns);
        AppendAxis(analysis.Columns, ColumnRollupMode(analysis), isRow: false, args, outputColumns);

        var filterExpressions = analysis.Filters
            .Where(f => f.Values.Count > 0)
            .Select(BuildFilterExpression)
            .ToList();
        args.AddRange(filterExpressions);

        string? defineBlock = null;
        if (analysis.TopBottom is { } topBottom)
        {
            defineBlock = BuildTopBottomDefine(topBottom, analysis, filterExpressions, out var treatAsFilterArg);
            args.Add(treatAsFilterArg);
        }

        for (var i = 0; i < analysis.Measures.Count; i++)
        {
            var measure = analysis.Measures[i];
            var alias = Naming.MeasureAlias(i);
            args.Add($"\"{alias}\", {DaxIdentifierQuoting.QuoteMeasure(measure.MemberName)}");
            outputColumns.Add(new QueryPlanColumn(Naming.AliasReaderName(alias), QueryPlanColumnRole.Measure, measure.ObjectId, measure.MemberName, measure.DataType, measure.FormatString, i));
        }

        var sortKeyArgs = new List<string>();
        var rowOrderKeys = BuildAxisOrderKeys(ResolvedAxis.Rows, analysis, sortKeyArgs, outputColumns);
        var columnOrderKeys = BuildAxisOrderKeys(ResolvedAxis.Columns, analysis, sortKeyArgs, outputColumns);
        args.AddRange(sortKeyArgs);

        var dax = "EVALUATE\nSUMMARIZECOLUMNS(\n    " + string.Join(",\n    ", args) + "\n)";

        var orderByKeys = rowOrderKeys.Concat(columnOrderKeys).ToList();
        if (orderByKeys.Count > 0)
        {
            dax += "\nORDER BY " + string.Join(", ", orderByKeys.Select(k => $"{k.Expression} {k.Direction}"));
        }

        if (defineBlock is not null)
        {
            dax = defineBlock + "\n" + dax;
        }

        var estimatedShape = new QueryPlanEstimatedShape(analysis.Rows.Count, analysis.Columns.Count, analysis.Measures.Count);
        var fingerprint = ComputeFingerprint(analysis, metadata);

        return new QueryPlan(metadata.ModelId, dax, outputColumns, analysis.Totals, analysis.Suppression, Array.Empty<string>(), fingerprint, estimatedShape);
    }

    internal static AxisRollupMode RowRollupMode(ValidatedAnalysis analysis) =>
        AxisRollup.ModeFor(analysis.Rows.Count, analysis.Totals.Rows, analysis.Totals.Subtotals);

    internal static AxisRollupMode ColumnRollupMode(ValidatedAnalysis analysis) =>
        AxisRollup.ModeFor(analysis.Columns.Count, analysis.Totals.Columns, analysis.Totals.Subtotals);

    /// <summary>
    /// TASK-0030: the rollup shape follows <see cref="AxisRollup.ModeFor"/>, which reads the
    /// SUBTOTALS flag as well as the axis's own totals flag. Asking for every level's rollup
    /// when the user wants only a grand total makes SSAS compute N+1 granularities so the
    /// transformer can throw N-1 of them away.
    /// </summary>
    private static void AppendAxis(
        IReadOnlyList<ResolvedFieldItem> fields,
        AxisRollupMode mode,
        bool isRow,
        List<string> args,
        List<QueryPlanColumn> outputColumns)
    {
        if (fields.Count == 0)
        {
            return;
        }

        for (var i = 0; i < fields.Count; i++)
        {
            var field = fields[i];
            var role = isRow ? QueryPlanColumnRole.RowGroupBy : QueryPlanColumnRole.ColumnGroupBy;
            outputColumns.Add(new QueryPlanColumn(
                Naming.GroupByReaderName(field.TableName, field.MemberName),
                role,
                field.ObjectId,
                field.MemberName,
                field.DataType,
                null,
                i));
        }

        if (mode == AxisRollupMode.None)
        {
            args.AddRange(fields.Select(f => DaxIdentifierQuoting.QuoteColumn(f.TableName, f.MemberName)));
            return;
        }

        // The flag's alias index is the FIELD it describes, not its position in the flag list.
        // They differ in PerLevelWithoutGrandTotal, where field 0 is not rolled up and so has
        // no flag; carrying the field index here is what lets the transformer put each flag
        // back against the right field.
        var flagCount = AxisRollup.FlagCountFor(mode, fields.Count);
        for (var i = 0; i < flagCount; i++)
        {
            var fieldIndex = AxisRollup.FieldIndexForFlag(mode, i);
            var alias = isRow ? Naming.RowTotalFlagAlias(fieldIndex) : Naming.ColumnTotalFlagAlias(fieldIndex);
            outputColumns.Add(new QueryPlanColumn(
                Naming.AliasReaderName(alias),
                isRow ? QueryPlanColumnRole.RowTotalFlag : QueryPlanColumnRole.ColumnTotalFlag,
                null,
                null,
                "boolean",
                null,
                fieldIndex));
        }

        var columnRefs = fields.Select(f => DaxIdentifierQuoting.QuoteColumn(f.TableName, f.MemberName)).ToList();

        if (mode == AxisRollupMode.Grouped)
        {
            // ROLLUPGROUP makes the whole axis ONE rollup group: detail rows plus a single
            // all-blank grand-total row, instead of one granularity per level.
            var flag = isRow ? Naming.RowTotalFlagAlias(0) : Naming.ColumnTotalFlagAlias(0);
            var grouped = fields.Count == 1
                ? columnRefs[0]
                : $"ROLLUPGROUP({string.Join(", ", columnRefs)})";
            args.Add($"ROLLUPADDISSUBTOTAL({grouped}, \"{flag}\")");
            return;
        }

        // PerLevelWithoutGrandTotal leaves the OUTERMOST field out of the rollup and groups by
        // it plainly. Every intermediate subtotal still comes back -- they are the rows where
        // the deeper fields are rolled up -- but the all-blank row that would be the grand
        // total is never produced, because producing it is what rolling up field 0 means.
        // Excluding it in the plan rather than filtering the result keeps every consumer,
        // grid and exports alike, seeing exactly the same rows.
        var firstRolledUpField = mode == AxisRollupMode.PerLevelWithoutGrandTotal ? 1 : 0;

        if (firstRolledUpField == 1)
        {
            args.Add(columnRefs[0]);
        }

        var parts = new List<string>();
        for (var i = firstRolledUpField; i < fields.Count; i++)
        {
            var alias = isRow ? Naming.RowTotalFlagAlias(i) : Naming.ColumnTotalFlagAlias(i);
            parts.Add(columnRefs[i]);
            parts.Add($"\"{alias}\"");
        }

        args.Add($"ROLLUPADDISSUBTOTAL({string.Join(", ", parts)})");
    }

    private static string BuildFilterExpression(ResolvedFilterItem filter)
    {
        var columnRef = DaxIdentifierQuoting.QuoteColumn(filter.TableName, filter.ColumnName);
        var literals = filter.Values.Select(v => DaxLiteralSerializer.Serialize(v.DataType, v.RawValue));
        var set = "{" + string.Join(", ", literals) + "}";

        return filter.Mode switch
        {
            "include" => $"TREATAS({set}, {columnRef})",
            "exclude" => $"FILTER(ALL({columnRef}), NOT({columnRef} IN {set}))",
            _ => throw new InvalidOperationException($"Unsupported filter mode '{filter.Mode}'; the validator must reject this before compilation.")
        };
    }

    private readonly record struct OrderKey(string Expression, string Direction);

    /// <summary>
    /// Builds one axis's ORDER BY key block. Explicit sorts for this axis come first (in
    /// the caller's own order); if there are none but the single TopBottom targets this
    /// axis, its own rank becomes the default presentation order; deterministic ASC
    /// tie-breakers for any not-yet-covered axis field are always appended last.
    /// </summary>
    private static List<OrderKey> BuildAxisOrderKeys(
        ResolvedAxis axis,
        ValidatedAnalysis analysis,
        List<string> sortKeyArgs,
        List<QueryPlanColumn> outputColumns)
    {
        var axisFields = axis == ResolvedAxis.Rows ? analysis.Rows : analysis.Columns;
        var otherFields = axis == ResolvedAxis.Rows ? analysis.Columns : analysis.Rows;
        var explicitSorts = (analysis.Sorts ?? Array.Empty<ResolvedSortItem>()).Where(s => s.Target == axis).ToList();
        var isRow = axis == ResolvedAxis.Rows;
        var rollupMode = isRow ? RowRollupMode(analysis) : ColumnRollupMode(analysis);

        var keys = new List<OrderKey>();
        var coveredLabelFields = new HashSet<(string TableName, string MemberName)>();

        // TASK-0018. The subtotal flag for field i, emitted by ROLLUPADDISSUBTOTAL in
        // AppendAxis, is TRUE exactly when field i is rolled up on this row. It is what
        // distinguishes rows that are otherwise INDISTINGUISHABLE to ORDER BY: a rollup and
        // a deeper row can carry identical values in every grouping column (a ragged
        // hierarchy padded with blanks, or a member whose remaining levels are all blank),
        // and DAX guarantees no stable order between tied rows.
        //
        // Emitted DESC and BEFORE the field's own value key, not after. That position is
        // what makes the contract hold in BOTH directions:
        //   - DESC on a boolean puts TRUE first, so the rollup precedes the details it
        //     summarizes, and the grand total (every flag TRUE) precedes everything.
        //   - Placing it AFTER the value would make correctness depend on where BLANK
        //     sorts: a rollup's own value column is BLANK, which sorts first under ASC but
        //     LAST under DESC -- so a label sort DESC would put each subtotal *after* its
        //     own detail rows. Covered by SsasDaxCompilerTests'
        //     "label DESC keeps the subtotal ahead of its own detail rows".
        //
        // TASK-0030: a GROUPED rollup has ONE flag describing the whole axis, so every field
        // resolves to that same flag rather than to its own. Returning null for the deeper
        // fields instead would look equivalent -- the default per-field loop starts at 0 and
        // would emit it anyway -- but an explicit LABEL sort asks for one specific field's
        // key, and a sort on a deeper field would then get no structural key at all: under
        // DESC the grand total's blank value sorts LAST, burying it beneath the rows it
        // summarizes, and under ASC it ties with any genuine (Blank) member on that field.
        // AddKey dedups by expression, so answering with the same flag every time is free.
        OrderKey? SubtotalFlagKey(int fieldIndex)
        {
            if (rollupMode == AxisRollupMode.None)
            {
                return null;
            }

            // The outermost field carries no flag when there is no grand total: nothing is
            // rolled up at that level, so there is no structural row to place ahead of it.
            if (rollupMode == AxisRollupMode.PerLevelWithoutGrandTotal && fieldIndex == 0)
            {
                return null;
            }

            var flagIndex = rollupMode == AxisRollupMode.Grouped ? 0 : fieldIndex;
            var alias = isRow ? Naming.RowTotalFlagAlias(flagIndex) : Naming.ColumnTotalFlagAlias(flagIndex);
            return new OrderKey(Naming.AliasReaderName(alias), "DESC");
        }

        // TASK-0022. A measure sort on a NESTED axis must order siblings within their own
        // parent, not every row globally: one flat key per member scatters a branch's rows
        // by their individual values, so parents land after descendants and branches
        // interleave (measured on the real server before this task).
        //
        // Instead, one key per level, each the measure aggregated at THAT level's ancestor
        // path. It is constant across a branch, so the whole branch takes its root's
        // position and stays contiguous. Interleaved with the structural flag and the value
        // fallback, level by level:
        //
        //     IsSubtotal0 DESC, levelKey0 dir, value0 ASC, IsSubtotal1 DESC, ...
        //
        // The deepest level removes only the other axis, so it is byte-identical to the
        // single key this used to emit -- the old behavior is the last element of the new
        // sequence, not a special case.
        // Every explicit sort for this axis contributes, in the caller's own order --
        // QueryLimits.MaxSorts exists precisely because a compound multi-key sort is part of
        // the contract. An earlier version of this method returned right after the first
        // measure sort, which silently discarded any other sort on the same axis; a
        // well-formed, already-validated request must never lose part of itself in silence.
        //
        // Duplicate keys are dropped rather than emitted twice: a key that already appears
        // earlier can never break a tie the earlier occurrence did not, so re-emitting it
        // would only lengthen the DAX. First occurrence wins, which is what preserves the
        // caller's stated precedence.
        var emitted = new HashSet<string>(StringComparer.Ordinal);
        void AddKey(OrderKey key)
        {
            if (emitted.Add(key.Expression))
            {
                keys.Add(key);
            }
        }

        foreach (var sort in explicitSorts)
        {
            var direction = sort.Direction == "desc" ? "DESC" : "ASC";

            if (sort.Kind == ResolvedSortKind.Label)
            {
                coveredLabelFields.Add((sort.TableName, sort.MemberName));

                // Structural key first, so an explicitly sorted level still keeps its own
                // rollup ahead of its details in either direction. The user's chosen
                // direction still decides the order of the members themselves.
                var fieldIndex = IndexOfField(axisFields, sort.TableName, sort.MemberName);
                if (fieldIndex >= 0 && SubtotalFlagKey(fieldIndex) is { } flag)
                {
                    AddKey(flag);
                }

                AddKey(new OrderKey(DaxIdentifierQuoting.QuoteColumn(sort.TableName, sort.MemberName), direction));
                continue;
            }

            for (var i = 0; i < axisFields.Count; i++)
            {
                if (SubtotalFlagKey(i) is { } levelFlag)
                {
                    AddKey(levelFlag);
                }

                var removed = otherFields.Concat(axisFields.Skip(i + 1)).ToList();
                var levelAlias = AddSortKeyColumn(sort.MemberName, removed, analysis.Filters, sortKeyArgs, outputColumns);
                AddKey(new OrderKey(Naming.AliasReaderName(levelAlias), direction));
                AddKey(new OrderKey(DaxIdentifierQuoting.QuoteColumn(axisFields[i].TableName, axisFields[i].MemberName), "ASC"));
                coveredLabelFields.Add((axisFields[i].TableName, axisFields[i].MemberName));
            }
        }

        if (keys.Count == 0 && analysis.TopBottom is { } topBottom && topBottom.Target == axis)
        {
            var direction = topBottom.Direction == "top" ? "DESC" : "ASC";
            var alias = AddSortKeyColumn(topBottom.MeasureName, otherFields, analysis.Filters, sortKeyArgs, outputColumns);
            AddKey(new OrderKey(Naming.AliasReaderName(alias), direction));
        }

        for (var i = 0; i < axisFields.Count; i++)
        {
            var field = axisFields[i];
            if (coveredLabelFields.Contains((field.TableName, field.MemberName)))
            {
                continue;
            }

            if (SubtotalFlagKey(i) is { } flag)
            {
                AddKey(flag);
            }

            // TASK-0021: the model's own order comes before the caption, so a field whose
            // captions are not alphabetically meaningful still reads in business order. The
            // caption key stays behind it as the deterministic tie-break when two members
            // share a sort key, or when the model defines none.
            if (field.SortByColumnName is not null)
            {
                var modelAlias = AddModelSortKeyColumn(field, analysis.Measures, sortKeyArgs, outputColumns);
                AddKey(new OrderKey(Naming.AliasReaderName(modelAlias), "ASC"));
            }

            AddKey(new OrderKey(DaxIdentifierQuoting.QuoteColumn(field.TableName, field.MemberName), "ASC"));
        }

        return keys;
    }

    private static int IndexOfField(IReadOnlyList<ResolvedFieldItem> fields, string tableName, string memberName)
    {
        for (var i = 0; i < fields.Count; i++)
        {
            if (fields[i].TableName == tableName && fields[i].MemberName == memberName)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>
    /// Emits a named SUMMARIZECOLUMNS expression ("__sortKeyN") for a measure-based sort
    /// or Top/Bottom-N presentation key: the measure aggregated with the OTHER axis's own
    /// columns removed from filter context (CALCULATE(measure, ALL(...))), so the value
    /// is identical for every appearance of a given target-axis member. Registered with
    /// QueryPlanColumnRole.SortKey so IQueryResultTransformer never reads it as a cell.
    ///
    /// If one of the OTHER axis's columns is also targeted by an active Context Filter
    /// (<paramref name="filters"/>), that column's own filter expression is re-applied as
    /// an additional CALCULATE modifier alongside the ALL(...) -- the standard "ALL(...)
    /// except column X" DAX idiom, where a narrower same-column filter argument overrides
    /// a broader ALL() in the same CALCULATE call. Without this, ALL(...) would also
    /// silently clear the query's own filter on that column, computing the sort key over
    /// unfiltered data while the displayed cells (built without this ALL() wrapper)
    /// correctly respect the filter -- producing a presentation order that does not match
    /// the filtered totals actually shown. Empirically confirmed against a real local
    /// SSAS instance (QueryPipelineIntegrationTests
    /// Pipeline_SortByMeasure_WithOverlappingFilterOnOtherAxis_MatchesFilteredTotals).
    /// </summary>
    /// <param name="removedFields">
    /// Every column to take OUT of the sort key's filter context. Always the other axis's
    /// own fields -- so one target-axis member has one key regardless of how the other axis
    /// splits it. For a hierarchy-aware measure sort (TASK-0022) it ALSO carries the deeper
    /// fields of the target axis itself, which is what turns the key into "the ancestor's
    /// total at this level": constant across a whole branch, so the branch sorts as a unit
    /// instead of its rows scattering by their individual values.
    /// </param>
    /// <summary>
    /// Projects the model-defined Sort By Column (TASK-0021) for one axis field as a named
    /// extension column, so default ordering follows the order the model author declared
    /// instead of the caption's alphabetical order -- fiscal periods, month names and coded
    /// accounts all sort by their business key this way.
    ///
    /// MAX(target) rather than the bare column because SUMMARIZECOLUMNS can only order by
    /// something it returns or groups by, and grouping by the target was measured to change
    /// cardinality (9 rows became 17) by splitting each display member by its sort key.
    /// Inside a row's own group context display and sort column are functionally dependent,
    /// so MAX is that member's single value; for a rollup row it is the MAX over the
    /// rolled-up set, which is meaningless as an ordering value and harmless, because the
    /// IsSubtotal flag already placed the rollup ahead of its branch.
    ///
    /// The blank guard tests EVERY measure, not just one. SUMMARIZECOLUMNS drops a row only
    /// when every extension column is blank, so the key has to be blank exactly when the
    /// row carries no measure value at all -- guarding on a single measure would blank the
    /// key (and so degrade the order) for a row another selected measure legitimately keeps.
    /// </summary>
    private static string AddModelSortKeyColumn(
        ResolvedFieldItem field,
        IReadOnlyList<ResolvedFieldItem> measures,
        List<string> sortKeyArgs,
        List<QueryPlanColumn> outputColumns)
    {
        var index = sortKeyArgs.Count;
        var alias = Naming.SortKeyAlias(index);
        var targetRef = DaxIdentifierQuoting.QuoteColumn(field.TableName, field.SortByColumnName!);

        if (measures.Count == 0)
        {
            // Never emit an unguarded key. With no measure there is no extension column, so
            // SUMMARIZECOLUMNS eliminates nothing; adding this one would start eliminating
            // rows whose sort target is blank -- the exact cardinality change this design
            // exists to avoid. AnalysisValidator already rejects a measureless analysis
            // (ValidationFailureCode.NoMeasures), so this fails loudly if that rule is ever
            // relaxed, instead of silently dropping rows.
            throw new InvalidOperationException(
                "A model sort key needs at least one selected measure to guard against row elimination.");
        }

        var allBlank = string.Join(
            " && ",
            measures.Select(m => $"ISBLANK({DaxIdentifierQuoting.QuoteMeasure(m.MemberName)})"));
        var valueExpr = $"IF({allBlank}, BLANK(), CALCULATE(MAX({targetRef})))";

        sortKeyArgs.Add($"\"{alias}\", {valueExpr}");
        outputColumns.Add(new QueryPlanColumn(Naming.AliasReaderName(alias), QueryPlanColumnRole.SortKey, null, null, "double", null, null));

        return alias;
    }

    private static string AddSortKeyColumn(
        string measureName,
        IReadOnlyList<ResolvedFieldItem> removedFields,
        IReadOnlyList<ResolvedFilterItem> filters,
        List<string> sortKeyArgs,
        List<QueryPlanColumn> outputColumns)
    {
        var index = sortKeyArgs.Count;
        var alias = Naming.SortKeyAlias(index);
        var measureRef = DaxIdentifierQuoting.QuoteMeasure(measureName);
        var removedRefs = removedFields.Select(f => DaxIdentifierQuoting.QuoteColumn(f.TableName, f.MemberName)).ToList();

        string valueExpr;
        if (removedRefs.Count == 0)
        {
            valueExpr = measureRef;
        }
        else
        {
            var calcArgs = new List<string> { measureRef, $"ALL({string.Join(", ", removedRefs)})" };

            // Re-apply any Context Filter that targets one of the removed columns. Without
            // this, ALL(...) also clears the query's own filter on that column and the key
            // is computed over unfiltered data while the displayed cells respect the filter
            // -- a presentation order that disagrees with the totals on screen. Applies to
            // same-axis removals for exactly the same reason it applies to the other axis.
            foreach (var field in removedFields)
            {
                var overlappingFilter = filters.FirstOrDefault(f =>
                    f.Values.Count > 0 && f.TableName == field.TableName && f.ColumnName == field.MemberName);
                if (overlappingFilter is not null)
                {
                    calcArgs.Add(BuildFilterExpression(overlappingFilter));
                }
            }

            valueExpr = $"CALCULATE({string.Join(", ", calcArgs)})";
        }

        // SUMMARIZECOLUMNS drops a grouping row only when EVERY extension column is blank.
        // An ancestor-level key is non-blank for a whole branch, so without this guard a
        // sort would resurrect rows whose own measure is blank -- measured on the real
        // server: the same analysis returned 73 rows sorted and 53 unsorted. Ordering must
        // never change WHICH rows exist, only their sequence, so the key is forced blank
        // exactly when the row's own measure is blank, which is the same condition the
        // unsorted query drops on.
        valueExpr = $"IF(ISBLANK({measureRef}), BLANK(), {valueExpr})";

        sortKeyArgs.Add($"\"{alias}\", {valueExpr}");
        outputColumns.Add(new QueryPlanColumn(Naming.AliasReaderName(alias), QueryPlanColumnRole.SortKey, null, null, "double", null, null));

        return alias;
    }

    /// <summary>
    /// Builds the DEFINE VAR __topBottom = TOPN(...) block that ranks the target axis's
    /// own group-by combinations (ignoring the other axis entirely -- the MVP "overall,
    /// not per-parent" scope) and returns the TREATAS(...) filter argument that restricts
    /// the outer query to exactly that ranked set.
    /// </summary>
    private static string BuildTopBottomDefine(
        ResolvedTopBottomItem topBottom,
        ValidatedAnalysis analysis,
        List<string> filterExpressions,
        out string treatAsFilterArg)
    {
        var axisFields = topBottom.Target == ResolvedAxis.Rows ? analysis.Rows : analysis.Columns;
        var axisColumnRefs = axisFields.Select(f => DaxIdentifierQuoting.QuoteColumn(f.TableName, f.MemberName)).ToList();
        var measureRef = DaxIdentifierQuoting.QuoteMeasure(topBottom.MeasureName);

        var rankArgs = new List<string>(axisColumnRefs);
        rankArgs.AddRange(filterExpressions);
        rankArgs.Add($"\"@rank\", {measureRef}");

        var rankingTable = "SUMMARIZECOLUMNS(\n            " + string.Join(",\n            ", rankArgs) + "\n        )";

        // TOPN's own "order" argument: 0 = descending (highest value first, the
        // default), 1 = ascending (lowest value first). "top" wants the highest values,
        // so descending (0); "bottom" wants the lowest values, so ascending (1). Verified
        // empirically against a real local SSAS instance by the real-SSAS Top/Bottom N
        // proof tests (known Adventure Works category sales ranking).
        var rankOrder = topBottom.Direction == "top" ? "0" : "1";
        var tieBreakerPairs = string.Join(", ", axisColumnRefs.Select(r => $"{r}, 1"));
        var orderByArgs = axisColumnRefs.Count == 0
            ? $"[@rank], {rankOrder}"
            : $"[@rank], {rankOrder}, {tieBreakerPairs}";

        var topN = $"TOPN(\n            {topBottom.Count.ToString(CultureInfo.InvariantCulture)},\n            {rankingTable},\n            {orderByArgs}\n        )";

        var defineBlock = "DEFINE\n    VAR __topBottom =\n        " + topN;

        var selectArgs = axisColumnRefs.Select((r, i) => $"\"k{i}\", {r}");
        var selectColumns = $"SELECTCOLUMNS(__topBottom, {string.Join(", ", selectArgs)})";
        treatAsFilterArg = $"TREATAS({selectColumns}, {string.Join(", ", axisColumnRefs)})";

        return defineBlock;
    }

    /// <summary>
    /// Hash of the normalized semantic state plus a structural model-version proxy
    /// (docs/architecture/DAX_COMPILER.md compilation stage 8). Sorts are hashed in
    /// submission order (order is semantically significant, like Rows/Columns/Measures);
    /// TopBottom is a single value so its fields are concatenated directly.
    /// </summary>
    private static string ComputeFingerprint(ValidatedAnalysis analysis, ModelMetadata metadata)
    {
        var sb = new StringBuilder();

        sb.Append("model=").Append(metadata.ModelId).Append(';');
        sb.Append("rows=").AppendJoin(',', analysis.Rows.Select(r => r.ObjectId)).Append(';');
        sb.Append("cols=").AppendJoin(',', analysis.Columns.Select(c => c.ObjectId)).Append(';');
        sb.Append("meas=").AppendJoin(',', analysis.Measures.Select(m => m.ObjectId)).Append(';');
        sb.Append("filters=").AppendJoin(
            ',',
            analysis.Filters
                .OrderBy(f => f.ObjectId, StringComparer.Ordinal)
                .Select(f => $"{f.ObjectId}:{f.Mode}:{string.Join('|', f.Values.Select(v => v.RawValue).OrderBy(v => v, StringComparer.Ordinal))}")).Append(';');
        sb.Append("totals=").Append(analysis.Totals.Rows).Append(',').Append(analysis.Totals.Columns).Append(',').Append(analysis.Totals.Subtotals).Append(';');
        sb.Append("suppress=")
            .Append(analysis.Suppression.BlankRows).Append(',')
            .Append(analysis.Suppression.BlankColumns).Append(',')
            .Append(analysis.Suppression.ZeroRows).Append(',')
            .Append(analysis.Suppression.ZeroColumns).Append(';');

        var sorts = analysis.Sorts ?? Array.Empty<ResolvedSortItem>();
        sb.Append("sorts=").AppendJoin(
            ',',
            sorts.Select(s => $"{s.Target}:{s.Kind}:{s.TableName}.{s.MemberName}:{s.Direction}")).Append(';');

        if (analysis.TopBottom is { } topBottom)
        {
            sb.Append("topBottom=")
                .Append(topBottom.Target).Append(':')
                .Append(topBottom.MeasureTableName).Append('.').Append(topBottom.MeasureName).Append(':')
                .Append(topBottom.Direction).Append(':')
                .Append(topBottom.Count).Append(';');
        }
        else
        {
            sb.Append("topBottom=none;");
        }

        sb.Append("modelVersion=").Append(ComputeModelStructureHash(metadata));

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }

    private static string ComputeModelStructureHash(ModelMetadata metadata)
    {
        var sb = new StringBuilder();
        foreach (var table in metadata.Tables.OrderBy(t => t.Name, StringComparer.Ordinal))
        {
            sb.Append('T').Append(table.Name).Append(':').Append(table.IsVisible).Append(';');
            foreach (var column in table.Columns.OrderBy(c => c.Name, StringComparer.Ordinal))
            {
                sb.Append('C').Append(column.Name).Append(':').Append(column.DataType).Append(':').Append(column.IsVisible).Append(';');
            }

            foreach (var measure in table.Measures.OrderBy(m => m.Name, StringComparer.Ordinal))
            {
                sb.Append('M').Append(measure.Name).Append(':').Append(measure.DataType).Append(':').Append(measure.IsVisible).Append(';');
            }
        }

        var bytes = Encoding.UTF8.GetBytes(sb.ToString());
        var hash = SHA256.HashData(bytes);
        return Convert.ToHexString(hash)[..16].ToLowerInvariant();
    }
}
