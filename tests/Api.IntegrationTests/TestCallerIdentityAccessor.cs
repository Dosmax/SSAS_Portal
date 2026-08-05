using Microsoft.AspNetCore.Http;
using SsasStudio.Domain.Identity;

namespace SsasStudio.Api.IntegrationTests;

// The real HttpCallerIdentityAccessor (src/Api/Identity) only ever reads a
// System.Security.Principal.WindowsIdentity off HttpContext.User -- correct for
// production (ADR-008, Windows Integrated Authentication) but it means the name on
// TestAuthHandler's plain ClaimsIdentity (a non-Windows principal, by design -- see its
// own doc comment) is NEVER consulted: every request would silently fall through to
// WindowsIdentity.GetCurrent().Name, i.e. the actual OS account running the test process,
// for every test regardless of TestAuthHandler's configured UserName. That collapses two
// different "callers" (e.g. CustomWebApplicationFactory.CallerName "alice" vs "bob") onto
// the SAME effective identity, which would make an ownership/IDOR test meaningless
// (silently pass or fail for the wrong reason). This test double instead reads the
// authenticated ClaimsPrincipal's Name claim directly, so AnalysesControllerTests can
// exercise two genuinely distinct caller identities. Never used outside "Testing" (see
// CustomWebApplicationFactory.ConfigureWebHost) -- production always uses the real
// HttpCallerIdentityAccessor unchanged.
internal sealed class TestCallerIdentityAccessor : ICallerIdentityAccessor
{
    private readonly IHttpContextAccessor _httpContextAccessor;

    public TestCallerIdentityAccessor(IHttpContextAccessor httpContextAccessor)
    {
        _httpContextAccessor = httpContextAccessor;
    }

    public EffectiveIdentity Resolve()
    {
        var name = _httpContextAccessor.HttpContext?.User?.Identity?.Name ?? "unknown";
        return new EffectiveIdentity(name, EffectiveIdentitySource.ProcessIdentityFallback);
    }

    public System.Security.Principal.WindowsIdentity? TryGetDelegationCapableWindowsIdentity() => null;
}
