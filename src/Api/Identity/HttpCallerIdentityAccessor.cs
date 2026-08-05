using System.Security.Principal;
using SsasStudio.Domain.Identity;

namespace SsasStudio.Api.Identity;

// Resolves the effective identity from the authenticated request. This is the only place
// in the solution that reads HttpContext.User for identity purposes; Infrastructure.Ssas
// depends on the ICallerIdentityAccessor abstraction, not on ASP.NET Core types.
public sealed class HttpCallerIdentityAccessor : ICallerIdentityAccessor
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public HttpCallerIdentityAccessor(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public EffectiveIdentity Resolve()
    {
        if (_httpContextAccessor.HttpContext?.User?.Identity is WindowsIdentity windowsIdentity
            && windowsIdentity.IsAuthenticated)
        {
            var source = IsDelegationCapable(windowsIdentity)
                ? EffectiveIdentitySource.DelegatedWindowsIdentity
                : EffectiveIdentitySource.ProcessIdentityFallback;

            return new EffectiveIdentity(windowsIdentity.Name ?? "unknown", source);
        }

        // No authenticated Windows principal on the request (anonymous/dev call, or a
        // non-Negotiate authentication result). The process identity will be used and
        // that fact is always surfaced, never hidden, to the caller of this method.
        var processName = WindowsIdentity.GetCurrent().Name ?? "unknown";
        return new EffectiveIdentity(processName, EffectiveIdentitySource.ProcessIdentityFallback);
    }

    public WindowsIdentity? TryGetDelegationCapableWindowsIdentity()
    {
        if (_httpContextAccessor.HttpContext?.User?.Identity is WindowsIdentity windowsIdentity
            && windowsIdentity.IsAuthenticated
            && IsDelegationCapable(windowsIdentity))
        {
            return windowsIdentity;
        }

        return null;
    }

    private static bool IsDelegationCapable(WindowsIdentity windowsIdentity) =>
        windowsIdentity.ImpersonationLevel == TokenImpersonationLevel.Delegation;
}
