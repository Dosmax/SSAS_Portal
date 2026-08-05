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

public sealed record ColumnMetadata(
    string Name,
    string DataType,
    bool IsVisible);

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
/// The ONE deliberate exception to "never pre-combine visibility" in this codebase:
/// <c>TMSCHEMA_LEVELS</c> has no <c>IsHidden</c> of its own to preserve separately, so this
/// is already <c>!hierarchy.IsHidden &amp;&amp; resolvedColumn.IsVisible</c> at read time
/// (<c>AdomdSsasMetadataService.ReadHierarchiesByTable</c>).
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
