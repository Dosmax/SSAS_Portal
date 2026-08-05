using Microsoft.EntityFrameworkCore;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Sql.IntegrationTests;

// Documents a real, verified finding from this task rather than an assumption: the EF
// Core InMemory database provider does NOT enforce optimistic concurrency tokens the way
// a real relational provider (SqlServer/Sqlite/etc.) does -- SaveChangesAsync here
// succeeds for both writers with no DbUpdateConcurrencyException, even though
// ConcurrencyToken is mapped with IsConcurrencyToken() in SavedAnalysisDbContext. This is
// why EfSavedAnalysisService's own explicit If-Match string comparison (done BEFORE any
// mutation, in UpdateAsync/DeleteAsync) is the PRIMARY, load-bearing correctness
// mechanism for the ETag contract this repository's automated test suite actually
// verifies -- not a redundant defense-in-depth layer on top of a native check. The
// DbUpdateConcurrencyException catch blocks in EfSavedAnalysisService remain correct and
// are exercised for real once a SqlServer/other relational provider is configured in
// production, but that native enforcement itself is not exercised by this test suite
// (no reachable SQL Server instance in this environment -- see docs/tasks/
// TASK-0014-save-open-rename-duplicate-delete-with-etag.md "Design decisions").
public sealed class SavedAnalysisDbContextConcurrencyTests
{
    private static SavedAnalysisDbContext OpenContext(string databaseName)
    {
        var options = new DbContextOptionsBuilder<SavedAnalysisDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new SavedAnalysisDbContext(options);
    }

    [Fact]
    public async Task InMemoryProvider_DoesNotEnforceConcurrencyTokensNatively_LastWriterWins()
    {
        var dbName = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();

        await using (var seed = OpenContext(dbName))
        {
            seed.SavedAnalyses.Add(new SavedAnalysisEntity
            {
                Id = id,
                OwnerId = @"DOMAIN\alice",
                Name = "Original",
                ModelId = "model-1",
                SchemaVersion = 1,
                DefinitionJson = "{}",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                ConcurrencyToken = Guid.NewGuid(),
            });
            await seed.SaveChangesAsync();
        }

        await using var contextA = OpenContext(dbName);
        await using var contextB = OpenContext(dbName);

        var entityA = await contextA.SavedAnalyses.FirstAsync(e => e.Id == id);
        var entityB = await contextB.SavedAnalyses.FirstAsync(e => e.Id == id);

        entityA.Name = "Updated by A";
        await contextA.SaveChangesAsync();

        // With a real relational provider this second SaveChangesAsync would throw
        // DbUpdateConcurrencyException (entityB still holds the pre-A ConcurrencyToken).
        // The InMemory provider does not perform that check, so this succeeds instead --
        // the exact, verified reason EfSavedAnalysisService never relies on this alone.
        entityB.Name = "Updated by B";
        await contextB.SaveChangesAsync();

        await using var verify = OpenContext(dbName);
        var finalState = await verify.SavedAnalyses.FirstAsync(e => e.Id == id);
        Assert.Equal("Updated by B", finalState.Name);
    }

    // TASK-0014 independent review finding 3: the test above proves InMemory does NOT
    // enforce the ConcurrencyToken value itself, but that is a narrower claim than "InMemory
    // never throws DbUpdateConcurrencyException at all". This test proves the ONE condition
    // under which it genuinely does: a tracked entity whose underlying row has been deleted
    // (via a different DbContext instance/session sharing the same database name) by the
    // time SaveChangesAsync runs. This is fully deterministic and single-threaded -- no real
    // concurrency/race is needed, since the InMemory provider only compares "does this row
    // still exist" at save time, not wall-clock timing.
    [Fact]
    public async Task ModifyingATrackedEntity_AfterItsRowIsDeletedElsewhere_ThrowsDbUpdateConcurrencyException()
    {
        var dbName = Guid.NewGuid().ToString();
        var id = Guid.NewGuid();

        await using (var seed = OpenContext(dbName))
        {
            seed.SavedAnalyses.Add(new SavedAnalysisEntity
            {
                Id = id,
                OwnerId = @"DOMAIN\alice",
                Name = "Original",
                ModelId = "model-1",
                SchemaVersion = 1,
                DefinitionJson = "{}",
                CreatedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
                ConcurrencyToken = Guid.NewGuid(),
            });
            await seed.SaveChangesAsync();
        }

        await using var contextA = OpenContext(dbName);
        var trackedByA = await contextA.SavedAnalyses.FirstAsync(e => e.Id == id);

        // Simulate a different writer's hard delete already having committed.
        await using (var contextB = OpenContext(dbName))
        {
            var toDelete = await contextB.SavedAnalyses.FirstAsync(e => e.Id == id);
            contextB.SavedAnalyses.Remove(toDelete);
            await contextB.SaveChangesAsync();
        }

        trackedByA.Name = "Updated by A after the row was deleted elsewhere";

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => contextA.SaveChangesAsync());
    }
}
