using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Persistence;

namespace SsasStudio.Infrastructure.Sql.Persistence;

/// <summary>
/// EF Core-backed <see cref="ISavedAnalysisService"/>. Every method takes
/// <c>ownerId</c> as an explicit parameter and every query filters by it -- there is no
/// method here that resolves a row by <c>Id</c> alone (docs/architecture/SECURITY.md
/// "Saved-analysis ownership/sharing is app-level"; see the interface doc comment for the
/// IDOR-resistance contract this implementation must uphold).
/// </summary>
public sealed class EfSavedAnalysisService : ISavedAnalysisService
{
    private readonly SavedAnalysisDbContext _db;

    public EfSavedAnalysisService(SavedAnalysisDbContext db)
    {
        _db = db;
    }

    public async Task<IReadOnlyList<SavedAnalysisSummary>> ListAsync(string ownerId, CancellationToken cancellationToken)
    {
        var entities = await _db.SavedAnalyses
            .AsNoTracking()
            .Where(e => e.OwnerId == ownerId)
            .OrderByDescending(e => e.UpdatedAtUtc)
            .ToListAsync(cancellationToken);

        return entities.Select(ToSummary).ToList();
    }

    public async Task<SavedAnalysisDetail?> GetAsync(string ownerId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await FindOwned(ownerId, id, track: false, cancellationToken);
        return entity is null ? null : ToDetail(entity);
    }

    public Task<int> CountAsync(string ownerId, CancellationToken cancellationToken) =>
        _db.SavedAnalyses.AsNoTracking().CountAsync(e => e.OwnerId == ownerId, cancellationToken);

    public async Task<SavedAnalysisDetail> CreateAsync(
        string ownerId,
        string name,
        string modelId,
        int schemaVersion,
        string definitionJson,
        CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var entity = new SavedAnalysisEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Name = name,
            ModelId = modelId,
            SchemaVersion = schemaVersion,
            DefinitionJson = definitionJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            ConcurrencyToken = Guid.NewGuid(),
        };

        _db.SavedAnalyses.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDetail(entity);
    }

    public async Task<SavedAnalysisUpdateResult> UpdateAsync(
        string ownerId,
        Guid id,
        string name,
        string modelId,
        int schemaVersion,
        string definitionJson,
        string ifMatchETag,
        CancellationToken cancellationToken)
    {
        var entity = await FindOwned(ownerId, id, track: true, cancellationToken);
        if (entity is null)
        {
            // Not owned (or does not exist at all) is reported identically -- checked
            // BEFORE the ETag comparison, so a mismatched-owner request never falls
            // through to (or distinguishes itself via) the conflict path below.
            return new SavedAnalysisUpdateResult(SavedAnalysisUpdateStatus.NotFound, null);
        }

        if (!string.Equals(NormalizeETag(ETagOf(entity)), NormalizeETag(ifMatchETag), StringComparison.Ordinal))
        {
            return new SavedAnalysisUpdateResult(SavedAnalysisUpdateStatus.ETagMismatch, ToDetail(entity));
        }

        entity.Name = name;
        entity.ModelId = modelId;
        entity.SchemaVersion = schemaVersion;
        entity.DefinitionJson = definitionJson;
        entity.UpdatedAtUtc = DateTimeOffset.UtcNow;
        entity.ConcurrencyToken = Guid.NewGuid();

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Only reachable on a real relational provider (SqlServer in production):
            // a concurrent writer committed between our read above and this
            // SaveChangesAsync call, and the provider-native concurrency check (see
            // SavedAnalysisDbContext.OnModelCreating) caught what the explicit
            // pre-check above could not, since it ran a moment earlier. The InMemory
            // provider this repository tests against does not raise this exception (a
            // verified finding, see tests/Sql.IntegrationTests/
            // SavedAnalysisDbContextConcurrencyTests.cs), so this branch is currently
            // unexercised by the automated suite; it is kept as correct, defensive
            // handling for the real production provider. Report the CURRENT state
            // (never silently overwrite it), same as an ordinary mismatch.
            var current = await FindOwned(ownerId, id, track: false, cancellationToken);
            return new SavedAnalysisUpdateResult(SavedAnalysisUpdateStatus.ETagMismatch, current is null ? null : ToDetail(current));
        }

        return new SavedAnalysisUpdateResult(SavedAnalysisUpdateStatus.Ok, ToDetail(entity));
    }

    public async Task<SavedAnalysisDetail?> DuplicateAsync(string ownerId, Guid id, string newName, CancellationToken cancellationToken)
    {
        var source = await FindOwned(ownerId, id, track: false, cancellationToken);
        if (source is null)
        {
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        var copy = new SavedAnalysisEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Name = newName,
            ModelId = source.ModelId,
            SchemaVersion = source.SchemaVersion,
            DefinitionJson = source.DefinitionJson,
            CreatedAtUtc = now,
            UpdatedAtUtc = now,
            ConcurrencyToken = Guid.NewGuid(),
        };

        _db.SavedAnalyses.Add(copy);
        await _db.SaveChangesAsync(cancellationToken);
        return ToDetail(copy);
    }

    public async Task<SavedAnalysisDeleteResult> DeleteAsync(string ownerId, Guid id, string? ifMatchETag, CancellationToken cancellationToken)
    {
        var entity = await FindOwned(ownerId, id, track: true, cancellationToken);
        if (entity is null)
        {
            return new SavedAnalysisDeleteResult(SavedAnalysisDeleteStatus.NotFound);
        }

        if (ifMatchETag is not null && !string.Equals(NormalizeETag(ETagOf(entity)), NormalizeETag(ifMatchETag), StringComparison.Ordinal))
        {
            return new SavedAnalysisDeleteResult(SavedAnalysisDeleteStatus.ETagMismatch, ToDetail(entity));
        }

        _db.SavedAnalyses.Remove(entity);

        try
        {
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            var current = await FindOwned(ownerId, id, track: false, cancellationToken);
            return new SavedAnalysisDeleteResult(SavedAnalysisDeleteStatus.ETagMismatch, current is null ? null : ToDetail(current));
        }

        return new SavedAnalysisDeleteResult(SavedAnalysisDeleteStatus.Ok);
    }

    private Task<SavedAnalysisEntity?> FindOwned(string ownerId, Guid id, bool track, CancellationToken cancellationToken)
    {
        var query = _db.SavedAnalyses.Where(e => e.Id == id && e.OwnerId == ownerId);
        if (!track)
        {
            query = query.AsNoTracking();
        }

        return query.FirstOrDefaultAsync(cancellationToken);
    }

    private static SavedAnalysisSummary ToSummary(SavedAnalysisEntity entity) => new(
        entity.Id, entity.Name, entity.ModelId, entity.CreatedAtUtc, entity.UpdatedAtUtc, ETagOf(entity));

    private static SavedAnalysisDetail ToDetail(SavedAnalysisEntity entity) => new(
        entity.Id, entity.Name, entity.ModelId, entity.SchemaVersion, entity.DefinitionJson,
        entity.CreatedAtUtc, entity.UpdatedAtUtc, ETagOf(entity));

    // RFC 7232 opaque quoted ETag. Callers (the API layer) must send back exactly what
    // they last received in If-Match; NormalizeETag tolerates a caller that echoes the
    // value with or without the surrounding quotes, since some HTTP clients handle
    // quoting differently.
    private static string ETagOf(SavedAnalysisEntity entity) => $"\"{entity.ConcurrencyToken:N}\"";

    private static string NormalizeETag(string value) => value.Trim().Trim('"');
}
