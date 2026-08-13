using SsasStudio.Domain.Metadata;

namespace SsasStudio.Api.Contracts.Metadata;

/// <summary>
/// Maps the internal, security-scoped <see cref="ModelMetadata"/> onto the public
/// <see cref="ModelMetadataResponse"/>. Pure, explicit, and deliberately free of
/// reflection or auto-mapping: every field that reaches the browser is written out by hand
/// here, so widening the public contract is always a conscious edit rather than a side
/// effect of adding a domain property.
///
/// What this mapper drops, and why it exists at all: a column's resolved model sort target
/// (TASK-0021). The relation points at a hidden column, is used only when the compiler
/// builds ORDER BY, and must never reach the browser -- not its name, not its identifier,
/// not the fact that it was resolved.
/// </summary>
public static class MetadataResponseMapper
{
    public static ModelMetadataResponse ToResponse(ModelMetadata metadata) =>
        new(
            metadata.ModelId,
            metadata.CubeName,
            metadata.Tables.Select(ToResponse).ToList(),
            metadata.RetrievedAtUtc);

    private static TableMetadataResponse ToResponse(TableMetadata table) =>
        new(
            table.Name,
            table.IsVisible,
            // LEGACY, TEMPORARY: hidden columns are still mapped. They were already on the
            // wire before this boundary existed, and the client depends on them today --
            // 19 of 86 hierarchy levels in the corporate model resolve to a HIDDEN column,
            // and the client addresses a level's member browsing by that column's own
            // identifier. Dropping them here would break member browsing on those levels,
            // so the removal, and the semantic level addressing that has to replace it,
            // are TASK-0023. This mapper does not pretend to have fixed that exposure.
            table.Columns.Select(ToResponse).ToList(),
            table.Measures.Select(ToResponse).ToList(),
            table.Hierarchies.Select(ToResponse).ToList());

    private static ColumnMetadataResponse ToResponse(ColumnMetadata column) =>
        new(column.Name, column.DataType, column.IsVisible);

    private static MeasureMetadataResponse ToResponse(MeasureMetadata measure) =>
        new(measure.Name, measure.IsVisible, measure.DataType, measure.FormatString);

    private static HierarchyMetadataResponse ToResponse(HierarchyMetadata hierarchy) =>
        new(hierarchy.Name, hierarchy.IsVisible, hierarchy.Levels.Select(ToResponse).ToList());

    // LEGACY, TEMPORARY: ColumnName is the underlying physical column of the level, and it
    // can name a hidden column. Same reason as above -- the client builds both its
    // duplicate guard and its member-search identifier from it. Removed by TASK-0023.
    private static LevelMetadataResponse ToResponse(LevelMetadata level) =>
        new(level.Name, level.IsVisible, level.Ordinal, level.ColumnName, level.DataType);
}
