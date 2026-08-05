namespace SsasStudio.Infrastructure.Sql.Persistence;

/// <summary>
/// EF Core row shape for one saved analysis. <see cref="DefinitionJson"/> is the
/// serialized semantic <c>AnalysisDefinition</c> only -- never DAX or result rows
/// (ADR-005). <see cref="ConcurrencyToken"/> backs the API's ETag; see
/// <see cref="SavedAnalysisDbContext"/> for why it is an application-managed GUID rather
/// than a native SQL Server ROWVERSION column.
/// </summary>
public sealed class SavedAnalysisEntity
{
    public Guid Id { get; set; }

    /// <summary>The caller's own effective identity name (docs/architecture/SECURITY.md
    /// "Saved-analysis ownership/sharing is app-level"). Every query in
    /// <see cref="EfSavedAnalysisService"/> filters by this column; there is no code path
    /// that looks up a row by <see cref="Id"/> alone.</summary>
    public string OwnerId { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;

    public string ModelId { get; set; } = string.Empty;

    public int SchemaVersion { get; set; }

    public string DefinitionJson { get; set; } = string.Empty;

    public DateTimeOffset CreatedAtUtc { get; set; }

    public DateTimeOffset UpdatedAtUtc { get; set; }

    /// <summary>Optimistic concurrency token, regenerated on every successful write.
    /// Deliberately an application-managed <see cref="Guid"/>, not a SQL Server native
    /// ROWVERSION/rowversion column, so the exact same entity/DbContext model works
    /// unchanged against both the production SqlServer provider and the InMemory
    /// provider this solution's automated tests use (InMemory has no rowversion
    /// equivalent) -- see docs/tasks/TASK-0014-save-open-rename-duplicate-delete-with-etag.md
    /// "Design decisions".</summary>
    public Guid ConcurrencyToken { get; set; }
}
