using System.Security.Principal;
using SsasStudio.Domain.Identity;

namespace SsasStudio.Ssas.IntegrationTests;

// Test double standing in for the Api layer's HttpCallerIdentityAccessor. It never
// claims delegation is available (TryGetDelegationCapableWindowsIdentity always returns
// null), so every test using it exercises the process-identity fallback path honestly.
// A real two-identity delegation proof needs a domain-joined environment; see
// RlsOlsTwoIdentityProofTests.
internal sealed class FakeCallerIdentityAccessor : ICallerIdentityAccessor
{
    public EffectiveIdentity Resolve() =>
        new(WindowsIdentity.GetCurrent().Name ?? "unknown", EffectiveIdentitySource.ProcessIdentityFallback);

    public WindowsIdentity? TryGetDelegationCapableWindowsIdentity() => null;
}
