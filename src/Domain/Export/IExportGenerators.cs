using SsasStudio.Domain.Query;

namespace SsasStudio.Domain.Export;

/// <summary>
/// Turns an already-authorized, already-transformed <see cref="QueryResult"/> into RFC
/// 4180 CSV bytes. Never touches SSAS/DAX/metadata -- it only formats what
/// <see cref="IQueryResultTransformer"/> already computed (row/column axis members,
/// subtotal/grand-total flags, formatted display text).
/// </summary>
public interface ICsvExportGenerator
{
    byte[] Generate(QueryResult result);
}

/// <summary>
/// Turns an already-authorized, already-transformed <see cref="QueryResult"/> into a
/// well-formed single-sheet .xlsx workbook's bytes. See
/// <c>SsasStudio.Domain.Export.XlsxExportGenerator</c>'s own doc comment for why this is a
/// hand-written minimal OOXML writer rather than a third-party library dependency.
/// </summary>
public interface IXlsxExportGenerator
{
    byte[] Generate(QueryResult result);
}
