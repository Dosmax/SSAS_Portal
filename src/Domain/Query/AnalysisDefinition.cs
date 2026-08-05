namespace SsasStudio.Domain.Query;

/// <summary>
/// Server-side mirror of the browser's canonical semantic analysis state
/// (src/Web/src/state/analysisState.ts, contract docs/architecture/ANALYSIS_STATE.md).
/// This is the ONLY shape the API accepts for "what to query": object IDs and typed
/// filter values, never DAX text, table names, or column names supplied free-form. Every
/// object ID here is resolved and authorized against the caller's own metadata snapshot
/// by <see cref="IAnalysisValidator"/> before any DAX is built.
/// </summary>
public sealed record AnalysisDefinition(
    int SchemaVersion,
    string? ModelId,
    string Adapter,
    IReadOnlyList<AxisItem> Rows,
    IReadOnlyList<AxisItem> Columns,
    IReadOnlyList<AxisItem> Measures,
    IReadOnlyList<FilterAxisItem> Filters,
    TotalsFlags Totals,
    SuppressionFlags Suppression,
    IReadOnlyList<SortSpec>? Sorts = null,
    TopBottomSpec? TopBottom = null);

public sealed record AxisItem(string ObjectId, string Insertion);

/// <summary>
/// "All" (no explicit values) is the absence of a filter, not enumeration of every
/// member (docs/architecture/ANALYSIS_STATE.md "Validation rules"). <paramref name="Mode"/>
/// is "include" or "exclude".
/// </summary>
public sealed record FilterAxisItem(string ObjectId, string Mode, IReadOnlyList<FilterValue> Values);

/// <summary>
/// One typed filter value as submitted by the browser. <paramref name="Type"/> is the
/// client's own claim about the value's type; it is never trusted on its own — the
/// validator cross-checks it against the target column's real, authorized
/// <c>ColumnMetadata.DataType</c> before this value is allowed anywhere near the
/// compiler. <paramref name="Key"/> is the raw stable member key text; <paramref name="Caption"/>
/// is display-only and is never used as a lookup key (member captions are never trusted
/// as unique keys, per docs/architecture/DAX_COMPILER.md "Filters").
/// </summary>
public sealed record FilterValue(string Type, string Key, string Caption);

public sealed record TotalsFlags(bool Rows, bool Columns, bool Subtotals);

public sealed record SuppressionFlags(bool BlankRows, bool BlankColumns, bool ZeroRows, bool ZeroColumns);

/// <summary>
/// One explicit sort key, per docs/architecture/ANALYSIS_STATE.md's <c>sorts: []</c> and
/// the <c>ChangeSort</c> command. <paramref name="Target"/> is "rows" or "columns" — the
/// axis whose presentation order this key controls. <paramref name="By"/> MUST equal an
/// object ID that already appears elsewhere in the same <see cref="AnalysisDefinition"/>:
/// either a field already on the <paramref name="Target"/> axis (a "label sort" — order by
/// that field's own group-by value) or a measure already in <c>Measures</c> (a "measure
/// sort" — order the axis by that measure's value, aggregated across the OTHER axis, per
/// docs/architecture/DAX_COMPILER.md "Sorting and Top/Bottom"). This "must already be
/// referenced elsewhere" rule is a deliberate safety property: <see cref="IAnalysisValidator"/>
/// never does a fresh authorized-object lookup for <paramref name="By"/>, so a sort can
/// never become a new avenue for referencing an object the caller did not already
/// legitimately place on the analysis. <paramref name="Direction"/> is "asc" or "desc".
/// </summary>
public sealed record SortSpec(string Target, string By, string Direction);

/// <summary>
/// The single, MVP-scoped "overall" Top/Bottom N (docs/architecture/DAX_COMPILER.md: "MVP
/// Top/Bottom scope is explicitly overall, not per-parent" — one global ranking of the
/// target axis's own group-by combinations, not a separate Top N computed per parent
/// group). <paramref name="Target"/> is "rows" or "columns". <paramref name="By"/> MUST
/// equal a measure object ID already present in the same <see cref="AnalysisDefinition"/>'s
/// <c>Measures</c> (same safety property as <see cref="SortSpec.By"/> — never a fresh
/// lookup). <paramref name="Direction"/> is "top" or "bottom". <paramref name="Count"/> is
/// bounded by <see cref="QueryLimits.MaxTopBottomCount"/>.
/// </summary>
public sealed record TopBottomSpec(string Target, string By, string Direction, int Count);

/// <summary>
/// The full POST /queries request body per docs/architecture/API_CONTRACTS.md
/// "Query request".
/// </summary>
public sealed record QueryRequest(
    int StateRevision,
    AnalysisDefinition Analysis,
    string RunMode,
    string? Culture);
