using System.Security.Principal;

namespace SsasStudio.Domain.Identity;

/// <summary>
/// Resolves the caller's effective identity for the current request. Implemented in the
/// Api layer (which owns transport/authentication) and consumed by Infrastructure.Ssas so
/// that every SSAS call can be attributed to the same identity used for authorization.
/// See docs/architecture/SYSTEM_OVERVIEW.md "Non-negotiable boundaries".
/// </summary>
public interface ICallerIdentityAccessor
{
    /// <summary>Describes who the caller is and how confidently that identity can be
    /// delegated to SSAS. Always available, even in the fallback case.</summary>
    EffectiveIdentity Resolve();

    /// <summary>
    /// Returns a Windows identity suitable for <see cref="WindowsIdentity.RunImpersonated(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle, Action)"/>
    /// only when the current request was authenticated with a delegation-capable token
    /// (Kerberos, not NTLM). Returns null otherwise; callers must then use the process
    /// identity and must not claim per-user delegation occurred.
    /// </summary>
    WindowsIdentity? TryGetDelegationCapableWindowsIdentity();
}
