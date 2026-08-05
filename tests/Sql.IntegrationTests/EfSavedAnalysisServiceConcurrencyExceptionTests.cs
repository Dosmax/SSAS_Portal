using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Persistence;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Sql.IntegrationTests;

// TASK-0014 independent review finding 3: EfSavedAnalysisService.UpdateAsync/DeleteAsync's
// DbUpdateConcurrencyException catch blocks were previously untested -- the sibling
// SavedAnalysisDbContextConcurrencyTests.cs only proves the InMemory provider does NOT
// enforce concurrency tokens on an ordinary conflicting update; nothing actually drove
// execution into these catch blocks to verify they map to ETagMismatch and return the
// current (re-fetched) row.
//
// Two options from the finding were evaluated and rejected before landing on the approach
// below:
//   (a) EF Core Sqlite provider for a real relational concurrency check. REJECTED:
//       `dotnet add package Microsoft.EntityFrameworkCore.Sqlite --version 10.0.0` against
//       an isolated scratch project produces NU1903 -- a High-severity advisory on the
//       transitive `SQLitePCLRaw.lib.e_sqlite3` 2.1.11 package
//       (https://github.com/advisories/GHSA-2m69-gcr7-jv3q). Adding a known-vulnerable
//       dependency, even test-only, is exactly what this task's own EF Core Design
//       exclusion decision (see SsasStudio.Infrastructure.Sql.csproj) was written to avoid.
//   (b) A genuine multi-threaded race against a single EfSavedAnalysisService/DbContext
//       instance (start UpdateAsync as a background Task, delete the row from a second
//       context once the first context's FindOwned query has tracked the entity).
//       REJECTED: empirically confirmed both unreliable (the background Task frequently
//       runs to completion before the "concurrent" delete lands, so the exception is
//       often not raised at all) AND unsafe (DbContext is not thread-safe --
//       touching the same instance from two threads at once threw
//       System.InvalidOperationException in scratch testing, not just flakiness).
//
// The approach used instead is fully deterministic and single-threaded: a small,
// test-only SavedAnalysisDbContext subclass overrides SaveChangesAsync to inject a
// genuinely committed concurrent delete (via a *different* DbContext instance sharing the
// same InMemory database name) the first time SaveChangesAsync is called, then delegates
// to the base implementation. This reproduces exactly the real-world race window (a
// concurrent hard delete landing between EfSavedAnalysisService's FindOwned query and its
// own SaveChangesAsync call) without any timing dependency: the InMemory provider's own
// "the targeted row no longer exists in the store" check (see
// SavedAnalysisDbContextConcurrencyTests.
// ModifyingATrackedEntity_AfterItsRowIsDeletedElsewhere_ThrowsDbUpdateConcurrencyException)
// does the rest, deterministically, every time.
public sealed class EfSavedAnalysisServiceConcurrencyExceptionTests
{
    private const string OwnerA = @"DOMAIN\alice";

    [Fact]
    public async Task UpdateAsync_ConcurrentDeleteBetweenFetchAndSave_MapsToETagMismatchWithNullCurrent()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<SavedAnalysisDbContext>().UseInMemoryDatabase(dbName).Options;

        Guid id;
        string eTag;
        await using (var seedDb = new SavedAnalysisDbContext(options))
        {
            var seedService = new EfSavedAnalysisService(seedDb);
            var created = await seedService.CreateAsync(OwnerA, "Original", "model-1", 1, "{}", CancellationToken.None);
            id = created.Id;
            eTag = created.ETag;
        }

        await using var interceptingDb = new ConcurrentDeleteInjectingDbContext(options, dbName, id);
        var service = new EfSavedAnalysisService(interceptingDb);

        var result = await service.UpdateAsync(OwnerA, id, "Should not apply", "model-1", 1, "{\"x\":1}", eTag, CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.ETagMismatch, result.Status);
        // The row is genuinely gone (a real concurrent hard delete, not merely a changed
        // value), so the re-fetched "current" state is honestly null -- unlike an ordinary
        // stale-ETag conflict (where the row still exists with someone else's changes),
        // this specific InMemory-reachable trigger condition IS a delete, so there is no
        // "current" row left to report.
        Assert.Null(result.Detail);
    }

    [Fact]
    public async Task DeleteAsync_ConcurrentDeleteBetweenFetchAndSave_MapsToETagMismatchWithNullCurrent()
    {
        var dbName = Guid.NewGuid().ToString();
        var options = new DbContextOptionsBuilder<SavedAnalysisDbContext>().UseInMemoryDatabase(dbName).Options;

        Guid id;
        string eTag;
        await using (var seedDb = new SavedAnalysisDbContext(options))
        {
            var seedService = new EfSavedAnalysisService(seedDb);
            var created = await seedService.CreateAsync(OwnerA, "To delete", "model-1", 1, "{}", CancellationToken.None);
            id = created.Id;
            eTag = created.ETag;
        }

        await using var interceptingDb = new ConcurrentDeleteInjectingDbContext(options, dbName, id);
        var service = new EfSavedAnalysisService(interceptingDb);

        var result = await service.DeleteAsync(OwnerA, id, eTag, CancellationToken.None);

        Assert.Equal(SavedAnalysisDeleteStatus.ETagMismatch, result.Status);
        Assert.Null(result.Detail);
    }

    // Test-only: overrides SaveChangesAsync to inject a real, committed concurrent delete
    // (via a separate DbContext instance against the same InMemory database name) exactly
    // once, immediately before delegating to the base SaveChangesAsync -- deterministically
    // reproducing the one condition under which the InMemory provider raises
    // DbUpdateConcurrencyException (see this file's own header comment).
    private sealed class ConcurrentDeleteInjectingDbContext : SavedAnalysisDbContext
    {
        private readonly string _dbName;
        private readonly Guid _targetId;
        private bool _injected;

        public ConcurrentDeleteInjectingDbContext(DbContextOptions<SavedAnalysisDbContext> options, string dbName, Guid targetId)
            : base(options)
        {
            _dbName = dbName;
            _targetId = targetId;
        }

        public override async Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            if (!_injected)
            {
                _injected = true;
                var concurrentOptions = new DbContextOptionsBuilder<SavedAnalysisDbContext>()
                    .UseInMemoryDatabase(_dbName)
                    .Options;
                await using var concurrentWriter = new SavedAnalysisDbContext(concurrentOptions);
                var row = await concurrentWriter.SavedAnalyses.FirstOrDefaultAsync(e => e.Id == _targetId, cancellationToken);
                if (row is not null)
                {
                    concurrentWriter.SavedAnalyses.Remove(row);
                    await concurrentWriter.SaveChangesAsync(cancellationToken);
                }
            }

            return await base.SaveChangesAsync(cancellationToken);
        }
    }
}
