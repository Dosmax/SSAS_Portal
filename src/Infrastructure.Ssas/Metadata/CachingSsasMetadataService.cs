using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SsasStudio.Domain.Identity;
using SsasStudio.Domain.Metadata;
using SsasStudio.Domain.Query;

namespace SsasStudio.Infrastructure.Ssas.Metadata;

/// <summary>
/// Caches the security-scoped metadata snapshot for <c>QueryLimits.MetadataCacheMinutes</c>
/// (TASK-0032). Decorates the real reader; it never talks to SSAS itself.
///
/// The setting has existed since the query engine was built and was read by nothing, so every
/// query, member search and export re-read the whole model first: measured at 673-987 ms per
/// request against the corporate model, and about a quarter of the wall clock of a six-query
/// exploration session (TASK-0031 discovery).
///
/// SECURITY. A snapshot is what SSAS chose to show ONE principal against ONE catalog, so the
/// entry belongs to that pair and nothing else -- see <see cref="MetadataCacheKey"/> for what
/// the key includes and why. Two properties matter more than the speed:
///
/// - No entry is ever served to a different principal, identity source, connection, server,
///   catalog or configuration version. A miss costs one read; a wrong hit would show one user
///   another user's authorized object list.
/// - Expiration is ABSOLUTE, never sliding. A sliding window would let an actively used
///   snapshot outlive an authorization change indefinitely.
///
/// REVOCATION WINDOW, stated plainly because it is a real weakening: when a user's SSAS
/// permissions change -- a role removed, an object hidden by OLS -- this cache can keep
/// serving the previous metadata for up to the configured TTL. It affects what the Model
/// Explorer OFFERS, never what SSAS returns: every query is still executed by SSAS under the
/// caller's own identity.
///
/// What the user actually gets differs by mechanism, and the two are worth telling apart
/// because they look nothing alike in a support call:
///
/// - RLS revoked or restricted: the object still exists in the caller's schema, the query
///   SUCCEEDS, and it can return zero rows.
/// - OLS removed the object from the schema: a query built from a stale snapshot normally
///   FAILS at the server, because the object it names is not there for this caller. The error
///   is classified and sanitized on the way out (<c>SsasErrorClassifier</c>,
///   <c>SsasExceptionHandler</c>) and stays generic -- the raw provider message never reaches
///   the caller -- so a stale snapshot cannot be turned into an existence oracle.
///
/// In neither case is data returned outside the caller's authorization. What can outlive the
/// change is the OFFERED metadata: previously visible objects may stay listed until the
/// absolute TTL expires.
///
/// Set <c>MetadataCacheMinutes</c> to 0 to disable caching entirely and restore read-through
/// behavior.
/// </summary>
public sealed class CachingSsasMetadataService : ISsasMetadataService
{
    private readonly ISsasMetadataService _inner;
    private readonly MetadataSnapshotStore _store;
    private readonly ILogger<CachingSsasMetadataService> _logger;
    private readonly QueryLimits _limits;

    public CachingSsasMetadataService(
        ISsasMetadataService inner,
        MetadataSnapshotStore store,
        IOptions<QueryLimits> limits,
        ILogger<CachingSsasMetadataService> logger)
    {
        _inner = inner;
        _store = store;
        _limits = limits.Value;
        _logger = logger;
    }

    public async Task<ModelMetadata> GetMetadataAsync(EngineContext context, CancellationToken cancellationToken)
    {
        if (_limits.MetadataCacheMinutes <= 0)
        {
            return await _inner.GetMetadataAsync(context, cancellationToken);
        }

        var key = MetadataCacheKey.For(context, ConfigurationVersion);

        var hit = _store.TryGet(key);
        if (hit is not null)
        {
            _logger.LogDebug("Metadata cache hit. key={KeyFingerprint}", key.Fingerprint());
            return hit;
        }

        var gate = _store.GateFor(key);
        await gate.WaitAsync(cancellationToken);
        try
        {
            // Someone else may have populated it while this call waited on the gate. That is
            // the coalescing: the second caller returns the first caller's result instead of
            // issuing an identical read.
            var afterWait = _store.TryGet(key);
            if (afterWait is not null)
            {
                _logger.LogDebug("Metadata cache coalesced hit. key={KeyFingerprint}", key.Fingerprint());
                return afterWait;
            }

            // Only a completed, successful read is stored. An exception propagates without
            // storing anything, and so does a cancellation: caching a failure would turn a
            // transient outage into a TTL-long one, and a cancelled read may be incomplete.
            var metadata = await _inner.GetMetadataAsync(context, cancellationToken);

            _store.Set(key, metadata, TimeSpan.FromMinutes(_limits.MetadataCacheMinutes));

            _logger.LogInformation(
                "Metadata cache miss; snapshot cached. key={KeyFingerprint} ttlMinutes={TtlMinutes} tables={TableCount} entries={EntryCount}",
                key.Fingerprint(),
                _limits.MetadataCacheMinutes,
                metadata.Tables.Count,
                _store.Count);

            return metadata;
        }
        finally
        {
            _store.ReleaseGate(key, gate);
        }
    }

    /// <summary>
    /// The configuration component of the key, and an honest account of what it covers.
    ///
    /// The configuration inputs that can change WHAT SSAS RETURNS -- the connection ID, its
    /// server and its catalog -- are already key components in their own right, so re-pointing
    /// a connection at a different catalog cannot serve a stale snapshot even without this.
    /// The cache is also per-process and in-memory, so it cannot outlive a deployment.
    ///
    /// What it is for: bump it when the SHAPE of the snapshot changes, so a reader change is
    /// never read back through an entry built by the previous shape. It is not a substitute
    /// for a hot-reload story -- if configuration hot-reload is ever added, this must become
    /// the reloaded configuration's own version, not a constant.
    /// </summary>
    private const string ConfigurationVersion = "v1";
}
