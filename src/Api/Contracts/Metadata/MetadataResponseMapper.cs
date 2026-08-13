using SsasStudio.Domain.Metadata;

namespace SsasStudio.Api.Contracts.Metadata;

/// <summary>
/// Maps the internal, security-scoped <see cref="ModelMetadata"/> onto the public
/// <see cref="ModelMetadataResponse"/>. Pure, explicit, and deliberately free of
/// reflection or auto-mapping: every field that reaches the browser is written out by hand
/// here, so widening the public contract is always a conscious edit rather than a side
/// effect of adding a domain property.
///
/// Two things this drops on purpose:
///
/// A column's resolved model sort target (TASK-0021). It points at a hidden column, is used
/// only when the compiler builds ORDER BY, and must never reach the browser -- not its name,
/// not its identifier, not the fact that it was resolved.
///
/// Every hidden object, and the physical column name behind a level (TASK-0023). Filtering
/// here rather than in the browser is what lets the public types carry no visibility flag at
/// all: what arrives is what the caller may use. A level's identity travels as an opaque
/// <see cref="PhysicalKeyProtector"/> key instead of its column's name, so the duplicate
/// guard still works without the browser knowing the physical field.
/// </summary>
public static class MetadataResponseMapper
{
    // The second Where drops a table left with nothing visible: it would carry only its own
    // name, which is one more object named than the caller can act on. The browser already
    // skipped such tables; dropping them here keeps the contract's promise literal.
    public static ModelMetadataResponse ToResponse(ModelMetadata metadata) =>
        new(
            metadata.ModelId,
            metadata.CubeName,
            metadata.Tables
                .Where(t => t.IsVisible)
                .Select(ToResponse)
                .Where(t => t.Columns.Count > 0 || t.Measures.Count > 0 || t.Hierarchies.Count > 0)
                .ToList(),
            metadata.RetrievedAtUtc);

    private static TableMetadataResponse ToResponse(TableMetadata table) =>
        new(
            table.Name,
            table.Columns.Where(c => c.IsVisible).Select(c => ToResponse(table, c)).ToList(),
            table.Measures.Where(m => m.IsVisible).Select(ToResponse).ToList(),
            table.Hierarchies.Where(h => h.IsVisible).Select(h => ToResponse(table, h)).ToList());

    private static ColumnMetadataResponse ToResponse(TableMetadata table, ColumnMetadata column) =>
        new(column.Name, column.DataType, PhysicalKeyProtector.Compute(table.Name, column.Name));

    private static MeasureMetadataResponse ToResponse(MeasureMetadata measure) =>
        new(measure.Name, measure.DataType, measure.FormatString);

    private static HierarchyMetadataResponse ToResponse(TableMetadata table, HierarchyMetadata hierarchy) =>
        new(
            hierarchy.Name,
            hierarchy.Levels.Where(l => l.IsVisible).Select(l => ToResponse(table, l)).ToList());

    // The level's key is computed from ITS OWN underlying column, which is what makes it
    // equal to that column's key when the column is also visible -- and harmlessly unique
    // when it is not.
    private static LevelMetadataResponse ToResponse(TableMetadata table, LevelMetadata level) =>
        new(level.Name, level.Ordinal, level.DataType, PhysicalKeyProtector.Compute(table.Name, level.ColumnName));
}
