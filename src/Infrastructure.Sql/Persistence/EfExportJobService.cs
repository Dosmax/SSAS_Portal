using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Export;

namespace SsasStudio.Infrastructure.Sql.Persistence;

/// <summary>
/// EF Core-backed <see cref="IExportJobService"/>. Every method takes <c>ownerId</c> as an
/// explicit parameter, and every read filters by it AND by "not yet expired" -- there is
/// no method here that resolves a row by <c>Id</c> alone (docs/architecture/SECURITY.md
/// "Saved-analysis ownership/sharing is app-level", applied identically to export jobs).
/// </summary>
public sealed class EfExportJobService : IExportJobService
{
    private readonly ExportJobDbContext _db;

    public EfExportJobService(ExportJobDbContext db)
    {
        _db = db;
    }

    public async Task<int> CountActiveAsync(string ownerId, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await DeleteExpiredForOwnerAsync(ownerId, now, cancellationToken);
        return await _db.ExportJobs.AsNoTracking().CountAsync(e => e.OwnerId == ownerId && e.ExpiresAtUtc > now, cancellationToken);
    }

    public async Task<ExportJobRecord> CreateAsync(
        string ownerId,
        string name,
        ExportFormat format,
        string modelId,
        byte[] content,
        string contentType,
        DateTimeOffset expiresAtUtc,
        CancellationToken cancellationToken)
    {
        var entity = new ExportJobEntity
        {
            Id = Guid.NewGuid(),
            OwnerId = ownerId,
            Name = name,
            Format = format.ToWireValue(),
            ModelId = modelId,
            Content = content,
            ContentType = contentType,
            CreatedAtUtc = DateTimeOffset.UtcNow,
            ExpiresAtUtc = expiresAtUtc,
        };

        _db.ExportJobs.Add(entity);
        await _db.SaveChangesAsync(cancellationToken);
        return ToRecord(entity);
    }

    public async Task<ExportJobStatus?> GetStatusAsync(string ownerId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await FindActiveOwned(ownerId, id, cancellationToken);
        return entity is null ? null : ToStatus(entity);
    }

    public async Task<ExportJobRecord?> GetForDownloadAsync(string ownerId, Guid id, CancellationToken cancellationToken)
    {
        var entity = await FindActiveOwned(ownerId, id, cancellationToken);
        return entity is null ? null : ToRecord(entity);
    }

    private async Task<ExportJobEntity?> FindActiveOwned(string ownerId, Guid id, CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        await DeleteExpiredForOwnerAsync(ownerId, now, cancellationToken);
        return await _db.ExportJobs
            .AsNoTracking()
            .Where(e => e.Id == id && e.OwnerId == ownerId && e.ExpiresAtUtc > now)
            .FirstOrDefaultAsync(cancellationToken);
    }

    // Best-effort, per-owner lazy cleanup: rows past ExpiresAtUtc are already treated as
    // not-found by every read path (see the class doc comment), but nothing deleted them,
    // so dbo.ExportJobs -- which stores full generated file bytes per row -- grew without
    // bound over the life of a deployment; the per-owner cap (QueryLimits.MaxExportsPerOwner)
    // only ever counted ACTIVE rows, so an owner's expired rows never counted against
    // themselves either. Deliberately piggy-backs on the two call sites that already touch
    // a given owner's rows (CountActiveAsync, FindActiveOwned) rather than a separate
    // scheduled background job/worker, consistent with this feature's whole design
    // direction of "no background job infrastructure" (see ExportsController's own doc
    // comment on staying synchronous). Tradeoff, accepted for this MVP: this bounds one
    // owner's own storage over time (every count/status/download call for that owner also
    // sweeps that owner's expired rows), but does NOT guarantee prompt *global* cleanup --
    // an owner who never calls any export endpoint again leaves their expired rows in place
    // indefinitely. A real scheduled cleanup job is a deployment/ops follow-up, same
    // category as the pre-existing deferred RLS/OLS two-identity proof.
    private async Task DeleteExpiredForOwnerAsync(string ownerId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var expired = await _db.ExportJobs
            .Where(e => e.OwnerId == ownerId && e.ExpiresAtUtc <= now)
            .ToListAsync(cancellationToken);

        if (expired.Count == 0)
        {
            return;
        }

        _db.ExportJobs.RemoveRange(expired);
        await _db.SaveChangesAsync(cancellationToken);
    }

    private static ExportJobStatus ToStatus(ExportJobEntity entity) => new(
        entity.Id, entity.Name, ParseFormat(entity), entity.ModelId, entity.CreatedAtUtc, entity.ExpiresAtUtc);

    private static ExportJobRecord ToRecord(ExportJobEntity entity) => new(
        entity.Id, entity.Name, ParseFormat(entity), entity.ModelId, entity.Content, entity.ContentType, entity.CreatedAtUtc, entity.ExpiresAtUtc);

    private static ExportFormat ParseFormat(ExportJobEntity entity) =>
        ExportFormatExtensions.TryParse(entity.Format, out var format)
            ? format
            : throw new InvalidOperationException($"Stored export job {entity.Id} has an unrecognized format '{entity.Format}'.");
}
