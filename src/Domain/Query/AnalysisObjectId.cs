namespace SsasStudio.Domain.Query;

public enum AnalysisObjectKind
{
    Column,
    Measure
}

/// <summary>
/// Parses the semantic object ID scheme produced by the browser's explorer index
/// (src/Web/src/state/metadataIndex.ts: <c>columnObjectId</c>/<c>measureObjectId</c>),
/// e.g. <c>column::Product::Name</c> or <c>measure::Internet Sales::Internet Total Sales</c>.
/// This is parsing only: it never authorizes anything by itself. An ID is only
/// authorized once <see cref="IAnalysisValidator"/> resolves it against the caller's own
/// metadata snapshot and finds a matching, visible table/column or table/measure.
/// </summary>
public static class AnalysisObjectId
{
    private const string Separator = "::";

    public static bool TryParse(string objectId, out AnalysisObjectKind kind, out string tableName, out string memberName)
    {
        kind = default;
        tableName = string.Empty;
        memberName = string.Empty;

        if (string.IsNullOrEmpty(objectId))
        {
            return false;
        }

        var parts = objectId.Split(Separator, StringSplitOptions.None);
        if (parts.Length != 3)
        {
            return false;
        }

        var kindText = parts[0];
        tableName = parts[1];
        memberName = parts[2];

        if (string.IsNullOrEmpty(tableName) || string.IsNullOrEmpty(memberName))
        {
            return false;
        }

        if (string.Equals(kindText, "column", StringComparison.Ordinal))
        {
            kind = AnalysisObjectKind.Column;
            return true;
        }

        if (string.Equals(kindText, "measure", StringComparison.Ordinal))
        {
            kind = AnalysisObjectKind.Measure;
            return true;
        }

        return false;
    }
}
