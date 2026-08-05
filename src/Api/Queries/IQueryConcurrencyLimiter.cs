using System.Collections.Concurrent;

namespace SsasStudio.Api.Queries;

/// <summary>
/// Enforces <c>QueryLimits.MaxConcurrentInteractiveQueriesPerUser</c> (TASK-0016
/// hardening: this limit was declared since TASK-0003 but never actually consumed
/// anywhere -- confirmed by TASK-0015's own noted residual finding -- meaning a single
/// caller could previously fire an unbounded number of concurrent interactive queries,
/// each holding a short-lived ADOMD connection, with no per-user throttle). Tracks an
/// in-flight count per caller effective identity, the same "one entry per in-flight
/// request lifetime, registered at the start and released in a <c>finally</c> block"
/// pattern <see cref="IQueryCancellationRegistry"/> already uses for per-correlation-id
/// cancellation -- this is the companion count-per-owner tracker. Registered as a
/// singleton so the count is shared across every request the process handles, not scoped
/// per-request.
/// </summary>
public interface IQueryConcurrencyLimiter
{
    /// <summary>
    /// Attempts to reserve one of <paramref name="maxConcurrent"/> concurrent interactive
    /// query slots for <paramref name="ownerId"/>. Returns true and reserves a slot (which
    /// the caller MUST release via <see cref="Exit"/>, even on failure/cancellation/
    /// timeout, e.g. in a <c>finally</c> block) if the owner's current in-flight count is
    /// below the limit; returns false (reserving nothing) otherwise.
    /// </summary>
    bool TryEnter(string ownerId, int maxConcurrent);

    /// <summary>Releases a previously reserved slot for <paramref name="ownerId"/>. Safe to
    /// call even if the owner's count is already zero (never goes negative) -- defensive
    /// only, since every real caller pairs this with a prior successful
    /// <see cref="TryEnter"/>.</summary>
    void Exit(string ownerId);
}

public sealed class QueryConcurrencyLimiter : IQueryConcurrencyLimiter
{
    private readonly ConcurrentDictionary<string, int> _inFlightCountByOwner = new(StringComparer.Ordinal);

    public bool TryEnter(string ownerId, int maxConcurrent)
    {
        while (true)
        {
            var current = _inFlightCountByOwner.GetOrAdd(ownerId, 0);
            if (current >= maxConcurrent)
            {
                return false;
            }

            // Optimistic CAS instead of a lock: contention is bounded by one owner's own
            // concurrent requests (typically tiny, bounded by maxConcurrent itself), and a
            // lost race here just means retrying, never an incorrect count.
            if (_inFlightCountByOwner.TryUpdate(ownerId, current + 1, current))
            {
                return true;
            }
        }
    }

    public void Exit(string ownerId)
    {
        while (true)
        {
            if (!_inFlightCountByOwner.TryGetValue(ownerId, out var current) || current <= 0)
            {
                return;
            }

            if (current == 1)
            {
                // Atomically remove rather than update-to-zero, so this dictionary doesn't
                // keep a permanent zero-valued entry for every distinct owner ever seen
                // over the life of the singleton process (TASK-0016 code-review finding:
                // unbounded, never-shrinking growth). The KeyValuePair-based Remove only
                // succeeds if the stored value still exactly matches 1 at this instant, so
                // a concurrent TryEnter that already bumped it to 2 safely loses this race
                // and we retry against the fresh value instead of deleting a live slot out
                // from under it.
                if (((ICollection<KeyValuePair<string, int>>)_inFlightCountByOwner)
                    .Remove(new KeyValuePair<string, int>(ownerId, 1)))
                {
                    return;
                }

                continue;
            }

            if (_inFlightCountByOwner.TryUpdate(ownerId, current - 1, current))
            {
                return;
            }
        }
    }
}
