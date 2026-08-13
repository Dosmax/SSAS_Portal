namespace SsasStudio.Domain.Query;

public enum ValidationFailureCode
{
    ModelMismatch,
    UnknownObject,
    ObjectNotVisible,
    IneligibleAxis,
    DuplicateOnAxis,
    DuplicateGroupByName,
    UnsupportedFilterMode,
    FilterTypeMismatch,
    FilterValueFormat,
    NoMeasures,
    NoRowsOrColumns,
    TooManyMeasures,
    TooManyFieldsOnAxis,
    UnsupportedSchemaVersion,
    UnsupportedSortTarget,
    UnsupportedSortDirection,
    DuplicateSort,
    TooManySorts,
    SortByNotOnAnalysis,
    SortTargetAxisEmpty,
    UnsupportedTopBottomTarget,
    UnsupportedTopBottomDirection,
    TopBottomByNotAMeasure,
    TopBottomCountOutOfRange,
    TopBottomTargetAxisEmpty
}

/// <summary>
/// One validation failure. <paramref name="Detail"/> is safe to return to an
/// authenticated, authorized caller for this request (it may name the object ID the
/// caller itself supplied), but must never be used to enumerate hidden/unauthorized
/// object names the caller did not already send.
/// </summary>
public sealed record ValidationFailure(ValidationFailureCode Code, string Detail);

public sealed record ValidationResult(bool IsValid, ValidatedAnalysis? Analysis, IReadOnlyList<ValidationFailure> Failures)
{
    public static ValidationResult Success(ValidatedAnalysis analysis) => new(true, analysis, Array.Empty<ValidationFailure>());

    public static ValidationResult Failed(IReadOnlyList<ValidationFailure> failures) => new(false, null, failures);
}

/// <summary>Which shelf a resolved field belongs to, kept distinct from filter items.</summary>
public enum ResolvedAxis
{
    Rows,
    Columns,
    Measures
}

/// <summary>
/// A rows/columns/measures item after resolution against authorized metadata: the
/// object ID it came from, its axis, its underlying table/column-or-measure name, its
/// declared data type (columns; "string" placeholder is never used for measures because
/// measures are typed too), and its FormatString (measures only).
/// </summary>
public sealed record ResolvedFieldItem(
    ResolvedAxis Axis,
    int AxisIndex,
    string ObjectId,
    AnalysisObjectKind Kind,
    string TableName,
    string MemberName,
    string DataType,
    string? FormatString,
    string? SortByColumnName = null);

/// <summary>A resolved, type-checked filter value: the raw text plus the column's own
/// authoritative data type it will be serialized against.</summary>
public sealed record ResolvedFilterValue(string RawValue, string DataType);

public sealed record ResolvedFilterItem(
    string ObjectId,
    string TableName,
    string ColumnName,
    string DataType,
    string Mode,
    IReadOnlyList<ResolvedFilterValue> Values);

/// <summary>Whether a resolved sort key orders by a group-by field's own label value, or
/// by a measure's value (aggregated across the other axis; see <see cref="SortSpec"/>).</summary>
public enum ResolvedSortKind
{
    Label,
    Measure
}

/// <summary>
/// A resolved, safe-to-compile sort key: which axis it presents, whether it orders by a
/// label or a measure, the underlying table/member name (resolved from whichever
/// already-resolved row/column/measure item <see cref="SortSpec.By"/> matched — never a
/// fresh metadata lookup), and direction ("asc"/"desc").
/// </summary>
public sealed record ResolvedSortItem(
    ResolvedAxis Target,
    ResolvedSortKind Kind,
    string TableName,
    string MemberName,
    string Direction);

/// <summary>
/// The resolved, MVP-scoped "overall" Top/Bottom N: target axis, the measure it ranks by
/// (resolved from an already-resolved measure item), direction ("top"/"bottom"), and a
/// bounded count.
/// </summary>
public sealed record ResolvedTopBottomItem(
    ResolvedAxis Target,
    string MeasureTableName,
    string MeasureName,
    string Direction,
    int Count);

/// <summary>
/// Normalized, fully authorized form of <see cref="AnalysisDefinition"/>, deterministically
/// ordered (rows, then columns, then measures, then filters, all in their original axis
/// order) and ready for <see cref="IDaxCompiler"/>. Nothing here still needs metadata
/// lookups; the compiler trusts every value in this type completely.
/// </summary>
public sealed record ValidatedAnalysis(
    string ModelId,
    IReadOnlyList<ResolvedFieldItem> Rows,
    IReadOnlyList<ResolvedFieldItem> Columns,
    IReadOnlyList<ResolvedFieldItem> Measures,
    IReadOnlyList<ResolvedFilterItem> Filters,
    TotalsFlags Totals,
    SuppressionFlags Suppression,
    IReadOnlyList<ResolvedSortItem>? Sorts = null,
    ResolvedTopBottomItem? TopBottom = null);

public interface IAnalysisValidator
{
    ValidationResult Validate(AnalysisDefinition analysis, Metadata.ModelMetadata metadata, QueryLimits limits);
}
