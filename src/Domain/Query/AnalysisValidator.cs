using SsasStudio.Domain.Metadata;

namespace SsasStudio.Domain.Query;

/// <summary>
/// Resolves every object ID in an AnalysisDefinition against the callers
/// own authorized ModelMetadata snapshot (never a live re-fetch, never a
/// second/different snapshot) and enforces docs/architecture/ANALYSIS_STATE.md
/// "Validation rules" plus docs/architecture/DAX_COMPILER.md compilation stage 1-2. Pure,
/// adapter-neutral domain logic (ADR-002): no ADOMD/DAX-specific dependency.
/// </summary>
public sealed class AnalysisValidator : IAnalysisValidator
{
    /// <param name="SortByColumnName">
    /// INTERNAL (TASK-0021): the model-defined Sort By Column for this object, already
    /// resolved same-table inside the caller's own security-scoped snapshot, or null. Never
    /// accepted from the request and never echoed back to the client -- it exists so the
    /// compiler can order by the model's own key instead of the caption.
    /// </param>
    private sealed record AuthorizedObject(
        AnalysisObjectKind Kind,
        string TableName,
        string MemberName,
        string DataType,
        string? FormatString,
        string? SortByColumnName = null);

    public ValidationResult Validate(AnalysisDefinition analysis, ModelMetadata metadata, QueryLimits limits)
    {
        var failures = new List<ValidationFailure>();

        if (analysis.SchemaVersion != 1)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedSchemaVersion, $"schemaVersion {analysis.SchemaVersion} is not supported."));
            return ValidationResult.Failed(failures);
        }

        if (string.IsNullOrEmpty(analysis.ModelId) || !string.Equals(analysis.ModelId, metadata.ModelId, StringComparison.Ordinal))
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.ModelMismatch, "analysis.modelId does not match the authorized model for this request."));
            return ValidationResult.Failed(failures);
        }

        var authorized = BuildAuthorizedObjects(metadata);

        var rows = ResolveAxis(analysis.Rows, ResolvedAxis.Rows, authorized, failures);
        var columns = ResolveAxis(analysis.Columns, ResolvedAxis.Columns, authorized, failures);
        var measures = ResolveAxis(analysis.Measures, ResolvedAxis.Measures, authorized, failures);
        var filters = ResolveFilters(analysis.Filters, authorized, failures);

        CheckCrossAxisDuplicate(rows, columns, failures);

        if (measures.Count == 0)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.NoMeasures, "At least one measure is required."));
        }
        else if (measures.Count > limits.MaxMeasures)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TooManyMeasures, $"At most {limits.MaxMeasures} measures are allowed."));
        }

        if (rows.Count == 0 && columns.Count == 0)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.NoRowsOrColumns, "At least one row or column field is required."));
        }

        if (rows.Count > limits.MaxFieldsPerAxis)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TooManyFieldsOnAxis, $"At most {limits.MaxFieldsPerAxis} row fields are allowed."));
        }

        if (columns.Count > limits.MaxFieldsPerAxis)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TooManyFieldsOnAxis, $"At most {limits.MaxFieldsPerAxis} column fields are allowed."));
        }

        var sorts = ResolveSorts(analysis.Sorts, rows, columns, measures, limits, failures);
        var topBottom = ResolveTopBottom(analysis.TopBottom, rows, columns, measures, limits, failures);

        if (failures.Count > 0)
        {
            return ValidationResult.Failed(failures);
        }

        var validated = new ValidatedAnalysis(
            metadata.ModelId,
            rows,
            columns,
            measures,
            filters,
            analysis.Totals,
            analysis.Suppression,
            sorts,
            topBottom);

        return ValidationResult.Success(validated);
    }

    private static Dictionary<string, AuthorizedObject> BuildAuthorizedObjects(ModelMetadata metadata)
    {
        var authorized = new Dictionary<string, AuthorizedObject>(StringComparer.Ordinal);

        foreach (var table in metadata.Tables)
        {
            if (!table.IsVisible)
            {
                continue;
            }

            foreach (var column in table.Columns)
            {
                if (!column.IsVisible)
                {
                    continue;
                }

                var objectId = string.Join("::", "column", table.Name, column.Name);
                authorized[objectId] = new AuthorizedObject(AnalysisObjectKind.Column, table.Name, column.Name, column.DataType, null, column.SortByColumnName);
            }

            foreach (var measure in table.Measures)
            {
                if (!measure.IsVisible)
                {
                    continue;
                }

                var objectId = string.Join("::", "measure", table.Name, measure.Name);
                authorized[objectId] = new AuthorizedObject(AnalysisObjectKind.Measure, table.Name, measure.Name, measure.DataType, measure.FormatString);
            }

            // TASK-0017: a Level resolves to its underlying column BEFORE it reaches this
            // dictionary -- authorized as AnalysisObjectKind.Column against the level's
            // resolved ColumnName/DataType, not a new AnalysisObjectKind. Every downstream
            // consumer (ResolveAxis/ResolveFilters/ResolveSorts/ResolveTopBottom,
            // SsasDaxCompiler) is therefore unchanged: a level::... object ID is
            // indistinguishable from the matching column::... one from here on, except
            // that both may now legitimately resolve to the SAME physical
            // (TableName, MemberName) -- see the physical-key duplicate checks in
            // ResolveAxis/CheckCrossAxisDuplicate below.
            foreach (var hierarchy in table.Hierarchies)
            {
                if (!hierarchy.IsVisible)
                {
                    continue;
                }

                foreach (var level in hierarchy.Levels)
                {
                    if (!level.IsVisible)
                    {
                        continue;
                    }

                    var objectId = string.Join("::", "level", table.Name, hierarchy.Name, level.Name);

                    // TASK-0021: a level orders by ITS UNDERLYING COLUMN's model sort key.
                    // Looked up against table.Columns rather than the authorized dictionary
                    // on purpose -- a level's underlying column is frequently hidden
                    // (measured: 19 of 86 levels), so it is deliberately absent from the
                    // authorized set as a selectable object while still being the column
                    // this level resolves to.
                    var levelColumn = table.Columns.FirstOrDefault(c => c.Name == level.ColumnName);

                    authorized[objectId] = new AuthorizedObject(
                        AnalysisObjectKind.Column,
                        table.Name,
                        level.ColumnName,
                        level.DataType,
                        null,
                        levelColumn?.SortByColumnName);
                }
            }
        }

        return authorized;
    }

    private static List<ResolvedFieldItem> ResolveAxis(
        IReadOnlyList<AxisItem> items,
        ResolvedAxis axis,
        Dictionary<string, AuthorizedObject> authorized,
        List<ValidationFailure> failures)
    {
        var result = new List<ResolvedFieldItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        // TASK-0017: a level::... object ID and a column::... object ID can now resolve to
        // the SAME physical (TableName, MemberName) -- e.g. Rows containing both
        // "level::Date::Calendar::Year" and "column::Date::Calendar Year" -- which the raw
        // ObjectId-keyed `seen` set above would not catch. Without this, SsasDaxCompiler.
        // AppendAxis would append the same 'Table'[Column] reference twice into
        // SUMMARIZECOLUMNS's flat group-by list, and both QueryPlanColumn entries would
        // share the identical Naming.GroupByReaderName reader name, which
        // SsasQueryResultTransformer.Transform's reader-name-keyed ordinal dictionary would
        // silently collapse to one ordinal.
        var seenPhysical = new HashSet<(string TableName, string MemberName)>();

        for (var i = 0; i < items.Count; i++)
        {
            var item = items[i];

            if (!seen.Add(item.ObjectId))
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.DuplicateOnAxis, $"'{item.ObjectId}' appears more than once on the {axis} axis."));
                continue;
            }

            if (!authorized.TryGetValue(item.ObjectId, out var resolved))
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.UnknownObject, $"'{item.ObjectId}' is not an authorized object for this model."));
                continue;
            }

            if (!seenPhysical.Add((resolved.TableName, resolved.MemberName)))
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.DuplicateOnAxis, $"'{item.ObjectId}' refers to the same underlying field as another item already on the {axis} axis."));
                continue;
            }

            var expectedKind = axis == ResolvedAxis.Measures ? AnalysisObjectKind.Measure : AnalysisObjectKind.Column;
            if (resolved.Kind != expectedKind)
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.IneligibleAxis, $"'{item.ObjectId}' is not eligible for the {axis} axis."));
                continue;
            }

            result.Add(new ResolvedFieldItem(axis, result.Count, item.ObjectId, resolved.Kind, resolved.TableName, resolved.MemberName, resolved.DataType, resolved.FormatString, resolved.SortByColumnName));
        }

        return result;
    }

    private static List<ResolvedFilterItem> ResolveFilters(
        IReadOnlyList<FilterAxisItem> items,
        Dictionary<string, AuthorizedObject> authorized,
        List<ValidationFailure> failures)
    {
        var result = new List<ResolvedFilterItem>();
        var seen = new HashSet<string>(StringComparer.Ordinal);

        foreach (var item in items)
        {
            if (!seen.Add(item.ObjectId))
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.DuplicateOnAxis, $"'{item.ObjectId}' appears more than once on the filters axis."));
                continue;
            }

            if (item.Mode != "include" && item.Mode != "exclude")
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedFilterMode, $"Filter mode '{item.Mode}' for '{item.ObjectId}' is not supported."));
                continue;
            }

            if (!authorized.TryGetValue(item.ObjectId, out var resolved) || resolved.Kind != AnalysisObjectKind.Column)
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.UnknownObject, $"'{item.ObjectId}' is not an authorized filterable column for this model."));
                continue;
            }

            var values = new List<ResolvedFilterValue>();
            var valid = true;

            foreach (var value in item.Values)
            {
                if (!string.Equals(value.Type, resolved.DataType, StringComparison.Ordinal))
                {
                    failures.Add(new ValidationFailure(
                        ValidationFailureCode.FilterTypeMismatch,
                        $"Filter value type '{value.Type}' for '{item.ObjectId}' does not match the column's data type '{resolved.DataType}'."));
                    valid = false;
                    continue;
                }

                if (!TypedValueFormat.IsWellFormed(resolved.DataType, value.Key))
                {
                    failures.Add(new ValidationFailure(
                        ValidationFailureCode.FilterValueFormat,
                        $"Filter value '{value.Key}' for '{item.ObjectId}' is not a well-formed {resolved.DataType} value."));
                    valid = false;
                    continue;
                }

                values.Add(new ResolvedFilterValue(value.Key, resolved.DataType));
            }

            if (!valid)
            {
                continue;
            }

            result.Add(new ResolvedFilterItem(item.ObjectId, resolved.TableName, resolved.MemberName, resolved.DataType, item.Mode, values));
        }

        return result;
    }

    /// <summary>
    /// Compares the RESOLVED (TableName, MemberName) tuple, not the raw ObjectId string --
    /// required since TASK-0017: a level::... field on one axis and a column::... field on
    /// the other axis can resolve to the same physical column (see ResolveAxis's matching
    /// seenPhysical comment for why this matters, not just cosmetically).
    /// </summary>
    private static void CheckCrossAxisDuplicate(
        IReadOnlyList<ResolvedFieldItem> rows,
        IReadOnlyList<ResolvedFieldItem> columns,
        List<ValidationFailure> failures)
    {
        var rowPhysicalFields = new HashSet<(string TableName, string MemberName)>(rows.Select(r => (r.TableName, r.MemberName)));
        foreach (var column in columns)
        {
            if (rowPhysicalFields.Contains((column.TableName, column.MemberName)))
            {
                failures.Add(new ValidationFailure(
                    ValidationFailureCode.DuplicateGroupByName,
                    $"'{column.ObjectId}' cannot appear on both the rows and columns axes in the same query."));
            }
        }
    }

    /// <summary>
    /// Resolves AnalysisDefinition.Sorts per SortSpec's contract: By must match an
    /// object ID already resolved onto the target axis (label sort) or already resolved
    /// as a measure (measure sort) -- never a fresh authorized-metadata lookup, so a sort
    /// can never reference an object the caller did not already legitimately place on
    /// this same analysis.
    /// </summary>
    private static List<ResolvedSortItem> ResolveSorts(
        IReadOnlyList<SortSpec>? sorts,
        IReadOnlyList<ResolvedFieldItem> rows,
        IReadOnlyList<ResolvedFieldItem> columns,
        IReadOnlyList<ResolvedFieldItem> measures,
        QueryLimits limits,
        List<ValidationFailure> failures)
    {
        var result = new List<ResolvedSortItem>();
        if (sorts is null || sorts.Count == 0)
        {
            return result;
        }

        if (sorts.Count > limits.MaxSorts)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TooManySorts, $"At most {limits.MaxSorts} sort keys are allowed."));
        }

        var seen = new HashSet<(string Target, string By)>();

        foreach (var sort in sorts)
        {
            if (sort.Target != "rows" && sort.Target != "columns")
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedSortTarget, $"Sort target '{sort.Target}' is not supported."));
                continue;
            }

            if (sort.Direction != "asc" && sort.Direction != "desc")
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedSortDirection, $"Sort direction '{sort.Direction}' is not supported."));
                continue;
            }

            if (!seen.Add((sort.Target, sort.By)))
            {
                failures.Add(new ValidationFailure(ValidationFailureCode.DuplicateSort, $"Sort by '{sort.By}' for target '{sort.Target}' is specified more than once."));
                continue;
            }

            var targetAxisKind = sort.Target == "rows" ? ResolvedAxis.Rows : ResolvedAxis.Columns;
            var targetAxisFields = sort.Target == "rows" ? rows : columns;

            var labelField = targetAxisFields.FirstOrDefault(f => f.ObjectId == sort.By);
            if (labelField is not null)
            {
                result.Add(new ResolvedSortItem(targetAxisKind, ResolvedSortKind.Label, labelField.TableName, labelField.MemberName, sort.Direction));
                continue;
            }

            var measureField = measures.FirstOrDefault(m => m.ObjectId == sort.By);
            if (measureField is not null)
            {
                if (targetAxisFields.Count == 0)
                {
                    failures.Add(new ValidationFailure(ValidationFailureCode.SortTargetAxisEmpty, $"Cannot sort the {sort.Target} axis by a measure when it has no fields."));
                    continue;
                }

                result.Add(new ResolvedSortItem(targetAxisKind, ResolvedSortKind.Measure, measureField.TableName, measureField.MemberName, sort.Direction));
                continue;
            }

            failures.Add(new ValidationFailure(
                ValidationFailureCode.SortByNotOnAnalysis,
                $"Sort 'by' value '{sort.By}' must already be a field on the {sort.Target} axis or a measure already in this analysis."));
        }

        return result;
    }

    /// <summary>
    /// Resolves AnalysisDefinition.TopBottom per TopBottomSpec's contract: By must match
    /// a measure object ID already resolved as part of this same analysis (same
    /// "no fresh lookup" safety property as ResolveSorts).
    /// </summary>
    private static ResolvedTopBottomItem? ResolveTopBottom(
        TopBottomSpec? topBottom,
        IReadOnlyList<ResolvedFieldItem> rows,
        IReadOnlyList<ResolvedFieldItem> columns,
        IReadOnlyList<ResolvedFieldItem> measures,
        QueryLimits limits,
        List<ValidationFailure> failures)
    {
        if (topBottom is null)
        {
            return null;
        }

        if (topBottom.Target != "rows" && topBottom.Target != "columns")
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedTopBottomTarget, $"Top/Bottom N target '{topBottom.Target}' is not supported."));
            return null;
        }

        if (topBottom.Direction != "top" && topBottom.Direction != "bottom")
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.UnsupportedTopBottomDirection, $"Top/Bottom N direction '{topBottom.Direction}' is not supported."));
            return null;
        }

        if (topBottom.Count < 1 || topBottom.Count > limits.MaxTopBottomCount)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TopBottomCountOutOfRange, $"Top/Bottom N count must be between 1 and {limits.MaxTopBottomCount}."));
            return null;
        }

        var targetAxisKind = topBottom.Target == "rows" ? ResolvedAxis.Rows : ResolvedAxis.Columns;
        var targetAxisFields = topBottom.Target == "rows" ? rows : columns;

        if (targetAxisFields.Count == 0)
        {
            failures.Add(new ValidationFailure(ValidationFailureCode.TopBottomTargetAxisEmpty, $"Cannot apply Top/Bottom N to the {topBottom.Target} axis when it has no fields."));
            return null;
        }

        var measureField = measures.FirstOrDefault(m => m.ObjectId == topBottom.By);
        if (measureField is null)
        {
            failures.Add(new ValidationFailure(
                ValidationFailureCode.TopBottomByNotAMeasure,
                $"Top/Bottom N 'by' value '{topBottom.By}' must already be a measure in this analysis."));
            return null;
        }

        return new ResolvedTopBottomItem(targetAxisKind, measureField.TableName, measureField.MemberName, topBottom.Direction, topBottom.Count);
    }
}
