namespace SsasStudio.Infrastructure.Ssas.Metadata;

/// <summary>
/// Maps the Tabular Object Model's <c>DataType</c> integer enum (as returned by the
/// $SYSTEM.TMSCHEMA_COLUMNS and $SYSTEM.TMSCHEMA_MEASURES DMVs) to the fixed lowercase
/// vocabulary used throughout the domain/DAX-compiler contract: "string", "int64",
/// "double", "decimal", "datetime", "boolean". This is deliberately the ONE place that
/// interprets that integer code; nothing else should hand-roll the mapping.
///
/// The TOM DataType code is NOT the same enumeration as the legacy MDSCHEMA_* rowsets'
/// OLE DB DATA_TYPE column. Values below were verified empirically against a real local
/// SSAS Tabular instance (Adventure Works Internet Sales, TASK-0003) by querying
/// $SYSTEM.TMSCHEMA_COLUMNS/$SYSTEM.TMSCHEMA_MEASURES directly and cross-checking known
/// numeric columns/measures (e.g. "Yearly Income" formatted as currency resolved to 10,
/// "Total Children" resolved to 6, "Internet Total Discount Amount" resolved to 8,
/// "Name Style" formatted as a boolean resolved to 11, "Birth Date" resolved to 9), not
/// assumed from documentation alone.
/// </summary>
public static class TabularDataTypeMapper
{
    /// <summary>
    /// Tabular Object Model DataType code meaning "not explicitly set"; callers must
    /// resolve the effective type from the paired Inferred* code instead of mapping this
    /// value directly. See <see cref="ResolveEffective"/>.
    /// </summary>
    public const int Automatic = 1;

    /// <summary>
    /// Maps one concrete (already-resolved, non-Automatic) TOM DataType code to the fixed
    /// lowercase vocabulary. Throws <see cref="UnmappedTabularDataTypeException"/> for any
    /// code this project does not have a proven, tested mapping for, rather than silently
    /// defaulting to "string" (the bug this replaces).
    /// </summary>
    public static string Map(int tomDataType) => tomDataType switch
    {
        2 => "string",
        6 => "int64",
        8 => "double",
        9 => "datetime",
        10 => "decimal",
        11 => "boolean",
        _ => throw new UnmappedTabularDataTypeException(tomDataType)
    };

    /// <summary>
    /// Resolves a column's effective data type from its paired Explicit/Inferred TOM
    /// DataType codes (TMSCHEMA_COLUMNS.ExplicitDataType / InferredDataType). When the
    /// explicit code is <see cref="Automatic"/> (calculated columns whose type was never
    /// pinned by the modeler), falls back to the inferred code; otherwise the explicit
    /// code is authoritative. Either code can still fail to map, in which case this
    /// throws <see cref="UnmappedTabularDataTypeException"/>.
    /// </summary>
    public static string ResolveEffective(int explicitDataType, int inferredDataType) =>
        Map(explicitDataType == Automatic ? inferredDataType : explicitDataType);
}

/// <summary>
/// Thrown by <see cref="TabularDataTypeMapper"/> for a TOM DataType code with no proven
/// mapping to the fixed lowercase vocabulary (for example Binary/17 or another code this
/// project has not encountered and tested against a real model). Callers must not treat
/// this as "string" by default; see docs/architecture/DAX_COMPILER.md and the caller's
/// own handling for how the affected object is excluded/logged.
/// </summary>
public sealed class UnmappedTabularDataTypeException : Exception
{
    public int TomDataType { get; }

    public UnmappedTabularDataTypeException(int tomDataType)
        : base($"Tabular Object Model DataType code {tomDataType} has no proven mapping to the fixed data-type vocabulary.")
    {
        TomDataType = tomDataType;
    }
}
