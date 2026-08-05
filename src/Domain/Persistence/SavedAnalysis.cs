namespace SsasStudio.Domain.Persistence;

/// <summary>
/// A saved analysis persists the same semantic <see cref="Query.AnalysisDefinition"/> the
/// browser/API already use for querying -- object IDs and typed filter values, never
/// generated DAX or result rows (ADR-005, docs/architecture/BACKEND.md "Persist semantic
/// analysis definitions; do not persist generated DAX or query results as the saved
/// analysis"). Every method here is scoped by <c>ownerId</c> (the caller's own effective
/// identity name, docs/architecture/SECURITY.md "Saved-analysis ownership/sharing is
/// app-level"): a lookup for an id that exists but belongs to a different owner returns
/// the same "not found" result as an id that does not exist at all, so this interface
/// itself cannot be used to enumerate or infer the existence of another user's saved
/// analyses (IDOR resistance is a contract of this interface, not just of the controller
/// that calls it).
/// </summary>
public interface ISavedAnalysisService
{
    Task<IReadOnlyList<SavedAnalysisSummary>> ListAsync(string ownerId, CancellationToken cancellationToken);

    /// <summary>Returns null when no analysis with <paramref name="id"/> is owned by
    /// <paramref name="ownerId"/> -- indistinguishable from "does not exist anywhere",
    /// by design.</summary>
    Task<SavedAnalysisDetail?> GetAsync(string ownerId, Guid id, CancellationToken cancellationToken);

    /// <summary>Count of analyses currently owned by <paramref name="ownerId"/> -- backs
    /// <see cref="Query.QueryLimits.MaxSavedAnalysesPerOwner"/> (TASK-0014 independent
    /// review finding 2), checked by the controller before <c>Create</c>/<c>Duplicate</c>.</summary>
    Task<int> CountAsync(string ownerId, CancellationToken cancellationToken);

    Task<SavedAnalysisDetail> CreateAsync(
        string ownerId,
        string name,
        string modelId,
        int schemaVersion,
        string definitionJson,
        CancellationToken cancellationToken);

    /// <summary>
    /// Updates an owned analysis only if <paramref name="ifMatchETag"/> equals its current
    /// ETag (optimistic concurrency, AC-12 "stale update returns concurrency conflict").
    /// Returns <see cref="SavedAnalysisUpdateStatus.NotFound"/> for an id not owned by
    /// <paramref name="ownerId"/> -- checked BEFORE the ETag comparison, so a mismatched
    /// owner never reaches (or leaks the existence of) the conflict path.
    /// <paramref name="modelId"/> is persisted onto the row (TASK-0014 independent review
    /// finding 1): the caller must have already re-authorized it (see
    /// <c>AnalysesController.EnsureModelAuthorized</c>) before calling this -- this service
    /// does not itself talk to SSAS or metadata.
    /// </summary>
    Task<SavedAnalysisUpdateResult> UpdateAsync(
        string ownerId,
        Guid id,
        string name,
        string modelId,
        int schemaVersion,
        string definitionJson,
        string ifMatchETag,
        CancellationToken cancellationToken);

    /// <summary>Returns null when the source id is not owned by <paramref name="ownerId"/>.
    /// The duplicate is always created for the same <paramref name="ownerId"/> -- this
    /// method has no cross-owner "copy someone else's analysis to me" capability.</summary>
    Task<SavedAnalysisDetail?> DuplicateAsync(string ownerId, Guid id, string newName, CancellationToken cancellationToken);

    /// <summary><paramref name="ifMatchETag"/> is optional for delete; when supplied it
    /// must match the current ETag or the delete is refused as a conflict.</summary>
    Task<SavedAnalysisDeleteResult> DeleteAsync(string ownerId, Guid id, string? ifMatchETag, CancellationToken cancellationToken);
}

public sealed record SavedAnalysisSummary(
    Guid Id,
    string Name,
    string ModelId,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string ETag);

/// <summary><paramref name="DefinitionJson"/> is the serialized
/// <see cref="Query.AnalysisDefinition"/> exactly as authored/saved -- deserializing and
/// re-authorizing it against fresh metadata is the caller's (API controller's)
/// responsibility, not this service's; this service never talks to SSAS or metadata.</summary>
public sealed record SavedAnalysisDetail(
    Guid Id,
    string Name,
    string ModelId,
    int SchemaVersion,
    string DefinitionJson,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset UpdatedAtUtc,
    string ETag);

public enum SavedAnalysisUpdateStatus
{
    Ok,
    NotFound,
    ETagMismatch,
}

public sealed record SavedAnalysisUpdateResult(SavedAnalysisUpdateStatus Status, SavedAnalysisDetail? Detail);

public enum SavedAnalysisDeleteStatus
{
    Ok,
    NotFound,
    ETagMismatch,
}

public sealed record SavedAnalysisDeleteResult(SavedAnalysisDeleteStatus Status, SavedAnalysisDetail? Detail = null);
