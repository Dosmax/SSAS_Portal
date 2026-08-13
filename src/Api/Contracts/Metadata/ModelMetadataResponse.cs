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
/// The shape mirrors what the client already consumed, field for field and casing for
/// casing, so this introduced no client change.
/// </summary>
public sealed record ModelMetadataResponse(
    string ModelId,
    string CubeName,
    IReadOnlyList<TableMetadataResponse> Tables,
    DateTimeOffset RetrievedAtUtc);

public sealed record TableMetadataResponse(
    string Name,
    bool IsVisible,
    IReadOnlyList<ColumnMetadataResponse> Columns,
    IReadOnlyList<MeasureMetadataResponse> Measures,
    IReadOnlyList<HierarchyMetadataResponse> Hierarchies);

/// <summary>
/// Deliberately does NOT carry the column's model-defined sort target. That relation is
/// internal to the query plan (TASK-0021); the browser neither needs it nor may learn the
/// hidden target's name or identifier from it.
/// </summary>
public sealed record ColumnMetadataResponse(
    string Name,
    string DataType,
    bool IsVisible);

public sealed record MeasureMetadataResponse(
    string Name,
    bool IsVisible,
    string DataType,
    string? FormatString);

public sealed record HierarchyMetadataResponse(
    string Name,
    bool IsVisible,
    IReadOnlyList<LevelMetadataResponse> Levels);

public sealed record LevelMetadataResponse(
    string Name,
    bool IsVisible,
    int Ordinal,
    string ColumnName,
    string DataType);
