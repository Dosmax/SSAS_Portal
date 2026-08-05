namespace SsasStudio.Domain.Export;

/// <summary>
/// Persists completed export jobs (TASK-0015, AC-13). Unlike
/// <c>SsasStudio.Domain.Persistence.ISavedAnalysisService</c>, there is no Update: an
/// export job is write-once at <see cref="CreateAsync"/> time -- the file bytes it carries
/// are exactly what POST /exports just generated under the caller's own authorized
/// identity, and nothing here ever regenerates or mutates a job afterward. Every method is
/// scoped by <c>ownerId</c> (the caller's own effective identity name), and every lookup
/// also excludes expired rows: an id that exists but is owned by someone else, or has
/// expired, is indistinguishable from one that never existed at all (IDOR resistance, the
/// same contract <c>ISavedAnalysisService</c> upholds for saved analyses).
/// </summary>
public interface IExportJobService
{
    /// <summary>Count of the owner's currently non-expired export jobs -- backs
    /// <see cref="Query.QueryLimits.MaxExportsPerOwner"/>. Expired rows do not count
    /// against the cap: this MVP has no periodic cleanup job, so an old,
    /// already-inaccessible row must not permanently consume a caller's quota.</summary>
    Task<int> CountActiveAsync(string ownerId, CancellationToken cancellationToken);

    Task<ExportJobRecord> CreateAsync(
        string ownerId,
        string name,
        ExportFormat format,
        string modelId,
        byte[] content,
        string contentType,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken);

    /// <summary>Status only (no file bytes). Returns null when not owned, does not exist,
    /// or has expired -- all three indistinguishable to the caller.</summary>
    Task<ExportJobStatus?> GetStatusAsync(string ownerId, Guid id, CancellationToken cancellationToken);

    /// <summary>Full record including file bytes, for download. Same
    /// not-found/not-owned/expired semantics as <see cref="GetStatusAsync"/>.</summary>
    Task<ExportJobRecord?> GetForDownloadAsync(string ownerId, Guid id, CancellationToken cancellationToken);
}

public sealed record ExportJobStatus(
    Guid Id,
    string Name,
    ExportFormat Format,
    string ModelId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);

public sealed record ExportJobRecord(
    Guid Id,
    string Name,
    ExportFormat Format,
    string ModelId,
    byte[] Content,
    string ContentType,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc);
