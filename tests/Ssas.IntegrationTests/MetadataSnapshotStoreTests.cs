using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Infrastructure.Ssas.Metadata;

namespace SsasStudio.Ssas.IntegrationTests;

/// <summary>
/// TASK-0032, store-level. The decorator's tests drive this through async calls, which is the
/// realistic path but a poor instrument for a race: awaiting hides whether two writers were
/// ever genuinely simultaneous. These tests hit <see cref="MetadataSnapshotStore"/> directly
/// from real threads released by a barrier, which is the only way to make the check-then-act
/// window this class had actually open.
/// </summary>
public sealed class MetadataSnapshotStoreTests
{
    private static MetadataCacheKey Key(string principal, string catalog = "Catalog A") =>
        new(principal, EffectiveIdentitySource.DelegatedWindowsIdentity, "model-a", "SERVER1", catalog, "v1");

    /// <summary>
    /// The snapshot carries the principal it belongs to in its cube name, so a test can tell
    /// not merely that SOME entry survived but that it is still the right one.
    /// </summary>
    private static ModelMetadata Snapshot(string principal) =>
        new("model-a", principal, Array.Empty<TableMetadata>(), DateTimeOffset.UtcNow);

    [Fact]
    public void ConcurrentWriters_OfDistinctKeys_NeverExceedTheCeiling()
    {
        const int maxEntries = 4;
        const int writers = 32;

        var store = new MetadataSnapshotStore(maxEntries: maxEntries);
        var ttl = TimeSpan.FromMinutes(15);

        // A real barrier. Task.WhenAll alone can complete callbacks one after another on the
        // same thread and never overlap the critical region at all -- the sequential test this
        // replaces passed for exactly that reason.
        using var barrier = new Barrier(writers);
        var errors = new System.Collections.Concurrent.ConcurrentBag<Exception>();

        var threads = Enumerable.Range(0, writers).Select(i => new Thread(() =>
        {
            try
            {
                var principal = "CONTOSO\\user" + i;
                barrier.SignalAndWait();
                store.Set(Key(principal), Snapshot(principal), ttl);
            }
            catch (Exception ex)
            {
                errors.Add(ex);
            }
        })).ToList();

        foreach (var t in threads) t.Start();
        var allFinished = threads.All(t => t.Join(TimeSpan.FromSeconds(30)));

        // Join's timeout result is asserted, not discarded. A thread that deadlocks -- say
        // because someone later puts an await under the write lock -- never adds an entry and
        // never throws, so both assertions below would still hold and the test would pass
        // while masking exactly the bug it exists to catch.
        Assert.True(allFinished, "a writer thread did not finish; the store may deadlock");
        Assert.Empty(errors);
        Assert.True(
            store.Count <= maxEntries,
            $"concurrent writers overshot the ceiling: {store.Count} entries for a max of {maxEntries}");
    }

    [Fact]
    public void ConcurrentWriters_DoNotMixSnapshotsBetweenIdentities()
    {
        // A ceiling that holds while entries get shuffled between principals would be worse
        // than no ceiling. Whatever survives must still belong to the identity that wrote it.
        const int maxEntries = 8;
        const int writers = 32;

        var store = new MetadataSnapshotStore(maxEntries: maxEntries);
        var ttl = TimeSpan.FromMinutes(15);

        using var barrier = new Barrier(writers);
        var threads = Enumerable.Range(0, writers).Select(i => new Thread(() =>
        {
            var principal = "CONTOSO\\user" + i;
            barrier.SignalAndWait();
            store.Set(Key(principal), Snapshot(principal), ttl);
        })).ToList();

        foreach (var t in threads) t.Start();
        var allFinished = threads.All(t => t.Join(TimeSpan.FromSeconds(30)));

        Assert.True(allFinished, "a writer thread did not finish; the store may deadlock");
        Assert.True(store.Count <= maxEntries, "ceiling broken: " + store.Count);

        var survivors = 0;
        for (var i = 0; i < writers; i++)
        {
            var principal = "CONTOSO\\user" + i;
            var found = store.TryGet(Key(principal));
            if (found is null)
            {
                continue;
            }

            survivors++;
            Assert.Equal(principal, found.CubeName);
        }

        Assert.True(survivors > 0, "everything was evicted; the test proved nothing");
        Assert.True(survivors <= maxEntries, "more survivors than the ceiling allows");
    }

    [Fact]
    public void ReplacingAnExistingKey_DoesNotEvictAnybody()
    {
        // A replacement cannot grow the count, so it must not cost another principal their
        // entry. Getting this wrong would make a busy user quietly evict everyone else.
        var store = new MetadataSnapshotStore(maxEntries: 3);
        var ttl = TimeSpan.FromMinutes(15);

        store.Set(Key("CONTOSO\\alice"), Snapshot("CONTOSO\\alice"), ttl);
        store.Set(Key("CONTOSO\\bob"), Snapshot("CONTOSO\\bob"), ttl);
        store.Set(Key("CONTOSO\\carol"), Snapshot("CONTOSO\\carol"), ttl);

        for (var i = 0; i < 10; i++)
        {
            store.Set(Key("CONTOSO\\alice"), Snapshot("CONTOSO\\alice"), ttl);
        }

        Assert.Equal(3, store.Count);
        Assert.NotNull(store.TryGet(Key("CONTOSO\\bob")));
        Assert.NotNull(store.TryGet(Key("CONTOSO\\carol")));
    }

    [Fact]
    public void ADifferentCatalogForTheSamePrincipal_IsADifferentEntry()
    {
        var store = new MetadataSnapshotStore();
        var ttl = TimeSpan.FromMinutes(15);

        store.Set(Key("CONTOSO\\alice", "Catalog A"), Snapshot("A"), ttl);
        store.Set(Key("CONTOSO\\alice", "Catalog B"), Snapshot("B"), ttl);

        Assert.Equal("A", store.TryGet(Key("CONTOSO\\alice", "Catalog A"))!.CubeName);
        Assert.Equal("B", store.TryGet(Key("CONTOSO\\alice", "Catalog B"))!.CubeName);
    }
}
