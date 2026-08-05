using System.Security.Principal;

namespace SsasStudio.Infrastructure.Ssas.Identity;

/// <summary>
/// Runs synchronous ADOMD.NET work under Windows impersonation when a delegation-capable
/// identity is available, otherwise runs it as the API process identity. ADOMD.NET has no
/// async API, so the work is fully synchronous inside <see cref="WindowsIdentity.RunImpersonated{T}(Microsoft.Win32.SafeHandles.SafeAccessTokenHandle, Func{T})"/>;
/// this deliberately avoids flowing impersonation across `await` boundaries, which is not
/// reliably supported.
/// </summary>
internal static class ImpersonationRunner
{
    public static Task<T> RunAsync<T>(WindowsIdentity? delegationIdentity, Func<T> work, CancellationToken cancellationToken)
    {
        return Task.Run(() =>
        {
            cancellationToken.ThrowIfCancellationRequested();

            return delegationIdentity is not null
                ? WindowsIdentity.RunImpersonated(delegationIdentity.AccessToken, work)
                : work();
        }, cancellationToken);
    }
}
