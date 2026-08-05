namespace SsasStudio.Infrastructure.Sql.Persistence;

/// <summary>
/// EF Core row shape for one completed export job (TASK-0015). Stores the generated file
/// bytes directly in the row rather than a filesystem path -- avoids introducing a new
/// filesystem-permission/path-traversal surface for what is already a bounded-size
/// artifact of the same order of magnitude as a query result (the file is generated from
/// one already-bounded <c>SsasStudio.Domain.Query.QueryResult</c>, itself bounded by
/// <c>QueryLimits.MaxSourceRows</c>/<c>MaxRenderedCells</c>). Write-once: nothing in
/// <see cref="EfExportJobService"/> ever updates a row after Create.
/// </summary>
public sealed class ExportJobEntity
{
    public Guid Id { get; set; }

    /// <summary>The caller's own effective identity name (mirrors
    /// <c>SavedAnalysisEntity.OwnerId</c>'s doc comment). Every query in
    /// <see cref="EfExportJobService"/> filters by this column; there is no code path that
    /// looks up a row by <see cref="Id"/> alone.</summary>
    public string OwnerId { get; set; } = string.Empty;

    /// <summary>Display name used only to derive the downloaded file's name -- never used
    /// for authorization.</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>"csv" or "xlsx" (<see cref="SsasStudio.Domain.Export.ExportFormatExtensions.ToWireValue"/>)
    /// -- stored as text, not an int, so the column stays self-describing.</summary>
    public string Format { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public byte[] Content { get; set; } = Array.Empty<byte>();

    public string ContentType { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    /// <summary>Once this passes, every query in <see cref="EfExportJobService"/> treats
    /// the row as not-found (see <c>IExportJobService</c>'s doc comment) -- there is no
    /// distinguishable "expired" state exposed to the caller.</summary>
    public DateTimeOffset ExpiresAtUtc { get; set; }
}
