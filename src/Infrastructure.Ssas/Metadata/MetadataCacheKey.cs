using System.Security.Cryptography;
using System.Text;
using SsasStudio.Domain.Identity;

namespace SsasStudio.Infrastructure.Ssas.Metadata;

/// <summary>
/// The cache key for one security-scoped metadata snapshot (TASK-0032).
///
/// Metadata is filtered by SSAS for the CALLER, so a snapshot belongs to one principal
/// against one catalog and nothing else. Every component that could change what SSAS
/// returns is part of the key, and the key is compared by value:
///
/// - the effective principal's NAME, so two users never share an entry;
/// - the identity SOURCE, because a delegated call and a process-identity fallback can
///   resolve to different SSAS principals and must never share an entry;
/// - the connection ID, server and catalog, so two models never share an entry;
/// - a configuration version, so a connection catalog edit cannot serve a stale snapshot.
///
/// Name comparison is ORDINAL, deliberately. Windows account names are compared
/// case-insensitively by Windows itself, but folding case here would mean deciding that
/// "DOMAIN\alice" and "domain\ALICE" are the same principal on this layer's authority. If
/// they are, they get two entries and one extra read; if they are somehow not, they never
/// share one. Fail-closed costs a cache miss.
/// </summary>
public sealed record MetadataCacheKey(
    string PrincipalName,
    EffectiveIdentitySource IdentitySource,
    string ConnectionId,
    string Server,
    string Catalog,
    string ConfigurationVersion)
{
    public static MetadataCacheKey For(EngineContext context, string configurationVersion) =>
        new(
            context.Identity.Name,
            context.Identity.Source,
            context.ConnectionId,
            context.Server,
            context.Catalog,
            configurationVersion);

    /// <summary>
    /// A short, non-reversible fingerprint for LOGGING. Hit and miss rates are worth
    /// observing; who asked for what is not, and an account name in a log line is a
    /// disclosure the rest of this codebase is careful to avoid. Keyed with a per-process
    /// random value so the digest cannot be confirmed against a guessed principal.
    /// </summary>
    public string Fingerprint()
    {
        // Unit separator: it cannot occur in an account, server or catalog name. A space
        // could, and would let two different key tuples collapse into one payload.
        var payload = string.Join(
            '\u001F',
            PrincipalName,
            IdentitySource.ToString(),
            ConnectionId,
            Server,
            Catalog,
            ConfigurationVersion);

        var digest = HMACSHA256.HashData(LogKey, Encoding.UTF8.GetBytes(payload));
        return Convert.ToHexString(digest.AsSpan(0, 6));
    }

    private static readonly byte[] LogKey = RandomNumberGenerator.GetBytes(32);
}
