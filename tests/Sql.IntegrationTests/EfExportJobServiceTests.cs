using Microsoft.EntityFrameworkCore;
using SsasStudio.Domain.Export;
using SsasStudio.Infrastructure.Sql.Persistence;

namespace SsasStudio.Sql.IntegrationTests;

// Exercises the real EfExportJobService against a real EF Core DbContext/provider
// (InMemory -- see SsasStudio.Infrastructure.Sql.csproj for why). Each test gets its own
// uniquely named InMemory database so tests never see each other's rows.
public sealed class EfExportJobServiceTests
{
    private const string OwnerA = @"DOMAIN\alice";
    private const string OwnerB = @"DOMAIN\bob";

    private static EfExportJobService CreateService(string databaseName)
    {
        var options = new DbContextOptionsBuilder<ExportJobDbContext>()
            .UseInMemoryDatabase(databaseName)
            .Options;
        return new EfExportJobService(new ExportJobDbContext(options));
    }

    private static byte[] SampleContent() => new byte[] { 1, 2, 3 };

    [Fact]
    public async Task CreateThenGetStatus_SameOwner_ReturnsTheSameJob()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var expiresAt = DateTimeOffset.UtcNow.AddMinutes(15);

        var created = await service.CreateAsync(
            OwnerA, "My export", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", expiresAt, CancellationToken.None);

        Assert.NotEqual(Guid.Empty, created.Id);
        Assert.Equal(ExportFormat.Csv, created.Format);

        var status = await service.GetStatusAsync(OwnerA, created.Id, CancellationToken.None);
        Assert.NotNull(status);
        Assert.Equal("My export", status!.Name);
        Assert.Equal(ExportFormat.Csv, status.Format);
        Assert.Equal("model-1", status.ModelId);
    }

    [Fact]
    public async Task GetForDownload_ReturnsTheStoredFileBytesAndContentType()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var content = SampleContent();

        var created = await service.CreateAsync(
            OwnerA, "My export", ExportFormat.Xlsx, "model-1", content, "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);

        var downloaded = await service.GetForDownloadAsync(OwnerA, created.Id, CancellationToken.None);

        Assert.NotNull(downloaded);
        Assert.Equal(content, downloaded!.Content);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", downloaded.ContentType);
    }

    [Fact]
    public async Task GetStatus_ExportOwnedByAnotherUser_ReturnsNull_NotTheOtherUsersData()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(
            OwnerA, "Alice only", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);

        var asBob = await service.GetStatusAsync(OwnerB, created.Id, CancellationToken.None);

        Assert.Null(asBob);
    }

    [Fact]
    public async Task GetForDownload_ExportOwnedByAnotherUser_ReturnsNull()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(
            OwnerA, "Alice only", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);

        var asBob = await service.GetForDownloadAsync(OwnerB, created.Id, CancellationToken.None);

        Assert.Null(asBob);
    }

    [Fact]
    public async Task GetStatus_ExpiredExport_ReturnsNull_SameAsNeverExisted()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);
        var created = await service.CreateAsync(
            OwnerA, "Expired", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);

        var status = await service.GetStatusAsync(OwnerA, created.Id, CancellationToken.None);
        var download = await service.GetForDownloadAsync(OwnerA, created.Id, CancellationToken.None);

        Assert.Null(status);
        Assert.Null(download);
    }

    [Fact]
    public async Task CountActiveAsync_OnlyCountsTheCallingOwnersOwnNonExpiredExports()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        await service.CreateAsync(OwnerA, "Alice 1", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);
        await service.CreateAsync(OwnerA, "Alice 2 (expired)", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);
        await service.CreateAsync(OwnerB, "Bob 1", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);

        Assert.Equal(1, await service.CountActiveAsync(OwnerA, CancellationToken.None));
        Assert.Equal(1, await service.CountActiveAsync(OwnerB, CancellationToken.None));
    }

    // Fix 5: an expired row is not just excluded from reads (already proven above by
    // GetStatus_ExpiredExport_ReturnsNull_SameAsNeverExisted) -- it is actually deleted
    // from storage the next time this owner's rows are touched, so dbo.ExportJobs does not
    // grow without bound. Proven via a FRESH DbContext instance against the same
    // underlying InMemory database, so this cannot pass merely because every read path
    // already filtered the row out before this fix.
    [Fact]
    public async Task CountActiveAsync_DeletesTheCallingOwnersOwnExpiredRows_FromStorage()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        var expired = await service.CreateAsync(
            OwnerA, "Expired", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);
        var stillActive = await service.CreateAsync(
            OwnerA, "Still active", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(15), CancellationToken.None);

        await service.CountActiveAsync(OwnerA, CancellationToken.None);

        var options = new DbContextOptionsBuilder<ExportJobDbContext>().UseInMemoryDatabase(db).Options;
        await using var freshDb = new ExportJobDbContext(options);
        Assert.False(await freshDb.ExportJobs.AnyAsync(e => e.Id == expired.Id));
        Assert.True(await freshDb.ExportJobs.AnyAsync(e => e.Id == stillActive.Id));
    }

    // Same opportunistic cleanup must also fire from the GetStatusAsync/GetForDownloadAsync
    // path (FindActiveOwned), not only CountActiveAsync.
    [Fact]
    public async Task GetStatusAsync_AlsoDeletesTheCallingOwnersOwnExpiredRows_FromStorage()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        var expired = await service.CreateAsync(
            OwnerA, "Expired", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);

        await service.GetStatusAsync(OwnerA, expired.Id, CancellationToken.None);

        var options = new DbContextOptionsBuilder<ExportJobDbContext>().UseInMemoryDatabase(db).Options;
        await using var freshDb = new ExportJobDbContext(options);
        Assert.False(await freshDb.ExportJobs.AnyAsync(e => e.Id == expired.Id));
    }

    // The opportunistic cleanup must never touch another owner's rows -- it is scoped to
    // ownerId, same as every other query in this service.
    [Fact]
    public async Task CountActiveAsync_NeverDeletesAnotherOwnersExpiredRows()
    {
        var db = Guid.NewGuid().ToString();
        var service = CreateService(db);

        var bobExpired = await service.CreateAsync(
            OwnerB, "Bob expired", ExportFormat.Csv, "model-1", SampleContent(), "text/csv", DateTimeOffset.UtcNow.AddMinutes(-1), CancellationToken.None);

        await service.CountActiveAsync(OwnerA, CancellationToken.None);

        var options = new DbContextOptionsBuilder<ExportJobDbContext>().UseInMemoryDatabase(db).Options;
        await using var freshDb = new ExportJobDbContext(options);
        Assert.True(await freshDb.ExportJobs.AnyAsync(e => e.Id == bobExpired.Id));
    }
}
