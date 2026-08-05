using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Persistence;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Sql.IntegrationTests;

// Exercises the real EfSavedAnalysisService against a real EF Core DbContext/provider
// (InMemory -- see the csproj comment for why). Each test gets its own uniquely named
// InMemory database so tests never see each other's rows.
public sealed class EfSavedAnalysisServiceTests
{
    private const string OwnerA = @"DOMAIN\alice";
    private const string OwnerB = @"DOMAIN\bob";

    private static EfSavedAnalysisService CreateService(string databaseName)
    {
        var options = new DbContextOptionsBuilder<SavedAnalysisDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new EfSavedAnalysisService(new SavedAnalysisDbContext(options));
    }

    [Fact]
    public async Task CreateThenGet_SameOwner_ReturnsTheSameDefinitionAndAnETag()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        var created = await service.CreateAsync(OwnerA, "My analysis", "model-1", 1, "{\"schemaVersion\":1}", CancellationToken.None);
        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.False(string.IsNullOrEmpty(created.ETag));

        var fetched = await service.GetAsync(OwnerA, created.Id, CancellationToken.None);
        Assert.NotNull(fetched);
        Assert.Equal(created.Name, fetched!.Name);
        Assert.Equal(created.DefinitionJson, fetched.DefinitionJson);
        Assert.Equal(created.ETag, fetched.ETag);
    }

    [Fact]
    public async Task Get_AnalysisOwnedByAnotherUser_ReturnsNull_NotTheOtherUsersData()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        var created = await service.CreateAsync(OwnerA, "Alice only", "model-1", 1, "{}", CancellationToken.None);

        var asBob = await service.GetAsync(OwnerB, created.Id, CancellationToken.None);

        Assert.Null(asBob);
    }

    [Fact]
    public async Task List_OnlyReturnsTheCallingOwnersOwnAnalyses()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        await service.CreateAsync(OwnerA, "Alice 1", "model-1", 1, "{}", CancellationToken.None);
        await service.CreateAsync(OwnerA, "Alice 2", "model-1", 1, "{}", CancellationToken.None);
        await service.CreateAsync(OwnerB, "Bob 1", "model-1", 1, "{}", CancellationToken.None);

        var aliceList = await service.ListAsync(OwnerA, CancellationToken.None);
        var bobList = await service.ListAsync(OwnerB, CancellationToken.None);

        Assert.Equal(2, aliceList.Count);
        Assert.Single(bobList);
        Assert.All(aliceList, s => Assert.DoesNotContain("Bob", s.Name));
    }

    [Fact]
    public async Task Update_CorrectETag_SucceedsAndIssuesANewETag()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Original", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.UpdateAsync(OwnerA, created.Id, "Renamed", "model-1", 1, "{\"x\":1}", created.ETag, CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.Ok, result.Status);
        Assert.Equal("Renamed", result.Detail!.Name);
        Assert.NotEqual(created.ETag, result.Detail.ETag);
    }

    [Fact]
    public async Task Update_StaleETag_ReturnsConflictAndDoesNotChangeTheStoredRow()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Original", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.UpdateAsync(OwnerA, created.Id, "Should not apply", "model-1", 1, "{\"x\":1}", "\"not-the-real-etag\"", CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.ETagMismatch, result.Status);
        Assert.Equal("Original", result.Detail!.Name);

        var stillOriginal = await service.GetAsync(OwnerA, created.Id, CancellationToken.None);
        Assert.Equal("Original", stillOriginal!.Name);
    }

    [Fact]
    public async Task Update_AnalysisOwnedByAnotherUser_ReturnsNotFound_NeverAConflict()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Alice only", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.UpdateAsync(OwnerB, created.Id, "Hijacked", "model-1", 1, "{}", created.ETag, CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.NotFound, result.Status);
    }

    [Fact]
    public async Task Duplicate_OwnedSource_CreatesANewIdOwnedByTheSameCaller()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Original", "model-1", 1, "{\"a\":1}", CancellationToken.None);

        var copy = await service.DuplicateAsync(OwnerA, created.Id, "Copy of Original", CancellationToken.None);

        Assert.NotNull(copy);
        Assert.NotEqual(created.Id, copy!.Id);
        Assert.Equal("Copy of Original", copy.Name);
        Assert.Equal(created.DefinitionJson, copy.DefinitionJson);

        var list = await service.ListAsync(OwnerA, CancellationToken.None);
        Assert.Equal(2, list.Count);
    }

    [Fact]
    public async Task Duplicate_AnalysisOwnedByAnotherUser_ReturnsNull()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Alice only", "model-1", 1, "{}", CancellationToken.None);

        var copy = await service.DuplicateAsync(OwnerB, created.Id, "Stolen copy", CancellationToken.None);

        Assert.Null(copy);
    }

    [Fact]
    public async Task Delete_NoIfMatch_DeletesUnconditionally()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "To delete", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.DeleteAsync(OwnerA, created.Id, ifMatchETag: null, CancellationToken.None);

        Assert.Equal(SavedAnalysisDeleteStatus.Ok, result.Status);
        Assert.Null(await service.GetAsync(OwnerA, created.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Delete_StaleIfMatch_RefusesAndLeavesTheRowInPlace()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "To delete", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.DeleteAsync(OwnerA, created.Id, "\"not-the-real-etag\"", CancellationToken.None);

        Assert.Equal(SavedAnalysisDeleteStatus.ETagMismatch, result.Status);
        Assert.NotNull(await service.GetAsync(OwnerA, created.Id, CancellationToken.None));
    }

    [Fact]
    public async Task Delete_AnalysisOwnedByAnotherUser_ReturnsNotFound_NeverDeletesIt()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Alice only", "model-1", 1, "{}", CancellationToken.None);

        var result = await service.DeleteAsync(OwnerB, created.Id, ifMatchETag: null, CancellationToken.None);

        Assert.Equal(SavedAnalysisDeleteStatus.NotFound, result.Status);
        Assert.NotNull(await service.GetAsync(OwnerA, created.Id, CancellationToken.None));
    }

    [Fact]
    public async Task ETag_ToleratesIfMatchSubmittedWithOrWithoutSurroundingQuotes()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Original", "model-1", 1, "{}", CancellationToken.None);

        var unquoted = created.ETag.Trim('"');
        var result = await service.UpdateAsync(OwnerA, created.Id, "Renamed", "model-1", 1, "{}", unquoted, CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.Ok, result.Status);
    }

    // TASK-0014 independent review finding 1: Update must persist a changed ModelId, not
    // just Name/DefinitionJson/SchemaVersion -- otherwise the stored ModelId column goes
    // stale and Get's own "re-authorize model access on open" check would validate the
    // WRONG (original) model.
    [Fact]
    public async Task Update_ToADifferentModelId_PersistsTheNewModelId()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(OwnerA, "Original", "model-1", 1, "{}", CancellationToken.None);
        Assert.Equal("model-1", created.ModelId);

        var result = await service.UpdateAsync(OwnerA, created.Id, "Original", "model-2", 1, "{}", created.ETag, CancellationToken.None);

        Assert.Equal(SavedAnalysisUpdateStatus.Ok, result.Status);
        Assert.Equal("model-2", result.Detail!.ModelId);

        var refetched = await service.GetAsync(OwnerA, created.Id, CancellationToken.None);
        Assert.Equal("model-2", refetched!.ModelId);
    }

    [Fact]
    public async Task CountAsync_OnlyCountsTheCallingOwnersOwnAnalyses()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        await service.CreateAsync(OwnerA, "Alice 1", "model-1", 1, "{}", CancellationToken.None);
        await service.CreateAsync(OwnerA, "Alice 2", "model-1", 1, "{}", CancellationToken.None);
        await service.CreateAsync(OwnerB, "Bob 1", "model-1", 1, "{}", CancellationToken.None);

        Assert.Equal(2, await service.CountAsync(OwnerA, CancellationToken.None));
        Assert.Equal(1, await service.CountAsync(OwnerB, CancellationToken.None));
    }
}
