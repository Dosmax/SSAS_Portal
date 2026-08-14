using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;
using SsasStudio.Infrastructure.Ssas.Metadata;

namespace SsasStudio.Ssas.IntegrationTests;

/// <summary>
/// TASK-0032. The cache is a security boundary before it is a speed-up: a snapshot is what
/// SSAS chose to show ONE principal against ONE catalog. Most of what follows proves entries
/// are NOT shared, which matters more than proving they are reused.
/// </summary>
public sealed class CachingSsasMetadataServiceTests
{
    private sealed class CountingReader : ISsasMetadataService
    {
        public int Calls;
        public TimeSpan Delay = TimeSpan.Zero;
        public Exception? Throw;

        public async Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref Calls);
            if (Delay > TimeSpan.Zero)
            {
                await Task.Delay(Delay, cancellationToken);
            }

            cancellationToken.ThrowIfCancellationRequested();

            if (Throw is not null)
            {
                throw Throw;
            }

            // The catalog is echoed into the snapshot so a test can tell WHICH model a cached
            // entry came from, not merely that some entry was returned.
            return new ModelMetadata(
                context.ConnectionId,
                context.Catalog,
                new List<TableMetadata>
                {
                    new(context.Catalog + " table", true, Array.Empty<ColumnMetadata>(), Array.Empty<MeasureMetadata>(), Array.Empty<HierarchyMetadata>())
                },
                DateTimeOffset.UtcNow);
        }
    }

    private sealed class FakeTime : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 8, 13, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now = _now.Add(by);
    }

    private static EngineContext Context(
        string principal = "CONTOSO\\alice",
        EffectiveIdentitySource source = EffectiveIdentitySource.DelegatedWindowsIdentity,
        string connectionId = "model-a",
        string server = "SERVER1",
        string catalog = "Catalog A") =>
        new(connectionId, server, catalog, new EffectiveIdentity(principal, source), "corr-1");

    private static CachingSsasMetadataService Build(
        CountingReader reader, MetadataSnapshotStore store, int ttlMinutes = 15)
    {
        var limits = QueryLimits.CreateDefault();
        limits.MetadataCacheMinutes = ttlMinutes;
        return new CachingSsasMetadataService(
            reader, store, Options.Create(limits), NullLogger<CachingSsasMetadataService>.Instance);
    }

    [Fact]
    public async Task FirstRead_GoesToSsas_AndTheSecondIsServedFromTheSnapshot()
    {
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore());

        var first = await svc.GetMetadataAsync(Context(), CancellationToken.None);
        var second = await svc.GetMetadataAsync(Context(), CancellationToken.None);

        Assert.Equal(1, reader.Calls);
        Assert.Same(first, second);
    }

    [Fact]
    public async Task SixSequentialQueries_ReadSsasOnce()
    {
        // The shape TASK-0031 measured: an exploration session paid the full metadata read
        // once per query. Six queries now cost one read.
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore());

        for (var i = 0; i < 6; i++)
        {
            await svc.GetMetadataAsync(Context(), CancellationToken.None);
        }

        Assert.Equal(1, reader.Calls);
    }

    [Fact]
    public async Task AnEntryExpires_Absolutely_AndIsNotExtendedByBeingRead()
    {
        var time = new FakeTime();
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore(timeProvider: time), ttlMinutes: 15);

        await svc.GetMetadataAsync(Context(), CancellationToken.None);

        // Read repeatedly across the window. A SLIDING expiry would keep renewing it here.
        time.Advance(TimeSpan.FromMinutes(10));
        await svc.GetMetadataAsync(Context(), CancellationToken.None);
        time.Advance(TimeSpan.FromMinutes(10));
        await svc.GetMetadataAsync(Context(), CancellationToken.None);

        Assert.Equal(2, reader.Calls);
    }

    [Fact]
    public async Task ADifferentPrincipal_NeverSeesAnotherPrincipalsSnapshot()
    {
        var reader = new CountingReader();
        var store = new MetadataSnapshotStore();
        var svc = Build(reader, store);

        var alice = await svc.GetMetadataAsync(Context(principal: "CONTOSO\\alice"), CancellationToken.None);
        var bob = await svc.GetMetadataAsync(Context(principal: "CONTOSO\\bob"), CancellationToken.None);

        Assert.Equal(2, reader.Calls);
        Assert.NotSame(alice, bob);
    }

    [Fact]
    public async Task ADifferentIdentitySource_IsADifferentPrincipal()
    {
        // A delegated call and a process-identity fallback can reach SSAS as different
        // accounts entirely. Sharing an entry between them would serve one identity's
        // authorized object list to another.
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore());

        await svc.GetMetadataAsync(Context(source: EffectiveIdentitySource.DelegatedWindowsIdentity), CancellationToken.None);
        await svc.GetMetadataAsync(Context(source: EffectiveIdentitySource.ProcessIdentityFallback), CancellationToken.None);

        Assert.Equal(2, reader.Calls);
    }

    [Theory]
    [InlineData("model-b", "SERVER1", "Catalog A")]
    [InlineData("model-a", "SERVER2", "Catalog A")]
    [InlineData("model-a", "SERVER1", "Catalog B")]
    public async Task ADifferentModelConnectionOrCatalog_GetsItsOwnEntry(string connectionId, string server, string catalog)
    {
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore());

        var first = await svc.GetMetadataAsync(Context(), CancellationToken.None);
        var second = await svc.GetMetadataAsync(
            Context(connectionId: connectionId, server: server, catalog: catalog), CancellationToken.None);

        Assert.Equal(2, reader.Calls);
        Assert.NotSame(first, second);
    }

    [Fact]
    public async Task TwoSimultaneousIdenticalLoads_AreCoalescedIntoOneRead()
    {
        var reader = new CountingReader { Delay = TimeSpan.FromMilliseconds(200) };
        var svc = Build(reader, new MetadataSnapshotStore());

        var a = svc.GetMetadataAsync(Context(), CancellationToken.None);
        var b = svc.GetMetadataAsync(Context(), CancellationToken.None);
        var results = await Task.WhenAll(a, b);

        Assert.Equal(1, reader.Calls);
        Assert.Same(results[0], results[1]);
    }

    [Fact]
    public async Task TwoSimultaneousLoadsForDifferentPrincipals_AreNotCoalesced()
    {
        // Coalescing must key on the same thing the cache does, or it would hand one
        // principal the snapshot another principal's read produced.
        var reader = new CountingReader { Delay = TimeSpan.FromMilliseconds(200) };
        var svc = Build(reader, new MetadataSnapshotStore());

        var a = svc.GetMetadataAsync(Context(principal: "CONTOSO\\alice"), CancellationToken.None);
        var b = svc.GetMetadataAsync(Context(principal: "CONTOSO\\bob"), CancellationToken.None);
        await Task.WhenAll(a, b);

        Assert.Equal(2, reader.Calls);
    }

    [Fact]
    public async Task AFailedRead_IsNotCached()
    {
        var reader = new CountingReader { Throw = new InvalidOperationException("SSAS is down") };
        var svc = Build(reader, new MetadataSnapshotStore());

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => svc.GetMetadataAsync(Context(), CancellationToken.None));

        // Caching the failure would turn a transient outage into a TTL-long outage.
        reader.Throw = null;
        var recovered = await svc.GetMetadataAsync(Context(), CancellationToken.None);

        Assert.NotNull(recovered);
        Assert.Equal(2, reader.Calls);
    }

    [Fact]
    public async Task ACancelledRead_IsNotCached()
    {
        var reader = new CountingReader { Delay = TimeSpan.FromMilliseconds(200) };
        var svc = Build(reader, new MetadataSnapshotStore());

        using var cts = new CancellationTokenSource();
        var pending = svc.GetMetadataAsync(Context(), cts.Token);
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);

        var after = await svc.GetMetadataAsync(Context(), CancellationToken.None);

        Assert.NotNull(after);
        Assert.Equal(2, reader.Calls);
    }

    [Fact]
    public async Task TtlOfZero_DisablesTheCacheEntirely()
    {
        var reader = new CountingReader();
        var svc = Build(reader, new MetadataSnapshotStore(), ttlMinutes: 0);

        await svc.GetMetadataAsync(Context(), CancellationToken.None);
        await svc.GetMetadataAsync(Context(), CancellationToken.None);
        await svc.GetMetadataAsync(Context(), CancellationToken.None);

        Assert.Equal(3, reader.Calls);
    }

    [Fact]
    public async Task TheEntryCountIsBounded()
    {
        var reader = new CountingReader();
        var store = new MetadataSnapshotStore(maxEntries: 4);
        var svc = Build(reader, store);

        for (var i = 0; i < 20; i++)
        {
            await svc.GetMetadataAsync(Context(principal: "CONTOSO\\user" + i), CancellationToken.None);
        }

        Assert.True(store.Count <= 4, "the store must not grow without bound; it held " + store.Count);
    }

    [Fact]
    public void TheLogFingerprint_RevealsNeitherPrincipalNorCatalog()
    {
        // Hit rates are worth logging. Who asked for what is not.
        var key = MetadataCacheKey.For(Context(principal: "CONTOSO\\alice", catalog: "Payroll"), "v1");
        var fingerprint = key.Fingerprint();

        Assert.DoesNotContain("alice", fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("CONTOSO", fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Payroll", fingerprint, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(fingerprint, MetadataCacheKey.For(Context(principal: "CONTOSO\\alice", catalog: "Payroll"), "v1").Fingerprint());
        Assert.NotEqual(fingerprint, MetadataCacheKey.For(Context(principal: "CONTOSO\\bob", catalog: "Payroll"), "v1").Fingerprint());
    }
}
