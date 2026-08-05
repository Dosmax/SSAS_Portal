using System.Collections.Concurrent;

namespace SsasStudio.Api.Queries;

/// <summary>
/// Tracks in-flight POST /queries requests by (owner, correlation ID) so a separate
/// POST /queries/{correlationId}/cancel request can request best-effort cancellation
/// (docs/architecture/API_CONTRACTS.md). Registered as a singleton; each entry's
/// lifetime is exactly one in-flight request (registered at the start, completed in a
/// <c>finally</c> block).
///
/// Correlation IDs are non-secret and client-controllable on the wire (see
/// docs/testing/SECURITY_TESTS.md), so the registry key also carries the caller's own
/// effective identity (TASK-0016 hardening): a caller can only ever cancel a query that
/// THEY registered, never another user's, even if they learn or guess that user's
/// correlation ID.
/// </summary>
public interface IQueryCancellationRegistry
{
    CancellationTokenSource Register(string ownerId, string correlationId, CancellationToken outerToken);

    void Complete(string ownerId, string correlationId);

    /// <returns>True if a matching in-flight query registered by THIS SAME owner was
    /// found and asked to cancel; false if no query with that (owner, correlation ID)
    /// pair is currently running (it may have already finished, failed, never existed,
    /// or belong to a different owner entirely — this is intentionally indistinguishable
    /// to the caller, since confirming existence of another user's correlation ID, or
    /// that it belongs to someone else, would be an information disclosure).</returns>
    bool TryCancel(string ownerId, string correlationId);
}

public sealed class QueryCancellationRegistry : IQueryCancellationRegistry
{
    private readonly ConcurrentDictionary<(string OwnerId, string CorrelationId), CancellationTokenSource> _bySource = new();

    public CancellationTokenSource Register(string ownerId, string correlationId, CancellationToken outerToken)
    {
        var linked = CancellationTokenSource.CreateLinkedTokenSource(outerToken);
        _bySource[(ownerId, correlationId)] = linked;
        return linked;
    }

    public void Complete(string ownerId, string correlationId)
    {
        if (_bySource.TryRemove((ownerId, correlationId), out var linked))
        {
            linked.Dispose();
        }
    }

    public bool TryCancel(string ownerId, string correlationId)
    {
        if (!_bySource.TryGetValue((ownerId, correlationId), out var linked))
        {
            return false;
        }

        try
        {
            linked.Cancel();
            return true;
        }
        catch (ObjectDisposedException)
        {
            return false;
        }
    }
}
