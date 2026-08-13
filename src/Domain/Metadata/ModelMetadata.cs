namespace SsasStudio.Domain.Metadata;

/// <summary>
/// Security-scoped semantic metadata for one model, as returned by SSAS for the caller's
/// effective identity. SSAS applies Object-Level Security before rows reach this layer:
/// hidden tables/columns/measures are simply absent from the schema rowsets used to build
/// this snapshot. The API never filters this list itself (no app-layer security trimming).
/// </summary>
public sealed record ModelMetadata(
    string ModelId,
    string CubeName,
    IReadOnlyList<TableMetadata> Tables,
    DateTimeOffset RetrievedAtUtc);

public sealed record TableMetadata(
    string Name,
    bool IsVisible,
    IReadOnlyList<ColumnMetadata> Columns,
    IReadOnlyList<MeasureMetadata> Measures,
    IReadOnlyList<HierarchyMetadata> Hierarchies);

/// <param name="SortByColumnName">
/// INTERNAL ONLY (TASK-0021). The model-defined Sort By Column for this column, resolved
/// at read time from <c>TMSCHEMA_COLUMNS.SortByColumnID</c> to another column IN THE SAME
/// TABLE and within the caller's own security-scoped snapshot; null when the model defines
/// none, when the target is not same-table, or when the target is simply absent for this
/// caller. That last case is what makes OLS safe here without a special case: an
/// OLS-restricted target never appears in the caller's rowset, so it resolves to null and
/// the deterministic fallback applies, with no way to tell it apart from "no sort column".
///
/// The target is almost always a HIDDEN column (measured: all 35 visible columns that
/// declare one point at a hidden target), so this must never reach the browser. It does
/// not: the metadata endpoint serializes
/// <c>SsasStudio.Api.Contracts.Metadata.ModelMetadataResponse</c> through an explicit
/// mapper, which does not map this property. Only <c>AnalysisValidator</c> and
/// <c>SsasDaxCompiler</c> read it.
/// </param>
public sealed record ColumnMetadata(
    string Name,
    string DataType,
    bool IsVisible,
    string? SortByColumnName = null);

/// <summary>
/// A Tabular natural hierarchy (TMSCHEMA_HIERARCHIES), one level removed from OLAP-style
/// user hierarchies: every level always resolves to exactly one underlying column (Tabular
/// hierarchies never have composite-key levels, unlike Multidimensional -- see TASK-0017
/// discovery). <paramref name="IsVisible"/> is the hierarchy's OWN <c>IsHidden</c> flag
/// only, same convention as <see cref="ColumnMetadata.IsVisible"/>/
/// <see cref="MeasureMetadata.IsVisible"/> -- a level's own effective visibility
/// additionally folds in its resolved column's visibility (see
/// <see cref="LevelMetadata.IsVisible"/> doc comment).
/// </summary>
public sealed record HierarchyMetadata(
    string Name,
    bool IsVisible,
    IReadOnlyList<LevelMetadata> Levels);

/// <summary>
/// One level of a <see cref="HierarchyMetadata"/>, resolved to its underlying column at
/// read time (TMSCHEMA_LEVELS.ColumnID -> TMSCHEMA_COLUMNS.ID). <paramref name="ColumnName"/>/
/// <paramref name="DataType"/> are copied from that resolved column, never cached or
/// re-derived elsewhere -- from <c>AnalysisValidator</c> onward a level is authorized as
/// an ordinary column reference to that same table/column.
/// </summary>
/// <param name="IsVisible">
/// <c>TMSCHEMA_LEVELS</c> has no <c>IsHidden</c> of its own, so this is derived at read time
/// (<c>AdomdSsasMetadataService.ReadHierarchiesByTable</c>) -- from the HIERARCHY's flag
/// alone, since TASK-0023.
///
/// It used to also fold in the resolved column's visibility, and that inverted the model
/// author's intent: they hide a level's underlying column precisely because the hierarchy is
/// the intended way in. Measured on the corporate income statements model, the fold removed
/// 19 of 86 levels and with them 9 of 18 visible hierarchies -- every fiscal-period one.
///
/// OLS still removes a level, by a different route: an OLS-restricted column never enters
/// the caller's <c>TMSCHEMA_COLUMNS</c> rowset, so the level fails to resolve and is excluded
/// before this flag is ever computed. Hidden and restricted are no longer the same thing, and
/// only the second still removes a level.
/// </param>
public sealed record LevelMetadata(
    string Name,
    bool IsVisible,
    int Ordinal,
    string ColumnName,
    string DataType);

/// <summary>
/// Deliberately excludes the measure's DAX expression. Generated/technical DAX is
/// diagnostics-role-gated per docs/architecture/SECURITY.md and is not part of the
/// Phase 0 metadata proof, which has no role infrastructure yet.
/// </summary>
/// <param name="DataType">
/// One of the fixed lowercase vocabulary values from
/// <c>SsasStudio.Infrastructure.Ssas.Metadata.TabularDataTypeMapper</c>
/// ("string","int64","double","decimal","datetime","boolean"). Additive property
/// (TASK-0003); defaults to "string" only to keep older positional-constructor call
/// sites source-compatible, not as a data-type guess — production code always passes
/// the real resolved value.
/// </param>
/// <param name="FormatString">The measure's model-defined display format, or null when
/// none is set. Used by the query result transformer to render typed values as display
/// text; never used to build DAX text.</param>
public sealed record MeasureMetadata(
    string Name,
    bool IsVisible,
    string DataType = "string",
    string? FormatString = null);
