using System.Collections.Concurrent;
using SsasStudio.Domain.Metadata;

namespace SsasStudio.Infrastructure.Ssas.Metadata;

/// <summary>
/// The store behind <see cref="CachingSsasMetadataService"/> (TASK-0032): entries keyed by
/// principal and catalog, absolute expiry only, bounded count.
///
/// Purpose-built rather than <c>IMemoryCache</c>, and that is a deliberate choice this
/// project's dependency rule asks to justify. Every behaviour required here is a restriction
/// rather than a feature: expiry must be absolute and never sliding, a failed or cancelled
/// read must never be stored, the entry count must be bounded, and equivalent concurrent
/// loads must coalesce. Configuring a general cache to refuse all of that is more code than
/// writing the small store that only does it, and it would put a new package in an assembly
/// whose whole job is talking to ADOMD.
///
/// Nothing here decides authorization. It stores what SSAS already decided to show one
/// principal, and hands the same object back for as long as the TTL allows.
/// </summary>
public sealed class MetadataSnapshotStore
{
    private sealed record Entry(ModelMetadata Metadata, DateTimeOffset ExpiresAt);

    private readonly ConcurrentDictionary<MetadataCacheKey, Entry> _entries = new();
    private readonly ConcurrentDictionary<MetadataCacheKey, SemaphoreSlim> _gates = new();
    private readonly int _maxEntries;
    private readonly TimeProvider _time;

    /// <param name="maxEntries">
    /// A ceiling on DISTINCT principal/catalog pairs held at once, not on bytes. One entry is
    /// one model's snapshot for one user; the count is what grows with users and models, and
    /// it is the number an operator can reason about.
    /// </param>
    public MetadataSnapshotStore(int maxEntries = 512, TimeProvider? timeProvider = null)
    {
        _maxEntries = Math.Max(1, maxEntries);
        _time = timeProvider ?? TimeProvider.System;
    }

    public int Count => _entries.Count;

    /// <summary>
    /// Returns a live snapshot, or null when there is none or it has expired. An expired entry
    /// is removed on the way out rather than left to accumulate.
    /// </summary>
    public ModelMetadata? TryGet(MetadataCacheKey key)
    {
        if (!_entries.TryGetValue(key, out var entry))
        {
            return null;
        }

        if (entry.ExpiresAt <= _time.GetUtcNow())
        {
            _entries.TryRemove(new KeyValuePair<MetadataCacheKey, Entry>(key, entry));
            return null;
        }

        return entry.Metadata;
    }

    /// <summary>
    /// Stores a snapshot with an ABSOLUTE lifetime. Re-storing the same key restarts that
    /// lifetime, which is correct -- it is a fresh read from SSAS -- and is not the same as a
    /// sliding window, which would extend an entry merely because someone read it.
    /// </summary>
    public void Set(MetadataCacheKey key, ModelMetadata metadata, TimeSpan ttl)
    {
        Evict();
        _entries[key] = new Entry(metadata, _time.GetUtcNow().Add(ttl));
    }

    /// <summary>
    /// Serializes loads of the SAME key so two concurrent callers issue one read. Per key, not
    /// global: a slow read for one model must not stall an unrelated one.
    /// </summary>
    public SemaphoreSlim GateFor(MetadataCacheKey key) => _gates.GetOrAdd(key, _ => new SemaphoreSlim(1, 1));

    /// <summary>Releases a gate nobody is waiting on, so the gate map cannot grow forever.</summary>
    public void ReleaseGate(MetadataCacheKey key, SemaphoreSlim gate)
    {
        gate.Release();
        if (gate.CurrentCount == 1)
        {
            // A racing caller may re-add a gate immediately; it still gets mutual exclusion,
            // at worst issuing one duplicate read.
            _gates.TryRemove(new KeyValuePair<MetadataCacheKey, SemaphoreSlim>(key, gate));
        }
    }

    private void Evict()
    {
        if (_entries.Count < _maxEntries)
        {
            return;
        }

        var now = _time.GetUtcNow();
        foreach (var (key, entry) in _entries)
        {
            if (entry.ExpiresAt <= now)
            {
                _entries.TryRemove(new KeyValuePair<MetadataCacheKey, Entry>(key, entry));
            }
        }

        // Still full of live entries: drop the ones closest to expiring. They are the ones
        // whose loss costs the least, and dropping is always safe -- the next caller re-reads.
        if (_entries.Count >= _maxEntries)
        {
            foreach (var (key, entry) in _entries.OrderBy(e => e.Value.ExpiresAt).Take(_entries.Count - _maxEntries + 1))
            {
                _entries.TryRemove(new KeyValuePair<MetadataCacheKey, Entry>(key, entry));
            }
        }
    }
}
