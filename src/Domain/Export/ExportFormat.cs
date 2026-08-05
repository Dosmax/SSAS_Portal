namespace SsasStudio.Domain.Export;

/// <summary>
/// The two export file formats POST /exports supports (AC-13,
/// docs/architecture/API_CONTRACTS.md "POST /exports").
/// </summary>
public enum ExportFormat
{
    Csv,
    Xlsx,
}

/// <summary>
/// Wire representation of <see cref="ExportFormat"/> ("csv"/"xlsx", lowercase, exact
/// match) -- mirrors <c>AnalysisValidator</c>'s own exact-match "include"/"exclude" filter
/// mode convention (src/Domain/Query/AnalysisValidator.cs) rather than tolerating case
/// variation. Also used as the persisted <c>ExportJobEntity.Format</c> column value, so a
/// stored row is self-describing without a separate lookup table.
/// </summary>
public static class ExportFormatExtensions
{
    public static string ToWireValue(this ExportFormat format) => format switch
    {
        ExportFormat.Csv => "csv",
        ExportFormat.Xlsx => "xlsx",
        _ => throw new ArgumentOutOfRangeException(nameof(format), format, "Unknown export format."),
    };

    public static bool TryParse(string? value, out ExportFormat format)
    {
        switch (value)
        {
            case "csv":
                format = ExportFormat.Csv;
                return true;
            case "xlsx":
                format = ExportFormat.Xlsx;
                return true;
            default:
                format = default;
                return false;
        }
    }
}
