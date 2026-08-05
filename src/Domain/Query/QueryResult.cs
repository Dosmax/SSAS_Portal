using System.Text.Json.Serialization;

namespace SsasStudio.Domain.Query;

public sealed record AxisFieldDescriptor(string ObjectId, string Caption, string DataType);

public sealed record MeasureDescriptor(string ObjectId, string Caption, string DataType, string? FormatString);

/// <summary>
/// One distinct combination of values for an axis's fields (e.g. one row header or one
/// column header in the crosstab). <paramref name="Values"/>/<paramref name="DisplayValues"/>
/// are positional, one entry per axis field in the same order as the matching
/// <c>RowFields</c>/<c>ColumnFields</c> list. A <c>Values</c>/<c>DisplayValues</c> entry is
/// null either because SSAS rolled that field's value up to a subtotal/grand-total row or
/// column, OR because the underlying dimension member value is a genuine blank -- these two
/// cases are NOT distinguishable from nullness alone. <paramref name="FieldIsRolledUp"/> is
/// the explicit, positional (same length/order as <c>Values</c>) signal that disambiguates
/// them: true exactly where SSAS rolled that specific field up for this entry. Consumers
/// (e.g. the frontend crosstab's subtotal-boundary/collapse-key/row-header-label logic)
/// must use <c>FieldIsRolledUp</c>, never value nullness, to decide "is this a subtotal
/// rollup" vs. "is this a genuine blank value".
/// </summary>
public sealed record AxisMember(
    IReadOnlyList<string?> Values,
    IReadOnlyList<string?> DisplayValues,
    bool IsSubtotal,
    bool IsGrandTotal,
    // Serialized as "rolledUpFields" (not the default camelCase "fieldIsRolledUp") to match
    // the frontend's AxisMember.rolledUpFields (src/Web/src/api/types.ts) -- a name mismatch
    // here previously meant every real (non-mocked) query response left the frontend field
    // undefined, crashing CrosstabGrid.tsx's subtotalBoundary on the very first real result
    // with an unhandled "Cannot read properties of undefined (reading 'findIndex')". Frontend
    // component tests never caught this because they construct QueryResult fixtures directly
    // as TS objects, bypassing the real JSON serialization boundary entirely.
    [property: JsonPropertyName("rolledUpFields")] IReadOnlyList<bool> FieldIsRolledUp);

/// <summary>
/// Distinguishes <c>BLANK</c>/no fact, numeric zero, and formatted-empty text per
/// docs/architecture/DAX_COMPILER.md "Suppression": <paramref name="IsBlank"/> is true
/// only for an actual SSAS BLANK/null, never for a legitimate zero.
/// </summary>
public sealed record CellValue(object? Raw, string Display, bool IsBlank);

/// <summary>
/// The full POST /queries response per docs/architecture/API_CONTRACTS.md "Query
/// response". <see cref="StateRevision"/> and <see cref="CorrelationId"/> are populated
/// by the caller of <see cref="IQueryResultTransformer.Transform"/> (the request's own
/// values, which the transformer itself never sees) via a <c>with</c> expression, mirroring
/// docs/architecture/BACKEND.md "Query orchestration".
/// </summary>
public sealed record QueryResult(
    int StateRevision,
    string CorrelationId,
    string ModelId,
    string Fingerprint,
    TimeSpan Elapsed,
    IReadOnlyList<AxisFieldDescriptor> RowFields,
    IReadOnlyList<AxisFieldDescriptor> ColumnFields,
    IReadOnlyList<MeasureDescriptor> Measures,
    IReadOnlyList<AxisMember> RowAxis,
    IReadOnlyList<AxisMember> ColumnAxis,
    IReadOnlyList<IReadOnlyList<IReadOnlyList<CellValue>>> Cells,
    IReadOnlyList<string> Warnings,
    bool TruncatedByRowLimit,
    bool TruncatedByCellLimit)
{
    public static QueryResult WithoutRequestContext(
        string modelId,
        string fingerprint,
        TimeSpan elapsed,
        IReadOnlyList<AxisFieldDescriptor> rowFields,
        IReadOnlyList<AxisFieldDescriptor> columnFields,
        IReadOnlyList<MeasureDescriptor> measures,
        IReadOnlyList<AxisMember> rowAxis,
        IReadOnlyList<AxisMember> columnAxis,
        IReadOnlyList<IReadOnlyList<IReadOnlyList<CellValue>>> cells,
        IReadOnlyList<string> warnings,
        bool truncatedByRowLimit,
        bool truncatedByCellLimit) =>
        new(0, string.Empty, modelId, fingerprint, elapsed, rowFields, columnFields, measures, rowAxis, columnAxis, cells, warnings, truncatedByRowLimit, truncatedByCellLimit);
}

public interface IQueryResultTransformer
{
    QueryResult Transform(QueryPlan plan, RawQueryResult rawResult, QueryLimits limits);
}
