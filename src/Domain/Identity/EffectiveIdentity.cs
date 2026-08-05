namespace SsasStudio.Domain.Identity;

/// <summary>
/// Represents the identity that will be presented to SSAS for a metadata or query
/// operation. SSAS remains authoritative for RLS/OLS; this type only carries the
/// resolved identity, it never carries pre-computed authorization decisions.
/// </summary>
/// <param name="Name">Windows account name (DOMAIN\user) or local account name.</param>
/// <param name="Source">How the identity was established. Never assume delegation succeeded
/// just because a name is present; check <see cref="Source"/>.</param>
public sealed record EffectiveIdentity(string Name, EffectiveIdentitySource Source);

public enum EffectiveIdentitySource
{
    /// <summary>
    /// The caller's Windows identity was resolved from the authenticated request and
    /// impersonated for the SSAS call (Negotiate/Kerberos, delegation-capable token).
    /// This is the only source that satisfies the "same effective identity for metadata
    /// and data" requirement end-to-end.
    /// </summary>
    DelegatedWindowsIdentity,

    /// <summary>
    /// No delegation-capable token was available (for example NTLM without delegation,
    /// or an un-authenticated development request). The call ran as the API process
    /// identity instead of the caller's identity. This must never be treated as proof
    /// of per-user RLS/OLS behavior.
    /// </summary>
    ProcessIdentityFallback
}
