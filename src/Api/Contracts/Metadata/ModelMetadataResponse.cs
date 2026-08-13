namespace SsasStudio.Api.Contracts.Metadata;

/// <summary>
/// The PUBLIC metadata contract: what the browser is allowed to see, deliberately separate
/// from <see cref="SsasStudio.Domain.Metadata.ModelMetadata"/>, which is the internal,
/// security-scoped snapshot the validator and DAX compiler work from.
///
/// Before TASK-0021 the controller serialized the domain record directly, so every property
/// added to the domain reached the browser automatically. TASK-0021 needed to resolve a
/// model's Sort By Column relation and use it when compiling ORDER BY -- an internal
/// relation that must never leave the server, since its target is a hidden column. Rather
/// than defend that with a serializer attribute, these types plus
/// <see cref="MetadataResponseMapper"/> make the boundary structural: a new internal
/// property cannot appear on the wire unless someone maps it here on purpose.
///
/// TASK-0023 made the contract mean something stronger: EVERYTHING HERE IS USABLE. Hidden
/// tables, columns, measures, hierarchies and levels are not sent with a false flag for the
/// client to filter -- they are simply absent, which is why no <c>IsVisible</c> survives on
/// these types. On the corporate model that removed 165 of 273 columns from the payload.
/// </summary>
public sealed record ModelMetadataResponse(
    string ModelId,
    string CubeName,
    IReadOnlyList<TableMetadataResponse> Tables,
    DateTimeOffset RetrievedAtUtc);

public sealed record TableMetadataResponse(
    string Name,
    IReadOnlyList<ColumnMetadataResponse> Columns,
    IReadOnlyList<MeasureMetadataResponse> Measures,
    IReadOnlyList<HierarchyMetadataResponse> Hierarchies);

/// <param name="PhysicalKey">
/// Opaque, per-process, and equal to the key of any level that resolves to this same column
/// -- which is the whole point: it lets the browser refuse to place a Level and its
/// underlying Column on one axis without ever learning the column's physical name. See
/// <see cref="PhysicalKeyProtector"/>. Never persisted, never sent back to the server.
/// </param>
/// <remarks>
/// Deliberately does NOT carry the column's model-defined sort target. That relation is
/// internal to the query plan (TASK-0021); the browser neither needs it nor may learn the
/// hidden target's name or identifier from it.
/// </remarks>
public sealed record ColumnMetadataResponse(
    string Name,
    string DataType,
    string PhysicalKey);

public sealed record MeasureMetadataResponse(
    string Name,
    string DataType,
    string? FormatString);

public sealed record HierarchyMetadataResponse(
    string Name,
    IReadOnlyList<LevelMetadataResponse> Levels);

/// <param name="PhysicalKey">
/// The same opaque key the level's underlying column carries. It replaces the column's own
/// NAME, which used to travel here and could name a hidden column (TASK-0023) -- 19 of 86
/// levels on the corporate model resolve to one.
/// </param>
public sealed record LevelMetadataResponse(
    string Name,
    int Ordinal,
    string DataType,
    string PhysicalKey);
